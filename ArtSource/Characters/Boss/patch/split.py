#!/usr/bin/env python3
"""Boss 專用：把 Boss.psd 的左右手拆成武器／手／手指圖層並合併補畫，輸出 Boss_split.psb。

  python split.py          （需要 character-rig 的 Python 環境）
原圖像素優先，補畫只用在原本被遮住的地方；原有圖層的 ID 不變。
"""
import os
import sys

import cv2
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "../../../../.claude/skills/character-rig/scripts"))
import psdlib as P  # noqa: E402

N = 2048
Y, X = np.mgrid[:N, :N]
psd, nodes = P.load(os.path.join(HERE, "../Boss.psd"))
by = {n.name: n for n in nodes}


def canvas(name):
    n, o = by[name], np.zeros((N, N, 4), np.float32)
    h, w = n.rgba.shape[:2]
    o[n.y:n.y + h, n.x:n.x + w] = n.rgba
    return o


def poly(p):
    m = np.zeros((N, N), np.uint8)
    cv2.fillPoly(m, [np.array(p, np.int32)], 1)
    return m > 0


def grow(m, r):
    return cv2.dilate(m.astype(np.uint8), np.ones((2 * r + 1,) * 2)) > 0


def near(a, c, tol):
    return (np.abs(a[..., :3] * 255 - c).max(2) < tol) & (a[..., 3] > .5)


def patch(name, box):
    """洋紅底補畫圖 → 畫布大小的非預乘 RGBA。"""
    im = np.asarray(Image.open(os.path.join(HERE, name)).convert("RGB"), np.float32) / 255
    m = np.minimum(im[..., 0], im[..., 2]) - im[..., 1]
    k = np.clip((m - .06) / .88, 0, 1)[..., None]
    pre = np.concatenate([np.clip(im - k * np.array([1, 0, 1], np.float32), 0, 1), 1 - k], 2)
    x0, y0, x1, y1 = box
    o = np.zeros((N, N, 4), np.float32)
    o[y0:y1, x0:x1] = cv2.resize(pre, (x1 - x0, y1 - y0), interpolation=cv2.INTER_AREA)
    a = o[..., 3:4]
    o[..., :3] = np.where(a > .01, o[..., :3] / np.maximum(a, .01), 0)
    return o


def cut(a, m):
    return a * np.concatenate([np.ones((N, N, 3), np.float32), m[..., None].astype(np.float32)], 2)


def skin(a, region):
    c = a[..., :3] * 255
    m = (c[..., 0] > 165) & (c[..., 0] - c[..., 1] > 17) & (a[..., 3] > .02) & region
    m = cv2.morphologyEx(m.astype(np.uint8), cv2.MORPH_CLOSE, np.ones((5, 5)))
    k, lab, st, _ = cv2.connectedComponentsWithStats(m)
    return np.isin(lab, [i for i in range(1, k) if st[i, 4] > 150])


R, L, H = canvas("右手"), canvas("左手"), canvas("頭")

# ---- 右手：手、鋸片、鋸身、手指
cx, cy = 575.1, 1685.6
r = np.hypot(X - cx, Y - cy)
line = 1690 + (X - 400) * 32 / 340                              # 護罩下緣
guard = 1665 + .12 * (X - 388)                                # 護罩實際底邊
below = (Y > line + 3) & (r < 175)
hub = r < 74
blade = np.where((below | hub)[..., None], R, patch("鋸片.png", (395, 1505, 755, 1865)))
blade[r > 172] = 0

sk = skin(R, Y > 1150)
arm = (Y < 1352) & ~((X < 500) & (Y > 1330)) | grow(sk, 1)
shadow = near(R, [129, 124, 125], 9) & (r < 122) & (r > 70) & (Y < line + 26)
shadow = cv2.morphologyEx(shadow.astype(np.uint8), cv2.MORPH_OPEN, np.ones((3, 3))) > 0
disc = near(R, [153, 143, 146], 9) & (r < 122)
saw = cut(R, (Y > 1335) & ~grow(sk, 3) & ~(arm & (Y < 1352) & (X > 500) & (X < 716)) & ~((Y > guard + 1) & (r < 176)) & ~hub & ~shadow & ~disc)
saw[(r < 96) & (saw[..., 3] > 0) & (r < 96)] = 0
saw[shadow & (Y < line + 26)] = [57 / 255, 67 / 255, 62 / 255, .25]
# 握把被手擋住的直桿：左右兩端截面對齊後內插
xl, xr, ys = 494, 724, np.arange(1345, 1450)
pre = saw.copy(); pre[..., :3] *= pre[..., 3:]
raw = R.copy(); raw[..., :3] *= raw[..., 3:]
A, B = raw[ys, xl], raw[ys, xr]
near_skin = grow(sk, 1)
samp = lambda c, d: np.stack([np.interp(ys + d, ys, c[:, i]) for i in range(4)], 1)
d = min(np.arange(15, 40, .25), key=lambda q: np.abs(samp(B, q) - A)[:75].sum())
for x in range(xl, xr + 1):
    t = (x - xl) / (xr - xl)
    fill = samp(A, -d * t) * (1 - t) + samp(B, d * (1 - t)) * t
    pre[ys, x] = np.where(near_skin[ys, x][:, None], fill, raw[ys, x])
