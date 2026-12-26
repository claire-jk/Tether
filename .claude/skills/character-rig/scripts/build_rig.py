#!/usr/bin/env python3
"""步驟 3b：PSB + rigspec.json → rig.json（網格、骨骼、權重；Unity 端由 CharacterRigApplier 套用）。

  build_rig.py char.psb char.rigspec.json char.rig.json

權重用 bone heat（Pinocchio 自動權重）：在圖層網格上解 (L + H) w = H p，
距離骨骼近的頂點吃該骨骼，並沿著「圖形內部」平滑過渡。每頂點最多 4 根骨骼（Unity 上限）。
"""
import argparse
import colorsys
import json
import math

import cv2
import numpy as np
from scipy.sparse import coo_matrix, diags
from scipy.sparse.linalg import splu
from scipy.spatial import Delaunay

import psdlib as P

ALPHA = 0.04


def seg_dist(p, a, b):
    ab = b - a
    t = np.clip(((p - a) @ ab) / max(ab @ ab, 1e-9), 0, 1)
    return np.linalg.norm(p - (a + t[:, None] * ab), axis=1)


def tri_pixels(t, w, h):
    """三角形涵蓋的像素中心與重心座標。"""
    x0, y0 = np.maximum(np.floor(t.min(0)).astype(int), 0)
    x1, y1 = np.minimum(np.ceil(t.max(0)).astype(int), (w, h))
    if x1 <= x0 or y1 <= y0:
        return None
    det = (t[1, 1] - t[2, 1]) * (t[0, 0] - t[2, 0]) + (t[2, 0] - t[1, 0]) * (t[0, 1] - t[2, 1])
    if abs(det) < 1e-9:
        return None
    X, Y = np.meshgrid(np.arange(x0, x1) + .5, np.arange(y0, y1) + .5)
    a = ((t[1, 1] - t[2, 1]) * (X - t[2, 0]) + (t[2, 0] - t[1, 0]) * (Y - t[2, 1])) / det
    b = ((t[2, 1] - t[0, 1]) * (X - t[2, 0]) + (t[0, 0] - t[2, 0]) * (Y - t[2, 1])) / det
    c = 1 - a - b
    m = (a >= -1e-6) & (b >= -1e-6) & (c >= -1e-6)
    return x0, y0, m, a, b, c


def make_mesh(alpha, grid):
    """圖層 alpha → 頂點(圖層像素座標, y 向下) 與三角形。"""
    h, w = alpha.shape
    solid = alpha > ALPHA
    pad = 6
    m = np.pad(solid.astype(np.uint8), pad)
    k = 3
    m = cv2.dilate(m, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * k + 1,) * 2))
    pts = []
    for c in cv2.findContours(m, cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE)[0]:
        if len(c) < 8:
            continue
        c = cv2.approxPolyDP(c, 1.2, True)[:, 0].astype(float)
        for a, b in zip(c, np.roll(c, -1, 0)):
            n = max(1, math.ceil(np.linalg.norm(b - a) / grid))
            pts += [a + (b - a) * i / n for i in range(n)]
    edge = np.array(pts) - pad + .5
    # 內部：六角格點，離邊緣至少 0.45 格
    dt = cv2.distanceTransform(m, cv2.DIST_L2, 5)
    inner = [(x + (grid / 2 if r % 2 else 0), y)
             for r, y in enumerate(np.arange(grid / 2, h, grid * .866)) for x in np.arange(grid / 2, w, grid)]
    inner = [q for q in inner if q[0] < w and dt[int(q[1]) + pad, int(q[0]) + pad] > .45 * grid]
    v = np.concatenate([edge, np.array(inner).reshape(-1, 2)])
    v = np.clip(v, 0, [w, h])                       # 不可超出 Sprite 範圍，否則會取樣到圖集鄰居
    v = np.unique(v.round(2), axis=0)
    keep, cover = [], np.zeros_like(solid)
    for t in Delaunay(v).simplices:
        px = tri_pixels(v[t], w, h)
        if px is None:
            continue
        x0, y0, mk, *_ = px
        s = np.s_[y0:y0 + mk.shape[0], x0:x0 + mk.shape[1]]
        if (solid[s] & mk).any():                   # 只留真的有蓋到圖的三角形
            keep.append(t)
            cover[s] |= mk
    tri = np.array(keep)
    used, inv = np.unique(tri, return_inverse=True)
    v, tri = v[used], inv.reshape(-1, 3)
    return v, tri, float((cover & solid).sum() / solid.sum())


