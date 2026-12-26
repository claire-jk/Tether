#!/usr/bin/env python3
"""步驟 6：animspec（人工編輯）→ anims.json（Unity 匯入）＋預覽動畫。

  anim.py <Name> [--clip 動作 ...] [--preview OUTDIR]

讀 ArtSource/Characters/<Name>/<Name>.animspec.json，寫 Assets/Characters/<Name>/<Name>.anims.json。
輸出的關鍵格帶斜率（三次 Hermite，與 Unity AnimationCurve 相同），預覽直接讀輸出檔的內容。
"""
import argparse
import json
import math
import multiprocessing as mp
import os
import subprocess

import numpy as np
from PIL import Image, ImageChops, ImageDraw

import preview
from fonts import font

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "../../../.."))
FPS = 30          # AnimationClip 的 frameRate，也是 IK 烘焙的預設取樣率（快動作用 "sample": 60）
CH = ("rot", "x", "y")


def with_slopes(pts, loop, dur):
    """[[秒, 值], ...] → [[秒, 值, 斜率], ...]；局部極值斜率為 0，不會衝過頭。"""
    pts = sorted([float(t), float(v)] for t, v in pts)
    if len(pts) == 1:
        return [[0, pts[0][1], 0], [dur, pts[0][1], 0]]
    n = len(pts)
    out = []
    for i, (t, v) in enumerate(pts):
        if loop or 0 < i < n - 1:
            a, c = pts[(i - 1) % n], pts[(i + 1) % n]
            ta, tc = a[0] - (dur if i == 0 else 0), c[0] + (dur if i == n - 1 else 0)
            l, r = (v - a[1]) / (t - ta), (c[1] - v) / (tc - t)
            m = 0 if l * r <= 0 else 2 * l * r / (l + r)
        else:
            m = 0
        out.append([t, v, m])
    if loop:                                    # 補上 0 與 dur 兩端，首尾值與斜率相同
        wrap = [[t + k * dur, v, m] for k in (-1, 0, 1) for t, v, m in out]
        v0, m0 = hermite(wrap, 0)
        out = [[0, v0, m0]] + [k for k in out if 1e-6 < k[0] < dur - 1e-6] + [[dur, v0, m0]]
    else:                                       # 頭尾沒寫到的時間維持不動
        if out[0][0] > 1e-6:
            out.insert(0, [0, out[0][1], 0])
        if out[-1][0] < dur - 1e-6:
            out.append([dur, out[-1][1], 0])
    return out


def hermite(keys, t):
    """回傳 (值, 斜率)。"""
    if t <= keys[0][0]:
        return keys[0][1], keys[0][2]
    for (t0, a, ma), (t1, b, mb) in zip(keys, keys[1:]):
        if t <= t1:
            h = t1 - t0
            s = (t - t0) / h
            v = (2*s**3 - 3*s**2 + 1) * a + (s**3 - 2*s**2 + s) * h * ma + (3*s**2 - 2*s**3) * b + (s**3 - s**2) * h * mb
            d = (6*s*s - 6*s) / h * a + (3*s*s - 4*s + 1) * ma + (6*s - 6*s*s) / h * b + (3*s*s - 2*s) * mb
            return v, d
    return keys[-1][1], keys[-1][2]


def pose_at(tracks, t):
    return {b: tuple(hermite(tr[c], t)[0] if c in tr else 0 for c in CH) for b, tr in tracks.items()}


def canvas_pose(bones, tracks, t):
    """讀輸出檔的姿勢；位移由父骨骼座標換回畫布方向（preview.fk 的慣例）。"""
    pose = pose_at(tracks, t)
    for b in bones:
        if b["parent"] >= 0 and b["name"] in pose:
            r, x, y = pose[b["name"]]
            w = math.radians(bones[b["parent"]]["worldRot"])
            pose[b["name"]] = (r, x * math.cos(w) - y * math.sin(w), x * math.sin(w) + y * math.cos(w))
    return pose


def ang(v):
    return math.degrees(math.atan2(v[1], v[0]))


def wrap180(a):
    return (a + 180) % 360 - 180


