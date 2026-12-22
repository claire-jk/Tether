"""共用：讀 PSD/PSB → 簡化圖層樹；寫出 Unity PSD Importer 可讀的 PSB。

Unity 的 PSD Importer 會忽略：圖層不透明度、混合模式、圖層效果、剪裁遮色片。
因此這裡把「能烘焙的」烘進像素，「不能烘焙的」記成警告。
"""
import struct
from dataclasses import dataclass, field

import numpy as np
from psd_tools import PSDImage
from psd_tools.compression import compress
from psd_tools.constants import Compression

BLEND = {  # 剪裁圖層合併進底層時支援的混合模式 (s=上層, d=下層)
    "norm": lambda s, d: s,
    "mul ": lambda s, d: s * d,
    "scrn": lambda s, d: s + d - s * d,
    "over": lambda s, d: np.where(d <= .5, 2 * s * d, 1 - 2 * (1 - s) * (1 - d)),
    "lddg": lambda s, d: np.minimum(s + d, 1),
    "lbrn": lambda s, d: np.maximum(s + d - 1, 0),
    "dark": np.minimum,
    "lite": np.maximum,
}


@dataclass
class Node:
    name: str
    id: int
    visible: bool = True
    children: list = None        # None = 一般圖層；list = 群組（由下到上）
    rgba: np.ndarray = None      # float32 H×W×4，0..1，非預乘
    x: int = 0
    y: int = 0
    kind: str = "pixel"
    warn: list = field(default_factory=list)

    @property
    def is_group(self):
        return self.children is not None

    @property
    def size(self):
        return (0, 0) if self.rgba is None else (self.rgba.shape[1], self.rgba.shape[0])


def leaves(nodes, visible=True):
    """由下到上走訪所有圖層，回傳 (node, 實際是否可見)。"""
    for n in nodes:
        v = visible and n.visible
        if n.is_group:
            yield from leaves(n.children, v)
        else:
            yield n, v


def _blend_key(layer):
    v = layer.blend_mode.value
    return v.decode() if isinstance(v, bytes) else str(v)


def _mask_canvas(layer, W, H):
    """圖層遮色片 → 全畫布 float，沒有則 None。"""
    m = layer.mask
    if m is None or m.disabled:
        return None
    out = np.full((H, W), m.background_color / 255, np.float32)
    im = m.topil()
    if im is not None:
        a = np.asarray(im.convert("L"), np.float32) / 255
        x0, y0 = max(m.left, 0), max(m.top, 0)
        x1, y1 = min(m.left + a.shape[1], W), min(m.top + a.shape[0], H)
        if x1 > x0 and y1 > y0:
            out[y0:y1, x0:x1] = a[y0 - m.top:y1 - m.top, x0 - m.left:x1 - m.left]
    return out


def _raster(layer, W, H):
    """圖層像素 → 裁到畫布內的 float RGBA。"""
    im = layer.topil() if layer.width and layer.height else None
    if im is None:
        return None
    a = np.asarray(im.convert("RGBA"), np.float32) / 255
    x0, y0 = max(layer.left, 0), max(layer.top, 0)
    x1, y1 = min(layer.left + a.shape[1], W), min(layer.top + a.shape[0], H)
    if x1 <= x0 or y1 <= y0:
        return None
    return a[y0 - layer.top:y1 - layer.top, x0 - layer.left:x1 - layer.left].copy(), x0, y0


def _merge_clip(base, clip, blend):
    """把剪裁圖層畫進底層（alpha 不變）。"""
    bh, bw = base.rgba.shape[:2]
    x0, y0 = max(base.x, clip.x), max(base.y, clip.y)
    x1 = min(base.x + bw, clip.x + clip.rgba.shape[1])
    y1 = min(base.y + bh, clip.y + clip.rgba.shape[0])
    if x1 <= x0 or y1 <= y0:
        return
    d = base.rgba[y0 - base.y:y1 - base.y, x0 - base.x:x1 - base.x]
    s = clip.rgba[y0 - clip.y:y1 - clip.y, x0 - clip.x:x1 - clip.x]
    a = s[..., 3:4]
    d[..., :3] = d[..., :3] * (1 - a) + np.clip(BLEND[blend](s[..., :3], d[..., :3]), 0, 1) * a


