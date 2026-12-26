"""Shorten long pauses in each voice line, trim the tail, level all lines together, and remap word times.
Writes public/audio/vo/<id>.wav and src/vo.json."""
import json, subprocess
from pathlib import Path
import numpy as np
H = Path(__file__).parent; OUT = H.parent / "public/audio/vo"; OUT.mkdir(parents=True, exist_ok=True)
W = json.loads((H / "words.json").read_text(encoding="utf-8")); SR = 48000
CAP, INNER = .46, .2      # longest pause after punctuation / inside a phrase
res, allx = {}, []
for k, v in W.items():
    x = np.frombuffer(subprocess.check_output(["ffmpeg","-v","error","-i",str(H/f"{k}.mp3"),"-ac","1","-ar",str(SR),"-f","f32le","-"]), np.float32).copy()
    n = SR // 100; e = np.array([np.sqrt((x[i:i+n]**2).mean()) for i in range(0, len(x)-n, n)]); quiet = e < 0.008
    runs, i = [], 0
    while i < len(quiet):
        if quiet[i]:
            j = i
            while j < len(quiet) and quiet[j]: j += 1
            runs.append((i/100, j/100)); i = j
        else: i += 1
    cuts = []
    for a, b in runs:
        if b >= len(quiet)/100 - .02: cuts.append((a + .15, len(x)/SR)); continue
        before = [w for w in v["words"] if w["s"] < (a+b)/2]
        cap = CAP if before and before[-1]["w"][-1] in ".,:" else INNER
        if a < .02: cuts.append((0, max(0, b - .03))); continue
        if b - a > cap: m = (a+b)/2; d = (b-a-cap)/2; cuts.append((m-d, m+d))
    keep = np.ones(len(x), bool)
    for a, b in cuts: keep[int(a*SR):int(b*SR)] = False
    y = x.copy()
    for a, b in cuts:                       # 6 ms fades at each join
        f = int(.006*SR); ia, ib = int(a*SR), int(b*SR)
        if ia > f: y[ia-f:ia] *= np.linspace(1, 0, f)
        if ib + f < len(y): y[ib:ib+f] *= np.linspace(0, 1, f)
    y = y[keep]
    m = lambda t: round(t - sum(max(0, min(t, b) - a) for a, b in cuts if a < t), 3)
    res[k] = {"dur": round(len(y)/SR, 3), "words": [{"w": w["w"], "s": m(w["s"]), "e": m(w["e"])} for w in v["words"]]}
    allx.append((k, y))
g = .11 / np.sqrt((np.concatenate([y[np.abs(y) > .01] for _, y in allx])**2).mean())
TRIM = {"studio": .78}     # lines read louder than their neighbours
for k, y in allx:
    subprocess.run(["ffmpeg","-v","error","-y","-f","f32le","-ar",str(SR),"-ac","1","-i","-","-af",f"volume={g*TRIM.get(k,1):.3f},alimiter=limit=0.8:level=false","-c:a","pcm_s16le",str(OUT/f"{k}.wav")], input=y.astype(np.float32).tobytes(), check=True)
(H.parent/"src/vo.json").write_text(json.dumps(res, indent=1), encoding="utf-8")
print("gain", round(float(g),2), {k: v["dur"] for k, v in res.items()}, sum(v["dur"] for v in res.values()))
