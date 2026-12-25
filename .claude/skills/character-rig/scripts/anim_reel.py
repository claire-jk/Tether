#!/usr/bin/env python3
"""把一個角色的全部動作剪成一支總覽影片（每個動作：原速，再慢速），標題用 animspec 的 "titles"。

  anim_reel.py <Name> OUT.mp4 [--clip 動作 ...] [--height 440]
"""
import argparse
import json
import math
import multiprocessing as mp
import zlib

import numpy as np
from PIL import Image, ImageDraw

import anim
import preview
from anim_debug import write
from fonts import font

FPS = 30


def _job(a):
    c, t = a
    c = _C[c]
    im = preview._RIG.draw({**anim.canvas_pose(_B, anim.unpack(c), t), **anim.shown(c, t)}, False)[0]
    q = np.asarray(im).astype(int)
    ys, xs = np.nonzero(np.abs(q - q[0, 0]).sum(2) > 6)
    return im.size, zlib.compress(im.tobytes(), 1), (xs.min(), ys.min(), xs.max(), ys.max())   # 影格很多，壓縮省記憶體


def _ini(psb, rig, h, C):
    global _C, _B
    _C, _B = C, rig["bones"]
    preview._init(psb, rig, h, .42)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("name"); ap.add_argument("out"); ap.add_argument("--clip", nargs="*"); ap.add_argument("--height", type=int, default=440)
    a = ap.parse_args()
    base = f"{anim.ROOT}/Assets/Characters/{a.name}/{a.name}"
    rig = json.load(open(base + ".rig.json"))
    spec = json.load(open(f"{anim.ROOT}/ArtSource/Characters/{a.name}/{a.name}.animspec.json"))
    C = {c["name"]: c for c in json.load(open(base + ".anims.json"))["clips"]}
    titles = spec.get("titles", {})
    names = a.clip or [n for n in titles if n in C] + [n for n in C if n not in titles]
    s, mar = a.height / rig["canvasH"], .42 * max(rig["canvasW"], rig["canvasH"])
    gy = (spec["ground"] + mar) * s
    plan = []                                   # (動作, 取樣秒, 副標, 地面位移)
    for n in names:
        c, d = C[n], C[n]["seconds"]
        if d <= .1:                             # 靜止姿勢（瞄準）
            plan += [(n, 0, "姿勢", 0)] * FPS
            continue
        slow = .25 if d < .9 else .5
        for rate, tag in ((1, "原速"), (slow, f"{slow} 倍速")):
            reps = max(1, math.ceil((2.0 if rate == 1 else 1.2) / d * rate)) if c["loop"] else (2 if rate == 1 and d < 1.2 else 1)
            for _ in range(1 if c["loop"] else reps):
                m = round(d / rate * FPS) * (reps if c["loop"] else 1)
                for i in range(m + (0 if c["loop"] else 1)):
                    t = i / FPS * rate
                    plan.append((n, t % d if c["loop"] else min(t, d), tag, spec["clips"][n].get("speed", 0) * t))
                if not c["loop"]:
                    plan += [plan[-1]] * (FPS // 3)
    key = lambda q: (q[0], round(q[1], 3))
    uniq = sorted({key(q) for q in plan})
    with mp.Pool(initializer=_ini, initargs=(base + ".psb", rig, a.height, C)) as pool:
        art = dict(zip(uniq, pool.map(_job, uniq, chunksize=8)))
    W, H = next(iter(art.values()))[0]
    bb = np.array([q[2] for q in art.values()])
    box = (int(max(0, bb[:, 0].min() - 20)), int(max(0, bb[:, 1].min() - 56)), int(min(W, bb[:, 2].max() + 20)), int(min(H, max(bb[:, 3].max(), gy) + 16)))
    unit = rig["pixelsPerUnit"] * s / 4

    def frames():
        for q in plan:
            im = Image.frombytes("RGB", (W, H), zlib.decompress(art[key(q)][1]))
            d = ImageDraw.Draw(im)
            d.line([0, gy, im.width, gy], fill=(150, 152, 165), width=2)
            if q[3]:
                x = -(q[3] * unit * 4) % unit
                while x < im.width:
                    d.line([x, gy, x - 5, gy + 8], fill=(150, 152, 165), width=2)
                    x += unit
            im = im.crop(box)
            d = ImageDraw.Draw(im)
            d.text((12, 8), titles.get(q[0], q[0]), font=font(22), fill="white")
            d.text((12, 36), f"{q[0]}　{C[q[0]]['seconds']:g} 秒　{q[2]}", font=font(14), fill=(190, 195, 210))
            yield im
    write(a.out, frames(), FPS)
    print(f"{len(names)} 個動作，{len(plan) / FPS:.0f} 秒")


if __name__ == "__main__":
    main()