def load(path):
    """回傳 (PSDImage, [Node...]，由下到上)。"""
    psd = PSDImage.open(path)
    mode = psd.color_mode.name
    if mode not in ("RGB", "GRAYSCALE"):
        raise SystemExit(f"色彩模式是 {mode}，請先在繪圖軟體轉成 RGB 再輸出 PSD。")
    if psd.depth not in (8, 16):
        raise SystemExit(f"色深是 {psd.depth} bit，請改用 8 或 16 bit。")
    W, H = psd.size
    auto_id = [100000]

    def walk(container, opacity, masks):
        out, base = [], None
        for L in container:
            lid = L.layer_id if L.layer_id and L.layer_id > 0 else None
            if lid is None:
                auto_id[0] += 1
                lid = auto_id[0]
            op = opacity * L.opacity / 255
            m = _mask_canvas(L, W, H)
            ms = masks + ([m] if m is not None else [])
            bk = _blend_key(L)
            if L.is_group():
                n = Node(L.name, lid, L.visible, children=walk(L, op, ms), kind="group")
                if bk not in ("norm", "pass"):
                    n.warn.append(f"群組混合模式 {bk!r} Unity 不支援，會變成一般混合")
                out.append(n)
                base = None
                continue
            n = Node(L.name, lid, L.visible, kind=L.kind)
            op *= getattr(L, "fill_opacity", 255) / 255
            r = _raster(L, W, H)
            if r is None:
                n.warn.append(f"沒有像素內容（類型 {L.kind}），Unity 不會產生 Sprite")
            else:
                n.rgba, n.x, n.y = r
                h, w = n.rgba.shape[:2]
                for mm in ms:
                    n.rgba[..., 3] *= mm[n.y:n.y + h, n.x:n.x + w]
                if op < .999:
                    n.rgba[..., 3] *= op
                    n.warn.append(f"不透明度 {op * 100:.0f}% 已烘焙進 alpha")
                if ms:
                    n.warn.append("圖層遮色片已烘焙進 alpha")
            if L.has_effects():
                n.warn.append("有圖層效果（描邊/陰影/光暈…），Unity 不支援且無法自動烘焙，請先點陣化")
            if L.has_vector_mask():
                n.warn.append("有向量遮色片/形狀，Unity 不支援，請先點陣化")
            if n.rgba is not None and (L.left < 0 or L.top < 0 or L.right > W or L.bottom > H):
                n.warn.append("內容超出畫布，超出部分已被裁切；若角色被切到請加大畫布")
            clipping = bool(L.clipping)
            if clipping and base is not None:
                if n.rgba is None:
                    base.warn.append(f"剪裁圖層「{L.name}」({L.kind}) 無法烘焙，效果會消失")
                elif L.visible:
                    if bk in BLEND:
                        _merge_clip(base, n, bk)
                        base.warn.append(f"剪裁圖層「{L.name}」已合併進本圖層")
                    else:
                        _merge_clip(base, n, "norm")
                        base.warn.append(f"剪裁圖層「{L.name}」混合模式 {bk!r} 不支援，以一般混合合併，請目視確認")
                continue
            if bk != "norm":
                n.warn.append(f"混合模式 {bk!r} Unity 不支援，會變成一般混合")
            out.append(n)
            base = n if n.rgba is not None else None
        return out

    return psd, walk(psd, 1.0, [])


def trim(n):
    """裁掉完全透明的邊；全透明則清空。"""
    if n.rgba is None:
        return
    ys, xs = np.where(n.rgba[..., 3] > 1 / 512)
    if not len(xs):
        n.rgba = None
        return
    x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    n.rgba = n.rgba[y0:y1, x0:x1]
    n.x += int(x0)
    n.y += int(y0)


def flatten(nodes, W, H):
    """以「Unity 會看到的樣子」合成，回傳非預乘 float RGBA。"""
    rgb, a = np.zeros((H, W, 3), np.float32), np.zeros((H, W, 1), np.float32)
    for n, v in leaves(nodes):
        if not v or n.rgba is None:
            continue
        h, w = n.rgba.shape[:2]
        s = np.s_[n.y:n.y + h, n.x:n.x + w]
        sa = n.rgba[..., 3:4]
        rgb[s] = n.rgba[..., :3] * sa + rgb[s] * (1 - sa)
        a[s] = sa + a[s] * (1 - sa)
    return np.concatenate([np.where(a > 0, rgb / np.maximum(a, 1e-6), 0), a], 2)


