#!/usr/bin/env python3
"""步態檢查：世界座標移動預覽與骨架／腳掌軌跡 Debug 預覽。

  anim_debug.py <Name> <動作> [<動作> ...] --out DIR [--speed unit/秒] [--slow 0.25]

讀 anims.json（和 Unity 吃同一份）。animspec 最外層要有 "ground" 與 "soles"：
  "soles": {"foot_R": {"heel": [x,y], "ball": [x,y], "toe": [x,y]}}   相對腳踝靜止位置，像素、y 向上
輸出四支 mp4：1 原地原速、2 原地慢速、3 實際移動（地面刻度固定、留腳印）、4 骨架與軌跡，並印出量測值；不給 --out 只量測。
"""
import argparse
import itertools
import json
import multiprocessing as mp
import subprocess

import numpy as np
from PIL import Image, ImageDraw

import anim
import preview
from fonts import font

FPS = 50
STANCE, SWING = (255, 176, 60), (70, 150, 255)      # 支撐期橘、擺動期藍
GRID = (150, 152, 165)
CONTACT = 8                                         # 鞋底離地小於此值（px）視為接地


class Motion:
    def __init__(self, rig, spec, clip, speed=None):
        self.bones, self.c = rig["bones"], clip
        self.tr, self.T = anim.unpack(clip), clip["seconds"]
        self.ix = {b["name"]: i for i, b in enumerate(self.bones)}
        self.rest = preview.fk(self.bones, {})
        self.gy = rig["canvasH"] - spec["ground"]
        self.soles = spec["soles"]
        s = spec["clips"][clip["name"]]
        self.speed = s.get("speed", 0) if speed is None else speed
        self.v = self.speed * rig["pixelsPerUnit"]       # 角色世界速度 px/秒（右為正）
        self.gait = {f: s["ik"][f]["gait"] for f in self.soles if "gait" in s.get("ik", {}).get(f, {})}

    def at(self, t):
        t = t % self.T
        pose = anim.canvas_pose(self.bones, self.tr, t)
        M = preview.fk(self.bones, pose)
        o = {"pose": pose, "hip": M[self.ix["hip"]][:2, 2], "M": M}
        for f, pts in self.soles.items():
            i = self.ix[f]
            A = M[i] @ np.linalg.inv(self.rest[i])
            q = {k: (A @ [*(self.rest[i][:2, 2] + p), 1])[:2] for k, p in pts.items()}
            q["ankle"] = M[i][:2, 2]
            q["leg"] = [M[self.bones[self.bones[i]["parent"]]["parent"]][:2, 2], M[self.bones[i]["parent"]][:2, 2], M[i][:2, 2]]
            q["clear"] = min(q["heel"][1], q["toe"][1]) - self.gy
            g = self.gait.get(f)
            q["stance"] = (t / self.T - g["phase"]) % 1 < g["stance"] if g else q["clear"] < CONTACT
            o[f] = q
        return o

    def report(self, n=240):
        P = [self.at(self.T * i / n) for i in range(n)]
        hip = np.array([p["hip"] for p in P])
        print(f"== {self.c['name']}　{self.T} 秒　{self.speed} unit/秒　骨盆起伏 {np.ptp(hip[:, 1]):.0f}px，最低在 {hip[:, 1].argmin() / n:.0%}、最高在 {hip[:, 1].argmax() / n:.0%}")
        for f in self.soles:
            st = np.array([p[f]["stance"] for p in P]); a = np.array([p[f]["ankle"] for p in P])
            start = next((i for i in range(n) if st[i] and not st[i - 1]), None)
            if start is None:
                print(f"  {f}: 沒有明確的支撐期"); continue
            k = 0
            slip, hgt = [], []
            while st[(start + k) % n] and k < n:
                q = P[(start + k) % n][f]
                g = self.gait.get(f)
                if g:                                    # 支點就是設計上釘住的點
                    i = self.ix[f]
                    x, y = (P[(start + k) % n]["M"][i] @ np.linalg.inv(self.rest[i]) @ [*(self.rest[i][:2, 2] + g["pivot"]), 1])[:2]
                else:
                    x, y = q["ball"]
                slip.append(x + self.v * self.T * k / n); hgt.append(y - self.gy); k += 1
            print(f"  {f}: 支撐期 {k / n:.0%}（{start / n:.0%} 起）　腳踝水平跨度 {np.ptp(a[:, 0]):.0f}px　抬高 {np.ptp(a[:, 1]):.0f}px　"
                  f"接地支點滑動 {np.ptp(slip):.1f}px　支點高度變化 {np.ptp(hgt):.1f}px　鞋底最深入地 {min(0, min(p[f]['clear'] for p in P)):.0f}px")


_M = None


def _init(psb, rig, h, m):
    global _M
    _M = m
    preview._init(psb, rig, h, .3)


def _draw(t):
    return preview._RIG.draw(_M.at(t)["pose"], False)[0]


