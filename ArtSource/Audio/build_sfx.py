"""用團隊原始音檔疊層製作戰鬥音效。
用法：python build_sfx.py <原檔資料夾> <輸出資料夾>
原檔來自團隊 Drive 的 TETHER_SFX。需要 ffmpeg、numpy、scipy。
每個音效 = 瞬間衝擊（清楚）＋主體（材質）＋低頻（重量）＋短空間殘響（鐵皮廠房）。
"""
import subprocess
import sys
import wave
from pathlib import Path

import numpy as np
from scipy.signal import butter, fftconvolve, resample_poly, sosfilt

SR = 44100
SRC, OUT = Path(sys.argv[1]), Path(sys.argv[2])
rng = np.random.default_rng(11)
cache = {}


def load(name):
    if name not in cache:
        path = next(p for p in SRC.iterdir() if p.stem == name)
        raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(path), "-f", "f32le", "-ac", "1", "-ar", str(SR), "-"],
                             capture_output=True, check=True).stdout
        x = np.frombuffer(raw, np.float32).astype(float)
        cache[name] = x / np.abs(x).max()
    return cache[name]


def n(sec):
    return int(sec * SR)


def onset(x, thr=0.25):
    """切掉前面的空白：從第一個明顯的瞬間前 1 毫秒開始。"""
    i = np.argmax(np.abs(x) > thr * np.abs(x).max())
    return x[max(0, i - n(0.001)):]


def seg(name, a=0.0, d=None, trim=True, pitch=1.0, thr=0.25):
    x = load(name)[n(a):]
    if trim:
        x = onset(x, thr)
    if pitch != 1.0:
        x = resample_poly(x, 1000, int(1000 * pitch))
    if d is not None:
        x = x[:n(d)]
    x = x / (np.abs(x).max() + 1e-9)
    return fade(x, 0.0005, min(0.03, len(x) / SR / 4))


def fade(x, a, r):
    x = x.copy()
    a, r = max(1, n(a)), max(1, n(r))
    x[:a] *= np.linspace(0, 1, a)
    x[-r:] *= np.linspace(1, 0, r)
    return x


def filt(x, lo=None, hi=None, order=2):
    if lo:
        x = sosfilt(butter(order, lo, "hp", fs=SR, output="sos"), x)
    if hi:
        x = sosfilt(butter(order, hi, "lp", fs=SR, output="sos"), x)
    return x


def decay(x, t60):
    return x * 10 ** (-3 * np.arange(len(x)) / SR / t60)


def noise(d, lo, hi):
    x = filt(rng.standard_normal(n(d)), lo, hi)
    return x / np.abs(x).max()


def thump(f0, f1, d):
    """低頻重擊：音高快速下滑的正弦波。"""
    t = np.arange(n(d)) / SR
    f = f1 + (f0 - f1) * np.exp(-t / (d * 0.18))
    x = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t / (d * 0.3))
    return fade(x, 0.001, 0.01)


def metal(base, d, bright=1.0, partials=(1, 1.52, 2.27, 2.83, 3.91, 5.12, 6.77)):
    """金屬共鳴：非整數倍的泛音。"""
    t = np.arange(n(d)) / SR
    x = sum(np.sin(2 * np.pi * base * p * t + i) * np.exp(-t * (4 + i * 5) / d) * bright ** i for i, p in enumerate(partials))
    return fade(x / np.abs(x).max(), 0.0005, 0.02)


def saw(d, f0, f1, tooth=9.0):
    """圓鋸馬達：鋸齒波＋摩擦噪音，隨轉速顫動。"""
    t = np.arange(n(d)) / SR
    f = np.linspace(f0, f1, len(t))
    ph = np.cumsum(f) / SR
    body = sum(np.sin(2 * np.pi * ph * k) / k for k in range(1, 14))
    grit = filt(rng.standard_normal(len(t)), 1800, 7000) * (0.5 + 0.5 * np.sin(2 * np.pi * ph * tooth / 3))
    x = 0.6 * body / 1.6 + 0.5 * grit
    return x / np.abs(x).max()


def swell(x, peak, power=2.0, tail=0.25):
    """揮動：在 peak 秒到最大，之後很快收掉。"""
    t = np.arange(len(x)) / SR
    env = np.where(t < peak, (t / peak) ** power, np.exp(-(t - peak) / tail * 3))
    return x * env


