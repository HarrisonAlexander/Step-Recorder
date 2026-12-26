"""Puts the intro's music in front of the track: the 472 frames before beat 128 (the breakdown), joined on the beat.
Reads public/audio/bgm.mp3, writes public/audio/bgm-with-intro.wav (not in git: run this once after cloning)."""
import re, subprocess
from pathlib import Path
import numpy as np
A = Path(__file__).parent / "public/audio"; SR = 48000
INTRO = int(re.search(r"INTRO = (\d+)", (A.parent.parent / "src/timeline.ts").read_text(encoding="utf-8"))[1])
x = np.frombuffer(subprocess.check_output(["ffmpeg","-v","error","-i",str(A/"bgm.mp3"),"-ac","2","-ar",str(SR),"-f","f32le","-"]), np.float32).reshape(-1, 2)
n, end, f = round(INTRO/30*SR), round(128*.4918*SR), int(.012*SR)      # end = the sample that lines up with the track's own start
y = np.zeros((n + len(x), 2), np.float32); y[:n+f] = x[end-n:end+f]
r = np.linspace(0, 1, f)[:, None] * np.pi/2; y[n:n+f] *= np.cos(r); h = x.copy(); h[:f] *= np.sin(r); y[n:] += h
subprocess.run(["ffmpeg","-v","error","-y","-f","f32le","-ar",str(SR),"-ac","2","-i","-","-c:a","pcm_s16le",str(A/"bgm-with-intro.wav")], input=np.clip(y, -1, 1).tobytes(), check=True)
