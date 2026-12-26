# Step Recorder promo: brief, look and storyboard

**Brief.** Record a task once in Windows; get a guide, a training module, a tutorial video and an AI skill from the same recording.
For people who are asked "how do you do this?" again and again. 1920x1080, 30 fps, about 103 s (16 s intro + 88 s film), voice + music + sound effects.

| Need | Decision |
|---|---|
| Combine both demo videos | One story: the Excel recording (video 1) becomes the publish outputs and Claude's run (video 2) |
| End to end | Record, why, guide, Studio, publish, training, video, skill, Claude doing it, same result |
| Real product | Studio, guide and quiz are 2x captures of the real pages; footage is from the two demo recordings |
| Honest | Claude's run is labelled "real run, waits cut, sped up"; SKILL.md lines are shortened, not invented |
| Kept off screen | Claude Code header (plan, folder), status line, notification popup |

**Look.** Studio's own dark theme: #111318, #181b22, ink #e8eaef, accent #4c8dff, record red #dc2626, Segoe UI Variable. The red record dot is the thread.

| Beat | Shot | Picture | Motion source |
|---|---|---|---|
| intro (32 beats) | Why it exists | Microsoft's own deprecation page, "deprecation" marked, down to the old tool's phased-out banner; the window lifts off, becomes steprec.exe, grows into the Studio; steps turn into training and a skill | HyperFrames, `intro/` |
| 0 | Hook | Spoken words over dimmed Excel | blur-slide |
| 14 | Brand | Record dot, wordmark, one line | own |
| 26 | Record | New recording dialog, click, red iris, work, 13 screenshots pile up on half beats | own |
| 44 | Why | The "Why this step?" box, the reason typed large | own |
| 54 | Guide | Pile deals into the real guide, scroll, stop on the reason | deck-deal-flyin |
| 76 | Studio | Reword, reorder, redact | own |
| 89 | Publish | The real Publish menu, six outputs, three chosen | own |
| 98 | Training | Quiz question answered on the screenshot | own |
| 104 | Video | The Tutorial.mp4 the app rendered | own |
| 110 | Skill | SKILL.md writes itself | own |
| 120 | Ask | The request typed into Claude Code | own |
| 128 | Agent | Music lifts; skill loads, Claude builds the workbook | own |
| 146 | Result | You and Claude side by side: steps, chart, total | own |
| 158 | Outro | Everything one recording made, around the wordmark | outro-group-photo-launch |

Music: "House Vibez" (Lily J, Mixkit free licence), 122 BPM. Effects: Freesound CC0, see `public/audio/sfx/FREESOUND-CREDITS.md`.
The intro plays on the track's own breakdown (beats 96-128); `python music.py` builds that file (needed once after cloning). The track is not in the repository: download it from https://mixkit.co and save it as `public/audio/bgm.mp3` first.
Source shown in the intro: support.microsoft.com/en-us/windows/apps/steps-recorder-deprecation, captured 2026-12-26 with `node capture/deprecation.mjs`.
Voice note: never start a line with "Polish"; the voice reads the capital as the nationality.
Build: `python vo/tighten.py`, then `node render.mjs` (add shot names to redo only those, `intro` also renders the HyperFrames project again; writes the versions with and without music).