def mix(*layers):
    """layers：(音訊, 音量 dB, 延遲秒)"""
    total = max(len(x) + n(at) for x, _, at in layers)
    out = np.zeros(total)
    for x, db, at in layers:
        out[n(at):n(at) + len(x)] += x * 10 ** (db / 20)
    return out


def room(d=0.45, bright=5000):
    ir = np.stack([decay(filt(rng.standard_normal(n(d)), 180, bright), d) for _ in range(2)])
    for ch, taps in enumerate(((0.013, 0.029, 0.041), (0.017, 0.025, 0.047))):
        for i, t in enumerate(taps):
            ir[ch, n(t)] += 6 * 0.7 ** i
    return ir / np.sqrt((ir ** 2).sum(1, keepdims=True))


ROOM, ROOM_BIG = room(), room(1.0, 3800)


def loudness(x):
    k = n(0.05)
    p = (x ** 2).mean(0) if x.ndim == 2 else x ** 2
    return 10 * np.log10(np.convolve(p, np.ones(k) / k, "same").max() + 1e-12)


def finish(name, x, loud, wet=-16, drive=1.4, big=False, ceiling=0.89):
    """loud：50 毫秒短時響度目標（dB）。"""
    x = filt(x, 32)
    # 收一點低頻、提一點清晰度：小喇叭播不出 100 Hz 以下，全靠低頻會變悶
    x = x - (0.45 if big else 0.62) * filt(x, None, 140, 1) + 0.6 * filt(x, 2200, None, 1)
    x = np.tanh(x / np.abs(x).max() * drive) / np.tanh(drive)
    ir = ROOM_BIG if big else ROOM
    rev = np.stack([fftconvolve(x, ir[c]) for c in range(2)])
    out = rev * 10 ** (wet / 20)
    out[:, :len(x)] += x
    for _ in range(3):    # 先拉到目標響度，超過上限的瞬間用軟限幅壓住
        out *= 10 ** ((loud - loudness(out)) / 20)
        over = np.abs(out) > ceiling * 0.8
        k = ceiling * 0.8
        out = np.where(over, np.sign(out) * (k + (ceiling - k) * np.tanh((np.abs(out) - k) / (ceiling - k))), out)
    lvl = np.abs(out).max(0)
    last = np.where(lvl > 10 ** (-60 / 20))[0][-1]
    out = out[:, :last + 1]
    r = min(n(0.03), out.shape[1] // 4)
    out[:, -r:] *= np.linspace(1, 0, r)
    write(name, out)


def write(name, x):
    OUT.mkdir(parents=True, exist_ok=True)
    with wave.open(str(OUT / f"{name}.wav"), "wb") as w:
        w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes((x.T.clip(-1, 1) * 32767).astype("<i2").tobytes())


def loop(name, x, loud):
    """頭尾 0.25 秒交疊，做成無縫循環。"""
    k = n(0.25)
    f = np.sqrt(np.linspace(0, 1, k))
    y = x[:-k].copy()
    y[:k] = x[:k] * f + x[-k:] * f[::-1]
    y = np.stack([y, np.roll(y, n(0.011))])
    y *= 10 ** ((loud - loudness(y)) / 20)
    write(name, y)


PISTOL, SWING, WHIFF = "手槍", "揮舞-重", "揮擊-輕"
SLAM_M, SLAM_D, CRASH = "重砸(金屬)", "重砸(塵土)", "大crash"
GAS, GAS_BIG = "栓動槍", "栓動槍大噴"
WIND, RUSH, GORE, POP = "超大風壓", "黑暗呼嘯而過", "毒泥冒泡", "爆裂-弱"


def main():
    # ── 佩妮洛普 ──
    finish("P_Normal", mix((seg(PISTOL, pitch=.95), 0, 0), (thump(150, 55, .11), -3, 0), (seg(POP, pitch=1.2, d=.12), -10, .002), (metal(1900, .05, .7), -24, .03)), -14, -20)
    finish("P_Light", mix((filt(seg(PISTOL, pitch=1.35), 160), 0, 0), (thump(190, 80, .07), -7, 0)), -16.5, -22)
    finish("P_Heavy", mix((seg(PISTOL, pitch=.72), 0, 0), (thump(120, 42, .22), 0, 0), (seg(SLAM_D, pitch=1.3, d=.3), -8, .004), (decay(seg(GAS_BIG, .3, .4), .35), -14, .01)), -10.5, -15, 1.8)
    finish("P_Function", mix((seg(POP, pitch=.8, d=.2), 0, 0), (decay(seg(GAS, 0, .3, pitch=.8), .22), -8, 0), (metal(740, .18, .8), -13, .005)), -18, -18)
    finish("P_Field", mix((thump(95, 38, .5), 0, 0), (swell(seg(RUSH, 2.0, .7), .12), -4, 0), (metal(310, .8, .85, (1, 1.5, 2, 3.01, 4.02)), -12, .02)), -15, -12)
    for i, nm in enumerate(("Case24", "Case26", "Case30")):
        finish(nm, seg(("彈殼2", "彈殼4", "彈殼8")[i], pitch=.92, d=.6, thr=.15), -29, -16)
    step = lambda p: mix((seg("輕-硬-腳步", d=.16, pitch=p), 0, 0), (thump(110, 60, .06), -7, 0))
    finish("P_Step", step(.95), -27, -20)
    finish("P_Jump", mix((swell(seg(WHIFF, 0, .2, pitch=1.3), .03), 0, 0), (seg("輕-硬-腳步", d=.1), -6, 0)), -24, -22)
    finish("P_Land", mix((seg(SLAM_D, pitch=1.5, d=.18), 0, 0), (seg("輕-硬-腳步", d=.14, pitch=.8), -3, 0)), -20, -18)
    finish("P_Dash", mix((swell(seg(RUSH, 2.1, .32, trim=False, pitch=1.4), .035, 1), 0, 0), (swell(noise(.25, 900, 6000), .025, 1, .16), -13, 0)), -18.5, -20)
    finish("P_Super", mix((swell(seg(RUSH, 2.0, .8, trim=False, pitch=1.05), .05, 1, .5), 0, 0), (thump(110, 40, .35), -2, 0), (decay(seg(GAS_BIG, .3, .5), .4), -13, 0)), -14, -14)
    finish("P_Hurt", mix((seg("打擊-拳頭1", d=.2), 0, 0), (seg("骨頭聲2", d=.35), -5, .004), (seg(GORE, 2.2, .25), -11, .01), (thump(100, 45, .2), -3, 0)), -11, -18, 1.8)
    finish("P_Down", mix((thump(80, 30, 1.0), 0, 0), (seg(SLAM_D, pitch=.75, d=.8), -3, 0), (swell(seg(RUSH, 1.8, 2.0, trim=False, pitch=.7), .5, 1, 1.4), -7, 0), (metal(98, 2.2, .8), -13, .05)), -13, -9, big=True)

    # ── 諾拉 ──
    whoosh = lambda peak, p, d: swell(filt(seg(SWING, 0, d, pitch=p), 90), peak, 1.6, .2)
    blade = lambda f, d: metal(f, d, .92, (1, 1.34, 1.98, 2.61, 3.4, 4.7))
    finish("N_Slash", mix((whoosh(.07, 1.15, .4), 0, 0), (swell(noise(.3, 2500, 9000), .07, 2, .14), -15, 0), (blade(2100, .3), -25, .06)), -18, -18)
    finish("N_Slam", mix((seg(SLAM_M, d=.6, pitch=.92), 0, 0), (seg(SLAM_D, d=.6, pitch=.9), -2, 0), (thump(95, 38, .3), 0, 0), (blade(880, .5), -20, .003)), -10.5, -14, 1.7)
    finish("N_Pursuit", mix((swell(seg(RUSH, 2.1, .4, trim=False, pitch=1.3), .06, 1, .25), 0, 0), (whoosh(.1, 1.25, .35), -3, .02)), -17, -18)
    finish("N_Deploy", mix((thump(120, 45, .25), -2, 0), (swell(seg(WIND, 0, .6, pitch=1.1), .03, 1, .5), 0, 0), (blade(620, .5), -18, .01)), -15, -14)
    finish("N_Recall", mix((swell(seg(RUSH, 1.9, .45, trim=False, pitch=1.2), .22, 2, .12), 0, 0), (seg(SLAM_M, d=.2, pitch=1.4), -9, .22), (blade(1240, .35), -16, .22)), -17, -16)
    finish("Parry", mix((seg(SLAM_M, d=.35, pitch=1.35), 0, 0), (blade(1480, .8), -5, 0), (blade(2230, .5), -9, .002), (thump(140, 55, .18), -2, 0)), -9, -12, 1.5)

    # ── 命中：拳擊的低頻＋清脆的碎裂＋肉感 ──
    crack = {"Hit12": ("骨頭聲", 1.0, 1.05), "Hit13": ("骨頭聲2", 1.15, .95), "Hit14": ("骨頭聲2", .95, .9), "Hit15": ("骨頭聲", .85, .82)}
    for i, (nm, (bone, bp, p)) in enumerate(crack.items()):
        finish(nm, mix((filt(seg(f"打擊-拳頭{i + 1}", d=.16, pitch=p), 55), 0, 0), (seg(bone, d=.16, pitch=bp), -5, 0),
                       (seg(POP, d=.08, pitch=1.3 + .1 * i), -5, 0), (seg(GORE, 2.2 + i * .35, .14, pitch=1.2), -13, .006)), -14.5 if i < 2 else -13.5, -22, 1.9)

    # ── 老卡爾 ──
    buzz = lambda peak, d, f: swell(saw(d, f, f * .7), peak, 1.5, .25)
    finish("Carl_Swing", mix((whoosh(.08, .82, .7), 0, 0), (buzz(.08, .6, 150), -8, 0), (thump(85, 38, .3), -5, .06)), -12, -14, 1.7)
    finish("Carl_Back", mix((whoosh(.03, 1.0, .4), 0, 0), (buzz(.03, .35, 190), -8, 0), (thump(100, 45, .15), -7, .01)), -13, -16, 1.6)
    piston = lambda p: mix((seg(SLAM_M, d=.35, pitch=p), 0, 0), (seg(PISTOL, pitch=p * .7), -2, 0), (thump(110, 36, .28), 1, 0))
    finish("Carl_Bolt", mix((piston(.85), 0, 0), (decay(seg(GAS, 0, .9, pitch=.75), .7), -11, .012), (seg("鎖鏈1", .9, .25, pitch=.8), -20, .32)), -9.5, -13, 2.0)
    finish("Carl_Blast", mix((piston(.65), 0, 0), (seg(CRASH, d=1.2, pitch=.85), -3, 0), (decay(seg(GAS_BIG, .3, 1.6), 1.6), -9, .01)), -7.5, -10, 2.0, True)
    finish("Carl_Load", mix((seg(SLAM_M, d=.12, pitch=1.6), -4, 0), (decay(seg(GAS, 0, .2, pitch=.8), .18), -10, .03), (seg(SLAM_M, d=.18, pitch=1.15), 0, .13)), -18, -16)
    finish("Hook_Fire", mix((piston(1.05), 0, 0), (decay(seg(GAS, 0, .4), .35), -13, .01), (swell(seg(WHIFF, 0, .4), .06, 1, .3), -6, .02), (seg("鎖鏈1", .8, .6, pitch=.72), -8, .05)), -12, -14, 1.7)
    chain = lambda src, a, d, p: mix((seg(src, a, d, pitch=p), 0, 0), (seg(src, a, d, pitch=p * .55), -3, 0))
    finish("Hook_Pull", mix((chain("鎖鏈2(較長)", .2, 1.1, .7), 0, 0), (seg(SLAM_M, d=.2, pitch=1.1), -2, 0), (filt(saw(1.1, 55, 75), None, 500), -9, .05)), -15.5, -16)
    finish("Hook_Miss", mix((seg(SLAM_M, d=.3, pitch=1.2), 0, 0), (chain("鎖鏈4", .2, .6, .75), -5, .03)), -17, -14)
    finish("Carl_Dash", mix((swell(seg(WIND, 0, .9, pitch=.9), .04, 1, .9), 0, 0), (seg(SLAM_D, d=.4), -5, 0), (buzz(.1, .8, 130), -11, 0)), -13.5, -14, 1.6)
    finish("Carl_Break", mix((seg(SLAM_M, d=.8, pitch=.7), 0, 0), (seg(CRASH, d=.9, pitch=1.1), -5, .01), (thump(90, 30, .7), 0, 0), (blade(520, 1.2), -12, .005)), -8, -10, 1.8, True)
    finish("Carl_Wake", mix((swell(seg(WIND, 0, 1.6, pitch=.7), .06, 1, 1.6), 0, 0), (thump(70, 28, 1.0), 0, 0), (swell(saw(1.4, 48, 70), .3, 1, 1.0), -8, 0)), -10.5, -10, 1.8, True)

    # ── 小怪 ──
    finish("Minion_Swing", swell(seg(WHIFF, 0, .3), .05, 1.2, .16), -19, -20)
    finish("Minion_Drop", mix((seg(SLAM_D, d=.4, pitch=1.1), 0, 0), (seg(GORE, 2.2, .3), -10, .01)), -16, -16)
    finish("Minion_Die", mix((seg("骨頭聲", d=.3, pitch=.8), 0, 0), (seg("骨頭聲2", d=.4, pitch=.75), -2, .05), (seg(GORE, 2.6, .5, pitch=.8), -5, .03), (thump(110, 45, .2), -5, .05)), -14.5, -16, 1.6)

    # ── 機關 ──
    finish("Crash", mix((seg(CRASH, d=2.2), 0, 0), (thump(85, 32, .5), -3, 0)), -8, -13, 1.5, True)
    motor = fade(saw(1.6, 46, 62), .15, .5)
    finish("Lift", mix((filt(motor, None, 900), 0, 0), (chain("鎖鏈5", .15, 1.6, .55), -4, 0), (seg(SLAM_M, d=.3, pitch=.8), -1, 0)), -17, -12)
    finish("Bag_Drop", mix((chain("鎖鏈4", .2, .8, .6), 0, 0), (seg(SLAM_M, d=.2, pitch=.9), -4, 0), (seg(GORE, 2.6, .4, pitch=.7), -10, .1)), -19, -12)
    finish("Bag_Burst", mix((seg(SLAM_D, d=.8, pitch=.8), 0, 0), (seg(POP, d=.3, pitch=.6), 0, 0), (seg(GORE, 2.2, .9, pitch=.9), -4, .02), (thump(80, 28, .6), 1, 0), (seg(CRASH, d=.7, pitch=1.3), -8, .01)), -8, -11, 2.0, True)
    finish("Bag_Wet", mix((seg(GORE, 2.2, .3, pitch=1.1), 0, 0), (seg("打擊-拳頭2", d=.15, pitch=1.2), -3, 0)), -19, -20)
    finish("Explosion", mix((seg(POP, d=.4, pitch=.7), 0, 0), (seg(SLAM_D, d=.5), -1, 0), (thump(100, 35, .4), 0, 0), (seg(CRASH, d=.4, pitch=1.4), -7, 0)), -10.5, -13, 1.9)
    finish("Charge", fade(mix((saw(1.0, 60, 150), 0, 0), (seg("白磷灼燒", .2, 1.0), -4, 0)), .25, .12), -19.5, -16)
    finish("Saw_Start", mix((seg(SLAM_M, d=.2, pitch=1.3), -2, 0), (fade(saw(.6, 60, 210), .05, .15), 0, 0)), -14.5, -16)
    wob = 1 + .18 * np.sin(2 * np.pi * 1.0 * np.arange(n(2.25)) / SR)
    loop("Saw_Loop", filt(saw(2.25, 208, 208) * wob, 90, 6500), -18.5)
    loop("Scrape_Loop", filt(noise(2.25, 250, 5200) * (.7 + .3 * np.abs(noise(2.25, 4, 18))) + .5 * filt(saw(2.25, 52, 52), None, 400), 45), -18.5)

    # ── 預警：老卡爾的鋸子催轉，快刀短促尖銳、慢刀低沉拉長 ──
    finish("Tell_Fast", mix((blade(2600, .22), 0, 0), (fade(saw(.12, 330, 420), .002, .05), -4, 0)), -14, -20)
    finish("Tell_Slow", mix((fade(saw(.42, 95, 230), .03, .06), 0, 0), (blade(1050, .5), -8, 0)), -14.5, -18)
    beep = mix(*[(blade(1700, .12), 0, .09 * i) for i in range(3)])
    finish("Bag_Alert", mix((beep, 0, 0), (seg(GORE, 2.6, .3), -10, 0)), -16, -18)


if __name__ == "__main__":
    main()
    print(len(list(OUT.glob("*.wav"))))
