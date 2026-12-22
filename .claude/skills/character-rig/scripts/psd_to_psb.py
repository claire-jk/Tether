#!/usr/bin/env python3
"""步驟 2+3a：PSD → 透明背景 PSB，並產生圖層健檢報告與總覽圖。

  psd_to_psb.py in.psd out.psb --report DIR [--keep-bg] [--matte 圖層名 ...] [--tolerance 24]
"""
import argparse
import json
import os
import re

import cv2
import numpy as np
from PIL import Image, ImageDraw

import psdlib as P
from fonts import font


def border_color(rgba):
    e = np.concatenate([rgba[0], rgba[-1], rgba[:, 0], rgba[:, -1]])
    med = np.median(e[:, :3], 0)
    return med, float((np.abs(e[:, :3] - med).max(1) < 12 / 255).mean())


def matte(n, tol):
    """從邊緣 flood fill 去除單色底，並還原邊緣的反鋸齒顏色。回傳封閉殘留底色的像素數。"""
    rgb = n.rgba[..., :3]
    bg, _ = border_color(n.rgba)
    dist = np.abs(rgb - bg).max(2)
    like = (dist < tol / 255).astype(np.uint8)
    _, lab = cv2.connectedComponents(np.pad(like, 1, constant_values=1), connectivity=4)
    lab = lab[1:-1, 1:-1]
    outside = (lab == lab_outside(like)) & (like > 0)
    # 緊鄰背景 2px 內：以「與底色的距離」估 alpha，再反推前景色
    near = cv2.dilate(outside.astype(np.uint8), np.ones((5, 5), np.uint8)) > 0
    ref = cv2.dilate(np.where(outside, 0, dist).astype(np.float32), np.ones((7, 7), np.uint8))
    a = np.ones_like(dist)
    edge = near & ~outside
    a[edge] = np.clip(dist[edge] / np.maximum(ref[edge], 1e-3), 0, 1)
    a[outside] = 0
    fg = (rgb - bg * (1 - a[..., None])) / np.maximum(a[..., None], 1e-3)
    n.rgba[..., :3] = np.where((edge & (a > .02))[..., None], np.clip(fg, 0, 1), rgb)
    n.rgba[..., 3] *= a
    return int(((like > 0) & ~outside).sum())


def lab_outside(like):
    # pad 後左上角必為背景，其標號就是「外側」
    _, lab = cv2.connectedComponents(np.pad(like, 1, constant_values=1), connectivity=4)
    return lab[0, 0]


def fix_background(nodes, W, H, a):
    log = []

    def walk(ns):
        for n in list(ns):
            if n.is_group:
                walk(n.children)
                continue
            if n.rgba is None:
                continue
            w, h = n.size
            opaque = float((n.rgba[..., 3] > .98).mean())
            forced = n.name in a.matte
            full = w * h >= .95 * W * H and opaque > .98
            if not (full or forced):
                if opaque > .98 and w * h > 400 and border_color(n.rgba)[1] > .95 and \
                        n.rgba[..., :3].std((0, 1)).max() > .03:
                    n.warn.append("矩形範圍完全不透明且邊框單色，可能帶有底色；若是請加 --matte")
                continue
            if a.keep_bg and not forced:
                continue
            bg, uniform = border_color(n.rgba)
            hexc = "#%02x%02x%02x" % tuple(int(v) for v in P.to8(bg))
            differs = float((np.abs(n.rgba[..., :3] - bg).max(2) > a.tolerance / 255).mean())
            if not forced and differs < .001:
                ns.remove(n)
                log.append(f"移除單色背景圖層「{n.name}」({hexc})")
            elif forced or uniform > .95:
                left = matte(n, a.tolerance)
                log.append(f"圖層「{n.name}」底色 {hexc} 已去背")
                if left > 50:
                    n.warn.append(f"去背後仍有 {left}px 與底色相近的封閉區域（可能是手臂間的空隙，也可能是眼白），請目視確認")
            else:
                n.warn.append("整張不透明且邊緣非單色：無法判斷是場景背景還是角色，未處理")
                log.append(f"！圖層「{n.name}」整張不透明且非單色，需人工決定（刪除或去背）")
    walk(nodes)
    return log