def solve_leg(bones, idx, rest, pose, foot, off):
    """兩段 IK：讓 foot 骨骼的根部停在（靜止位置＋位移），並保持世界角度；膝蓋一律往前彎。"""
    f = idx[foot]; s = bones[f]["parent"]; th = bones[s]["parent"]
    goal = rest[f][:2, 2] + [off[1], off[2]]
    M = preview.fk(bones, pose)
    hip = M[th][:2, 2]
    a = math.hypot(bones[s]["x"], bones[s]["y"])
    b = math.hypot(bones[f]["x"], bones[f]["y"])
    d = goal - hip
    dist = math.hypot(*d)
    reach = dist > a + b
    dist = min(dist, a + b - 1e-6)
    A = math.degrees(math.acos((a*a + dist*dist - b*b) / (2*a*dist)))
    B = math.degrees(math.acos((b*b + dist*dist - a*a) / (2*b*dist)))
    base = ang(d)
    # 骨骼軸向與「關節到下一關節」的夾角
    wa, wb = base + A - ang((bones[s]["x"], bones[s]["y"])), base - B - ang((bones[f]["x"], bones[f]["y"]))
    parent = ang(M[bones[th]["parent"]][:2, 0])
    r_th = wrap180(wa - parent - bones[th]["rot"])
    r_s = wrap180(wb - wa - bones[s]["rot"])
    r_f = wrap180(ang(rest[f][:2, 0]) + off[0] - wb - bones[f]["rot"])
    for i, r in ((th, r_th), (s, r_s), (f, r_f)):
        _, x, y = pose.get(bones[i]["name"], (0, 0, 0))
        pose[bones[i]["name"]] = (r, x, y)
    return reach


def gait_target(g, V, p):
    """步態腳掌目標：支撐期支點鎖在地面上、隨地面等速移動；擺動期走弧線。回傳 (rot, x, y)，相對腳踝靜止位置。
    g：phase 著地相位、stance 支撐期比例、start 著地時（以腳掌踩平計）的 x、x 左右腳對齊用的位移、
    pivot 前腳掌支點（相對腳踝）、roll 支撐期腳掌角度 [[相位, 度]]、swing 擺動期 [[相位, x, y, 度]]。"""
    p, c = (p - g.get("phase", 0)) % 1, g["stance"]
    px, py = g["pivot"]

    def planted(q, r):
        a = math.radians(r)
        return (r, g["start"] + V * q + px - (px * math.cos(a) - py * math.sin(a)), py - (px * math.sin(a) + py * math.cos(a)))
    if p <= c:
        roll = with_slopes(g["roll"], False, 1)
        r, x, y = planted(p, hermite(roll, p)[0])
    else:
        a, b = planted(c, g["roll"][-1][1]), planted(0, g["roll"][0][1])
        pts = [[c, a[1], a[2], a[0]], *g["swing"], [1, b[1], b[2], b[0]]]
        ends = {1: (.4 * V, .1 * V)}            # 離地後水平速度漸緩；著地前幾乎不往回收
        out = []
        for i in (3, 1, 2):
            k = with_slopes([[q[0], q[i]] for q in pts], False, 1)
            lo, hi = ends.get(i, ((k[1][1] - k[0][1]) / (k[1][0] - k[0][0]), (k[-1][1] - k[-2][1]) / (k[-1][0] - k[-2][0])))
            k[0][2], k[-1][2] = lo, hi
            out.append(hermite(k, p)[0])
        r, x, y = out
    return r, x + g.get("x", 0), y


