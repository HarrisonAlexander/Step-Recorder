"""A plain gradient that hides the desktop behind the demo windows. Kill the process to remove it."""
import ctypes, tkinter as tk
from PIL import Image, ImageTk
import numpy as np
ctypes.windll.shcore.SetProcessDpiAwareness(2)
W, H = 3440, 1392
y, x = np.mgrid[0:H, 0:W].astype(float); k = np.clip((x / W + y / H) / 2, 0, 1)[..., None]
g = np.array([30, 41, 66]) * (1 - k) + np.array([13, 17, 28]) * k
g += 26 * np.exp(-(((x - W * .5) / 900) ** 2 + ((y - 250) / 520) ** 2))[..., None] * np.array([.6, .8, 1.3])
r = tk.Tk(); r.title("Demo backdrop"); r.overrideredirect(True); r.geometry(f"{W}x{H}+0+0")
im = ImageTk.PhotoImage(Image.fromarray((g + np.random.rand(H, W, 1)).clip(0, 255).astype("uint8")))
tk.Label(r, image=im, bd=0).pack(); r.lift(); r.mainloop()
