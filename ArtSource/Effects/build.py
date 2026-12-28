#!/usr/bin/env python3
"""ArtSource/Effects/source 的原圖 → Unity 用的特效貼圖（含 .meta）。

用法（環境同 .claude/skills/character-rig）：
    ~/.cache/rigenv/bin/python ArtSource/Effects/build.py

輸出在 Assets/Effects/Textures/，可重複執行；GUID 由名稱推得，重跑不會斷參考。
筆觸類原圖是黑底灰階：亮度轉成 alpha，顏色由材質決定，所以輸出的 RGB 全白。
"""
import hashlib
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(f"{HERE}/../../Assets/Effects/Textures")
PAD = 4                  # 四周透明像素，避免取樣時邊緣拖影
# 名稱: (原圖, 亮度到達多少算不透明 0–255, 輸出寬度)
STROKES = {"Fx_BossSlash": ("01_boss_slash.png", 204, 1024)}


def guid(name):
    return hashlib.md5(f"tether/Effects/{name}".encode()).hexdigest()


def meta(name, wrap, srgb):
    return f"""fileFormatVersion: 2
guid: {guid(name)}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: {srgb}
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  isReadable: 0
  streamingMipmaps: 0
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: {wrap}
    wrapV: {wrap}
    wrapW: {wrap}
  nPOTScale: 0
  compressionQuality: 50
  spriteMode: 0
  alphaUsage: 1
  alphaIsTransparency: 1
  textureType: 0
  textureShape: 1
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 2
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def save(name, img, wrap=1, srgb=1):
    img.save(f"{OUT}/{name}.png", optimize=True)
    with open(f"{OUT}/{name}.png.meta", "w", newline="\n") as f:
        f.write(meta(name, wrap, srgb))
    print(name, img.size, guid(name))


def stroke(name, src, full, width):
    lum = np.asarray(Image.open(f"{HERE}/source/{src}").convert("RGB")).max(2).astype("f4")
    ys, xs = np.where(lum > 20)
    lum = lum[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
    alpha = np.clip((lum - 6) / (full - 6), 0, 1) * 255
    # 高度取 4 的倍數，才能用 BC 壓縮
    h = round(alpha.shape[0] * width / alpha.shape[1] / 4) * 4
    a = Image.fromarray(alpha.round().astype("u1")).resize((width - PAD * 2, h - PAD * 2), Image.LANCZOS)
    rgba = Image.new("RGBA", (width, h), (255, 255, 255, 0))
    canvas = Image.new("L", (width, h), 0)
    canvas.paste(a, (PAD, PAD))
    rgba.putalpha(canvas)
    save(name, rgba)


def noise(name, size=256):
    """可無縫拼接的雜訊；重新排成均勻分布，溶解速度才會一致。"""
    rng = np.random.default_rng(7)
    k = np.fft.fftfreq(size) * size
    fx, fy = np.meshgrid(k, k)
    f = np.hypot(fx * 1.6, fy * .35)          # 沿筆觸方向拉長成條狀，碎開時像撕裂的筆毛
    spec = np.fft.fft2(rng.standard_normal((size, size))) * np.where(f > 0, 1 / (1 + f ** 2.6), 0) * np.exp(-(f / 14) ** 2)
    n = np.fft.ifft2(spec).real
    rank = n.ravel().argsort().argsort().reshape(n.shape) / (n.size - 1)
    save(name, Image.fromarray((rank * 255).round().astype("u1")), wrap=0, srgb=0)


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    for key, args in STROKES.items():
        stroke(key, *args)
    noise("Fx_Noise")