def solve_follow(bones, idx, rest, pose, hand, cfg, t):
    """讓 hand（例如左手）握住 cfg["bone"]（例如鐮刀）上的同一點；slide 可沿握柄滑動（px），weight 0 = 放開。"""
    w = hermite(cfg["weight"], t)[0] if "weight" in cfg else 1
    if w <= 0:
        return
    h = idx[hand]; f = bones[h]["parent"]; u = bones[f]["parent"]; k = idx[cfg["bone"]]
    M = preview.fk(bones, pose)
    D = M[k] @ np.linalg.inv(rest[k])
    p = rest[h][:2, 2].copy()
    if "slide" in cfg:
        p += rest[k][:2, 0] * hermite(cfg["slide"], t)[0]
    goal = (D @ [*p, 1])[:2] - M[u][:2, 2]
    a, b = math.hypot(bones[f]["x"], bones[f]["y"]), math.hypot(bones[h]["x"], bones[h]["y"])
    lim = a + b - 3
    if math.hypot(*goal) > lim:                 # 搆不到就沿握柄滑到最近的可及處
        axis = D[:2, :2] @ rest[k][:2, 0]
        m = goal @ axis
        q = m * m - goal @ goal + lim * lim
        goal = goal + axis * (-m if q < 0 else -m + math.copysign(math.sqrt(q), m))
    dist = min(max(math.hypot(*goal), abs(a - b) + 1), a + b - 1e-6)
    A = math.degrees(math.acos((a*a + dist*dist - b*b) / (2*a*dist)))
    B = math.degrees(math.acos((b*b + dist*dist - a*a) / (2*b*dist)))
    base = ang(goal)
    wa, wb = base - A - ang((bones[f]["x"], bones[f]["y"])), base + B - ang((bones[h]["x"], bones[h]["y"]))
    parent = ang(M[bones[u]["parent"]][:2, 0])
    new = (wrap180(wa - parent - bones[u]["rot"]), wrap180(wb - wa - bones[f]["rot"]),
           wrap180(ang(rest[h][:2, 0]) + ang(D[:2, 0]) - wb - bones[h]["rot"]))
    for i, v in zip((u, f, h), new):
        o, x, y = pose.get(bones[i]["name"], (0, 0, 0))
        pose[bones[i]["name"]] = (o + wrap180(v - o) * w, x, y)


def springs(bones, tracks, cfg, dur, loop, vel, n):
    """頭髮、裙襬等的慣性：每根骨骼是阻尼擺，受父骨骼轉動、支點加速度與空氣阻力帶動。
    cfg {骨骼: [頻率 Hz, 阻尼比, 風阻, 慣性, 最大角度]}；vel(t) = 角色的世界速度 px/秒（原地動畫沒有這項資訊）。"""
    order = [(i, b, cfg[b["name"]]) for i, b in enumerate(bones) if b["name"] in cfg]
    par = [b["parent"] for b in bones]
    off = [complex(b["x"], b["y"]) for b in bones]
    rest = [math.radians(b["rot"]) for b in bones]
    wr = [math.radians(bones[p]["worldRot"]) if p >= 0 else 0 for p in par]
    sub = max(1, math.ceil(240 * dur / n))
    dt = dur / n / sub
    base = {b: v for b, v in tracks.items() if b not in cfg}
    N = n * sub
    pose = [pose_at(base, i * dt) for i in range(N + 1)]
    names = [b["name"] for b in bones]
    th = {i: 0.0 for i, *_ in order}
    st = {}
    out = {b["name"]: [] for _, b, _ in order}
    lead = N * 4 if loop else round(1.2 / dt)
    for step in range(-lead, N + 1):
        k = step % N if loop else max(step, 0)
        if loop and step == N:
            k = 0
        p = pose[k]
        A, P = [0.0] * len(bones), [0j] * len(bones)
        v0 = complex(*vel(k * dt))
        for i, nm in enumerate(names):
            q = par[i]
            rot, x, y = p.get(nm, (0, 0, 0))
            d = complex(x, y)
            if q >= 0:
                d *= complex(math.cos(-wr[i]), math.sin(-wr[i]))
                P[i] = P[q] + (off[i] + d) * complex(math.cos(A[q]), math.sin(A[q]))
                phi = A[q]
            else:
                P[i], phi = off[i] + d, 0.0
            if i in th:
                hz, zeta, drag, gain, lim = cfg[nm]
                eq = phi + rest[i]
                if i not in st:
                    st[i] = [eq, 0.0, P[i], 0j, eq]
                psi, om, p0, u0, eq0 = st[i]
                u = (P[i] - p0) / dt
                acc = (u - u0) / dt if step > -lead + 1 else 0j
                L = max(60.0, bones[i]["length"])
                w = 2 * math.pi * hz
                dr = complex(math.cos(psi), math.sin(psi))
                F = -acc * gain - (u * gain + v0) * drag
                tq = (dr.real * F.imag - dr.imag * F.real) / L
                om += (-w * w * (psi - eq) - 2 * zeta * w * (om - .5 * (eq - eq0) / dt) + tq) * dt
                psi += om * dt
                m = math.radians(lim)
                if abs(psi - eq) > m:
                    psi = eq + math.copysign(m, psi - eq); om *= .5
                st[i] = [psi, om, P[i], u, eq]
                th[i] = psi - eq
                A[i] = psi
            else:
                A[i] = phi + rest[i] + math.radians(rot)
        if step >= 0 and step % sub == 0:
            for i, b, _ in order:
                out[b["name"]].append(math.degrees(th[i]))
    return out