def write(path, frames, fps=FPS):
    frames = iter(frames)
    first = next(frames)
    w, h = (q // 2 * 2 for q in first.size)
    ff = subprocess.Popen(["ffmpeg", "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{w}x{h}", "-r", str(fps), "-i", "-",
                           "-pix_fmt", "yuv420p", "-crf", "18", "-movflags", "+faststart", path], stdin=subprocess.PIPE)
    for f in itertools.chain([first], frames):
        ff.stdin.write(f.crop((0, 0, w, h)).tobytes())
    ff.stdin.close()
    if ff.wait():
        raise SystemExit("ffmpeg 失敗")
    print("✔", path)


def cutout(im):
    """去掉純色背景，得到可貼上的角色。"""
    a = np.asarray(im).astype(int)
    m = (np.abs(a - a[0, 0]).sum(2) > 6)
    return Image.fromarray((m * 255).astype(np.uint8))


def world(m, art, s, mar, title, slow):
    """相機固定，角色照 speed 真的往前走；著地支點留下腳印。"""
    any_ = next(iter(art.values()))
    H = any_.height
    cyc = 4
    dist = abs(m.v) * m.T * cyc * s
    W = int(dist + 1500 * s + 120)
    gy = int((m.H - m.gy + mar) * s)
    box = [0, int(mar * s * .35), W, gy + 90]
    x0 = (W - 900 * s if m.v < 0 else 900 * s)
    n = round(m.T * FPS)
    frames, prints = [], []
    for i in range(int(n * cyc / slow)):
        t = i / FPS * slow
        im = Image.new("RGB", (W, H), any_.getpixel((0, 0)))
        d = ImageDraw.Draw(im)
        d.line([0, gy, W, gy], fill=GRID, width=2)
        unit = m.ppu * s
        k = 0
        while k * unit / 4 < W:
            x = k * unit / 4
            d.line([x, gy, x, gy + (22 if k % 4 == 0 else 10)], fill=GRID, width=2 if k % 4 == 0 else 1)
            if k % 4 == 0:
                d.text((x + 4, gy + 22), f"{k // 4}", font=font(14), fill=GRID)
            k += 1
        root = x0 + m.v * t * s                         # 角色根的世界 x（像素）
        o = m.at(t)
        key = min(art, key=lambda q: abs(q - round(t % m.T, 5)))
        c = art[key]
        ox = int(round(root - (m.bones[0]["x"] + mar) * s))
        im.paste(c, (ox, 0), cutout(c))
        d = ImageDraw.Draw(im)
        for f in m.soles:
            q = o[f]
            if q["stance"]:
                p = q["ball"]
                prints.append((root + (p[0] - m.bones[0]["x"]) * s, f))
        for x, f in prints[-4000:]:
            d.line([x, gy + 3, x, gy + 9], fill=STANCE if f.endswith("R") else (255, 110, 150))
        im = im.crop((0, box[1], W, min(H, box[3])))
        ImageDraw.Draw(im).text((10, 8), title, font=font(18), fill="white")
        frames.append(im)
    return frames


def inplace(m, art, s, mar, title, slow):
    cx = (m.bones[0]["x"] + mar) * s
    gy = int((m.H - m.gy + mar) * s)
    frames = []
    for i in range(round(m.T * FPS / slow) * (6 if slow == 1 else 3)):
        im = art[min(art, key=lambda q: abs(q - round(i / FPS * slow % m.T, 5)))].copy()
        d = ImageDraw.Draw(im)
        d.line([0, gy, im.width, gy], fill=GRID, width=2)
        im = im.crop((int(cx - 760 * s), int((mar + 40) * s), int(cx + 900 * s), gy + 40))
        ImageDraw.Draw(im).text((10, 6), title, font=font(17), fill="white")
        frames.append(im)
    return frames


def debug(m, art, s, mar, title, slow):
    any_ = next(iter(art.values()))
    N = 120
    P = [m.at(m.T * i / N) for i in range(N)]
    S = lambda p: ((p[0] + mar) * s, (m.H - p[1] + mar) * s)
    xs = [S(p["hip"])[0] for p in P]
    cx = np.mean(xs)
    x0, x1 = int(cx - 760 * s), int(cx + 900 * s)
    gy = S((0, m.gy))[1]
    y0, y1 = int((mar + 60) * s), int(gy + 60 * s)
    bar = 74
    frames = []
    for i in range(round(m.T * FPS / slow) * (3 if slow == 1 else 2)):
        t = (i / FPS * slow) % m.T
        o = m.at(t)
        key = min(art, key=lambda q: abs(q - round(t, 5)))
        im = Image.blend(Image.new("RGB", any_.size, any_.getpixel((0, 0))), art[key], .45)
        d = ImageDraw.Draw(im)
        d.line([0, gy, im.width, gy], fill=(230, 230, 240), width=2)
        for f in m.soles:
            near = f.endswith("R")
            for a, b in zip(P, P[1:] + P[:1]):          # 腳踝軌跡
                d.line([S(a[f]["ankle"]), S(b[f]["ankle"])], fill=STANCE if a[f]["stance"] else SWING, width=4 if near else 2)
                d.line([S(a[f]["toe"]), S(b[f]["toe"])], fill=tuple(v * 2 // 3 for v in (STANCE if a[f]["stance"] else SWING)), width=1)
        for a, b in zip(P, P[1:] + P[:1]):
            d.line([S(a["hip"]), S(b["hip"])], fill=(120, 255, 140), width=3)
        for f in m.soles:
            q, near = o[f], f.endswith("R")
            col = STANCE if q["stance"] else SWING
            d.line([S(p) for p in q["leg"]], fill=(255, 255, 255) if near else (170, 175, 190), width=5 if near else 3)
            d.line([S(q["heel"]), S(q["ankle"]), S(q["toe"]), S(q["heel"])], fill=col, width=4)
            for k, c in (("ankle", "white"), ("heel", (255, 90, 90)), ("toe", (255, 240, 90))):
                x, y = S(q[k]); r = 6 if near else 5
                d.ellipse([x - r, y - r, x + r, y + r], fill=c, outline="black")
        x, y = S(o["hip"]); d.ellipse([x - 8, y - 8, x + 8, y + 8], fill=(120, 255, 140), outline="black")
        im = im.crop((x0, y0, x1, y1))
        out = Image.new("RGB", (im.width, im.height + 34 + bar + 26), (30, 31, 36))
        out.paste(im, (0, 34))
        d = ImageDraw.Draw(out)
        d.text((10, 6), title, font=font(17), fill="white")
        d.text((10, 42), "綠：骨盆　白：腳踝　紅：腳跟　黃：腳尖", font=font(14), fill="white")
        d.text((10, 62), "橘：支撐期　藍：擺動期　粗線：右腳（近）", font=font(14), fill="white")
        bx, bw, by = 70, out.width - 90, im.height + 40
        for r, f in enumerate(m.soles):
            y = by + r * 24
            d.text((8, y), "右腳" if f.endswith("R") else "左腳", font=font(14), fill="white")
            for k in range(N):
                d.rectangle([bx + bw * k / N, y, bx + bw * (k + 1) / N, y + 16], fill=STANCE if P[k][f]["stance"] else SWING)
        hy = [p["hip"][1] for p in P]
        y = by + 48
        d.text((8, y), "骨盆", font=font(14), fill="white")
        pts = [(bx + bw * k / N, y + 20 - 20 * (h - min(hy)) / max(1e-6, max(hy) - min(hy))) for k, h in enumerate(hy)]
        d.line(pts, fill=(120, 255, 140), width=2)
        x = bx + bw * t / m.T
        d.line([x, by - 4, x, y + 24], fill="white", width=2)
        d.text((min(x + 4, out.width - 44), y + 26), f"{t / m.T:.0%}", font=font(14), fill="white")
        frames.append(out)
    return frames


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("name"); ap.add_argument("clips", nargs="+"); ap.add_argument("--out")
    ap.add_argument("--speed", type=float); ap.add_argument("--slow", type=float, default=.25); ap.add_argument("--height", type=int, default=800)
    a = ap.parse_args()
    base = f"{anim.ROOT}/Assets/Characters/{a.name}/{a.name}"
    rig = json.load(open(base + ".rig.json"))
    spec = json.load(open(f"{anim.ROOT}/ArtSource/Characters/{a.name}/{a.name}.animspec.json"))
    clips = {c["name"]: c for c in json.load(open(base + ".anims.json"))["clips"]}
    s, mar = a.height / rig["canvasH"], .3 * max(rig["canvasW"], rig["canvasH"])
    for n in a.clips:
        m = Motion(rig, spec, clips[n], a.speed)
        m.H, m.ppu = rig["canvasH"], rig["pixelsPerUnit"]
        m.report()
        if not a.out:
            continue
        ts = sorted({round(i / FPS * q % m.T, 5) for q in (1, a.slow) for i in range(round(m.T * FPS / q))})
        with mp.Pool(initializer=_init, initargs=(base + ".psb", rig, a.height, m)) as pool:
            art = dict(zip(ts, pool.map(_draw, ts, chunksize=2)))
        o = f"{a.out}/{a.name}_{n}"
        tag = f"{n}　{m.speed} unit/秒"
        write(f"{o}_1_原地_原速.mp4", inplace(m, art, s, mar, f"{n}　原速", 1))
        write(f"{o}_2_原地_{a.slow}倍速.mp4", inplace(m, art, s, mar, f"{n}　{a.slow} 倍速", a.slow))
        write(f"{o}_3_實際移動.mp4", world(m, art, s, mar, f"{tag}　原速", 1) + world(m, art, s, mar, f"{tag}　{a.slow} 倍速", a.slow))
        write(f"{o}_4_debug.mp4", debug(m, art, s, mar, f"{tag}　原速", 1) + debug(m, art, s, mar, f"{tag}　{a.slow} 倍速", a.slow))


if __name__ == "__main__":
    main()
