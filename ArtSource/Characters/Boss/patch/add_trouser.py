#!/usr/bin/env python3
"""從「身體」複製遠側（左）褲管成為獨立圖層「左褲管」，並調整下半身圖層順序：
左腳 → 左褲管 → 右腳 → … → 身體（含右褲管），近側小腿才會畫在遠側褲管前面。
「身體」的像素不變；重疊的部分由 rigspec 的 "drop" 從身體網格讓出來。
在 split.py、add_hook.py 之後執行，可重複執行。用法：add_trouser.py 檔案.psb [檔案.psb ...]"""
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "../../../../.claude/skills/character-rig/scripts"))
import psdlib as P

N = 2048
TOP, SEAM, APEX, OVER = 1212, 1037, 1530, 60     # 腰帶下緣、左右褲管分界 x、開口頂端 y、藏在右褲管後面的重疊寬度
ORDER = ["軟管", "左手", "勾爪", "噴槍", "左手手指", "左腳", "左褲管", "右腳", "身體"]

for f in sys.argv[1:]:
    nodes = [n for n in P.load(f)[1] if n.name != "左褲管"]
    assert all(n.id != 16 for n in nodes)
    by = {n.name: n for n in nodes}
    b = by["身體"]
    full = np.zeros((N, N, 4), np.float32)
    h, w = b.rgba.shape[:2]
    full[b.y:b.y + h, b.x:b.x + w] = b.rgba
    full[:TOP] = 0
    full[:APEX, :SEAM - OVER] = 0
    full[APEX:, :SEAM] = 0
    t = P.Node("左褲管", 16)
    t.rgba, t.x, t.y = full, 0, 0
    P.trim(t)
    by["左褲管"] = t
    rest = [n for n in nodes if n.name not in ORDER]
    i = sum(n.name == "背景" for n in rest)       # 背景留在最底
    new = rest[:i] + [by[k] for k in ORDER] + rest[i:]
    P.write_psb(f, new, N, N)
    print(f, [(n.name, n.id) for n in P.load(f)[1]], (t.x, t.y, t.size))
