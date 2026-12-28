#!/usr/bin/env python3
"""不開 Unity，直接產生「套用綁骨＋產生動畫」的結果檔：.psb.meta、.anim、RigSet.asset 與各自的 .meta。

  unity_export.py <Name>            產生檔案（沿用既有的 GUID；沒有 meta 的檔案才新建）
  unity_export.py <Name> --check    不寫檔，和現有檔案逐項比對（數值容許浮點誤差）

對應 CharacterRigApplier.cs 與 CharacterClipBuilder.cs，兩邊要一起改。
圖集位置照 com.unity.2d.common 的 ImagePacker 計算；就算不同，PSD Importer 匯入時也會自行校正。
匯入設定取自 TEMPLATE 角色的 .psb.meta（由 Unity 產生）。
"""
import argparse
import hashlib
import json
import math
import os
import re
import struct
import zlib

import numpy as np
import yaml
from psd_tools import PSDImage

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "../../../.."))
CHARS = f"{ROOT}/Assets/Characters"
TEMPLATE = "Penelope"
RIGSET_SCRIPT = f"{ROOT}/Assets/Scripts/Visual/CharacterRigSet.cs.meta"
PREFAB_ID = -8653719598885068355          # PSD Importer 以固定名稱 "Prefab" 註冊，每個角色都相同
F = np.float32


def num(v):
    """Unity 的浮點寫法：float32 的最短表示。"""
    v = F(v)
    if v == 0:
        return "0"
    if v == int(v) and abs(v) < 1e7:
        return str(int(v))
    s = np.format_float_positional(v, unique=True, trim="-") if 1e-4 <= abs(v) < 1e7 else np.format_float_scientific(v, unique=True, trim="-", exp_digits=2)
    return s


def vec(**k):
    return "{" + ", ".join(f"{a}: {num(b)}" for a, b in k.items()) + "}"


def text(s):
    if s.isascii():
        return s
    return '"' + "".join(c if ord(c) < 128 else "\\u%04X" % ord(c) for c in s) + '"'


def new_guid(*key):
    return hashlib.md5("/".join(("tether-rig", *key)).encode()).hexdigest()


def meta_guid(path, *key):
    if os.path.exists(path):
        return re.search(r"^guid: (\w+)", open(path).read(), re.M)[1]
    return new_guid(*key)