saw = np.concatenate([np.where(pre[..., 3:] > .004, pre[..., :3] / np.maximum(pre[..., 3:], .004), 0), pre[..., 3:]], 2)

hand = cut(R, arm)
thumb = poly([(652, 1376), (709, 1380), (699, 1437), (652, 1434)]) & (~sk | (X > 668))
hand[thumb] = [236 / 255, 211 / 255, 203 / 255, 1]
hand[thumb & (Y > 1408)] = [207 / 255, 175 / 255, 167 / 255, 1]
ol = np.zeros((N, N), np.uint8)
cv2.line(ol, (708, 1380), (698, 1437), 1, 4)
hand[ol > 0] = [205 / 255, 170 / 255, 152 / 255, 1]
fingers_R = cut(R, grow(sk, 1) & poly([(490, 1335), (675, 1335), (675, 1370), (664, 1392), (662, 1429), (668, 1446), (660, 1480), (490, 1480)]))

# ---- 左手：軟管、手、噴槍、手指
hm = near(L, [125, 88, 93], 16) & (L[..., 0] - L[..., 1] > .1) & ((Y > 1462) | (X < 1300))
k, lab, st, _ = cv2.connectedComponentsWithStats(hm.astype(np.uint8))
hm = np.isin(lab, [i for i in range(1, k) if st[i, 4] > 200])
hose = cut(L, grow(hm, 2))
hose[poly([(1566, 1479), (1584, 1484), (1597, 1462), (1577, 1455)])] = [125 / 255, 88 / 255, 93 / 255, 1]
sl = skin(L, (X > 1340) & (Y > 1000))
edge = poly([(1400, 1272), (1490, 1215), (1500, 1238), (1418, 1296)])        # 手掌與握把交界：保留原圖的握把輪廓線
gun = cut(L, poly([(1380, 1310), (1505, 1225), (1500, 1160), (1530, 1040), (1800, 1040), (1800, 1500), (1550, 1500), (1550, 1400), (1420, 1365)])
          & ~np.where(edge, sl, grow(sl, 3)) & ~grow(hm, 1))
gp = patch("噴槍.png", (1350, 1035, 1810, 1495))
hid = grow(sl, 4) & poly([(1370, 1300), (1500, 1215), (1500, 1165), (1580, 1165), (1580, 1300), (1430, 1375)])
gun = np.where(hid[..., None] & (gun[..., 3:] < .5), gp, gun)
palm = patch("左手.png", (1230, 950, 1690, 1410))
am = (grow(sl, 1) | (X < 1450) & (Y < 1225) | (X < 1510) & (Y < 1120)) & ~grow(hm & (X < 1300), 3) & ~poly([(1510, 1100), (1530, 1040), (1800, 1040), (1800, 1200), (1550, 1200)])
base_L = cut(L, am)
pp = grow(poly([(1411, 1284), (1500, 1229), (1532, 1276), (1440, 1322)]), 5)
base_L = np.where((pp & (~sl | edge))[..., None], palm, base_L)
fingers_L = cut(L, grow(sl, 1) & poly([(1492, 1180), (1570, 1180), (1585, 1300), (1480, 1385), (1415, 1372), (1428, 1305), (1475, 1255), (1505, 1258), (1505, 1245), (1492, 1229)]))

# ---- 閉眼：只取眼睛附近真的有改到的像素
cl = patch("閉眼.png", (900, 200, 1260, 560))
box = np.zeros((N, N), bool); box[352:425, 1000:1104] = True; box[380:430, 1138:1186] = True
ch = grow((np.abs(cl[..., :3] - H[..., :3]).max(2) > .05) & box, 3) & box
soft = cv2.GaussianBlur(ch.astype(np.float32), (0, 0), .8) * ch
eyes = np.concatenate([cl[..., :3], (soft * H[..., 3])[..., None]], 2)


def put(name, a):
    k, lab, st, _ = cv2.connectedComponentsWithStats((a[..., 3] > .02).astype(np.uint8), connectivity=8)
    a = cut(a, ~np.isin(lab, [i for i in range(1, k) if st[i, 4] < 12]))      # 清掉零星雜點
    n = by[name]
    n.rgba, n.x, n.y = a.astype(np.float32), 0, 0
    P.trim(n)


def new(name, a, nid):
    n = P.Node(name, nid)
    by[name] = n
    put(name, a)
    return n


put("右手", hand)
put("左手", base_L)
nid = max(n.id for n in P.all_nodes(nodes)) + 1
extra = {k: new(k, a, nid + i) for i, (k, a) in enumerate(
    [("軟管", hose), ("噴槍", gun), ("左手手指", fingers_L), ("鋸片", blade), ("鋸身", saw), ("右手手指", fingers_R), ("閉眼", eyes)])}
order = ["背景", "左腳", "右腳", "軟管", "左手", "噴槍", "左手手指", "身體", "右手", "鋸片", "鋸身", "右手手指", "頭", "閉眼"]
P.write_psb(os.path.join(HERE, "../Boss_split.psb"), [by[k] for k in order], N, N)
print("握把截面位移", d, "新圖層", {k: (n.id, n.x, n.y, n.size) for k, n in extra.items()})
