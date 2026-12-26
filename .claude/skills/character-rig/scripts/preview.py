#!/usr/bin/env python3
"""步驟 4：左「純角色」右「骨骼＋權重」同步動畫，以及靜態檢查圖。

  preview.py char.psb char.rig.json OUTDIR [--spec char.rigspec.json] [--only 骨骼 ...]

輸出 <name>_preview.gif / .mp4（先待機、再逐一轉動每根骨骼）與 <name>_poses.png（各骨骼最大角度的定格）。
直接讀 rig.json（和 Unity 吃同一份資料），變形公式與 SpriteSkin 相同（線性混合蒙皮）。
"""
import argparse
import json
import math
import os
import multiprocessing as mp
import subprocess

import cv2
import numpy as np
from PIL import Image, ImageDraw

import psdlib as P
from build_rig import tri_pixels
from fonts import font

BG = np.array([58, 60, 68], np.float32) / 255


def mat(x, y, deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return np.array([[c, -s, x], [s, c, y], [0, 0, 1]])


def fk(bones, pose):
    M = []
    for i, b in enumerate(bones):
        r, x, y = pose.get(b["name"], (0, 0, 0))
        # 位移以畫布方向給（y 向上），換到父骨骼座標
        pr = math.radians(-bones[b["parent"]]["worldRot"]) if b["parent"] >= 0 else 0
        dx, dy = x * math.cos(pr) - y * math.sin(pr), x * math.sin(pr) + y * math.cos(pr)
        m = mat(b["x"] + dx, b["y"] + dy, b["rot"] + r)
        M.append(M[b["parent"]] @ m if b["parent"] >= 0 else m)
    return M


class Rig:
    def __init__(self, psb, rig, height, margin=.12):
        _, nodes = P.load(psb)
        art = {n.name: n for n, v in P.leaves(nodes) if v and n.rgba is not None}
        self.bones = rig["bones"]
        s = self.s = min(1.0, height / rig["canvasH"])
        self.H = rig["canvasH"]
        mx = self.m = margin * max(rig["canvasW"], rig["canvasH"])
        self.w, self.h = (int((q + 2 * mx) * s) // 2 * 2 for q in (rig["canvasW"], rig["canvasH"]))
        self.inv = [np.linalg.inv(m) for m in fk(self.bones, {})]
        self.cols = np.array([b["color"] for b in self.bones], np.float32)
        self.parts = []
        for p in rig["parts"]:
            n = art[p["layer"]]
            tex = n.rgba.copy(); tex[..., :3] *= tex[..., 3:]
            tw, th = max(1, round(n.size[0] * s)), max(1, round(n.size[1] * s))
            tex = cv2.resize(tex, (tw, th), interpolation=cv2.INTER_AREA) if s < 1 else tex
            v = np.array(p["verts"]).reshape(-1, 2)
            bi = np.array(p["bones"])[np.array(p["boneIndex"]).reshape(-1, 4)]
            bw = np.array(p["weights"]).reshape(-1, 4)
            uv = np.stack([(v[:, 0] - n.x) * tw / n.size[0], (self.H - v[:, 1] - n.y) * th / n.size[1]], 1)
            tri, k = np.array(p["tris"]).reshape(-1, 3), p.get("frontTris", 0)
            for tr in ([tri[:-k], tri[-k:]] if k else [tri]):       # 同圖層自我重疊：後畫的部分疊在上面
                self.parts.append(dict(hidden=p["layer"] if p.get("hidden") else None, layer=p["layer"], tex=tex, v=np.c_[v, np.ones(len(v))], tri=tr,
                                       bi=bi, bw=bw, uv=uv, col=(self.cols[bi] * bw[..., None]).sum(1)))

    def screen(self, p):
        return np.stack([(p[..., 0] + self.m) * self.s, (self.H - p[..., 1] + self.m) * self.s], -1)

    def draw(self, pose, weights_view=True):
        w, h = self.w, self.h
        M = fk(self.bones, pose)
        S = np.array([m @ i for m, i in zip(M, self.inv)])
        L = np.broadcast_to(BG, (h, w, 3)).copy()
        R = L.copy()
        for p in self.parts:
            if p["hidden"] and p["hidden"] not in pose:      # 平常不顯示的圖層（閉眼等）
                continue
            q = np.einsum("vk,vkij,vj->vi", p["bw"], S[p["bi"]], p["v"])[:, :2]
            sc = self.screen(q)
            uvm = np.full((h, w, 2), -10, np.float32)
            cm = np.zeros((h, w, 3), np.float32)
            for t in p["tri"]:
                r = tri_pixels(sc[t], w, h)
                if r is None or not r[2].any():
                    continue
                x0, y0, mk, a, b, c = r
                sl = np.s_[y0:y0 + mk.shape[0], x0:x0 + mk.shape[1]]
                bc = np.stack([a[mk], b[mk], c[mk]], 1)
                uvm[sl][mk] = bc @ p["uv"][t] - .5
                cm[sl][mk] = bc @ p["col"][t]
            px = cv2.remap(p["tex"], uvm[..., 0], uvm[..., 1], cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
            px[uvm[..., 0] < -5] = 0
            L = px[..., :3] + L * (1 - px[..., 3:])
            if weights_view:
                lum = px[..., :3].mean(2, keepdims=True)
                tint = cm * (.35 * px[..., 3:] + .65 * lum)
                R = tint + R * (1 - px[..., 3:])
                lines = [np.round(sc[t] * 8).astype(np.int32) for t in p["tri"]]
                wire = R.copy()
                cv2.polylines(wire, lines, True, (1, 1, 1), 1, cv2.LINE_AA, 3)
                R = R * .72 + wire * .28
        L, R = (Image.fromarray(P.to8(np.clip(q, 0, 1))) for q in (L, R))
        if weights_view:
            d = ImageDraw.Draw(R)
            for b, m in zip(self.bones, M):
                ln, wd = b["length"], b["length"] * .08
                k = self.screen((m @ np.array([[0, ln * .15, ln, ln * .15], [0, wd, 0, -wd], [1] * 4])).T[:, :2])
                c = tuple(int(q * 255) for q in b["color"])
                d.polygon([tuple(q) for q in k], fill=c, outline=(255, 255, 255))
                x, y = k[0]
                d.ellipse([x - 4, y - 4, x + 4, y + 4], fill=(255, 255, 255), outline=(0, 0, 0))
        return L, R


def key_at(keys, t):
    """等距循環關鍵格，Catmull-Rom 內插；t 為 0–1 的循環相位。"""
    n = len(keys)
    i, f = int(math.floor(t * n)), t * n - math.floor(t * n)
    a, b, c, d = (keys[(i + k) % n] for k in (-1, 0, 1, 2))
    return b + .5 * f * (c - a + f * (2 * a - 5 * b + 4 * c - d + f * (3 * (b - c) + d - a)))


def clip_pose(clip, t):
    return {b: tuple(key_at(tr[k], t) if k in tr else 0 for k in ("rot", "x", "y")) for b, tr in clip["tracks"].items()}


def compose(rig, pose, title, active=None):
    L, R = rig.draw(pose)
    lh = 20
    legend = 170
    H = max(rig.h, 40 + lh * len(rig.bones)) + 34
    im = Image.new("RGB", (rig.w * 2 + 8 + legend, H // 2 * 2), (30, 31, 36))
    im.paste(L, (0, 34)); im.paste(R, (rig.w + 8, 34))
    d = ImageDraw.Draw(im)
    d.text((10, 6), "純角色", font=font(17), fill="white")
    d.text((rig.w + 18, 6), f"骨骼＋權重　{title}", font=font(17), fill="white")
    for i, b in enumerate(rig.bones):
        x, y = rig.w * 2 + 18, 40 + i * lh
        if b["name"] == active:
            d.rectangle([x - 6, y - 1, im.width, y + lh - 2], fill=(90, 90, 105))
        d.rectangle([x, y + 3, x + 12, y + 15], fill=tuple(int(q * 255) for q in b["color"]))
        d.text((x + 18, y), b["name"], font=font(13), fill="white")
    return im


_RIG = None


def _init(*args):
    global _RIG
    cv2.setNumThreads(1)
    _RIG = Rig(*args)


def _job(j):
    return compose(_RIG, *j)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("psb"); ap.add_argument("rig"); ap.add_argument("outdir")
    ap.add_argument("--spec"); ap.add_argument("--only", nargs="*", help="只預覽這些骨骼")
    ap.add_argument("--clip", help="改為預覽 rigspec 內 clips 的這段循環動畫（原速三次＋慢速一次）")
    ap.add_argument("--height", type=int, default=560); ap.add_argument("--fps", type=int, default=15)
    a = ap.parse_args()
    os.makedirs(a.outdir, exist_ok=True)
    data = json.load(open(a.rig))
    base = f"{a.outdir}/{data['name']}"
    frames = []
    spec = json.load(open(a.spec)) if a.spec else {}
    idle = spec.get("idle")
    clip = spec["clips"][a.clip] if a.clip else None
    if clip:
        base += f"_{a.clip}"
        unknown = set(clip["tracks"]) - {b["name"] for b in data["bones"]}
        if unknown:
            raise SystemExit(f"{a.clip} 用到不存在的骨骼：{unknown}")
        n = round(clip["seconds"] * a.fps)
        frames += [(clip_pose(clip, i / n), a.clip) for i in range(n)] * 3
        frames += [(clip_pose(clip, i / (3 * n)), f"{a.clip}（慢速 1/3）") for i in range(3 * n)]
    elif idle and not a.only:
        unknown = set(idle["tracks"]) - {b["name"] for b in data["bones"]}
        if unknown:
            raise SystemExit(f"idle 用到不存在的骨骼：{unknown}")
        n = round(idle["seconds"] * a.fps)
        bl = idle.get("blink")
        blink = lambda t: {bl["layer"]: (0, 0, 0)} if bl and bl["at"] <= t < bl["at"] + bl["len"] else {}
        f = lambda t, tr: tuple(tr[k][0] * math.sin(2 * math.pi * (t - tr[k][1])) if k in tr else 0 for k in ("rot", "x", "y"))
        frames += [({b: f(i / n, tr) for b, tr in idle["tracks"].items()} | blink(i / n), "待機") for i in range(n)] * 2
    targets = [b for b in data["bones"] if not a.only or b["name"] in a.only] if not clip else []
    n = round(1.1 * a.fps)
    stills = [(clip_pose(clip, i / 8), f"{a.clip} {i}/8") for i in range(8)] if clip else []
    for b in targets:
        lo, hi = b["rom"]
        at = lambda ang: ({b["name"]: (ang, 0, 0)}, f"{b['name']} {ang:+.0f}°", b["name"])
        for i in range(n):
            q = math.sin(2 * math.pi * i / n)
            frames.append(at(q * hi if q > 0 else -q * lo))
        stills += [at(lo), at(hi)]
    uniq = {repr(j): j for j in frames + stills}
    with mp.Pool(initializer=_init, initargs=(a.psb, data, a.height)) as pool:
        done = dict(zip(uniq, pool.map(_job, uniq.values(), chunksize=2)))
    frames, stills = ([done[repr(j)] for j in q] for q in (frames, stills))
    w, h = stills[0].size
    cols = 2
    sheet = Image.new("RGB", (w * cols, h * (-(-len(stills) // cols))))
    for i, s in enumerate(stills):
        sheet.paste(s, (i % cols * w, i // cols * h))
    if sheet.height > 6000 or sheet.width > 2400:
        sheet.thumbnail((2400, 6000))
    sheet.save(f"{base}_poses.png")
    ff = subprocess.Popen(["ffmpeg", "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{w}x{h}", "-r", str(a.fps),
                           "-i", "-", "-pix_fmt", "yuv420p", "-crf", "20", "-movflags", "+faststart", f"{base}_preview.mp4"], stdin=subprocess.PIPE)
    for f in frames:
        ff.stdin.write(f.tobytes())
    ff.stdin.close()
    if ff.wait():
        raise SystemExit("ffmpeg 失敗")
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", f"{base}_preview.mp4", "-filter_complex",
                    "split[a][b];[a]palettegen=max_colors=160[p];[b][p]paletteuse=dither=none:diff_mode=rectangle", f"{base}_preview.gif"], check=True)
    for e in ("preview.gif", "preview.mp4", "poses.png"):
        print(f"✔ {base}_{e}  {os.path.getsize(f'{base}_{e}') / 1e6:.1f} MB")


if __name__ == "__main__":
    main()
