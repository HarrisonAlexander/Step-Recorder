"""Cleans Recordly's blue background off the frame edges, and adds zooms where Recordly's camera is still: footage/raw-recordly.mp4 -> footage/raw.mp4 (same length, same markers).
Times are this take's raw.mp4 seconds; a new take needs new ones."""
import shutil, subprocess
from pathlib import Path
import cv2, numpy as np
F = Path(__file__).parent / "footage"; SRC = F / "raw-recordly.mp4"; OUT = F / "raw.mp4"
ZOOMS = [(156.0, 195.6, (300, 320, 1320)),      # start, end, view (x, y, width): Claude Code
         (256.4, 264.6, (20, 250, 1060)),       # the PivotTable and its chart
         (265.2, 270.8, (300, 320, 1320))]      # Claude's summary
EASE = .7
if not SRC.exists(): shutil.move(OUT, SRC)
ease = lambda t: 0 if t <= 0 else 1 if t >= 1 else t * t * t * (t * (6 * t - 15) + 10)
v = cv2.VideoCapture(str(SRC)); fps = v.get(cv2.CAP_PROP_FPS)
p = subprocess.Popen(["ffmpeg", "-y", "-v", "error", "-f", "rawvideo", "-pix_fmt", "bgr24", "-s", "1920x1080", "-r", str(fps), "-i", "-",
    "-vf", "scale=out_color_matrix=bt709:out_range=tv", "-c:v", "libx264", "-preset", "slow", "-crf", "15", "-pix_fmt", "yuv420p",
    "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-movflags", "+faststart", str(OUT)], stdin=subprocess.PIPE)
def clean(f):
    """During a zoom Recordly can show 1-8 px of its background at an edge: repeat the picture's own edge there."""
    for turn in range(4):                                       # right edge, then the others by rotating
        s = f[:, -14:].astype(int); w = int(((s[..., 0] > 170) & (s[..., 0] - s[..., 2] > 110)).mean(0).__gt__(.5).sum())
        if w: f = f.copy(); f[:, -(w + 2):] = f[:, -(w + 3):-(w + 2)]
        f = np.rot90(f)
    return np.ascontiguousarray(f)
n = 0
while True:
    ok, f = v.read()
    if not ok: break
    f = clean(f); t = n / fps; n += 1
    for a, b, (x, y, w) in ZOOMS:
        k = ease((t - a) / EASE) * ease((b - t) / EASE)
        if k > 0:
            X, Y, z = x * k, y * k, 1920 / (1920 + (w - 1920) * k)
            f = cv2.warpAffine(f, np.float32([[z, 0, -X * z], [0, z, -Y * z]]), (1920, 1080), flags=cv2.INTER_LANCZOS4, borderMode=cv2.BORDER_REPLICATE)
    p.stdin.write(f.tobytes())
p.stdin.close(); assert p.wait() == 0; print(n, "frames ->", OUT)