def laplacian(v, tri):
    n = len(v)
    I, J, W = [], [], []
    for k in range(3):
        i, j, o = tri[:, k], tri[:, (k + 1) % 3], tri[:, (k + 2) % 3]
        a, b = v[i] - v[o], v[j] - v[o]
        cot = (a * b).sum(1) / np.maximum(np.abs(a[:, 0] * b[:, 1] - a[:, 1] * b[:, 0]), 1e-6)
        cot = np.clip(cot, .02, 20) / 2
        I += [i, j]; J += [j, i]; W += [cot, cot]
    A = coo_matrix((np.concatenate(W), (np.concatenate(I), np.concatenate(J))), (n, n)).tocsr()
    a, b = v[tri[:, 1]] - v[tri[:, 0]], v[tri[:, 2]] - v[tri[:, 0]]
    area = np.abs(a[:, 0] * b[:, 1] - a[:, 1] * b[:, 0]) / 2
    mass = np.bincount(tri.ravel(), np.repeat(area / 3, 3), n)
    return diags(np.asarray(A.sum(1)).ravel()) - A, mass


def heat_weights(v, tri, segs, stiffness, bones=(), regions=()):
    d = np.stack([seg_dist(v, a, b) for a, b in segs], 1)
    for r in regions:                               # 區域內只考慮指定骨骼（部位靠很近但不相連時用）
        if set(r["bones"]) - set(bones):
            raise SystemExit(f"regions 用到的骨骼 {set(r['bones']) - set(bones)} 不在該圖層的 bones 內")
        poly = np.array(r["poly"], np.float32)
        inside = np.array([cv2.pointPolygonTest(poly, (float(x), float(y)), False) >= 0 for x, y in v])
        d[np.ix_(inside, [b not in r["bones"] for b in bones])] = 1e6
    dm = np.maximum(d.min(1), 1.0)
    near = d <= d.min(1, keepdims=True) * 1.0001 + 1e-6
    p = near / near.sum(1, keepdims=True)
    L, mass = laplacian(v, tri)
    H = stiffness * mass / dm ** 2
    w = splu((L + diags(H)).tocsc()).solve(H[:, None] * p)
    return np.clip(w, 0, 1)


def apply_overrides(w, v, bones, ovs):
    for o in ovs:
        if "band" in o:                             # 橫帶（腰帶等）：[上緣 y, 下緣 y]，feather = [往上, 往下] 的過渡距離
            (y0, y1), (f0, f1) = o["band"], o["feather"]
            k = np.minimum(np.clip(1 - (y0 - v[:, 1]) / f0, 0, 1), np.clip(1 - (v[:, 1] - y1) / f1, 0, 1))[:, None]
        else:
            x, y, r = o["circle"]
            f = max(o.get("feather", r * .4), 1e-3)
            k = np.clip((r - np.linalg.norm(v - [x, y], axis=1)) / f, 0, 1)[:, None]
        k = k * k * (3 - 2 * k)
        target = np.zeros(len(bones))
        for b, val in (o["weights"] if "weights" in o else {o["bone"]: 1}).items():
            if b not in bones:
                raise SystemExit(f"override 用到的骨骼 {b} 不在該圖層的 bones 內")
            target[bones.index(b)] = val
        w = w * (1 - k) + k * target / target.sum()
    return w


def mesh_weights(v, pv, tri, pw):
    """網格上任意點的權重；網格外的點取最近的邊緣（布比腿寬的部分）。"""
    e = np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]])
    a, d = pv[e[:, 0]], pv[e[:, 1]] - pv[e[:, 0]]
    T = pv[tri]
    m = np.linalg.inv(np.stack([T[:, 1] - T[:, 0], T[:, 2] - T[:, 0]], 2))
    out = np.empty((len(v), pw.shape[1]))
    for i, p in enumerate(v):
        uv = np.einsum("nij,nj->ni", m, p - T[:, 0])
        bc = np.c_[1 - uv.sum(1), uv]
        k = bc.min(1).argmax()
        if bc[k].min() >= -1e-6:
            out[i] = bc[k] @ pw[tri[k]]
        else:
            t = np.clip(((p - a) * d).sum(1) / np.maximum((d * d).sum(1), 1e-9), 0, 1)
            k = np.linalg.norm(a + d * t[:, None] - p, axis=1).argmin()
            out[i] = pw[e[k, 0]] * (1 - t[k]) + pw[e[k, 1]] * t[k]
    return out


