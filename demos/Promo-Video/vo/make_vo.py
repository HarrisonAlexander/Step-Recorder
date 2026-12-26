"""Voice narration.json with ElevenLabs (same voice and settings as the two training videos).
python make_vo.py [id ...]   needs ELEVENLABS_API_KEY. Writes <id>.mp3 and timings to words.json."""
import base64, json, os, subprocess, sys
from pathlib import Path
import requests
H = Path(__file__).parent
V = "o2DGhBiPl3h1XgXonocO"
lines = json.loads((H / "narration.json").read_text(encoding="utf-8"))
only = set(sys.argv[1:])
out = {}
for i, l in enumerate(lines):
    mp3, al = H / f"{l['id']}.mp3", H / f"{l['id']}.json"
    if not mp3.exists() or l["id"] in only:
        r = requests.post(f"https://api.elevenlabs.io/v1/text-to-speech/{V}/with-timestamps?output_format=mp3_44100_128",
            headers={"xi-api-key": os.environ["ELEVENLABS_API_KEY"]}, timeout=120,
            json={"text": l["text"], "model_id": "eleven_multilingual_v2",
                  "voice_settings": {"stability": .5, "similarity_boost": .8, "style": .15, "speed": 1.0},
                  "previous_text": lines[i-1]["text"] if i else None,
                  "next_text": lines[i+1]["text"] if i + 1 < len(lines) else None})
        r.raise_for_status(); d = r.json()
        mp3.write_bytes(base64.b64decode(d["audio_base64"]))
        al.write_text(json.dumps(d["alignment"]), encoding="utf-8")
    a = json.loads(al.read_text(encoding="utf-8"))
    words, cur = [], None
    for c, s, e in zip(a["characters"], a["character_start_times_seconds"], a["character_end_times_seconds"]):
        if c.isspace(): cur = None; continue
        if cur is None: cur = {"w": "", "s": round(s, 3)}; words.append(cur)
        cur["w"] += c; cur["e"] = round(e, 3)
    dur = float(subprocess.check_output(["ffprobe","-v","error","-show_entries","format=duration","-of","csv=p=0",str(mp3)]))
    out[l["id"]] = {"dur": round(dur, 3), "words": words}
(H / "words.json").write_text(json.dumps(out, indent=1), encoding="utf-8")
print({k: (v["dur"], v["words"][-1]["e"]) for k, v in out.items()}, sum(v["dur"] for v in out.values()))
