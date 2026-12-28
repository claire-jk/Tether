"""產生戰鬥介面（BattleHud）的暫用素材，輸出到 Assets/UI/BattleHud。
正式圖畫好後，用同檔名 PNG 直接覆蓋即可；尺寸不同時記得改 .meta 的 spriteBorder / spritePixelsToUnits。
需要：pip install pillow numpy psd-tools
"""
import hashlib
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter
from psd_tools import PSDImage

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Assets/UI/BattleHud"
SCALE = 3          # 介面 1 單位 = 3 像素（1920x1080 基準）
SS = 3             # 超取樣
rng = np.random.default_rng(7)

BRASS = [(0.0, (46, 32, 24)), (0.35, (112, 82, 55)), (0.65, (176, 139, 95)), (1.0, (236, 208, 160))]
THREAD = [(0.0, (30, 52, 68)), (0.5, (92, 146, 176)), (1.0, (170, 214, 232))]


def ramp(v, stops):
    xs = [s[0] for s in stops]
    return np.stack([np.interp(v, xs, [s[1][c] for s in stops]) for c in range(3)], -1)


def noise(h, w, cell):
    small = rng.random((max(2, h // cell + 2), max(2, w // cell + 2))) * 255
    return np.asarray(Image.fromarray(small.astype(np.uint8)).resize((w, h), Image.BICUBIC)) / 255.0 - 0.5


class Canvas:
    """座標單位為介面單位，原點在中心，y 向下。"""

    def __init__(self, w, h):
        self.w, self.h, self.k = w, h, SCALE * SS
        H, W = int(h * self.k), int(w * self.k)
        self.y, self.x = np.mgrid[0:H, 0:W]
        self.x = (self.x + 0.5) / self.k - w / 2
        self.y = (self.y + 0.5) / self.k - h / 2
        self.rgb = np.zeros((H, W, 3))
        self.a = np.zeros((H, W))

    def cover(self, sd):
        return np.clip(0.5 - sd * self.k, 0, 1)

    def over(self, rgb, a):
        out = a + self.a * (1 - a)
        rgb = np.broadcast_to(np.asarray(rgb, float), self.rgb.shape)
        num = rgb * a[..., None] + self.rgb * (self.a * (1 - a))[..., None]
        self.rgb = np.where(out[..., None] > 1e-6, num / np.maximum(out, 1e-6)[..., None], rgb)
        self.a = out

    def tube(self, dx, dy, radius, stops, grain=None, outline=0.55):
        """dx, dy：到中心線最近點的向量。畫成有立體感的圓管，外加深色描邊。"""
        d = np.hypot(dx, dy)
        self.over((22, 15, 14), self.cover(d - radius - outline) * 0.9)
        t = np.clip(d / radius, 0, 1)
        nx, ny = dx / np.maximum(d, 1e-6) * t, dy / np.maximum(d, 1e-6) * t
        nz = np.sqrt(np.clip(1 - t * t, 0, 1))
        v = np.clip(0.18 + 0.75 * np.clip(-0.45 * nx - 0.65 * ny + 0.62 * nz, 0, 1), 0, 1)
        if grain is not None:
            v = np.clip(v + grain, 0, 1)
        self.over(ramp(v, stops), self.cover(d - radius))

    def segment(self, a, b):
        ax, ay, bx, by = *a, *b
        ux, uy = bx - ax, by - ay
        t = np.clip(((self.x - ax) * ux + (self.y - ay) * uy) / (ux * ux + uy * uy), 0, 1)
        return self.x - ax - t * ux, self.y - ay - t * uy

    def stitch(self, cx, cy, r):
        for s in (1, -1):
            self.tube(*self.segment((cx - r, cy - r * s), (cx + r, cy + r * s)), 0.75, THREAD, outline=0.4)

    def grain(self, amount=0.22):
        h, w = self.a.shape
        return amount * (noise(h, w, 40) + 0.6 * noise(h, w, 9))

    def image(self):
        arr = np.dstack([self.rgb, self.a * 255]).clip(0, 255).astype(np.uint8)
        W, H = int(self.w * SCALE), int(self.h * SCALE)
        im = Image.fromarray(arr, "RGBA")
        # 預乘後縮小，避免邊緣出現黑邊
        return im.convert("RGBa").resize((W, H), Image.LANCZOS).convert("RGBA")


META = (ROOT / "Assets/ImageTest/菱形.png.meta").read_text(encoding="utf-8")


def save(im, name, border=(0, 0, 0, 0), ppu=100 * SCALE):
    OUT.mkdir(parents=True, exist_ok=True)
    im.save(OUT / f"{name}.png")
    meta = OUT / f"{name}.png.meta"
    guid = hashlib.md5(f"Tether/BattleHud/{name}".encode()).hexdigest()
    head, rest = META.split("  externalObjects: {}\n", 1)
    body, tail = rest.split("  spriteSheet:\n", 1)
    body = body.replace("spriteBorder: {x: 0, y: 0, z: 0, w: 0}", "spriteBorder: {x: %d, y: %d, z: %d, w: %d}" % border)
    body = body.replace("spritePixelsToUnits: 100", f"spritePixelsToUnits: {ppu}")
    body = body.replace("textureCompression: 1", "textureCompression: 0").replace("spriteMeshType: 1", "spriteMeshType: 0")
    sprite_id = hashlib.md5(guid.encode()).hexdigest()
    meta.write_text(
        f"fileFormatVersion: 2\nguid: {guid}\nTextureImporter:\n  internalIDToNameTable: []\n  externalObjects: {{}}\n"
        + body
        + "  spriteSheet:\n    serializedVersion: 2\n    sprites: []\n    outline: []\n    customData: \n"
        "    physicsShape: []\n    bones: []\n"
        f"    spriteID: {sprite_id}\n"
        "    internalID: 0\n    vertices: []\n    indices: \n    edges: []\n    weights: []\n    secondaryTextures: []\n"
        "    spriteCustomMetadata:\n      entries: []\n    nameFileIdTable: {}\n"
        "  mipmapLimitGroupName: \n  pSDRemoveMatte: 0\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
        encoding="utf-8", newline="\n")


def ring(name, size, thick, stitches=0):
    c = Canvas(size, size)
    r = size / 2 - thick - 1.2
    d = np.hypot(c.x, c.y)
    nx, ny = c.x / np.maximum(d, 1e-6), c.y / np.maximum(d, 1e-6)
    # 內緣陰影，讓框看起來有厚度
    c.over((10, 8, 12), np.clip((d - (r - thick * 3.2)) / (thick * 3.2), 0, 1) * (d < r) * 0.55)
    c.tube(nx * (d - r), ny * (d - r), thick, BRASS, c.grain())
    for i in range(stitches):
        a = np.pi / 2 + i * 2 * np.pi / stitches
        c.over((40, 27, 20), c.cover(np.hypot(*c.segment((np.cos(a) * (r - thick), np.sin(a) * (r - thick)),
                                                         (np.cos(a) * (r + thick), np.sin(a) * (r + thick)))) - 0.35) * 0.8)
    save(c.image(), name)


def bar(name, height, gap, thick, stitch):
    """上下兩條銅軌＋兩端圓弧與縫線；左右 border 固定，中段拉長。"""
    w = 80
    c = Canvas(w, height)
    left, right = -w / 2 + gap + thick + 1.5, w / 2 - gap - thick - 1.5
    cx = np.clip(c.x, left, right)
    dx, dy = c.x - cx, c.y
    d = np.hypot(dx, dy)
    nx, ny = dx / np.maximum(d, 1e-6), dy / np.maximum(d, 1e-6)
    g = c.grain(0.2)
    b = int(30 * c.k)
    g[:, b:-b] = 0.0                       # 會被拉長的中段不放雜點
    fade = int(6 * c.k)
    f = np.linspace(1, 0, fade)
    g[:, b - fade:b] *= f
    g[:, -b:-b + fade] *= f[::-1]
    c.tube(nx * (d - gap), ny * (d - gap), thick, BRASS, g)
    for x in (left + 2.5, right - 2.5):
        for y in (-gap, gap):
            c.stitch(x, y, stitch)
    save(c.image(), name, border=(90, 0, 90, 0))


def rot(c, deg):
    a = np.radians(deg)
    return c.x * np.cos(a) + c.y * np.sin(a), -c.x * np.sin(a) + c.y * np.cos(a)


def box(u, v, cx, cy, hw, hh, r):
    qx, qy = np.abs(u - cx) - hw + r, np.abs(v - cy) - hh + r
    return np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0) - r


def shaded(c, u, sd, half, stops, g, outline=0.7):
    c.over((22, 15, 14), c.cover(sd - outline))
    t = np.clip(u / half, -1, 1)
    c.over(ramp(np.clip(0.75 - 0.45 * np.abs(t + 0.35) + g, 0, 1), stops), c.cover(sd))


def vial():
    """藥劑瓶拆成兩張：液體（灰階，由程式上色）與玻璃瓶身。"""
    c = Canvas(64, 64)
    u, v = rot(c, 32)
    body = box(u, v, 0, 0, 8.2, 17, 2)
    surface = v + 3.5 + 0.7 * np.sin(u * 0.6)
    c.over(np.repeat((205 + 50 * np.clip(-u / 8, -1, 1))[..., None], 3, -1), c.cover(np.maximum(body, -surface)))
    save(c.image(), "vial_liquid")

    c = Canvas(64, 64)
    u, v = rot(c, 32)
    body = box(u, v, 0, 0, 8.6, 17.4, 2)
    c.over((25, 20, 28), c.cover(np.abs(body) - 0.6))
    c.over((210, 220, 230), c.cover(body) * 0.13)
    c.over((255, 255, 255), c.cover(box(u, v, -5.0, 0, 1.2, 13, 1.2)) * 0.55)
    c.over((255, 255, 255), c.cover(box(u, v, 5.6, 2, 0.6, 9, 0.6)) * 0.3)
    g = c.grain(0.15)
    for s in (-1, 1):
        shaded(c, u, box(u, v, 0, s * 22.5, 2.6, 2.6, 1.6), 2.6, BRASS, g)
        shaded(c, u, box(u, v, 0, s * 18, 10.4, 3.2, 1.4), 10.4, BRASS, g)
        c.over((60, 42, 30), c.cover(box(u, v, 0, s * 16.6, 10.0, 0.35, 0.3)) * 0.7)
    save(c.image(), "vial_glass")


def cartridge():
    c = Canvas(64, 64)
    u, v = rot(c, 32)
    blue = [(0, (18, 38, 78)), (0.5, (52, 112, 190)), (1, (170, 220, 250))]
    steel = [(0, (48, 58, 74)), (0.5, (130, 158, 180)), (1, (232, 244, 250))]
    g = c.grain(0.12)
    hw = np.interp(v, [-25, -20, -8], [1.0, 3.2, 8.0])
    shaded(c, u, np.maximum(np.abs(u) - hw, np.maximum(-25 - v, v + 7)), 8, steel, g)
    shaded(c, u, box(u, v, 0, 5, 8.6, 13, 1.6), 8.6, blue, g)
    c.over((235, 248, 255), c.cover(box(u, v, -4.6, 5, 1.0, 9.5, 1)) * 0.6)
    shaded(c, u, box(u, v, 0, 20, 9.4, 2.6, 1), 9.4, BRASS, g)
    save(c.image(), "cartridge")


def diamond():
    c = Canvas(40, 40)
    m = (np.abs(c.x) + np.abs(c.y)) / np.sqrt(2)
    c.over((14, 12, 18), c.cover(m - 11) * 0.75)
    sx, sy = np.sign(c.x), np.sign(c.y)
    c.tube(sx * (m - 11) * 0.707, sy * (m - 11) * 0.707, 1.5, BRASS, c.grain())
    save(c.image(), "diamond_frame")
    c = Canvas(40, 40)
    v = np.clip(0.62 - c.y / 26 - c.x / 40 + c.grain(0.15), 0, 1)
    c.over(ramp(v, [(0, (88, 156, 190)), (0.5, (160, 214, 232)), (1, (232, 250, 255))]), c.cover(m - 8.4))
    save(c.image(), "diamond_fill")


def gauge():
    """彈藥大圓底座：深色錶面、刻度、銅框與下方鉚釘座。"""
    c = Canvas(150, 150)
    R = 60
    cy = c.y + 4
    d = np.hypot(c.x, cy)
    c.over(ramp(np.clip(1 - d / R, 0, 1), [(0, (24, 18, 26)), (1, (54, 42, 58))]), c.cover(d - R))
    for i in range(-8, 9):
        a = np.radians(-90 + i * 15)
        inner = 45 if i % 4 == 0 else 49
        p, q = [(np.cos(a) * r, np.sin(a) * r - 4) for r in (inner, 54)]
        c.over((214, 190, 160), c.cover(np.hypot(*c.segment(p, q)) - (0.8 if i % 4 == 0 else 0.55)) * 0.75)
    nx, ny = c.x / np.maximum(d, 1e-6), cy / np.maximum(d, 1e-6)
    c.tube(nx * (d - R), ny * (d - R), 4, BRASS, c.grain())
    plate = np.maximum(box(c.x, c.y, 0, 57, 50, 11, 5), -(np.hypot(c.x, cy) - 55))
    c.over((22, 15, 14), c.cover(plate - 0.9))
    c.over(ramp(np.clip(0.62 - (c.y - 57) / 30 + c.grain(0.2), 0, 1), BRASS), c.cover(plate))
    for s in (-1, 1):
        rr = np.hypot(c.x - s * 41, c.y - 58)
        c.over((44, 30, 22), c.cover(rr - 5))
        c.over(ramp(np.clip(0.6 - (c.x - s * 41 + c.y - 58) / 12, 0, 1), BRASS), c.cover(rr - 3.6))
    save(c.image(), "ammo_gauge")


def simple():
    c = Canvas(64, 64)
    c.over((255, 255, 255), c.cover(np.hypot(c.x, c.y) - 31))
    save(c.image(), "disc")

    # 血條填充：灰階筆觸，由程式上色
    h, w = 48, 1024
    v = 236 + 10 * noise(h, w, 60) + 16 * noise(h, w, 10)
    v += np.linspace(18, -34, h)[:, None]
    v = v.clip(0, 255).astype(np.uint8)
    save(Image.fromarray(np.dstack([v, v, v, np.full_like(v, 255)]), "RGBA"), "bar_fill")

    # 介面底下的暗色漸層
    n = 128
    y, x = np.mgrid[0:n, 0:n] / (n - 1) * 2 - 1
    a = np.clip(1 - np.hypot(x, y), 0, 1)
    a = a * a * (3 - 2 * a)
    im = np.zeros((n, n, 4), np.uint8)
    im[..., :3] = (8, 6, 10)
    im[..., 3] = (a * 255).astype(np.uint8)
    save(Image.fromarray(im, "RGBA"), "scrim", ppu=100)

    # 受傷時的畫面邊緣（白色，由程式上色）
    w, h = 512, 288
    y, x = np.mgrid[0:h, 0:w]
    x, y = np.abs((x + 0.5) / w * 2 - 1), np.abs((y + 0.5) / h * 2 - 1)
    a = np.clip(((x ** 4 + y ** 4) ** 0.25 - 0.72) / 0.40, 0, 1) ** 1.6
    im = np.full((h, w, 4), 255, np.uint8)
    im[..., 3] = (a * 255).astype(np.uint8)
    save(Image.fromarray(im, "RGBA"), "hurt_edge", ppu=100)


def portrait(name, psd, layers, center, half):
    """從角色 PSD 取頭部，裁成圓形頭像（含深色底）。"""
    doc = PSDImage.open(ROOT / "ArtSource/Characters" / psd)
    im = Image.new("RGBA", doc.size)
    for l in doc:
        if l.name in layers:
            im.alpha_composite(l.composite(viewport=(0, 0, *doc.size)).convert("RGBA"))
    size = 384
    cx, cy = center
    crop = im.crop((cx - half, cy - half, cx + half, cy + half)).resize((size * 2, size * 2), Image.LANCZOS)
    y, x = np.mgrid[0:size * 2, 0:size * 2]
    d = np.hypot(x - size, y - size) / size
    bg = np.zeros((size * 2, size * 2, 4), np.uint8)
    bg[..., :3] = ramp(np.clip(1 - d, 0, 1), [(0, (22, 18, 26)), (1, (52, 46, 60))])
    bg[..., 3] = 255
    out = Image.fromarray(bg, "RGBA")
    out.alpha_composite(crop)
    arr = np.asarray(out).copy()
    arr[..., 3] = (np.clip((1 - d) * size, 0, 1) * 255).astype(np.uint8)
    save(Image.fromarray(arr, "RGBA").resize((size, size), Image.LANCZOS), name)


if __name__ == "__main__":
    ring("ring_large", 150, 3.6, 4)
    ring("ring_small", 64, 2.4, 4)
    bar("bar_large", 44, 13.5, 2.3, 5.6)
    bar("bar_small", 32, 9, 1.8, 4.2)
    vial(); cartridge(); diamond(); gauge(); simple()
    portrait("portrait_penelope", "Penelope/Penelope.psd", {"頭", "衣服", "馬尾", "前髮", "髮飾", "左手袖子", "右手袖子", "圖層 28"}, (800, 520), 450)
    portrait("portrait_nora", "Nora/Nora.psd", {"兜帽後側", "斗篷", "兜帽", "肩甲"}, (735, 370), 350)
