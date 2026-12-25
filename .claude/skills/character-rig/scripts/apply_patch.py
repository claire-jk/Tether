#!/usr/bin/env python3
"""把補畫圖（純洋紅 #FF00FF 底）墊到指定圖層下方，原圖像素維持在上層。

  apply_patch.py in.psd patch.json out.psb

patch.json：{圖層名: {"image": 檔名, "crop": [x0,y0,x1,y1] 補畫圖對應的畫布範圍,
                     "region": [[x,y]...] 只採用這個多邊形內的補畫}}
"""
import json
import os
import sys

import cv2
import numpy as np
from PIL import Image

import psdlib as P


def key_magenta(rgb):
    """洋紅底 → 預乘 RGBA；角色色偏灰，min(R,B)-G 就是底色混入量。"""
    m = np.minimum(rgb[..., 0], rgb[..., 2]) - rgb[..., 1]
    k = np.clip((m - .06) / .88, 0, 1)[..., None]
    return np.concatenate([np.clip(rgb - k * np.array([1, 0, 1], np.float32), 0, 1), 1 - k], 2)


def main(src, spec, dst):
    psd, nodes = P.load(src)
    W, H = psd.size
    todo = json.load(open(spec, encoding="utf-8"))
    by = {n.name: n for n, _ in P.leaves(nodes)}
    if set(todo) - set(by):
        raise SystemExit(f"找不到圖層：{set(todo) - set(by)}")
    for name, t in todo.items():
        im = np.asarray(Image.open(os.path.join(os.path.dirname(spec), t["image"])).convert("RGB"), np.float32) / 255
        x0, y0, x1, y1 = t["crop"]
        small = cv2.resize(key_magenta(im), (x1 - x0, y1 - y0), interpolation=cv2.INTER_AREA)
        pre = np.zeros((H, W, 4), np.float32)
        pre[y0:y1, x0:x1] = small
        mask = np.zeros((H, W), np.uint8)
        cv2.fillPoly(mask, [np.array(t["region"], np.int32)], 1)
        pre *= mask[..., None]
        pre[pre[..., 3] < 4 / 255] = 0
        n = by[name]
        h, w = n.rgba.shape[:2]
        o = np.zeros((H, W, 4), np.float32)
        o[n.y:n.y + h, n.x:n.x + w] = n.rgba
        oa = o[..., 3:4]
        a = oa + pre[..., 3:4] * (1 - oa)
        rgb = (o[..., :3] * oa + pre[..., :3] * (1 - oa)) / np.maximum(a, 1e-6)
        out = np.where(oa > .999, o, np.concatenate([rgb, a], 2)).astype(np.float32)
        print(f"✔ {name}：補上 {int(((a - oa) > .5).sum())} px")
        n.rgba, n.x, n.y = out, 0, 0
        P.trim(n)
    P.write_psb(dst, nodes, W, H)


main(*sys.argv[1:4])
