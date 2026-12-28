#!/usr/bin/env python3
"""ArtSource/Effects/source 的原圖 → Unity 用的特效貼圖（含 .meta）。

用法（環境同 .claude/skills/character-rig）：
    ~/.cache/rigenv/bin/python ArtSource/Effects/build.py

輸出在 Assets/Effects/Textures/，可重複執行；GUID 由名稱推得，重跑不會斷參考。
筆觸類原圖是黑底灰階：亮度轉成 alpha，顏色由材質決定，所以輸出的 RGB 全白。
煙塵與碎石保留明暗，全部排進一張圖集 Fx_Particles。
"""
import hashlib
import os

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(f"{HERE}/../../Assets/Effects/Textures")
PAD = 4                  # 四周透明像素，避免取樣時邊緣拖影
# 名稱: (原圖, 亮度到達多少算不透明 0–255, 輸出寬度[, 基準點])
STROKES = {"Fx_BossSlash": ("01_boss_slash.png", 204, 1024),
           "Fx_NoraSlash": ("03_nora_slash.png", 204, 1024),
           "Fx_MinionHit": ("02_minion_hit.png", 150, 512, (630, 957)),
           "Fx_GroundImpact": ("04_ground_impact.png", 165, 1024, (770, 650)),
           "Fx_BoltBlast": ("09_bolt_blast.png", 180, 1024, (116, 515))}
#   最後一項是基準點在原圖的像素位置；會換算成 pivot 印出，填進 FxSet
ATLAS = 1024


def guid(name):
    return hashlib.md5(f"tether/Effects/{name}".encode()).hexdigest()


