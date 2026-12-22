#!/usr/bin/env python3
"""產生自我測試用的 PSD + rigspec：白底、群組、重複名稱、剪裁陰影、半透明、隱藏層、雜點都有。
  make_test_psd.py DIR"""
import json
import sys

from PIL import Image, ImageDraw, ImageFilter
from psd_tools import PSDImage

W, H = 600, 800
out = sys.argv[1]


def art(fn, k=4):
    im = Image.new("RGBA", (W * k, H * k))
    d = ImageDraw.Draw(im)
    fn(lambda *p: [v * k for v in p], d, k)
    return im.resize((W, H), Image.LANCZOS)


def limb(pts, r, col):
    def f(S, d, k):
        for q, extra in ((0, (40, 30, 50)), (4, col)):
            p = [(x * k, y * k) for x, y in pts]
            w = (r - q) * k
            d.line(p, fill=extra, width=2 * w, joint="curve")
            for x, y in p:
                d.ellipse([x - w, y - w, x + w, y + w], fill=extra)
    return art(f)


def blob(box, col, kind="ellipse"):
    def f(S, d, k):
        kw = {"radius": 40 * k} if kind == "rounded_rectangle" else {}
        getattr(d, kind)(S(*box), fill=col, outline=(40, 30, 50), width=4 * k, **kw)
    return art(f)


psd = PSDImage.new("RGB", (W, H))


def add(im, name, parent=psd, **kw):
    b = im.getbbox()
    L = psd.create_pixel_layer(im.crop(b), name=name, top=b[1], left=b[0], **kw)
    if parent is not psd:
        parent.append(L)
    return L


add(Image.new("RGBA", (W, H), (255, 255, 255, 255)), "Background")
arm_b = add(limb([(370, 330), (440, 420), (470, 540)], 26, (90, 110, 190)), "arm")
legs = psd.create_group(name="legs")
add(limb([(335, 520), (345, 630), (340, 740)], 30, (70, 70, 110)), "leg_back", legs)
add(limb([(265, 520), (255, 630), (260, 740)], 30, (85, 85, 130)), "leg_front", legs)
body = add(blob((220, 280, 380, 550), (120, 150, 230), "rounded_rectangle"), "body")
shade = add(blob((180, 420, 420, 600), (90, 100, 160), "rectangle"), "body_shadow")
shade.clipping = True
head = blob((190, 90, 410, 310), (250, 220, 200))
d = ImageDraw.Draw(head)
d.ellipse([250, 190, 270, 220], fill=(40, 30, 50)); d.ellipse([330, 190, 350, 220], fill=(40, 30, 50))
d.point((205, 100), fill=(0, 0, 0, 255))
add(head, "head")
add(blob((180, 70, 420, 190), (80, 60, 120)), "hair")
add(limb([(230, 330), (160, 420), (130, 540)], 26, (120, 150, 230)), "arm")
aura = add(blob((250, 235, 350, 255), (250, 120, 140)), "blush"); aura.opacity = 128
hid = add(blob((10, 10, 60, 60), (255, 0, 0)), "sketch"); hid.visible = False
psd.save(f"{out}/TestChar.psd")

json.dump({
    "name": "TestChar", "pixelsPerUnit": 200,
    "bones": [
        {"name": "hip", "parent": None, "head": [300, 530], "tail": [300, 440]},
        {"name": "chest", "parent": "hip", "head": [300, 440], "tail": [300, 310]},
        {"name": "head", "parent": "chest", "head": [300, 300], "tail": [300, 90]},
        {"name": "arm_F", "parent": "chest", "head": [230, 330], "tail": [160, 420]},
        {"name": "forearm_F", "parent": "arm_F", "head": [160, 420], "tail": [130, 540], "rom": [-60, 20]},
        {"name": "arm_B", "parent": "chest", "head": [370, 330], "tail": [440, 420]},
        {"name": "forearm_B", "parent": "arm_B", "head": [440, 420], "tail": [470, 540], "rom": [-20, 60]},
        {"name": "thigh_F", "parent": "hip", "head": [265, 520], "tail": [255, 630]},
        {"name": "shin_F", "parent": "thigh_F", "head": [255, 630], "tail": [260, 740]},
        {"name": "thigh_B", "parent": "hip", "head": [335, 520], "tail": [345, 630]},
        {"name": "shin_B", "parent": "thigh_B", "head": [345, 630], "tail": [340, 740]},
    ],
    "layers": {
        "arm": {"bones": ["arm_B", "forearm_B"]}, "arm_2": {"bones": ["arm_F", "forearm_F"]},
        "leg_back": {"bones": ["thigh_B", "shin_B"]}, "leg_front": {"bones": ["thigh_F", "shin_F"]},
        "body": {"bones": ["hip", "chest"]}, "head": {"bones": ["head"]}, "hair": {"bones": ["head"]},
        "blush": {"bones": ["head"]},
    },
    "ignore": ["sketch"],
    "idle": {"seconds": 2, "tracks": {
        "chest": {"rot": [2, 0], "y": [3, 0]}, "head": {"rot": [3, 0.15]},
        "arm_F": {"rot": [6, 0.1]}, "forearm_F": {"rot": [8, 0.25]},
        "arm_B": {"rot": [6, 0.6]}, "forearm_B": {"rot": [8, 0.75]}}},
}, open(f"{out}/TestChar.rigspec.json", "w"), ensure_ascii=False, indent=1)
