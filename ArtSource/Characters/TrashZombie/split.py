#!/usr/bin/env python3
"""TrashZombie 專用：把單張完稿 source.webp 拆成圖層，輸出 TrashZombie.psd。

  python split.py          （需要 character-rig 的 Python 環境）
原圖像素不變，靜止時疊起來和原圖一致；只在被前面圖層遮住的地方補同色底與輪廓線，轉動關節時才不會露洞。
"""
import os

import cv2
import numpy as np
from PIL import Image
from psd_tools import PSDImage

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = np.asarray(Image.open(os.path.join(HERE, "source.webp")).convert("RGBA")).astype(np.float32)
N = SRC.shape[0]
LINE = np.array([106, 95, 92], np.float32)
A = SRC[..., 3] * (SRC[..., 3] > 10)                       # 背景有極淡的雜訊
A = np.where(A >= 248, 255, A)
n, lab, st, _ = cv2.connectedComponentsWithStats((A > 0).astype(np.uint8))
A = np.where(lab == 1 + st[1:, 4].argmax(), A, 0)
RGB = SRC[..., :3]
K5 = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5))


def smooth(p, closed=True):
    """控制點 → Catmull-Rom 曲線。"""
    p = np.array(p, float)
    out = []
    for i in range(len(p) if closed else len(p) - 1):
        a, b, c, d = (p[(i + k) % len(p)] if closed else p[min(max(i + k, 0), len(p) - 1)] for k in (-1, 0, 1, 2))
        for t in np.linspace(0, 1, 12, endpoint=False):
            out.append(.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
    return np.array(out if closed else out + [p[-1]])


def poly(p, curve=False):
    m = np.zeros((N * 4, N * 4), np.uint8)
    q = smooth(p) if curve else np.array(p, float)
    cv2.fillPoly(m, [np.round(q * 4).astype(np.int32)], 255)
    return cv2.resize(m, (N, N), interpolation=cv2.INTER_AREA).astype(np.float32) / 255


def stroke(p, width=4.2):
    m = np.zeros((N * 4, N * 4), np.uint8)
    cv2.polylines(m, [np.round(smooth(p, False) * 4).astype(np.int32)], False, 255, int(width * 4), cv2.LINE_AA)
    return cv2.resize(m, (N, N), interpolation=cv2.INTER_AREA).astype(np.float32) / 255


# ── 1. 分區：線條以外的色塊當種子，其餘像素（線條、雜邊）歸給最近的色塊 ──
gray = RGB.mean(2)
local = cv2.medianBlur(np.where(A[..., None] > 128, RGB, 255).astype(np.uint8), 25).astype(np.float32).mean(2)
free = ((local - gray < 14) & (gray > 112) & (A > 250)).astype(np.uint8)
n, comp, st, _ = cv2.connectedComponentsWithStats(free, connectivity=4)
SEEDS = {   # 圖層：該圖層內的點
    "後腿": [(180, 860), (185, 760), (110, 1050), (200, 1050)],
    "前腿": [(410, 880), (440, 1050)],
    "身體": [(280, 430), (450, 500), (250, 650), (610, 391)],
    "腰布": [(290, 800), (130, 760), (233, 822)],
    "機器": [(420, 320), (400, 262), (430, 274), (361, 306), (472, 316), (508, 300)],
    "手臂": [(680, 560), (900, 920), (1140, 950), (1060, 1000)],
    "繃帶尾": [(725, 910)],
    "繃帶": [(800, 790), (870, 780), (850, 820), (775, 880), (900, 750)],
}
names = list(SEEDS)
seed = np.zeros((N, N), np.int32)
for i, k in enumerate(names):
    for x, y in SEEDS[k]:
        c = comp[y, x]
        if c:
            seed[comp == c] = i + 1
        else:
            cv2.circle(seed, (x, y), 3, i + 1, -1)
_, vor = cv2.distanceTransformWithLabels((seed == 0).astype(np.uint8), cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL)
near = np.zeros(vor.max() + 1, np.int32)
near[vor[seed > 0]] = seed[seed > 0]
owner = near[vor]
# 縫線跨在兩塊之間：整條跟著手臂
for p in ([(552, 416), (588, 428), (588, 442), (552, 430)], [(520, 470), (566, 478), (566, 492), (520, 484)]):
    owner[(poly(p) > .5) & (gray < 112)] = names.index("手臂") + 1
# 交界的線條畫在前面的圖層上
dark = local - gray > 9
for front, backs in (("腰布", ["身體", "後腿", "前腿"]), ("機器", ["身體"]), ("手臂", ["身體"]), ("繃帶尾", ["手臂"]), ("繃帶", ["手臂", "繃帶尾"])):
    f = names.index(front) + 1
    m = cv2.dilate((owner == f).astype(np.uint8), K5) > 0
    owner[m & dark & np.isin(owner, [names.index(b) + 1 for b in backs])] = f

# ── 2. 補被遮住的部分 ──
FILL = {k: np.median(RGB[(owner == i + 1) & (free > 0)], 0) for i, k in enumerate(names)}
PURPLE, GREEN, BELLY = (np.median(RGB[y - 9:y + 9, x - 9:x + 9].reshape(-1, 3), 0) for x, y in ((470, 560), (280, 430), (300, 690)))
INNER = FILL["腰布"] * .72
ORDER = ["腰布內側", "後腿", "前腿", "身體", "腰布", "機器", "手臂", "繃帶尾", "繃帶"]    # 由後到前


def bleed(own, r):
    """往外延伸 r 像素：取最近的「非線條」顏色。"""
    core = own & (free > 0)
    core = cv2.erode(core.astype(np.uint8), K5) > 0
    _, v = cv2.distanceTransformWithLabels((~core).astype(np.uint8), cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL)
    ys, xs = np.nonzero(core)
    idx = np.zeros((v.max() + 1, 2), int)
    idx[v[core]] = np.stack([ys, xs], 1)
    q = idx[v]
    grown = cv2.dilate(own.astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * r + 1,) * 2)) > 0
    return cv2.GaussianBlur(RGB[q[..., 0], q[..., 1]], (0, 0), 2), grown