def trouser_pose(bones, idx, rest, pose, cfg, sway):
    """褲管：每段布的骨骼黏在對應的腿骨上，一起轉、一起移動，腿才不會穿出來。
    cfg {布骨骼: {"leg": 腿骨, "bend": 0–1}}；bend = 跟隨這一節關節彎曲的比例（小腿彎 60°、bend .8 → 布彎 48°）。"""
    p = dict(pose)
    M = preview.fk(bones, p)
    for b, c in cfg.items():
        i, l = idx[b], idx[c["leg"]]
        up = bones[l]["parent"]
        turn = lambda k: ang(M[k][:2, 0]) - ang(rest[k][:2, 0])
        a = turn(up) + wrap180(turn(l) - turn(up)) * c.get("bend", 1)
        r = math.radians(a)
        d = rest[i][:2, 2] - rest[l][:2, 2]
        pos = M[l][:2, 2] + [d[0] * math.cos(r) - d[1] * math.sin(r), d[0] * math.sin(r) + d[1] * math.cos(r)]
        q = bones[i]["parent"]
        off = M[q][:2, :2].T @ (pos - M[q][:2, 2]) - [bones[i]["x"], bones[i]["y"]]     # 父骨骼座標
        w = math.radians(bones[q]["worldRot"])
        p[b] = (wrap180(a + ang(rest[i][:2, 0]) - ang(M[q][:2, 0]) - bones[i]["rot"]) + sway.get(b, 0),
                off[0] * math.cos(w) - off[1] * math.sin(w), off[0] * math.sin(w) + off[1] * math.cos(w))
        M = preview.fk(bones, p)
    return {b: p[b] for b in cfg}


