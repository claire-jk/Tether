"""支援中文的字型（優先用專案內的 Noto Sans TC）。"""
import functools
import glob
import os

from PIL import ImageFont

_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), *[".."] * 4))
_CAND = [os.path.join(_ROOT, "Assets/Font/NotoSansTC-VariableFont_wght.ttf"),
         *glob.glob("/usr/share/fonts/**/*CJK*", recursive=True)]


@functools.lru_cache
def font(size):
    for c in _CAND:
        if os.path.exists(c):
            return ImageFont.truetype(c, size)
    return ImageFont.load_default(size)
