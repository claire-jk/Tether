#!/usr/bin/env python3
"""BossArena.psd（原檔名：場地完稿.psd）→ Unity 用的分層 PNG（含 .meta）與 BossArena.prefab。

用法（環境同 .claude/skills/character-rig）：
    ~/.cache/rigenv/bin/python ArtSource/Environments/BossArena/build.py ArtSource/Environments/BossArena/BossArena.psd

輸出在 Assets/Environments/BossArena/，可重複執行；GUID 與 fileID 由名稱推得，重跑不會斷參考。
重跑會覆蓋 prefab：位置、排序要改請改這裡的 PLACE，不要直接改 prefab。

PSD 是 Procreate 匯出的 CMYK，不能直接進 Unity：
  * 圖層用內嵌 ICC 轉 sRGB。
  * 半透明像素被混進白色（直接用會有白邊、燈光變灰），先在 CMYK 還原再轉色。
  * PSD 內附的合成圖是「1 - RGB」存成 CMY（K = 0），反相回來就是畫師看到的顏色，用來驗證。
"""
import hashlib, io, os, sys
import numpy as np
from PIL import Image, ImageCms
from psd_tools import PSDImage
from psd_tools.constants import Resource
from scipy.ndimage import gaussian_filter

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "../../.."))
OUT = f"{ROOT}/Assets/Environments/BossArena"
W, H = 3840, 2160
PPU = W / 17.8           # 畫面寬 = 場地寬 17.8（B1.1）
FEET_Y = 1923            # 畫布上角色腳底（世界 y = 0）的位置：地板亮面的中線
CAMERA_Y = 3.9           # 場景 CameraShakeAndTilt.fixedCameraPosition.y；畫面下緣 = -1.1 ＝ 畫布下緣
EXT_TOP = 1040           # 長按 W 上看 3.5 + 震動 + 招架傾斜會看到畫布以外，往上補的像素
EXT_BOTTOM = 280
OVERLAP = 8              # 延伸圖墊在主圖下方的重疊，避免接縫露底
RAIL_TOP, RAIL_BOTTOM = 656, 674     # 二樓欄杆橫桿的上下緣（畫布 y）
DECK_Y, DECK_BOTTOM = 766, 838       # 二樓樓板的上下緣；老卡爾站的高度 = BossBerserkTimeline.upperFloorY
LIT = "a97c105638bdf8b4a8650670310a4cd3"   # URP Sprite-Lit-Default


def load(path):
    psd = PSDImage.open(path)
    assert psd.size == (W, H) and psd.color_mode.name == "CMYK", (psd.size, psd.color_mode)
    prof = ImageCms.ImageCmsProfile(io.BytesIO(psd.image_resources.get_data(Resource.ICC_PROFILE)))
    to_rgb = ImageCms.buildTransform(prof, ImageCms.createProfile("sRGB"), "CMYK", "RGB", renderingIntent=1)
    layers = {}
    for l in psd:
        px = (l.numpy() * 255).round().astype("f4")          # 255 = 無墨
        a = px[..., 4:] / 255
        cmyk = np.clip(255 - (255 - px[..., :4]) / np.maximum(a, 1 / 255), 0, 255)
        img = Image.fromarray((255 - cmyk).round().astype("u1"), "CMYK")
        rgba = np.dstack([np.asarray(ImageCms.applyTransform(img, to_rgb)), px[..., 4].astype("u1")])
        # 兩個圖層都叫「背景」：底下那張是純白底，由上面那張取代
        layers[l.name] = rgba
    raw = psd.numpy()[..., :4]
    return layers, raw[..., :3] * raw[..., 3:] * 255


def over(base, top):
    a = top[..., 3:] / 255
    return base * (1 - a) + top[..., :3] * a


def lit_overlay(light, base):
    """專案是 Linear 色彩空間，半透明燈光直接疊會把底下的鐵皮紋路洗掉，和原稿不同。
    所以輸出「打光後的畫面」，只在有光的範圍不透明；要閃爍或熄燈就調 SpriteRenderer 的 alpha。"""
    a = light[..., 3].astype("f4") / 255
    # 低 alpha 處還原的顏色雜訊大，用 alpha 加權平滑
    w = gaussian_filter(a ** 2, 8)
    color = np.dstack([gaussian_filter(light[..., c] * a ** 2, 8) / np.maximum(w, 1e-7) for c in range(3)])
    lit = base * (1 - a[..., None]) + color * a[..., None]
    mask = np.clip(gaussian_filter(a, 6) / .03, 0, 1)
    return np.dstack([lit, mask * 255]).clip(0, 255).round().astype("u1")


