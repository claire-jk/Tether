#!/usr/bin/env python3
"""把死亡之勾的勾爪（勾爪.png＝Assets/Art/BossMechanics/OC_Hookshot_Head.png）裝到噴槍槍口，成為隱藏圖層「勾爪」。
在 split.py 之後執行；重複執行會取代舊的勾爪圖層。用法：add_hook.py 檔案.psb [檔案.psb ...]"""
import math
import os
import sys

import cv2
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "../../../../.claude/skills/character-rig/scripts"))
import psdlib as P

N = 2048
MUZZLE = (1748, 1271)       # 靜止姿勢的槍口中心（畫布像素）
ANGLE = 20.7                # 槍管方向：往右下
ROOT = (372, 380)           # 勾爪圖上刃面根部的中心；它左邊的柄插在槍管裡
SCALE = .372                # 刃面剛好收在畫布內（約遊戲飛行時的六成大）

im = cv2.imdecode(np.fromfile(os.path.join(HERE, "勾爪.png"), np.uint8), cv2.IMREAD_UNCHANGED).astype(np.float32) / 255
im = np.dstack([im[..., 2::-1] * im[..., 3:], im[..., 3]])
k = 4                                                   # 先放大畫再縮小，邊緣才平滑
c, s = math.cos(math.radians(ANGLE)) * SCALE * k, math.sin(math.radians(ANGLE)) * SCALE * k
ox, oy = MUZZLE[0] - 500, MUZZLE[1] - 400
M = np.array([[c, -s, (MUZZLE[0] - ox) * k - c * ROOT[0] + s * ROOT[1]], [s, c, (MUZZLE[1] - oy) * k - s * ROOT[0] - c * ROOT[1]]], np.float32)
big = cv2.warpAffine(im, M, (800 * k, 800 * k), flags=cv2.INTER_LINEAR)
out = cv2.resize(big, (800, 800), interpolation=cv2.INTER_AREA)
out[..., :3] = np.where(out[..., 3:] > 1e-4, out[..., :3] / np.maximum(out[..., 3:], 1e-4), 0)
full = np.zeros((N, N, 4), np.float32)
w = min(800, N - ox)
assert out[:, w - 2:, 3].max() < .02, "勾爪超出畫布"
full[oy:oy + 800, ox:ox + w] = out[:, :w]

for f in sys.argv[1:]:
    nodes = [n for n in P.load(f)[1] if n.name != "勾爪"]
    h = P.Node("勾爪", 15)
    assert all(n.id != 15 for n in nodes)
    h.rgba, h.x, h.y = full.copy(), 0, 0
    P.trim(h)
    nodes.insert([n.name for n in nodes].index("噴槍"), h)      # 在噴槍後面，柄才會藏在槍管裡
    P.write_psb(f, nodes, N, N)
    print(f, [(n.name, n.id) for n in P.load(f)[1]], (h.x, h.y, h.size))