def meta(name, wrap, srgb):
    return f"""fileFormatVersion: 2
guid: {guid(name)}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: {srgb}
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  isReadable: 0
  streamingMipmaps: 0
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: {wrap}
    wrapV: {wrap}
    wrapW: {wrap}
  nPOTScale: 0
  compressionQuality: 50
  spriteMode: 0
  alphaUsage: 1
  alphaIsTransparency: 1
  textureType: 0
  textureShape: 1
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 2
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def save(name, img, wrap=1, srgb=1):
    img.save(f"{OUT}/{name}.png", optimize=True)
    with open(f"{OUT}/{name}.png.meta", "w", newline="\n") as f:
        f.write(meta(name, wrap, srgb))
    print(name, img.size, guid(name))


def stroke(name, src, full, width, origin=None):
    lum = np.asarray(Image.open(f"{HERE}/source/{src}").convert("RGB")).max(2).astype("f4")
    ys, xs = np.where(lum > 20)
    lum = lum[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
    alpha = np.clip((lum - 6) / (full - 6), 0, 1) * 255
    # 高度取 4 的倍數，才能用 BC 壓縮
    h = round(alpha.shape[0] * width / alpha.shape[1] / 4) * 4
    a = Image.fromarray(alpha.round().astype("u1")).resize((width - PAD * 2, h - PAD * 2), Image.LANCZOS)
    rgba = Image.new("RGBA", (width, h), (255, 255, 255, 0))
    canvas = Image.new("L", (width, h), 0)
    canvas.paste(a, (PAD, PAD))
    rgba.putalpha(canvas)
    save(name, rgba)
    if origin:
        k = (width - PAD * 2) / (xs.max() + 1 - xs.min())
        kh = (h - PAD * 2) / (ys.max() + 1 - ys.min())
        px, py = (PAD + (origin[0] - xs.min()) * k) / width, 1 - (PAD + (origin[1] - ys.min()) * kh) / h
        print(f"    pivot {{x: {px:.4f}, y: {py:.4f}}}  高/寬 {h / width:.4f}")


def dust_pieces(src, split):
    """煙塵保留原圖明暗；split 時把分開的碎片各自切出來，由大到小。"""
    lum = np.asarray(Image.open(f"{HERE}/source/{src}").convert("RGB")).max(2).astype("f4")
    lab, n = ndimage.label(lum > 15)
    if not split:
        lab, n = (lum > 15).astype(int), 1
    out = []
    for i in range(1, n + 1):
        area = (lab == i).sum()
        if area < 2000:
            continue
        ys, xs = np.where(lab == i)
        box = np.s_[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
        one = np.where(lab[box] == i, lum[box], 0)
        tone = np.where(one > 15, np.interp(one, [25, 150], [.59, 1]), .75) * 255
        out.append((area, np.dstack([tone] * 3 + [np.clip(one / 70, 0, 1) * 255])))
    return [p for _, p in sorted(out, key=lambda q: -q[0])]


def debris_pieces(src, full=193):
    """洋紅底去背；去掉混進邊緣的洋紅。full 是變成全白的亮度。"""
    rgb = np.asarray(Image.open(f"{HERE}/source/{src}").convert("RGB")).astype("f4")
    key = (rgb[..., 0] + rgb[..., 2]) / 2 - rgb[..., 1]
    alpha = 1 - np.clip(key / key[:60].mean(), 0, 1)
    gray = np.where(alpha > .3, rgb[..., 1] / np.maximum(alpha, .05), 150)
    lab, n = ndimage.label(alpha > .5)
    out = []
    for i, box in enumerate(ndimage.find_objects(lab), 1):
        if (lab[box] == i).sum() > 500:
            tone = np.clip(gray[box] / full, 0, 1) * 255
            out.append(np.dstack([tone] * 3 + [alpha[box] * 255]))
    return out


def disk(r):
    y, x = np.mgrid[-r:r + 1, -r:r + 1]
    return x * x + y * y <= r * r


def trim(p):
    ys, xs = np.where(p[..., 3] > 8)
    return p[ys.min():ys.max() + 1, xs.min():xs.max() + 1]


def bag_scraps(src):
    """上排塑膠破片、下排屍塊。屍塊去掉垂下的細絲（看起來像長腳），斷骨拆成獨立的一片，才能另外上色。"""
    pieces = debris_pieces(src, 225)     # 標籤由上往下編號，前四個是上排
    flesh, bone = [], []
    for p in pieces[4:]:
        light = ndimage.binary_opening((p[..., 0] > 215) & (p[..., 3] > 200), disk(4))
        light[light.shape[0] // 3:] = False
        light[:, :light.shape[1] * 2 // 3] = False
        if light.sum() > 1200:
            q = p.copy()
            q[..., 3] *= ndimage.binary_dilation(light, disk(5))
            bone.append(trim(q))
            p[..., 3] *= ~ndimage.binary_dilation(light, disk(5))
        body = ndimage.binary_opening(p[..., 3] > 128, disk(13))
        p[..., 3] *= ndimage.binary_dilation(body, disk(3))
        flesh.append(trim(p))
    return pieces[:4], flesh, bone


def capsule(src):
    """陣勢彈的膠囊，不含尾跡。金屬蓋與玻璃分成兩張同樣大小的圖，才能只讓裡面跟著陣勢換色。"""
    lum = np.asarray(Image.open(f"{HERE}/source/{src}").convert("L")).astype("f4")[600:920, 540:1360]
    solid = ndimage.binary_opening(lum > 60, disk(3))
    dark = ndimage.binary_opening((lum > 60) & (lum < 150), disk(3))
    lab, _ = ndimage.label(dark)
    glass = ndimage.binary_fill_holes(lab == lab[150, 130])     # 左右蓋子之間
    glass = ndimage.binary_closing(np.pad(glass, 40), disk(30))[40:-40, 40:-40] & solid
    metal = solid & ~glass
    metal[:, :60] &= lum[:, :60] > 145     # 切掉連在左蓋上的尾跡
    lab, _ = ndimage.label(metal)
    metal = (lab == lab[150, 60]) | (lab == lab[150, 600]) | (lab == lab[150, 730])     # 左蓋、右蓋、圓頭；尾跡不要
    out = []
    for part in (metal, glass):
        a = ndimage.gaussian_filter(part.astype("f4"), 1)
        near = ndimage.distance_transform_edt(~part, return_distances=False, return_indices=True)
        tone = np.clip(lum[tuple(near)] / 215, 0, 1) * 255
        out.append(np.dstack([tone] * 3 + [a * 255]))
    ys, xs = np.where(solid & (metal | glass))
    return [p[ys.min():ys.max() + 1, xs.min():xs.max() + 1] for p in out]


def gas_burst(name, src, size=1024):
    """氣爆拆成兩層：噴流（較亮）與氣浪。氣浪被噴流蓋住的地方用旁邊的顏色補滿。中心與半徑對齊正方形。"""
    lum = np.asarray(Image.open(f"{HERE}/source/{src}").convert("RGB")).max(2).astype("f4")
    lab, n = ndimage.label(lum > 160)
    area = ndimage.sum(lab > 0, lab, range(1, n + 1))
    jets = np.isin(lab, np.flatnonzero(area > 60) + 1)
    hole = ndimage.binary_dilation(jets, disk(4))
    smooth = lambda m: ndimage.gaussian_filter(m.astype("f4"), 9)
    known, solid = ~hole, ~hole & (lum > 20)
    inside = smooth(solid) > smooth(known) * .5
    gas = np.where(hole, np.where(inside, smooth(lum * solid) / np.maximum(smooth(solid), 1e-4), 0), lum)
    ys, xs = np.where(lum > 20)
    cx, cy = (xs.min() + xs.max()) / 2, (ys.min() + ys.max()) / 2
    r = max(xs.max() - xs.min(), ys.max() - ys.min()) / 2
    box = (round(cx - r), round(cy - r), round(cx + r), round(cy + r))
    for part, values, full in (("Gas", gas, 160), ("Jets", np.where(ndimage.binary_dilation(jets, disk(1)), lum, 0), 185)):
        tone = np.clip(values / full, .3, 1) * 255
        rgba = np.dstack([tone] * 3 + [np.clip(values / 70, 0, 1) * 255]).round().astype("u1")
        img = Image.fromarray(rgba, "RGBA").crop(box).resize((size - PAD * 2,) * 2, Image.LANCZOS)
        sheet = Image.new("RGBA", (size, size), (190, 190, 190, 0))
        sheet.paste(img, (PAD, PAD))
        save(name + part, sheet)


def white(size, points):
    """純白的多邊形；放大四倍畫再縮小，邊緣才平滑。顏色由程式決定。"""
    a = Image.new("L", (size[0] * 4, size[1] * 4), 0)
    ImageDraw.Draw(a).polygon([(x * 4, y * 4) for x, y in points], fill=255)
    alpha = np.asarray(a.resize(size, Image.LANCZOS)).astype("f4")
    return np.dstack([np.full_like(alpha, 255)] * 3 + [alpha])


def spores():
    """陣勢用的不規則小顆粒，五種形狀。"""
    rng = np.random.default_rng(3)
    turn = np.arange(11) / 11 * 2 * np.pi
    return [white((40, 40), [(20 + r * np.cos(t), 20 + r * np.sin(t) * (.7 + .1 * k))
                             for t, r in zip(turn, rng.uniform(10, 18, 11))]) for k in range(5)]


def atlas(name, groups):
    """groups: [(組名, 圖片陣列, 最大的一張縮到多寬)]。由上往下逐列擺放，印出每張的範圍（左下原點）。"""
    sheet = np.zeros((ATLAS, ATLAS, 4), "u1")
    sheet[..., :3] = 190
    x = y = row = 0
    for group, pieces, width in groups:
        k = width / max(p.shape[1] for p in pieces)
        print(f"  {group}")
        for p in pieces:
            w, h = max(1, round(p.shape[1] * k)), max(1, round(p.shape[0] * k))
            if x + w + PAD * 2 > ATLAS:
                x, y, row = 0, y + row, 0
            assert y + h + PAD * 2 <= ATLAS, "圖集放不下"
            img = np.asarray(Image.fromarray(p.round().clip(0, 255).astype("u1"), "RGBA").resize((w, h), Image.LANCZOS))
            sheet[y + PAD:y + PAD + h, x + PAD:x + PAD + w] = img
            print(f"    x: {(x + PAD) / ATLAS:.4f}  y: {1 - (y + PAD + h) / ATLAS:.4f}  width: {w / ATLAS:.4f}  height: {h / ATLAS:.4f}")
            x, row = x + w + PAD * 2, max(row, h + PAD * 2)
    save(name, Image.fromarray(sheet, "RGBA"))


def noise(name, size=256):
    """可無縫拼接的雜訊；重新排成均勻分布，溶解速度才會一致。"""
    rng = np.random.default_rng(7)
    k = np.fft.fftfreq(size) * size
    fx, fy = np.meshgrid(k, k)
    f = np.hypot(fx * 1.6, fy * .35)          # 沿筆觸方向拉長成條狀，碎開時像撕裂的筆毛
    spec = np.fft.fft2(rng.standard_normal((size, size))) * np.where(f > 0, 1 / (1 + f ** 2.6), 0) * np.exp(-(f / 14) ** 2)
    n = np.fft.ifft2(spec).real
    rank = n.ravel().argsort().argsort().reshape(n.shape) / (n.size - 1)
    save(name, Image.fromarray((rank * 255).round().astype("u1")), wrap=0, srgb=0)


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    for key, args in STROKES.items():
        stroke(key, *args)
    noise("Fx_Noise")
    gas_burst("Fx_Burst", "10_gas_burst.png")
    plastic, flesh, bone = bag_scraps("11_bag_scraps.png")
    atlas("Fx_Particles", [("dust_wide", dust_pieces("06_dust_wide.png", False), 600),
                           ("dust_round", dust_pieces("05_dust_round.png", False), 380),
                           ("dust_thin", dust_pieces("07_dust_thin.png", True), 280),
                           ("debris", debris_pieces("08_debris.png"), 150),
                           ("spore", spores(), 40),
                           ("streak", [white((128, 16), [(1, 8), (90, 2), (127, 8), (90, 14)])], 128),
                           ("bullet_head", [white((128, 48), [(1, 24), (74, 2), (127, 24), (74, 46)])], 128),
                           ("capsule", capsule("12_bullets.png"), 200),
                           ("plastic", plastic, 110), ("flesh", flesh, 90), ("bone", bone, 40)])