def check(n):
    if n.rgba is None:
        return
    al = n.rgba[..., 3]
    num, _, st, _ = cv2.connectedComponentsWithStats((al > .1).astype(np.uint8), connectivity=8)
    areas = st[1:, cv2.CC_STAT_AREA]
    if len(areas) > 1:
        small = areas[areas < max(16, areas.max() * .002)]
        if len(small):
            n.warn.append(f"有 {len(small)} 個零星雜點（共 {small.sum()}px）")
        big = len(areas) - len(small)
        if big > 1:
            n.warn.append(f"由 {big} 塊不相連的圖形組成；若需分開動，請拆圖層")
    if max(n.size) < 4:
        n.warn.append("尺寸小於 4px，可能是殘留雜點")


def checker(w, h, s=12):
    y, x = np.mgrid[:h, :w]
    return np.repeat((np.where((x // s + y // s) % 2, 205, 240)).astype(np.uint8)[..., None], 3, 2)


def over(rgba, bg):
    a = rgba[..., 3:4]
    return Image.fromarray((rgba[..., :3] * 255 * a + bg * (1 - a)).round().astype(np.uint8))


def fit(im, box):
    s = min(box[0] / im.width, box[1] / im.height)
    return im.resize((max(1, round(im.width * s)), max(1, round(im.height * s))),
                     Image.LANCZOS if s < 1 else Image.NEAREST)


def overview(nodes, W, H, path):
    """第一格是整體（含座標格線），其後每個圖層一格：左為圖層本身、右為在畫布上的位置。"""
    ls = [(n, v) for n, v in P.leaves(nodes) if n.rgba is not None]
    comp = P.flatten(nodes, W, H)
    big = fit(over(comp, checker(W, H)), (900, 900))
    s = big.width / W
    d = ImageDraw.Draw(big)
    step = next(k for k in (10, 20, 50, 100, 200, 500, 1000, 2000, 5000) if max(W, H) / k <= 12)
    for x in range(0, W, step):
        d.line([(x * s, 0), (x * s, big.height)], fill=(90, 120, 200)); d.text((x * s + 2, 0), str(x), fill=(200, 0, 0), font=font(12))
    for y in range(step, H, step):
        d.line([(0, y * s), (big.width, y * s)], fill=(90, 120, 200)); d.text((2, y * s), str(y), fill=(200, 0, 0), font=font(12))
    cols, cw, ch = 4, 380, 230
    rows = -(-len(ls) // cols)
    out = Image.new("RGB", (max(cols * cw, big.width), big.height + 10 + rows * ch), "white")
    out.paste(big, (0, 0))
    d = ImageDraw.Draw(out)
    ghost = over(comp * np.array([1, 1, 1, .25], np.float32), np.full((H, W, 3), 255.))
    for i, (n, v) in enumerate(ls):
        x, y = i % cols * cw, big.height + 10 + i // cols * ch
        w, h = n.size
        out.paste(fit(over(n.rgba, checker(w, h)), (180, 190)), (x + 4, y + 34))
        pos = ghost.copy()
        full = np.zeros((H, W, 4), np.float32)
        full[n.y:n.y + h, n.x:n.x + w] = n.rgba
        pos = over(full, np.asarray(pos, np.float32))
        ImageDraw.Draw(pos).rectangle([n.x, n.y, n.x + w, n.y + h], outline=(255, 0, 0), width=max(1, W // 180))
        out.paste(fit(pos, (180, 190)), (x + 192, y + 34))
        d.text((x + 4, y), f"{i}. {n.name}" + ("" if v else "（隱藏）"), fill="black", font=font(15))
        d.text((x + 4, y + 18), f"x{n.x} y{n.y} {w}×{h}", fill=(110, 110, 110), font=font(11))
    out.save(path)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("src"); p.add_argument("dst")
    p.add_argument("--report", required=True)
    p.add_argument("--keep-bg", action="store_true", help="不處理背景")
    p.add_argument("--matte", nargs="*", default=[], help="強制對這些圖層做單色去背")
    p.add_argument("--tolerance", type=int, default=24)
    a = p.parse_args()
    os.makedirs(a.report, exist_ok=True)
    psd, nodes = P.load(a.src)
    W, H = psd.size
    names = {n.name for n in P.all_nodes(nodes)}
    if set(a.matte) - names:
        raise SystemExit(f"--matte 找不到圖層：{set(a.matte) - names}")

    # Photoshop 合成圖 vs「Unity 會看到的樣子」：差異代表有效果/混合模式遺失
    diff = None
    if psd.has_preview():
        ref = np.asarray(psd.topil().convert("RGBA"), np.float32) / 255
        mine = P.flatten(nodes, W, H)
        # 背景層隱藏時，繪圖軟體可能把合成圖存成黑底或其他底色：以合成圖的角落色為底來比
        bg = ref[0, 0, :3] if ref[..., 3].min() > .99 else np.ones(3, np.float32)
        on = lambda q: q[..., :3] * q[..., 3:4] + bg * (1 - q[..., 3:4])
        e = np.abs(on(ref) - on(mine)).max(2)
        diff = float((e > 16 / 255).mean())
        Image.fromarray(P.to8(e)).save(f"{a.report}/diff_vs_photoshop.png")

    log = fix_background(nodes, W, H, a)
    seen = {}
    for n, _ in P.leaves(nodes):
        P.trim(n)
        check(n)
        n.name = re.sub(r"[/\\]", "_", n.name).strip() or "layer"   # Unity 以名稱建 GameObject / 動畫路徑
        base = n.name
        while n.name in seen:
            seen[base] += 1
            n.name = f"{base}_{seen[base]}"
        if n.name != base:
            n.warn.append(f"圖層名稱「{base}」重複，已改名為「{n.name}」")
        seen.setdefault(n.name, 1)
    dropped = [n.name for n, _ in P.leaves(nodes) if n.rgba is None]
    os.makedirs(os.path.dirname(os.path.abspath(a.dst)), exist_ok=True)
    P.write_psb(a.dst, nodes, W, H)

    # 驗證：重新讀回並逐層比對
    psd2, back = P.load(a.dst)
    want = [(n, v) for n, v in P.leaves(nodes) if n.rgba is not None]
    got = list(P.leaves(back))
    assert psd2.version == 2 and psd2.size == (W, H) and len(want) == len(got), "PSB 驗證失敗：結構不符"
    for (n, v), (m, mv) in zip(want, got):
        ok = (n.name, n.id, v, n.x, n.y) == (m.name, m.id, mv, m.x, m.y) and np.array_equal(P.to8(n.rgba), P.to8(m.rgba))
        assert ok, f"PSB 驗證失敗：圖層 {n.name}"
    comp = P.flatten(back, W, H)[..., 3]
    corners = [float(comp[y, x]) for y in (0, -1) for x in (0, -1)]
    transparent = float((comp < .01).mean())

    overview(back, W, H, f"{a.report}/layers.png")
    rep = dict(source=os.path.basename(a.src), canvas=[W, H], background=log or ["原本就是透明，未修改"],
               transparent_ratio=round(transparent, 4), corner_alpha=corners, dropped_empty=dropped,
               diff_vs_photoshop=diff,
               layers=[dict(name=n.name, id=n.id, visible=v, x=n.x, y=n.y, w=n.size[0], h=n.size[1],
                            kind=n.kind, warnings=n.warn) for n, v in want])
    json.dump(rep, open(f"{a.report}/report.json", "w"), ensure_ascii=False, indent=1)
    print(f"✔ {a.dst}  {W}×{H}  {len(want)} 圖層  {os.path.getsize(a.dst) / 1e6:.1f} MB（已讀回逐層驗證）")
    for l in rep["background"]:
        print("  背景：", l)
    print(f"  透明像素 {transparent:.1%}；四角 alpha {corners}" + ("" if max(corners) < .01 else "  ← 四角不透明，請確認"))
    if diff is not None:
        print(f"  與 Photoshop 合成圖差異像素 {diff:.2%}" + ("  ← 有效果/混合模式遺失，看 diff_vs_photoshop.png" if diff > .002 else ""))
    if dropped:
        print("  空圖層已略過：", "、".join(dropped))
    for n, v in want:
        for w in n.warn:
            print(f"  [{n.name}] {w}")


main()