def railing(mid, base, *front):
    """二樓的欄杆與樓板前緣，疊在老卡爾前面，讓他看起來站在欄杆後面的樓板上（BossRigVisual.upperFloorSortingOrder）。
    顏色取自打光後的畫面，所以平常疊在原圖上看不出來；柱子在他後面，掛鉤與燈本來就在更前面，都要挖掉。"""
    a = np.zeros((H, W), "f4")
    a[RAIL_TOP - 14:DECK_BOTTOM] = mid[RAIL_TOP - 14:DECK_BOTTOM, :, 3]
    pillars = (mid[300:500, :, 3] > 8).any(0)
    pillars = np.convolve(pillars, np.ones(9), "same") > 0
    a[:RAIL_TOP + 2, pillars] = 0
    a[RAIL_BOTTOM - 2:DECK_Y + 2, pillars] = 0
    for f in front:
        a *= 1 - f[..., 3] / 255
    return np.dstack([base, a]).clip(0, 255).round().astype("u1")


def reflect(n, period):
    i = np.arange(n) % (2 * period)
    return np.where(i < period, i, 2 * period - 1 - i)


def extend_chain(c):
    """前景鎖鏈上端被畫布切掉，用兩個鏈環為一組往上接。"""
    a = c[..., 3].astype("f4")
    best = min(((np.abs(a[:40] - np.roll(a[d:d + 40], dx, 1)).mean(), d, dx)
                for d in range(290, 325) for dx in range(-8, 9)))
    _, d, dx = best
    out = c
    while out.shape[0] < c.shape[0] + EXT_TOP:
        # 每次都從目前最上端接同一組，累計位移歸零避免越接越歪
        out = np.vstack([np.roll(c[:d], dx if out.shape[0] == c.shape[0] else 0, 1), out])
    return out[out.shape[0] - c.shape[0] - EXT_TOP:]


def guid(name):
    return hashlib.md5(f"tether/BossArena/{name}".encode()).hexdigest()


def fid(name):
    return int(hashlib.md5(f"tether/BossArena/fid/{name}".encode()).hexdigest()[:15], 16)


def platform(t, over_):
    return f"""  - serializedVersion: 4
    buildTarget: {t}
    maxTextureSize: 4096
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 2
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: {over_}
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
"""


def texture_meta(name, pivot, opaque):
    return f"""fileFormatVersion: 2
guid: {guid(name)}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: 1
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  isReadable: 0
  streamingMipmaps: 0
  maxTextureSize: 4096
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 0
  compressionQuality: 50
  spriteMode: 1
  spriteExtrude: 1
  spriteMeshType: {0 if opaque else 1}
  alignment: 9
  spritePivot: {{x: {pivot[0]:.6f}, y: {pivot[1]:.6f}}}
  spritePixelsToUnits: {PPU:.6f}
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  spriteGenerateFallbackPhysicsShape: 0
  alphaUsage: 1
  alphaIsTransparency: 1
  spriteTessellationDetail: -1
  textureType: 8
  textureShape: 1
  platformSettings:
{platform("DefaultTexturePlatform", 0)}{platform("Standalone", 0)}  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    physicsShape: []
    bones: []
    spriteID: {guid(name + "/sprite")}
    internalID: 0
    vertices: []
    indices: 
    edges: []
    weights: []
    secondaryTextures: []
    nameFileIdTable: {{}}
  pSDRemoveMatte: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def simple_meta(name, body):
    return f"fileFormatVersion: 2\nguid: {guid(name)}\n{body}  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"


HDR = """  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
"""


def game_object(name, comps):
    lines = "".join(f"  - component: {{fileID: {c}}}\n" for c in comps)
    return f"""--- !u!1 &{fid(name)}
GameObject:
{HDR}  serializedVersion: 6
  m_Component:
{lines}  m_Layer: 0
  m_Name: {name}
  m_TagString: Untagged
  m_Icon: {{fileID: 0}}
  m_NavMeshLayer: 0
  m_StaticEditorFlags: 0
  m_IsActive: 1