# ---------------------------------------------------------------- 寫 PSB

def to8(a):
    return np.clip(np.rint(a * 255), 0, 255).astype(np.uint8)


def _pad(b, n):
    return b + b"\0" * (-len(b) % n)


def _block(key, data):
    return b"8BIM" + key + struct.pack(">I", len(data)) + data


def _record(name, lid, visible, rect, chans, section=None):
    t, l, b, r = rect
    rec = struct.pack(">4iH", t, l, b, r, len(chans))
    for cid, data in chans:
        rec += struct.pack(">hQ", cid, len(data))
    rec += b"8BIMnorm" + bytes([255, 0, (0 if visible else 2) | 8 | (16 if section else 0), 0])
    u16 = name.encode("utf-16-be")
    raw = name.encode("ascii", "replace")[:255]
    extra = struct.pack(">II", 0, 0) + _pad(bytes([len(raw)]) + raw, 4)
    extra += _block(b"luni", _pad(struct.pack(">I", len(u16) // 2) + u16, 4))
    extra += _block(b"lyid", struct.pack(">I", lid))
    if section:
        extra += _block(b"lsct", struct.pack(">I", section) + b"8BIMnorm")
    return rec + struct.pack(">I", len(extra)) + extra


def write_psb(path, nodes, W, H):
    records, blobs = [], []
    used = [n.id for n in _all(nodes)]
    next_id = max(used, default=0) + 1

    def add(name, lid, visible, rect, chans, section=None):
        records.append(_record(name, lid, visible, rect, chans, section))
        blobs.extend(d for _, d in chans)

    empty = [(c, b"\0\0") for c in (-1, 0, 1, 2)]

    def walk(ns):
        nonlocal next_id
        for n in ns:
            if n.is_group:
                add("</Layer group>", next_id, True, (0, 0, 0, 0), empty, 3)
                next_id += 1
                walk(n.children)
                add(n.name, n.id, n.visible, (0, 0, 0, 0), empty, 1)
            elif n.rgba is not None:
                px = to8(n.rgba)
                h, w = px.shape[:2]
                chans = [(c, struct.pack(">H", 1) + compress(
                    px[..., 3 if c < 0 else c].tobytes(), Compression.RLE, w, h, 8, 2)) for c in (-1, 0, 1, 2)]
                add(n.name, n.id, n.visible, (n.y, n.x, n.y + h, n.x + w), chans)

    walk(nodes)
    # 負的圖層數 = 合成圖的第一個 alpha 是透明度
    info = _pad(struct.pack(">h", -len(records)) + b"".join(records) + b"".join(blobs), 4)
    lm = struct.pack(">Q", len(info)) + info + struct.pack(">I", 0)
    comp = to8(flatten(nodes, W, H))
    merged = compress(np.moveaxis(comp, 2, 0).tobytes(), Compression.RLE, W, H * 4, 8, 2)
    def res(i, d):
        return b"8BIM" + struct.pack(">HHI", i, 0, len(d)) + _pad(d, 2)
    resources = res(1005, struct.pack(">IHHIHH", 72 << 16, 1, 1, 72 << 16, 1, 1))
    who = "character-rig".encode("utf-16-be")
    ustr = struct.pack(">I", len(who) // 2) + who
    resources += res(1057, struct.pack(">IB", 1, 1) + ustr + ustr + struct.pack(">I", 1))
    with open(path, "wb") as f:
        f.write(b"8BPS" + struct.pack(">H6xHIIHH", 2, 4, H, W, 8, 3))
        f.write(struct.pack(">I", 0))
        f.write(struct.pack(">I", len(resources)) + resources)
        f.write(struct.pack(">Q", len(lm)) + lm)
        f.write(struct.pack(">H", 1) + merged)


def _all(nodes):
    for n in nodes:
        yield n
        if n.is_group:
            yield from _all(n.children)


all_nodes = _all