def trim_mesh(v, tri, w, line, sign=1, only=None):
    """裁掉折線 line [[x, y], ...] 以上的網格（藏在褲管裡、永遠不該露出來的部分）；只動網格，不動原圖。
    sign=-1 改裁以下；only：只裁這些三角形。"""
    line = np.array(line, float)
    f = lambda p: sign * (p[1] - np.interp(p[0], line[:, 0], line[:, 1]))
    v, w, out, made = list(v), list(w), [], {}
    d = [f(p) for p in v]
    for n, t in enumerate(tri.tolist()):
        if only is not None and not only[n]:
            out.append(t)
            continue
        poly = []
        for k in range(3):
            i, j = t[k], t[(k + 1) % 3]
            if d[i] >= 0:
                poly.append(i)
            if d[i] * d[j] < 0:
                e = (min(i, j), max(i, j))
                if e not in made:
                    q = d[e[0]] / (d[e[0]] - d[e[1]])
                    made[e] = len(v)
                    v.append(v[e[0]] * (1 - q) + v[e[1]] * q); w.append(w[e[0]] * (1 - q) + w[e[1]] * q)
                poly.append(made[e])
        out += [[poly[0], poly[k], poly[k + 1]] for k in range(1, len(poly) - 1)]
    out = np.array(out)
    used = np.unique(out)
    re = np.full(len(v), -1); re[used] = np.arange(len(used))
    return np.array(v)[used], re[out], np.array(w)[used]


def cut_mesh(v, tri, seam, apex):
    """沿 seam 折線把網格切開；apex 以下左右各用自己的頂點（褲襠開口），兩條褲管才能分開。
    回傳 頂點、三角形、每個頂點的側別（-1 左、1 右、0 共用）。"""
    v, side, out, made = [tuple(p) for p in v], [0] * len(v), [], {}
    f = lambda p: p[0] - np.interp(p[1], seam[:, 1], seam[:, 0])

    def vert(key, p, s):
        s = s if p[1] > apex else 0
        if s == 0 and isinstance(key, int):
            return key
        if (key, s) not in made:
            made[key, s] = len(v); v.append(tuple(p)); side.append(s)
        return made[key, s]
    for t in tri.tolist():
        d = [f(v[i]) for i in t]
        for s in (-1, 1):
            poly = []
            for k in range(3):
                i, j, a, b = t[k], t[(k + 1) % 3], d[k] * s, d[(k + 1) % 3] * s
                if a >= 0:
                    poly.append(vert(i, v[i], s))
                if a * b < 0:
                    lo, hi = min(i, j), max(i, j)
                    q = f(v[lo]) / (f(v[lo]) - f(v[hi]))
                    poly.append(vert((lo, hi), np.array(v[lo]) + (np.array(v[hi]) - v[lo]) * q, s))
            if len(poly) >= 3 and max(d[k] * s for k in range(3)) > 0:
                out += [[poly[0], poly[k], poly[k + 1]] for k in range(1, len(poly) - 1)]
    out = np.array(out)
    used = np.unique(out)
    re = np.full(len(v), -1); re[used] = np.arange(len(used))
    return np.array(v)[used], re[out], np.array(side)[used]


def copy_weights(w, v, side_of, bones, cfg, done):
    """包著肢體的布（褲管、袖子）：直接照抄底下圖層同一位置的權重，兩層完全同步就不會穿模。
    cfg {"below": y, "seam": [[x, y, 半寬], ...], "apex": 開口頂端 y, "part": 開口往下多長內完全分開, "left"/"right": 圖層}
    seam 是左右兩管的分界線，半寬內平滑混合。"""
    seam = np.array(cfg["seam"], float)
    sx, sw = (np.interp(v[:, 1], seam[:, 1], seam[:, k]) for k in (0, 2))
    k = np.clip((v[:, 0] - sx) / np.maximum(sw, .5) * .5 + .5, 0, 1)
    k = k * k * (3 - 2 * k)
    keep = 1 - np.clip((v[:, 1] - cfg["apex"]) / cfg["part"], 0, 1)      # 開口以下逐漸只跟自己那條腿
    left = np.where(side_of != 0, side_of < 0, v[:, 0] < sx)
    k = np.where(left, k * keep, 1 - (1 - k) * keep)
    got = np.zeros_like(w)
    for side, mix in ((cfg["left"], 1 - k), (cfg["right"], k)):
        *mesh, pb = done[side]
        q = mesh_weights(v, *mesh)
        for j, b in enumerate(pb):
            got[:, bones.index(b)] += q[:, j] * mix
    return np.where((v[:, 1] >= cfg["below"])[:, None], got, w)