def bake(rig, name, clip, spring=None, moved=(), trousers=None):
    bones = rig["bones"]
    idx = {b["name"]: i for i, b in enumerate(bones)}
    dur, loop = clip["seconds"], clip.get("loop", False)
    unknown = (set(clip["tracks"]) | set(clip.get("ik", {})) | set(clip.get("follow", {}))) - set(idx)
    if unknown:
        raise SystemExit(f"{name} 用到不存在的骨骼：{unknown}")
    conv = lambda src: {b: {c: with_slopes([[t * dur, v] for t, v in tr[c]], loop, dur) for c in tr} for b, tr in src.items()}
    gaits = {b: v["gait"] for b, v in clip.get("ik", {}).items() if "gait" in v}
    tracks, ik = conv(clip["tracks"]), conv({b: v for b, v in clip.get("ik", {}).items() if b not in gaits})
    V = -clip.get("speed", 0) * rig["pixelsPerUnit"] * dur
    follow = {h: {k: with_slopes([[t * dur, v] for t, v in q], loop, dur) if isinstance(q, list) else q for k, q in c.items()} for h, c in clip.get("follow", {}).items()}
    if ik or gaits or follow:
        rest = preview.fk(bones, {})
        n = max(2, round(dur * clip.get("sample", FPS)))
        dt, legs, over = dur / n, {}, set()
        for i in range(n + 1):
            pose = pose_at(tracks, i * dt)
            for foot, off in {**pose_at(ik, i * dt), **{b: gait_target(g, V, i / n) for b, g in gaits.items()}}.items():
                if solve_leg(bones, idx, rest, pose, foot, off):
                    over.add(foot)
                j = idx[foot]
                for _ in range(3):
                    legs.setdefault(bones[j]["name"], []).append(pose[bones[j]["name"]][0])
                    j = bones[j]["parent"]
            for hand, c in follow.items():
                solve_follow(bones, idx, rest, pose, hand, c, i * dt)
                j = idx[hand]
                for _ in range(3):
                    legs.setdefault(bones[j]["name"], []).append(pose.get(bones[j]["name"], (0, 0, 0))[0])
                    j = bones[j]["parent"]
        if over:
            print(f"⚠ {name}：腿不夠長，{over} 會離開目標位置（把 hip 降低）")
        for b, v in legs.items():
            s = [((v[(i + 1) % n] - v[i - 1 if i else n - 1]) if loop else (v[min(i + 1, n)] - v[max(i - 1, 0)])) / (2 * dt) for i in range(n + 1)]
            tracks.setdefault(b, {})["rot"] = [[i * dt, v[i], s[i]] for i in range(n + 1)]
    auto = {b: c for b, c in (spring or {}).items() if b not in clip["tracks"]}
    if auto and not clip.get("partial"):
        n = max(2, round(dur * FPS))
        dt = dur / n
        u = rig["pixelsPerUnit"]
        vk = {c: with_slopes([[t * dur, v] for t, v in q], loop, dur) for c, q in clip.get("vel", {"x": [[0, clip.get("speed", 0)]]}).items()}
        vel = lambda t: tuple(hermite(vk[c], t)[0] * u if c in vk else 0 for c in "xy")
        for b, v in springs(bones, tracks, auto, dur, loop, vel, n).items():
            if loop:                        # 殘餘的首尾差攤平
                e = v[-1] - v[0]
                v = [q - e * i / n for i, q in enumerate(v)]
            s = [((v[(i + 1) % n] - v[i - 1 if i else n - 1]) if loop else (v[min(i + 1, n)] - v[max(i - 1, 0)])) / (2 * dt) for i in range(n + 1)]
            tracks[b] = {"rot": [[i * dt, v[i], s[i]] for i in range(n + 1)]}
    if trousers and not clip.get("partial"):
        rest = preview.fk(bones, {})
        n = max(2, round(dur * max(FPS, clip.get("sample", FPS))))
        dt = dur / n
        sway = {b: tracks.pop(b)["rot"] for b in trousers if b in tracks}
        got = {b: {c: [] for c in CH} for b in trousers}
        for i in range(n + 1):
            sw = {b: hermite(k, i * dt)[0] * trousers[b].get("sway", 0) for b, k in sway.items()}
            for b, v in trouser_pose(bones, idx, rest, pose_at(tracks, i * dt), trousers, sw).items():
                for c, q in zip(CH, v):
                    got[b][c].append(q)
        for b, tr in got.items():
            tracks[b] = {}
            for c, v in tr.items():
                s = [((v[(i + 1) % n] - v[i - 1 if i else n - 1]) if loop else (v[min(i + 1, n)] - v[max(i - 1, 0)])) / (2 * dt) for i in range(n + 1)]
                tracks[b][c] = [[i * dt, v[i], s[i]] for i in range(n + 1)]
    if not clip.get("partial"):             # 全身動作每根骨骼都要有曲線，切換動作時才不會殘留上一個姿勢
        flat = [[0, 0, 0], [dur, 0, 0]]
        for b in bones:
            tr = tracks.setdefault(b["name"], {})
            tr.setdefault("rot", flat)
            if b["name"] in moved and "x" not in tr and "y" not in tr:
                tr["x"], tr["y"] = flat, flat
    for b, tr in tracks.items():                # 位移以畫布方向撰寫，輸出換成父骨骼座標
        p = bones[idx[b]]["parent"]
        if p >= 0 and ("x" in tr or "y" in tr):
            at = {c: tr.get(c, [[0, 0, 0], [dur, 0, 0]]) for c in "xy"}
            ts = sorted({k[0] for c in "xy" for k in at[c]})
            q = [[hermite(at[c], t) for c in "xy"] for t in ts]
            c_, s_ = math.cos(math.radians(bones[p]["worldRot"])), math.sin(math.radians(bones[p]["worldRot"]))
            tr["x"] = [[t, *(c_ * u + s_ * v for u, v in zip(x, y))] for t, (x, y) in zip(ts, q)]
            tr["y"] = [[t, *(-s_ * u + c_ * v for u, v in zip(x, y))] for t, (x, y) in zip(ts, q)]
    layers = [dict(layer=q, keys=[dict(t=round(t * dur, 4), v=v) for t, v in k]) for q, k in clip.get("show", {}).items()]
    return dict(name=name, seconds=dur, loop=loop, speed=abs(clip.get("speed", 0)), additive=clip.get("additive", False), layers=layers, tracks=[
        dict(bone=b, **{c: [dict(zip("tvs", (round(q, 4) for q in k))) for k in tr[c]] for c in CH if c in tr}) for b, tr in tracks.items()])