# ── 圖集排版（ImagePacker.cs / ImagePackNode.cs）──
class Node:
    def __init__(self, x, y, w, h):
        self.r, self.id, self.size, self.kids = (x, y, w, h), -1, None, None

    def split(self, w, h):
        x, y, W, H = self.r
        a, b = self.size
        t = [Node(x + a, y, W - a, H), Node(x, y + b, a, H - b), Node(x, y + b, W, H - b), Node(x + a, y, W - a, b)]
        best, out = -1, None
        for i, n in enumerate(t):
            s = n.fit(w, h)
            if s is not None and best < s[0] ** 2 + s[1] ** 2:
                best, out = s[0] ** 2 + s[1] ** 2, (t[i // 2 * 2], t[i // 2 * 2 + 1])
        return out

    def fit(self, w, h):
        if w > self.r[2] or h > self.r[3]:
            return None
        if self.id == -1:
            return self.r[2] - w, self.r[3] - h
        kids = self.kids or self.split(w, h)
        if kids is None:
            return None
        s = [q for q in (k.fit(w, h) for k in kids) if q is not None]
        return min(reversed(s), key=lambda q: q[0] ** 2 + q[1] ** 2) if s else None

    def insert(self, i, w, h):
        if w > self.r[2] or h > self.r[3]:
            return False
        if self.id == -1:
            self.id, self.size = i, (w, h)
            return True
        self.kids = self.kids or self.split(w, h)
        if self.kids is None:
            return False
        a, b = (k.fit(w, h) for k in self.kids)
        if a is None and b is None:
            return False
        left = b is None or (a is not None and a[0] ** 2 + a[1] ** 2 < b[0] ** 2 + b[1] ** 2)
        return self.kids[0 if left else 1].insert(i, w, h)

    def walk(self):
        yield self
        for k in self.kids or ():
            yield from k.walk()


def pack(sizes, pad=4):
    pot = lambda v: 1 << max(0, v - 1).bit_length()
    w0, h0 = pot(sizes[0][0]), pot(sizes[0][1])
    order = sorted(range(len(sizes)), key=lambda i: (-sizes[i][0] * sizes[i][1], i))
    w, h = w0, h0
    while True:
        root = Node(0, 0, w, h)
        if all(root.insert(i, sizes[i][0] + 2 * pad, sizes[i][1] + 2 * pad) for i in order):
            break
        w, h = (pot(w + 1), h0) if w < h else (w, pot(h + 1))
    pos = {n.id: (n.r[0] + pad, n.r[1] + pad) for n in root.walk() if n.id != -1}
    return [pos[i] for i in range(len(sizes))], (w, h)


# ── .psb.meta ──
def layers_of(psb, canvas_h):
    """由上到下的圖層：名稱、ID、去掉透明邊後的位置與大小（左下原點）。"""
    out = []
    for q in reversed(list(PSDImage.open(psb).descendants())):
        if q.is_group() or not q.is_visible():
            continue
        a = np.asarray(q.topil().convert("RGBA"))[..., 3] > 0
        ys, xs = np.nonzero(a.any(1))[0], np.nonzero(a.any(0))[0]
        w, h = int(xs[-1] - xs[0] + 1), int(ys[-1] - ys[0] + 1)
        out.append(dict(name=q.name, id=q.layer_id, x=int(q.left + xs[0]), y=int(canvas_h - (q.top + ys[0]) - h), w=w, h=h))
    return out


def bone_yaml(b, guid, parent, x, y, rot, pad):
    r = math.radians(rot) / 2
    c = [min(255, int(round(v * 255))) for v in b["color"]] + [255]
    rows = [f"- name: {b['name']}", f"  guid: {guid}", f"  position: {vec(x=x, y=y, z=0)}",
            f"  rotation: {vec(x=0, y=0, z=math.sin(r), w=math.cos(r))}", f"  length: {num(b['length'])}", f"  parentId: {parent}",
            "  color:", "    serializedVersion: 2", f"    rgba: {c[0] | c[1] << 8 | c[2] << 16 | c[3] << 24}"]
    return [pad + q for q in rows]


def hexes(v):
    return b"".join(struct.pack("<i", i) for i in v).hex()


def psb_meta(name, rig, old):
    """old：既有 meta 的內容（沿用 GUID），沒有則 None。"""
    tpl = open(f"{CHARS}/{TEMPLATE}/{TEMPLATE}.psb.meta").read().split("\n")
    at = lambda s: next(i for i, q in enumerate(tpl) if q.startswith(s))
    head = tpl[:at("  layeredSpriteImportData:") + 1]
    mid = tpl[at("  spriteImportData:"):at("  characterData:") + 1]
    tail = tpl[next(i for i in range(at("  characterData:"), len(tpl)) if tpl[i].startswith("    characterGroups")):at("  psdLayers:") + 1]
    end = tpl[at("  mosaicPSDLayers:"):]
    if old:
        o = yaml.load(old, yaml.CSafeLoader)
        guid, imp = o["guid"], o["ScriptedImporter"]
        sid = {q["name"]: str(q["spriteID"]) for q in imp["psdLayers"]}
        bid = {q["name"]: q["guid"] for q in imp["characterData"]["bones"]}
        single = str(imp["singleSpriteImportData"][0]["spriteID"])
    else:
        guid, sid, bid, single = new_guid(name, "psb"), {}, {}, new_guid(name, "single")
    head = [f"guid: {guid}" if q.startswith("guid:") else f"    spritePixelsToUnits: {num(rig['pixelsPerUnit'])}" if q.startswith("    spritePixelsToUnits")
            else f"    spriteID: {single}" if q.startswith("    spriteID") else q for q in head]
    bones = rig["bones"]
    bg = [bid.get(b["name"]) or new_guid(name, "bone", b["name"]) for b in bones]
    layers = layers_of(f"{CHARS}/{name}/{name}.psb", rig["canvasH"])
    pos, size = pack([(q["w"], q["h"]) for q in layers])
    part = {p["layer"]: p for p in rig["parts"]}
    sp, ps, pl = [], [], []
    for k, (q, (mx, my)) in enumerate(zip(layers, pos)):
        s = sid.get(q["name"]) or new_guid(name, "sprite", q["name"])
        p = part.get(q["name"])
        n = text(q["name"])
        sp += [f"  - name: {n}", "    originalName: ", "    pivot: {x: 0.5, y: 0.5}", "    alignment: 0", "    border: {x: 0, y: 0, z: 0, w: 0}", "    customData: ",
               "    rect:", "      serializedVersion: 2", f"      x: {mx}", f"      y: {my}", f"      width: {q['w']}", f"      height: {q['h']}", f"    spriteID: {s}"]
        used = p["bones"] if p else []
        sp.append("    spriteBone:" if used else "    spriteBone: []")
        for i in used:
            b = bones[i]
            j = used.index(b["parent"]) if b["parent"] in used else -1
            sp += bone_yaml(b, bg[i], j, *((b["x"], b["y"], b["rot"]) if j >= 0 else (b["worldX"] - q["x"], b["worldY"] - q["y"], b["worldRot"])), "    ")
        sp.append("    spriteOutline: []")
        if p:
            v = np.array(p["verts"], F).reshape(-1, 2) - F([q["x"], q["y"]])
            w, bi = np.array(p["weights"]).reshape(-1, 4), np.array(p["boneIndex"]).reshape(-1, 4)
            sp.append("    vertices:")
            for a, ww, ii in zip(v, w, bi):
                sp += [f"    - position: {vec(x=a[0], y=a[1])}", "      boneWeight:"] + [f"        weight{m}: {num(ww[m])}" for m in range(4)] + [f"        boneIndex{m}: {ii[m]}" for m in range(4)]
            e = p["edges"]
            sp += ["    spritePhysicsOutline: []", f"    indices: {hexes(p['tris'])}", "    edges:"] + [f"    - {{x: {e[m]}, y: {e[m + 1]}}}" for m in range(0, len(e), 2)]
        else:
            sp += ["    vertices: []", "    spritePhysicsOutline: []", "    indices: ", "    edges: []"]
        sp += ["    tessellationDetail: 0", f"    uvTransform: {{x: {mx}, y: {my}}}",
               f"    spritePosition: {{x: {q['x']}, y: {q['y']}}}"]
        ps += ["    - spritePosition:", f"        x: {q['x']}", f"        y: {q['y']}", f"        width: {q['w']}", f"        height: {q['h']}",
               f"      spriteId: {s}", f"      bones: {hexes(used)}", "      parentGroup: -1", f"      order: {k}"]
        pl += [f"  - name: {n}", f"    spriteName: {n}", "    isGroup: 0", "    parentIndex: -1", f"    spriteID: {s}", f"    layerID: {q['id']}",
               f"    mosaicPosition: {{x: {mx}, y: {my}}}", "    flatten: 0", "    isImported: 1", "    isVisible: 1"]
    cb = ["    bones:"]
    for i, b in enumerate(bones):
        cb += bone_yaml(b, bg[i], b["parent"], b["x"], b["y"], b["rot"], "    ")
    dim = [f"    dimension: {{x: {rig['canvasW']}, y: {rig['canvasH']}}}"]
    return "\n".join(head + sp + mid + cb + ["    parts:"] + ps + dim + tail + pl + end), guid, size


# ── .anim ──
def key_yaml(t, v, s, w, pad="      "):
    f = (lambda q: "{" + ", ".join(f"{a}: {num(b)}" for a, b in zip("xyz", q)) + "}") if isinstance(v, (list, tuple)) else num
    return [pad + "- serializedVersion: 3", f"{pad}  time: {num(t)}", f"{pad}  value: {f(v)}", f"{pad}  inSlope: {f(s)}", f"{pad}  outSlope: {f(s)}",
            f"{pad}  tangentMode: 0", f"{pad}  weightedMode: 0", f"{pad}  inWeight: {f(w)}", f"{pad}  outWeight: {f(w)}"]


CURVE_END = ["      m_PreInfinity: 2", "      m_PostInfinity: 2", "      m_RotationOrder: 4"]


def hermite(keys, t):
    for (t0, a, ma), (t1, b, mb) in zip(keys, keys[1:]):
        if t <= t1:
            h = t1 - t0
            s = (t - t0) / h
            return ((2*s**3 - 3*s**2 + 1) * a + (s**3 - 2*s**2 + s) * h * ma + (3*s**2 - 2*s**3) * b + (s**3 - s**2) * h * mb,
                    (6*s*s - 6*s) / h * a + (3*s*s - 4*s + 1) * ma + (6*s - 6*s*s) / h * b + (3*s*s - 2*s) * mb)
    return keys[-1][1], keys[-1][2]


def merge(axes):
    """三軸各自的關鍵格 → 合併成向量關鍵格；某軸在該時間沒有關鍵格時取內插值，權重記為 1/3。"""
    ts = sorted({F(k[0]) for a in axes for k in a})
    out = []
    for t in ts:
        v, s, w = [], [], []
        for a in axes:
            hit = [k for k in a if F(k[0]) == t]
            q = hit[0][1:] if hit else hermite(a, float(t))
            v.append(q[0]); s.append(q[1]); w.append(0 if hit else 1 / 3)
        out += key_yaml(t, v, s, w)
    return out


def anim(name, clip, rig, rate):
    bones = {b["name"]: b for b in rig["bones"]}
    ppu, dur = rig["pixelsPerUnit"], clip["seconds"]

    def path(b):
        p = bones[b]["parent"]
        return (path(rig["bones"][p]["name"]) + "/" if p >= 0 else "") + b
    flat = lambda v: [[0, v, 0], [dur, v, 0]]
    euler, posi, edit, hint, bind = [], [], [], [], []

    def editor(attr, p, keys, cls=4, flags=16):
        rows = ["  - serializedVersion: 2", "    curve:", "      serializedVersion: 2", "      m_Curve:"]
        for t, v, s in keys:
            rows += key_yaml(t, v, s, 0)
        return rows + CURVE_END + [f"    attribute: {attr}", f"    path: {p}", f"    classID: {cls}", "    script: {fileID: 0}", f"    flags: {flags}"]

    def binding(p, attr):
        return ["    - serializedVersion: 2", f"      path: {zlib.crc32(p.encode())}", f"      attribute: {attr}", "      script: {fileID: 0}", "      typeID: 4",
                f"      customType: {4 if attr == 4 else 0}", "      isPPtrCurve: 0", "      isIntCurve: 0", "      isSerializeReferenceCurve: 0", "      metaData: 0"]
    for tr in clip["tracks"]:
        b, p = bones[tr["bone"]], path(tr["bone"])
        if tr.get("rot"):
            r = b["rot"] % 360
            bind += binding(p, 4)
            ax = [flat(0), flat(0), [[k["t"], r + k["v"], k["s"]] for k in tr["rot"]]]
            euler += ["  - curve:", "      serializedVersion: 2", "      m_Curve:"] + merge(ax) + CURVE_END + [f"    path: {p}"]
            for c, a in zip("xyz", ax):
                edit += editor(f"localEulerAnglesRaw.{c}", p, a)
                hint += ["  - serializedVersion: 2", "    curve:", "      serializedVersion: 2", "      m_Curve: []"] + CURVE_END + \
                        [f"    attribute: m_LocalEulerAngles.{c}", f"    path: {p}", "    classID: 4", "    script: {fileID: 0}", "    flags: 0"]
        if tr.get("x") or tr.get("y"):
            bind += binding(p, 1)
            # 根骨骼以角色 pivot（畫布底部中央）為原點
            rest = {"x": (b["x"] - (rig["canvasW"] / 2 if b["parent"] < 0 else 0)) / ppu, "y": b["y"] / ppu}
            ax = [[[k["t"], rest[c] + k["v"] / ppu, k["s"] / ppu] for k in tr[c]] if tr.get(c) else flat(rest[c]) for c in "xy"] + [flat(0)]
            posi += ["  - curve:", "      serializedVersion: 2", "      m_Curve:"] + merge(ax) + CURVE_END + [f"    path: {p}"]
            for c, a in zip("xyz", ax):
                edit += editor(f"m_LocalPosition.{c}", p, a)
    if clip.get("layers"):
        raise SystemExit("顯示／隱藏圖層的動作（show）尚未支援，請在 Unity 產生")
    sect = lambda n, r: [f"  {n}:"] + r if r else [f"  {n}: []"]
    add = int(bool(clip.get("additive")))
    if add:                                     # Unity 設定疊加基準後會清掉，載入時重建
        bind = []
    rows = ["%YAML 1.1", "%TAG !u! tag:unity3d.com,2011:", "--- !u!74 &7400000", "AnimationClip:", "  m_ObjectHideFlags: 0", "  m_CorrespondingSourceObject: {fileID: 0}",
            "  m_PrefabInstance: {fileID: 0}", "  m_PrefabAsset: {fileID: 0}", f"  m_Name: {name}_{clip['name']}", "  serializedVersion: 8", "  m_Legacy: 0", "  m_Compressed: 0",
            "  m_UseHighQualityCurve: 1", "  m_RotationCurves: []", "  m_CompressedRotationCurves: []", *sect("m_EulerCurves", euler), *sect("m_PositionCurves", posi),
            "  m_ScaleCurves: []", "  m_FloatCurves: []", "  m_PPtrCurves: []", f"  m_SampleRate: {num(rate)}", "  m_WrapMode: 0", "  m_Bounds:", "    m_Center: {x: 0, y: 0, z: 0}",
            "    m_Extent: {x: 0, y: 0, z: 0}", "  m_ClipBindingConstant:", *(["    genericBindings:"] + bind if bind else ["    genericBindings: []"]), "    pptrCurveMapping: []", "  m_AnimationClipSettings:", "    serializedVersion: 2",
            f"    m_AdditiveReferencePoseClip: {{fileID: {7400000 * add}}}", "    m_AdditiveReferencePoseTime: 0", "    m_StartTime: 0", f"    m_StopTime: {num(dur)}",
            "    m_OrientationOffsetY: 0", "    m_Level: 0", "    m_CycleOffset: 0", f"    m_HasAdditiveReferencePose: {add}", f"    m_LoopTime: {int(clip['loop'])}", "    m_LoopBlend: 0",
            "    m_LoopBlendOrientation: 0", "    m_LoopBlendPositionY: 0", "    m_LoopBlendPositionXZ: 0", "    m_KeepOriginalOrientation: 0", "    m_KeepOriginalPositionY: 1",
            "    m_KeepOriginalPositionXZ: 0", "    m_HeightFromFeet: 0", "    m_Mirror: 0", *sect("m_EditorCurves", edit), *sect("m_EulerEditorCurves", hint),
            "  m_HasGenericRootTransform: 0", "  m_HasMotionFloatCurves: 0", "  m_Events: []"]
    return "\n".join(rows) + "\n"


# ── RigSet.asset ──
def rigset(name, a, psb_guid, clip_guid):
    u = a["pixelsPerUnit"]
    script = re.search(r"guid: (\w+)", open(RIGSET_SCRIPT).read())[1]
    rows = ["%YAML 1.1", "%TAG !u! tag:unity3d.com,2011:", "--- !u!114 &11400000", "MonoBehaviour:", "  m_ObjectHideFlags: 0", "  m_CorrespondingSourceObject: {fileID: 0}",
            "  m_PrefabInstance: {fileID: 0}", "  m_PrefabAsset: {fileID: 0}", "  m_GameObject: {fileID: 0}", "  m_Enabled: 1", "  m_EditorHideFlags: 0",
            f"  m_Script: {{fileID: 11500000, guid: {script}, type: 3}}", f"  m_Name: {name}_RigSet", "  m_EditorClassIdentifier: Assembly-CSharp::Tether.Visual.CharacterRigSet",
            f"  prefab: {{fileID: {PREFAB_ID}, guid: {psb_guid}, type: 3}}", f"  displayScale: {num(a['displayScale'])}", f"  rootBone: {a['rootBone']}",
            f"  rootHeight: {num(a['rootHeight'] / u)}", f"  bodyHeight: {num(a['bodyHeight'] / u)}", f"  muzzleBone: {a['muzzleBone']}",
            f"  muzzleOffset: {vec(x=a['muzzleX'] / u, y=a['muzzleY'] / u)}"]
    rows += ["  hiddenLayers:"] + [f"  - {text(q)}" for q in a["hidden"]] if a["hidden"] else ["  hiddenLayers: []"]
    rows += [f"  hurtCenterY: {num(a.get('hurtCenterY', 0) / u)}", f"  hurtSize: {vec(x=a.get('hurtWidth', 0) / u, y=a.get('hurtHeight', 0) / u)}"]
    o = a.get("outline", [])
    rows += ["  hurtOutline:"] + [r for q in o for r in (f"  - bone: {q['bone']}", f"    point: {vec(x=q['x'] / u, y=q['y'] / u)}")] if o else ["  hurtOutline: []"]
    rows.append("  clips:")
    for c in a["clips"]:
        rows += [f"  - name: {c['name']}", f"    clip: {{fileID: 7400000, guid: {clip_guid[c['name']]}, type: 2}}", f"    speed: {num(c['speed'])}"]
    return "\n".join(rows) + "\n"


TAIL = "  userData: \n  assetBundleName: \n  assetBundleVariant: \n"


def side_meta(guid, kind):
    body = {"clip": "NativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 7400000\n", "asset": "NativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 11400000\n",
            "folder": "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n", "text": "TextScriptImporter:\n  externalObjects: {}\n"}[kind]
    return f"fileFormatVersion: 2\nguid: {guid}\n{body}{TAIL}"


NUM = re.compile(r"-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?")


def sort_bindings(s):
    """genericBindings 的順序由 Unity 內部決定、沒有意義，排序後再比。"""
    m = re.search(r"(    genericBindings:\n)(.*?)(    pptrCurveMapping)", s, re.S)
    if not m:
        return s
    return s[:m.start(2)] + "".join(sorted(re.split(r"(?=    - serializedVersion)", m[2]))) + s[m.start(3):]


def compare(new, path):
    """回傳 (結構或文字不同的行, 最大數值差)。"""
    a, b = (sort_bindings(q).rstrip("\n").split("\n") for q in (new, open(path).read().replace("\r\n", "\n")))
    if len(a) != len(b):
        i = next((i for i, (p, q) in enumerate(zip(a, b)) if NUM.sub("#", p) != NUM.sub("#", q)), min(len(a), len(b)))
        return [f"行數 {len(a)}／{len(b)}，第 {i + 1} 行起不同：{a[i:i+1]} vs {b[i:i+1]}"], 0
    bad, worst = [], 0
    for i, (p, q) in enumerate(zip(a, b)):
        if p == q:
            continue
        if re.search(r"guid|spriteI[dD]|indices|bones: ", p) or NUM.sub("#", p) != NUM.sub("#", q):
            bad.append(f"第 {i + 1} 行：{p.strip()[:90]} vs {q.strip()[:90]}")
            continue
        for x, y in zip(NUM.findall(p), NUM.findall(q)):
            x, y = float(x), float(y)
            d = abs(x - y) / max(1, abs(y))
            worst = max(worst, d)
            if d > 2e-4:
                bad.append(f"第 {i + 1} 行：{p.strip()[:90]} vs {q.strip()[:90]}")
    return bad, worst


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("name"); ap.add_argument("--check", action="store_true")
    a = ap.parse_args()
    n = a.name
    base = f"{CHARS}/{n}/{n}"
    rig, an = json.load(open(base + ".rig.json")), json.load(open(base + ".anims.json"))
    out = {}
    mp = base + ".psb.meta"
    out[mp], pg, size = psb_meta(n, rig, open(mp).read() if os.path.exists(mp) else None)
    adir = f"{CHARS}/{n}/Animations"
    cg = {}
    for c in an["clips"]:
        p = f"{adir}/{n}_{c['name']}.anim"
        cg[c["name"]] = meta_guid(p + ".meta", n, "clip", c["name"])
        out[p + ".meta"] = side_meta(cg[c["name"]], "clip")
        if a.check and c.get("layers"):
            continue
        out[p] = anim(n, c, rig, an["frameRate"])
    p = f"{adir}/{n}_RigSet.asset"
    out[p], out[p + ".meta"] = rigset(n, an, pg, cg), side_meta(meta_guid(p + ".meta", n, "rigset"), "asset")
    for p, k in ((f"{CHARS}/{n}.meta", "folder"), (adir + ".meta", "folder"), (base + ".rig.json.meta", "text"), (base + ".anims.json.meta", "text")):
        out[p] = side_meta(meta_guid(p, n, os.path.basename(p)), k)
    if a.check:
        fail, skip = 0, sum(bool(c.get("layers")) for c in an["clips"])
        for p, s in out.items():
            bad, worst = compare(s, p)
            fail += bool(bad)
            if bad:
                print(f"✘ {os.path.relpath(p, CHARS)}：{len(bad)} 處不同\n   " + "\n   ".join(bad[:4]))
        print(f"{n}：{len(out) - fail}/{len(out)} 個檔案相符，圖集 {size[0]}×{size[1]}" + (f"（{skip} 個含顯示／隱藏圖層的動作未比對）" if skip else ""))
        raise SystemExit(fail > 0)
    os.makedirs(adir, exist_ok=True)
    for p, s in out.items():
        with open(p, "w", newline="\n") as f:
            f.write(s)
    print(f"✔ {n}：寫入 {len(out)} 個檔案，圖集 {size[0]}×{size[1]}")


if __name__ == "__main__":
    main()