"""


def transform(name, pos=(0, 0), rot=0., scale=1., parent=None, children=()):
    kids = "".join(f"\n  - {{fileID: {fid(c + '/tf')}}}" for c in children) or " []"
    q = np.sin(np.radians(rot) / 2), np.cos(np.radians(rot) / 2)
    return f"""--- !u!4 &{fid(name + '/tf')}
Transform:
{HDR}  m_GameObject: {{fileID: {fid(name)}}}
  serializedVersion: 2
  m_LocalRotation: {{x: 0, y: 0, z: {q[0]:.7g}, w: {q[1]:.7g}}}
  m_LocalPosition: {{x: {pos[0]:.5g}, y: {pos[1]:.5g}, z: 0}}
  m_LocalScale: {{x: {scale:.6g}, y: {scale:.6g}, z: 1}}
  m_ConstrainProportionsScale: 0
  m_Children:{kids}
  m_Father: {{fileID: {fid(parent + '/tf') if parent else 0}}}
  m_LocalEulerAnglesHint: {{x: 0, y: 0, z: {rot:.7g}}}
"""


def renderer(name, order, size):
    return f"""--- !u!212 &{fid(name + '/sr')}
SpriteRenderer:
  serializedVersion: 3
{HDR}  m_GameObject: {{fileID: {fid(name)}}}
  m_Enabled: 1
  m_CastShadows: 0
  m_ReceiveShadows: 0
  m_DynamicOccludee: 1
  m_StaticShadowCaster: 0
  m_MotionVectors: 1
  m_LightProbeUsage: 1
  m_ReflectionProbeUsage: 1
  m_RenderingLayerMask: 1
  m_RendererPriority: 0
  m_Materials:
  - {{fileID: 2100000, guid: {LIT}, type: 2}}
  m_SortingLayerID: 0
  m_SortingLayer: 0
  m_SortingOrder: {order}
  m_MaskInteraction: 0
  m_Sprite: {{fileID: 21300000, guid: {guid(name)}, type: 3}}
  m_Color: {{r: 1, g: 1, b: 1, a: 1}}
  m_FlipX: 0
  m_FlipY: 0
  m_DrawMode: 0
  m_Size: {{x: {size[0]:.6g}, y: {size[1]:.6g}}}
  m_AdaptiveModeThreshold: 0.5
  m_SpriteTileMode: 0
  m_WasSpriteAssigned: 1
  m_SpriteSortPoint: 0
"""


def fade(name):
    """角色靠近時變淡（Assets/Scripts/Core/ForegroundFade.cs）；要改數值請改這裡。"""
    return f"""--- !u!114 &{fid(name + '/fade')}
MonoBehaviour:
{HDR}  m_GameObject: {{fileID: {fid(name)}}}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {{fileID: 11500000, guid: {guid("ForegroundFade.cs")}, type: 3}}
  m_Name: 
  m_EditorClassIdentifier: Assembly-CSharp::Tether.Core.ForegroundFade
  fadedAlpha: 0.3
  margin: 0.6
  fadeOutTime: 0.15
  fadeInTime: 0.4