def unpack(baked):
    return {tr["bone"]: {c: [[k["t"], k["v"], k["s"]] for k in tr[c]] for c in CH if c in tr} for tr in baked["tracks"]}


def bake_all(rig, spec):
    clips = spec["clips"]
    moved = {b for c in clips.values() for b, tr in c["tracks"].items() if "x" in tr or "y" in tr}
    hidden = {q for c in clips.values() for q in c.get("show", {})}      # 平常要關掉的圖層：每個全身動作都明確關閉
    out = []
    for n, c in clips.items():
        if hidden and not c.get("partial"):
            c = {**c, "show": {**{q: [[0, 0]] for q in hidden}, **c.get("show", {})}}
        out.append(bake(rig, n, c, spec.get("springs"), moved, spec.get("trousers")))
    return out


def shown(clip, t):
    """這個時間點要顯示的隱藏圖層（給 preview.Rig.draw）。"""
    on = {}
    for q in clip.get("layers", []):
        v = [k["v"] for k in q["keys"] if k["t"] <= t + 1e-6]
        if v and v[-1]:
            on[q["layer"]] = (0, 0, 0)
    return on


def _draw(pose):
    return preview._RIG.draw(pose)


def layout(pair, title, box, ground=None):
    if ground:                                  # 會捲動的地面：腳著地時應該跟著刻度走
        y, shift, gap = ground
        pair = [q.copy() for q in pair]
        for q in pair:
            d = ImageDraw.Draw(q)
            d.line([0, y, q.width, y], fill=(150, 152, 165), width=2)
            for k in range(-1, int(q.width / gap) + 2):
                x = k * gap - shift % gap
                d.line([x, y, x - 8, y + 12], fill=(150, 152, 165), width=2)
    L, R = (q.crop(box) for q in pair)
    im = Image.new("RGB", (L.width * 2 + 8, L.height + 34), (30, 31, 36))
    im.paste(L, (0, 34)); im.paste(R, (L.width + 8, 34))
    d = ImageDraw.Draw(im)
    d.text((10, 6), title, font=font(17), fill="white")
    d.text((L.width + 18, 6), "骨骼＋權重", font=font(17), fill="white")
    return im


