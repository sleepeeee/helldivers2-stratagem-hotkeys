# -*- coding: utf-8 -*-
"""開發用：畫程式圖示 data/app.ico（黃底黑箭頭，自己畫的）。"""
from pathlib import Path
from PIL import Image, ImageDraw
S = 1024
im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
d.rounded_rectangle((40, 40, S - 40, S - 40), 210, fill="#14171A", outline="#FFE300", width=56)
d.polygon([(512, 190), (770, 470), (610, 470), (610, 640), (414, 640), (414, 470), (254, 470)], fill="#FFE300")
d.rounded_rectangle((290, 720, 734, 812), 40, fill="#FFE300")
im.save(Path(__file__).resolve().parents[1] / "data" / "app.ico", sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)])