HIDDEN = {  # 圖層：[(形狀, 顏色)...], [輪廓線...]
    "腰布內側": ([(poly([(136, 722), (200, 742), (300, 752), (464, 735), (462, 770), (440, 800), (330, 838), (215, 842), (160, 815), (150, 780)]), INNER)], []),
    "後腿": ([(poly([(157, 818), (157, 780), (166, 735), (190, 712), (235, 712), (262, 745), (262, 790), (246, 830), (222, 862), (190, 870)], True), FILL["後腿"])],
            [[(157, 822), (157, 780), (166, 735), (190, 712), (235, 712), (262, 745), (262, 790), (246, 830), (222, 859)]]),
    "前腿": ([(poly([(327, 846), (318, 800), (322, 745), (350, 712), (410, 705), (455, 725), (476, 765), (484, 812), (440, 850)], True), FILL["前腿"])],
            [[(329, 848), (318, 800), (322, 745), (350, 712), (410, 705), (455, 725), (474, 765), (480, 800)]]),
    "身體": ([(poly([(146, 696), (152, 728), (190, 758), (260, 778), (340, 780), (415, 766), (447, 738), (452, 722), (300, 735)]), BELLY),
              (poly([(343, 335), (350, 300), (400, 290), (440, 292), (440, 345), (380, 345)]), GREEN),
              (poly([(436, 345), (438, 292), (480, 296), (512, 312), (524, 330), (490, 350)]), PURPLE),
              (poly([(596, 384), (628, 392), (652, 430), (655, 480), (636, 535), (600, 580), (545, 612), (520, 560), (540, 470)]), PURPLE)],
             [[(147, 700), (153, 728), (190, 758), (260, 778), (340, 780), (415, 766), (447, 738), (454, 724)],
              [(340, 322), (350, 300), (400, 290), (440, 291), (480, 296), (512, 312), (526, 330)],
              [(598, 385), (628, 392), (652, 430), (655, 480), (636, 535), (600, 580), (546, 606)]]),
    "手臂": ([(poly([(735, 822), (752, 860), (772, 912), (800, 905), (940, 850), (932, 832), (905, 790), (872, 735), (800, 760)]), FILL["手臂"])],
             [[(738, 826), (752, 860), (771, 908)], [(873, 737), (902, 785), (922, 822), (938, 846)]]),
    "繃帶尾": ([(poly([(744, 852), (762, 838), (790, 850), (784, 880), (757, 884)]), FILL["繃帶尾"])], []),
}


def layer(k):
    """回傳非預乘 RGBA（0–255）。"""
    own = (owner == names.index(k) + 1) & (A > 0) if k in names else np.zeros((N, N), bool)
    ahead = ORDER[ORDER.index(k) + 1:]
    cover = np.isin(owner, [names.index(q) + 1 for q in ahead]) & (A >= 250)      # 前面圖層完全不透明的地方才能補
    out = np.zeros((N, N, 4), np.float32)
    if k in names:
        c, g = bleed(own, 7)
        m = g & cover & ~own
        out[m, :3], out[m, 3] = c[m], 255
    shapes, lines = HIDDEN.get(k, ([], []))
    ok = (cover & ~own).astype(np.float32)
    for m, col in [(m, c) for m, c in shapes] + [(stroke(p), LINE) for p in lines]:
        a = (m * ok)[..., None]
        oa = out[..., 3:] / 255
        na = a + oa * (1 - a)
        out[..., :3] = np.where(na > 0, (col * a + out[..., :3] * oa * (1 - a)) / np.maximum(na, 1e-6), 0)
        out[..., 3] = na[..., 0] * 255
    out[own, :3], out[own, 3] = RGB[own], A[own]
    return out


def main():
    psd = PSDImage.new("RGB", (N, N))
    acc = np.zeros((N, N, 4), np.float32)                   # 預乘
    for k in ORDER:
        im = layer(k)
        a = im[..., 3:] / 255
        acc = np.concatenate([im[..., :3] * a, a], 2) + acc * (1 - a)
        pil = Image.fromarray(np.round(im).clip(0, 255).astype(np.uint8), "RGBA")
        b = pil.getbbox()
        psd.create_pixel_layer(pil.crop(b), name=k, top=b[1], left=b[0])
        print(k, b)
    want = np.concatenate([RGB * A[..., None] / 255, A[..., None] / 255], 2)
    d = np.abs(acc - want)
    d[..., 3] *= 255
    print(f"與原圖差異：最大 {d.max():.1f}／255，超過 8 的像素 {int((d.max(2) > 8).sum())}")
    psd.save(os.path.join(HERE, "TrashZombie.psd"))


if __name__ == "__main__":
    main()
