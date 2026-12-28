#!/usr/bin/env python3
"""由角色動畫算出斬擊特效的弧線，印出可貼進 RigFxSet 的數值（未乘 Display Scale 的 unit）。

  slash_path.py <角色> <動作> <武器圖層> <武器骨骼> <開始秒> <結束秒> [--min-reach px]
  例：slash_path.py Boss swing 鋸片 blade 0.555 0.645

--min-reach：只取骨骼 x 方向離根部這麼遠以上的部分（長柄武器只取刀頭時用）。
圓心與半徑是武器外緣、內緣的擬合結果；progress 是武器在這段時間的角度進度。
"""
import argparse
import json
import math
import os
import sys

import numpy as np

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "../.."))
sys.path.insert(0, f"{ROOT}/.claude/skills/character-rig/scripts")
from anim import canvas_pose  # noqa: E402
from preview import fk        # noqa: E402


def fit_circle(p):
    a = np.c_[2 * p, np.ones(len(p))]
    x, y, k = np.linalg.lstsq(a, (p ** 2).sum(1), rcond=None)[0]
    return np.array([x, y]), math.sqrt(k + x * x + y * y)


ap = argparse.ArgumentParser()
ap.add_argument("name"); ap.add_argument("clip"); ap.add_argument("layer"); ap.add_argument("bone")
ap.add_argument("start", type=float); ap.add_argument("end", type=float)
ap.add_argument("--min-reach", type=float); ap.add_argument("--samples", type=int, default=13)
o = ap.parse_args()

base = f"{ROOT}/Assets/Characters/{o.name}/{o.name}"
rig, anims = json.load(open(f"{base}.rig.json")), json.load(open(f"{base}.anims.json"))
bones = rig["bones"]
b = [x["name"] for x in bones].index(o.bone)
clip = next(c for c in anims["clips"] if c["name"] == o.clip)
tracks = {t["bone"]: {k: [[q["t"], q["v"], q["s"]] for q in t[k]] for k in ("rot", "x", "y") if k in t} for t in clip["tracks"]}
verts = np.array(next(p for p in rig["parts"] if p["layer"] == o.layer)["verts"]).reshape(-1, 2)
local = np.c_[verts, np.ones(len(verts))] @ np.linalg.inv(fk(bones, {})[b]).T
if o.min_reach is not None:
    local = local[local[:, 0] >= o.min_reach]
origin = np.array([bones[0]["worldX"], bones[0]["worldY"] - anims["rootHeight"]])


def weapon(t):
    return ((local @ fk(bones, canvas_pose(bones, tracks, t))[b].T)[:, :2] - origin) / anims["pixelsPerUnit"]


W = np.array([weapon(t) for t in np.linspace(o.start, o.end, 61)])
center = W.mean((0, 1))
for _ in range(20):
    d = np.linalg.norm(W - center, axis=2)
    outer = W[np.arange(len(W)), d.argmax(1)]
    center, radius = fit_circle(outer)
d = np.linalg.norm(W - center, axis=2)
mid = W.mean(1) - center
ang = np.degrees(np.unwrap(np.arctan2(mid[:, 1], mid[:, 0])))
prog = np.interp(np.linspace(0, 60, o.samples), np.arange(61), (ang - ang[0]) / (ang[-1] - ang[0]))
print(f"displayScale {anims['displayScale']}（以下數值乘上它就是場景中的 unit）")
print(f"center: {{x: {center[0]:.3f}, y: {center[1]:.3f}}}")
print(f"武器外半徑 {radius:.3f}、內半徑 {np.median(d.min(1)):.3f}，擬合誤差最大 {np.abs(np.linalg.norm(outer - center, axis=1) - radius).max():.3f}")
print(f"startAngle: {ang[0]:.1f}\nendAngle: {ang[-1]:.1f}")
print("progress:\n" + "\n".join(f"- {max(0, p):.4f}" for p in prog))
