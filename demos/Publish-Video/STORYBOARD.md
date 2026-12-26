# Part 2: publish a recording, and let an agent use it

**Follows** `demos/Excel-Training-Video` (part 1: record the task). **Viewer:** someone who has watched part 1.
**Goal:** they can publish a tutorial video and an agent skill, and have seen the skill build a workbook.
Uses a copy of the part 1 recording in its own demo library. Words are in `vo/narration.json`.

| Chapter | Beats | On screen |
|---|---|---|
| Cover | intro, open | Step Recorder with the 13-step recording |
| 1 Make a tutorial video | publish, video, render, watch | Publish > Tutorial video > Make video; the wait is cut; Watch video plays the result |
| 2 Make an agent skill | skill, install, inside | Publish > Agent skill > Install into Claude Code; SKILL.md |
| 3 Let the agent do it | blank, ask, finds, import, build, result, check | Blank workbook beside Claude Code; one plain request; Excel builds itself |
| Recap | recap | Recap card and sign-off |

## Rules for this film

- The workbook must really be built by Claude running the skill. If a take fails, film again; never fake it.
- Waits are cut or sped up, and the final report says which.
- Keep out of shot: the Office account badge, Claude Code's account line, the user's own recordings and folders.
- Totals to check against the source file: Food and beverages 56,144.84 (highest), Health and beauty 49,193.74 (lowest), all 322,966.75.

## Check in rehearsal

- Replay may press Insert before the table has loaded (it waits 0.6 s between steps). `--delay` slows it down.
- The skill runs `steprec.exe` from the installed step-recorder skill, which is the 2026-12-22 build.
- SKILL.md lists window titles as programs ("From Web is installed and open"): SkillWriter.cs uses the title, not the program.
- Rendering the tutorial video took 100 s here; the result is 100 s long.