def render(name, rig, clips, out, height, fps0, spec):
    os.makedirs(out, exist_ok=True)
    with mp.Pool(initializer=preview._init, initargs=(f"{ROOT}/Assets/Characters/{name}/{name}.psb", rig, height)) as pool:
        for c in clips:
            tr, dur = unpack(c), c["seconds"]
            n = max(1, round(dur * fps0))
            fps = n / dur                       # 循環剛好是整數格
            sl = 4 if dur < 1 else 2
            if c["loop"]:
                jobs = [(i / fps, "原速") for i in range(n)]
                slow = [(i / fps / sl, f"慢速 1/{sl}") for i in range(sl * n)]
            else:
                jobs = [(min(i / fps, dur), "原速") for i in range(n + 1 + fps0 // 2)]
                slow = [(min(i / fps / 4, dur), "慢速 1/4") for i in range(4 * n + 1 + fps0 // 2)]
            stills = [(dur * i / 8, f"{i}/8") for i in range(8 if c["loop"] else 9)]
            ts = sorted({round(t, 5) for t, _ in jobs + slow + stills})
            done = dict(zip(ts, pool.map(_draw, [{**canvas_pose(rig["bones"], tr, t), **shown(c, t)} for t in ts], chunksize=2)))
            # 裁到所有影格的聯集範圍
            bg = Image.new("RGB", done[0][0].size, done[0][0].getpixel((0, 0)))
            bx = np.array([ImageChops.difference(p[0], bg).getbbox() for p in done.values()])
            box = (max(0, bx[:, 0].min() - 24), max(0, bx[:, 1].min() - 24), min(bg.width, bx[:, 2].max() + 24), min(bg.height, bx[:, 3].max() + 24))
            box = (int(box[0]), int(box[1]), int(box[0] + (box[2] - box[0]) // 2 * 2), int(box[1] + (box[3] - box[1]) // 2 * 2))
            speed, sc = spec["clips"][c["name"]].get("speed"), height / rig["canvasH"]
            travel = (speed or 0) * rig["pixelsPerUnit"] * dur * sc
            gy = (spec.get("ground", 0) + .12 * max(rig["canvasW"], rig["canvasH"])) * sc
            show = lambda q: layout(done[round(q[0], 5)], f"{name}　{c['name']}　{q[1]}", box,
                                    (gy, travel * q[0] / dur, abs(travel) / max(1, round(abs(travel) / 60))) if speed else None)
            frames = [show(q) for q in jobs] * (max(2, math.ceil(4 / dur)) if c["loop"] else 3) + [show(q) for q in slow]
            base = f"{out}/{name}_{c['name']}"
            w, h = frames[0].size
            ff = subprocess.Popen(["ffmpeg", "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{w}x{h}", "-r", str(fps), "-i", "-",
                                   "-pix_fmt", "yuv420p", "-crf", "18", "-movflags", "+faststart", f"{base}.mp4"], stdin=subprocess.PIPE)
            for q in frames:
                ff.stdin.write(q.tobytes())
            ff.stdin.close()
            if ff.wait():
                raise SystemExit("ffmpeg 失敗")
            # GIF 只放左側純角色的原速一輪（自動重播），檔案小、方便直接看
            subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-t", str(len(jobs) / fps), "-i", f"{base}.mp4", "-filter_complex",
                            f"crop={box[2] - box[0]}:{h}:0:0,split[a][b];[a]palettegen=max_colors=200[p];[b][p]paletteuse=dither=none:diff_mode=rectangle", f"{base}.gif"], check=True)
            sheet = Image.new("RGB", (w * 3, h * 3))
            for i, q in enumerate(stills):
                sheet.paste(show(q), (i % 3 * w, i // 3 * h))
            sheet.save(f"{base}_poses.png")
            print(f"✔ {base}.gif / .mp4 / _poses.png")


def rig_info(rig, spec):
    """給遊戲端掛角色用：根骨骼離地高度、槍口位置（該骨骼的座標，像素）、平常隱藏的圖層。"""
    b = rig["bones"]
    o = dict(pixelsPerUnit=rig["pixelsPerUnit"], rootBone=b[0]["name"], rootHeight=round(b[0]["y"] - (rig["canvasH"] - spec["ground"]), 1),
             hidden=sorted({q for c in spec["clips"].values() for q in c.get("show", {})}), muzzleBone="", muzzleX=0, muzzleY=0)
    if "muzzle" in spec:
        bone, x, y = spec["muzzle"]
        i = [q["name"] for q in b].index(bone)
        p = np.linalg.inv(preview.fk(b, {})[i]) @ [x, rig["canvasH"] - y, 1]
        o.update(muzzleBone=bone, muzzleX=round(p[0], 1), muzzleY=round(p[1], 1))
    return o


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("name"); ap.add_argument("--clip", nargs="*"); ap.add_argument("--preview")
    ap.add_argument("--height", type=int, default=720); ap.add_argument("--fps", type=int, default=25)
    a = ap.parse_args()
    base = f"{ROOT}/Assets/Characters/{a.name}/{a.name}"
    rig = json.load(open(base + ".rig.json"))
    spec = json.load(open(f"{ROOT}/ArtSource/Characters/{a.name}/{a.name}.animspec.json"))
    clips = bake_all(rig, spec)
    with open(base + ".anims.json", "w") as f:
        f.write('{"version":1,"name":%s,"frameRate":%d,%s,"clips":[\n' % (json.dumps(a.name), FPS, json.dumps(rig_info(rig, spec), ensure_ascii=False)[1:-1]))
        f.write(",\n".join(json.dumps(c, ensure_ascii=False, separators=(",", ":")) for c in clips) + "\n]}\n")
    print(f"✔ {base}.anims.json（{len(clips)} 個動作）")
    if a.preview:
        render(a.name, rig, [c for c in clips if not a.clip or c["name"] in a.clip], a.preview, a.height, a.fps, spec)


if __name__ == "__main__":
    main()