def top4(w):
    w = np.where(w < .01, 0, w)
    if w.shape[1] > 4:
        w = np.where(w >= np.sort(w, 1)[:, -4:-3], w, 0)
    idx = np.argsort(-w, 1, kind="stable")[:, :4]
    idx = np.pad(idx, ((0, 0), (0, 4 - idx.shape[1])))
    val = np.take_along_axis(w, idx, 1)
    val[:, min(w.shape[1], 4):] = 0
    val /= val.sum(1, keepdims=True)
    return np.where(val > 0, idx, 0), val


def load_bones(spec, H):
    bs, names = spec["bones"], [b["name"] for b in spec["bones"]]
    if len(set(names)) != len(names):
        raise SystemExit("骨骼名稱重複")
    out = []
    for i, b in enumerate(bs):
        par = b.get("parent")
        if par is not None and par not in names[:i]:
            raise SystemExit(f"骨骼 {b['name']} 的 parent「{par}」不存在或排在它後面")
        hd, tl = (np.array([p[0], H - p[1]], float) for p in (b["head"], b["tail"]))   # 轉 y 向上
        d = tl - hd
        ang = math.degrees(math.atan2(d[1], d[0]))
        pi = names.index(par) if par is not None else -1
        if pi >= 0:
            q, r = out[pi], math.radians(-out[pi]["worldRot"])
            o = hd - [q["worldX"], q["worldY"]]
            lx, ly = o[0] * math.cos(r) - o[1] * math.sin(r), o[0] * math.sin(r) + o[1] * math.cos(r)
            lr = (ang - q["worldRot"] + 180) % 360 - 180
        else:
            (lx, ly), lr = hd, ang
        col = colorsys.hsv_to_rgb((i * .381966) % 1, .75 if i % 2 else .9, .95 if i % 3 else .75)
        out.append(dict(name=b["name"], parent=pi, x=float(lx), y=float(ly), rot=lr, length=float(np.hypot(*d)),
                        worldX=float(hd[0]), worldY=float(hd[1]), worldRot=ang,
                        color=[round(c, 3) for c in col], rom=[float(q) for q in b.get("rom", [-25, 25])]))
    return out, names


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("psb"); ap.add_argument("spec"); ap.add_argument("out")
    a = ap.parse_args()
    spec = json.load(open(a.spec))
    psd, nodes = P.load(a.psb)
    W, H = psd.size
    bones, names = load_bones(spec, H)
    layers = [(n, v) for n, v in P.leaves(nodes) if n.rgba is not None]
    known = {n.name for n, _ in layers}
    ignore = set(spec.get("ignore", []))
    missing = [n.name for n, v in layers if v and n.name not in spec["layers"] and n.name not in ignore]
    extra = (set(spec["layers"]) | ignore) - known
    if missing or extra:
        raise SystemExit(f"rigspec 與 PSB 圖層不一致。未設定：{missing}　PSB 沒有：{sorted(extra)}")

    parts, driven, done = [], {}, {}
    # 要照抄別層權重的圖層最後算；輸出仍照圖層順序
    for n, vis in sorted(layers, key=lambda q: "copy" in spec["layers"].get(q[0].name, {})):
        cfg = spec["layers"].get(n.name)
        if cfg is None:
            continue
        if not vis:
            print(f"  ⚠ [{n.name}] 是隱藏圖層，Unity 預設不匯入，已略過"); continue
        bl = cfg["bones"]
        if set(bl) - set(names):
            raise SystemExit(f"[{n.name}] 不存在的骨骼：{set(bl) - set(names)}")
        w, h = n.size
        rigid = len(bl) == 1
        grid = cfg.get("grid") or float(np.clip(max(w, h) / (6 if rigid else 12), 8, 200))
        v, tri, cover = make_mesh(n.rgba[..., 3], grid)
        side = np.zeros(len(v))
        if "copy" in cfg:
            c = cfg["copy"]
            v, tri, side = cut_mesh(v, tri, np.array(c["seam"], float) - [n.x, n.y, 0], c["apex"] - n.y)
            if "only" in c:                         # 只有一條褲管的圖層：開口以下不留另一側的網格
                tri = tri[~(side[tri] == (-1 if c["only"] == "right" else 1)).any(1)]
                used = np.unique(tri)
                re = np.full(len(v), -1); re[used] = np.arange(len(used))
                v, tri, side = v[used], re[tri], side[used]
        vc = v + [n.x, n.y]                                            # 畫布座標 y 向下
        if rigid:
            wt = np.ones((len(v), 1))
        else:
            sp = {b["name"]: b for b in spec["bones"]}
            segs = [(np.array(sp[b]["head"], float), np.array(sp[b]["tail"], float)) for b in bl]
            wt = heat_weights(vc, tri, segs, cfg.get("stiffness", 1.0), bl, cfg.get("regions", []))
        if "copy" in cfg:
            wt = copy_weights(wt, vc, side, bl, cfg["copy"], done)
        wt = apply_overrides(wt, vc, bl, cfg.get("overrides", []))
        done[n.name] = vc, tri, wt, bl
        if "trim" in cfg:
            vc, tri, wt = trim_mesh(vc, tri, wt, cfg["trim"])
            v = vc - [n.x, n.y]
        if "drop" in cfg:                           # 分界線右側、這個 y 以下讓給獨立圖層（左褲管）
            s = np.array(cfg["copy"]["seam"], float)
            m = vc[tri].mean(1)
            vc, tri, wt = trim_mesh(vc, tri, wt, [[0, cfg["drop"]], [W, cfg["drop"]]], -1, m[:, 0] > np.interp(m[:, 1], s[:, 1], s[:, 0]))
            v = vc - [n.x, n.y]
        idx, val = top4(wt)
        # Unity：y 向上、順時針
        t0 = vc[tri]
        area = np.cross(np.pad(t0[:, 1] - t0[:, 0], ((0, 0), (0, 1))), np.pad(t0[:, 2] - t0[:, 0], ((0, 0), (0, 1))))[:, 2]
        tri = np.where((area < 0)[:, None], tri[:, ::-1], tri)
        front = 0
        if "front" in cfg:                          # 同一圖層內重疊時（兩條褲管交錯），這些骨骼的部分畫在上面
            fw = wt[:, [bl.index(b) for b in cfg["front"]]].sum(1)[tri].mean(1)
            hi = fw > .5
            tri, front = np.concatenate([tri[~hi], tri[hi]]), int(hi.sum())
        e = np.sort(np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]]), 1)
        ue, cnt = np.unique(e, axis=0, return_counts=True)
        vu = np.stack([vc[:, 0], H - vc[:, 1]], 1)
        parts.append(dict(layer=n.name, **({"hidden": True} if n.name in spec.get("hidden", []) else {}), **({"frontTris": front} if front else {}), bones=[names.index(b) for b in bl],
                          verts=vu.round(3).ravel().tolist(), tris=tri.ravel().tolist(), edges=ue[cnt == 1].ravel().tolist(),
                          boneIndex=idx.ravel().tolist(), weights=val.round(5).ravel().tolist()))
        for b in bl:
            driven.setdefault(b, []).append(n)
        note = "" if cover > .999 else f"  ⚠ 網格只涵蓋 {cover:.2%} 的像素（零星雜點或 grid 太大）"
        dead = [b for j, b in enumerate(bl) if not ((idx == j) & (val > .5)).any()]
        note += f"  ⚠ {dead} 對此圖層沒有主導區域" if dead else ""
        print(f"  [{n.name}] {len(v)} 頂點 {len(tri)} 三角形  {'剛性' if rigid else '平滑'} → {', '.join(bl)}{note}")

    rank = {n.name: i for i, (n, _) in enumerate(layers)}
    parts.sort(key=lambda p: rank[p["layer"]])

    # 關節覆蓋檢查：換圖層的關節處，兩邊都要有圖，否則旋轉會露縫
    def alpha_at(n, x, y):
        x, y = int(x) - n.x, int(y) - n.y
        return 0 <= y < n.rgba.shape[0] and 0 <= x < n.rgba.shape[1] and n.rgba[y, x, 3] > .5
    for b in spec["bones"]:
        par = b.get("parent")
        mine, up = driven.get(b["name"], []), driven.get(par, [])
        if not mine or not up or {n.name for n in mine} & {n.name for n in up}:
            continue
        for who, ls in (("子", mine), ("父", up)):
            if not any(alpha_at(n, *b["head"]) for n in ls):
                print(f"  ⚠ 關節 {par}→{b['name']} 的樞紐點沒有{who}骨骼的圖層像素，旋轉時可能露縫（檢查 head 位置或請美術補畫接合處）")
    unused = [n for n in names if n not in driven]
    if unused:
        print("  註：沒有直接影響圖層的骨骼：", ", ".join(unused))
    json.dump(dict(version=1, name=spec["name"], pixelsPerUnit=spec.get("pixelsPerUnit", 0), canvasW=W, canvasH=H,
                   bones=bones, parts=parts), open(a.out, "w"), ensure_ascii=False, separators=(",", ":"))
    print(f"✔ {a.out}  {len(bones)} 骨骼  {len(parts)} 圖層  共 {sum(len(p['verts']) // 2 for p in parts)} 頂點")


if __name__ == "__main__":
    main()