"""


def world(px, py):
    return (px - W / 2) / PPU, (FEET_Y - py) / PPU


def main():
    L, truth = load(sys.argv[1])
    wall, mid, floor, pipe = L["背景"], L["中景"], L["地板"], L["中景 水管"]

    flat = np.full((H, W, 3), 255., "f4")
    for n in ("背景", "中景", "地板", "中景 水管"):
        flat = over(flat, L[n])
    light = lit_overlay(L["光線"], flat)
    rail = railing(mid, over(flat, light), L["右鎖鏈"], L["左鎖鏈"], L["燈"])
    for n in ("右鎖鏈", "左鎖鏈", "前景 鋸片", "前景 鎖鏈", "光線", "燈"):
        flat = over(flat, L[n])
    print(f"與畫師合成圖平均差 {np.abs(flat - truth).mean():.2f}/255")

    up = np.r_[reflect(EXT_TOP, 600)[::-1], :OVERLAP]                       # 只鏡射欄杆（y=650）以上，柱子與鐵皮自然延續
    top = over(wall[up][..., :3].astype("f4"), mid[up])
    top = np.dstack([top.round(), np.full(top.shape[:2], 255)]).astype("u1")
    down = np.r_[H - OVERLAP:H, H - 1 - reflect(EXT_BOTTOM, 140)]
    bottom = floor[down].copy()
    bottom[..., 3] = 255
    chain = extend_chain(L["前景 鎖鏈"])

    # 名稱: (圖, 圖左上角在畫布上的 y, 樞紐畫布座標（None = 圖中心）, 排序, 角度, 縮放)
    # 角色與招式在 0 附近；負 = 背景，50 以上 = 前景（擋在角色前面）
    C = None
    PLACE = {
        "Wall":            (wall, 0, C, -100, 0, 1),
        "WallExtendTop":   (top, -EXT_TOP, C, -101, 0, 1),
        "Beams":           (mid, 0, C, -90, 0, 1),
        "Floor":           (floor, 0, C, -80, 0, 1),
        "FloorExtendBottom": (bottom, H - OVERLAP, C, -81, 0, 1),
        "Pipe":            (pipe, 0, C, -70, 0, 1),
        "HookRight":       (L["右鎖鏈"], 0, (2912, 70), -60, 0, 1),    # 樞紐在掛鉤頂端，之後要擺盪直接轉 z
        "HookLeft":        (L["左鎖鏈"], 0, (1325, 70), -59, 0, 1),
        "LampLight":       (light, 0, (2180, 1010), -65, 0, 1),
        "Lamp":            (L["燈"], 0, (2180, 838), -40, 0, 1),
        "Railing":         (rail, 0, C, -29, 0, 1),
        # 用隱藏的「完整」鋸片對齊原本被畫布切掉的那片：樞紐在圓心，之後要旋轉直接轉 z
        "ForegroundSaw":   (L["前景 鋸片（完整）"], 0, (1715, 1159.5), 50, -38.3055, 1.2977),
        "ForegroundChain": (chain, -EXT_TOP, (105, 0), 51, 0, 1),
    }
    SAW_AT = (3599.8, 2061.6)

    os.makedirs(OUT, exist_ok=True)
    names = list(PLACE)
    root = "BossArena"
    doc = "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n"
    doc += game_object(root, [fid(root + "/tf")]) + transform(root, children=names)
    for n, (img, y0, piv, order, rot, scale) in PLACE.items():
        ys, xs = np.where(img[..., 3] > 0)
        # 裁到內容，寬高補成 4 的倍數（否則 BC7 壓縮會退回未壓縮）
        x1, y1, x2, y2 = xs.min(), ys.min(), xs.max() + 1, ys.max() + 1
        w, h = -(-(x2 - x1) // 4) * 4, -(-(y2 - y1) // 4) * 4
        crop = np.zeros((h, w, 4), "u1")
        crop[:y2 - y1, :x2 - x1] = img[y1:y2, x1:x2]
        crop[crop[..., 3] == 0] = 0
        opaque = bool((crop[..., 3] == 255).all())
        Image.fromarray(crop[..., :3] if opaque else crop).save(f"{OUT}/{n}.png", optimize=True)
        cx, cy = piv or (x1 + w / 2, y0 + y1 + h / 2)
        pivot = (cx - x1) / w, 1 - (cy - y0 - y1) / h
        open(f"{OUT}/{n}.png.meta", "w").write(texture_meta(n, pivot, opaque))
        pos = world(*(SAW_AT if n == "ForegroundSaw" else (cx, cy)))
        fades = n == "ForegroundSaw"
        doc += game_object(n, [fid(n + "/tf"), fid(n + "/sr")] + [fid(n + "/fade")] * fades)
        doc += transform(n, pos, rot, scale, root) + renderer(n, order, (w / PPU, h / PPU))
        if fades:
            doc += fade(n)
        print(f"{n:18} {w}×{h}  order {order}  {os.path.getsize(f'{OUT}/{n}.png') / 1e6:.1f} MB")
    open(f"{OUT}/{root}.prefab", "w").write(doc)
    open(f"{OUT}/{root}.prefab.meta", "w").write(simple_meta(root + ".prefab", "PrefabImporter:\n"))
    for d in (OUT, os.path.dirname(OUT)):
        if not os.path.exists(d + ".meta"):
            open(d + ".meta", "w").write(simple_meta("dir/" + os.path.basename(d), "folderAsset: yes\nDefaultImporter:\n"))
    print("root tf", fid(root + "/tf"), "root go", fid(root), "prefab guid", guid(root + ".prefab"))


main()
