---
name: step-recorder
description: Record what someone does in Windows applications as numbered steps with screenshots (and optional spoken narration) and turn it into a step-by-step guide (Guide.html), a video storyboard, or a draft agent skill, using the standalone steprec.exe (a psr.exe / Steps Recorder replacement with a tray app and a library of past recordings). Use when the user says "record my steps", "record what I do", "I'll show you how I do X", "make a how-to / training guide / work instructions", "document how to do X in <app>", "capture a repro", "narrate", "make a storyboard / tutorial video from a recording", "turn this recording into a skill", "open my recordings / the step recorder library", "psr", "Steps Recorder", or wants to learn how people work in an application to write training, documentation or a skill. Also: "enhance / improve this guide with AI", "make training / a quiz / a SCORM package", "practise this procedure", "assess / score my attempt", "replay / run this recording", "is this guide still current / verify it", "merge these recordings", "search my recordings for X", "export as Markdown", "make a tutorial video", "capture what the expert knows".
---

# Step Recorder (steprec.exe)

`steprec.exe` re-implements psr.exe / uireng.dll: mouse and keyboard hooks, native UI Automation
lookup of the control under the cursor, a screenshot of the application window per step with the
control outlined, optional microphone narration transcribed and attached to steps, and outputs:
**Guide.html** (step-by-step instructions), **Storyboard.html / storyboard.json** (tutorial video
plan), and **draft skills**. A tray app keeps a library of past recordings.

The executable ships inside this skill at `bin\steprec.exe`, relative to this skill's base
directory (shown as "Base directory for this skill" when the skill loads). Always build the path from
that directory. Never assume a fixed install location. It needs the .NET 9 Desktop Runtime. Every
command prints exactly one JSON object; `"ok": false` plus exit code 1 means failure (`error` says why).

```powershell
$rec = Join-Path '<skill base directory>' 'bin\steprec.exe'   # substitute the real base directory
```

## Before recording

Recording captures the user's screen, input and (only if asked) microphone. Start one only when the
user asked for it.
- Screenshots show the application window in use (`--capture window`, default), including its open
  menus; `--capture screen` takes the monitor, `--capture both` keeps both.
- Typed text is not recorded unless `--record-text` (needed when the guide must say what to type).
  Password fields are never read.
- Narration: `--audio` records the microphone; it is transcribed when the recording stops, locally
  by the built-in Whisper engine (`--transcriber local`, default; no Python needed, audio stays on the
  machine; `python` uses faster-whisper instead). Use
  `--transcriber openai` only if the user asks (it sends the audio to OpenAI). `--whisper-model
  small` is more accurate than the default `base`, and slower.
- `--pid <pid>` records one app only. `--title "How to ..."` names the guide.

## When the user records the task themselves: open the app

Launch the Step Recorder app prefilled, then let the user drive it:

```powershell
Start-Process $rec -ArgumentList @('app', '--title', '"How to submit an expense report"', '--record-text') -WindowStyle Minimized
# add '--audio' if they want to narrate, '--output', '"C:\path\folder"' to choose where it is saved
```

Tell them: press **Record** in the Step Recorder window, do the task (rest the cursor on each control
before clicking), use the floating toolbar to **Pause**, turn **Mic** on or off, add a **Comment**,
then press **Stop**. The guide opens by itself. When they say they are done, read the result:
`& $rec library` lists recordings newest first (`path`, `title`, `steps`); open
`<path>\steps.json` and `<path>\Guide.html`. The app also lives in the tray and in the Start menu as
"Step Recorder" (`& $rec install-shortcuts` creates the shortcuts if missing). If the app is already
running, launching it again just brings its window forward.

## When you control the recording

```powershell
& $rec start --output C:\path\task --title "How to ..." [--record-text] [--audio] [--pid N]
& $rec comment "Use the cost centre from your manager"   # a Note in the guide
& $rec why "Finance reconciles by cost centre"           # reason for the step just done
& $rec decision "Pick Travel for flights, Meals otherwise"  # marks it as a decision point
& $rec mic on ; & $rec mic off                           # narration on/off mid-recording
& $rec pause ; & $rec resume ; & $rec status
& $rec stop                                              # writes everything; may take a while when transcribing
```
Check `ok` after `start` (a session may already be running: stop it or use `--session <name>`).
If the app is open it shows the floating toolbar for recordings you start too.

## Output folder

| File | What it is |
|---|---|
| `Guide.html` | Self-contained guide: title, "before you start", numbered instructions with a focused screenshot and close-up per step, data tables for typed grids, narration quotes, notes. Prints to PDF. |
| `steps.json` | `schemaVersion` 2. Every step: `generatedInstruction`, `aiInstruction`, optional `instruction` (hand edit, wins), `why`, `expected`, `warning`, `decision`, `variant`, `hidden`, `redactions`, `annotations`, `narration`, `element` (name, controlTypeId, automationId, className, boundingRectangle, parent), `uiaStack`, `keyTokens`, `windowTitle`, `processName`, `screenshot`, `screenshotBounds`. Top level: `title`, `summary`, `audience`, `prerequisites`, `mistakes`, `glossary`, `parameters`, `tags`, `enhanced`, `verified`, `narration` segments. |
| `Training.html`, `*-scorm.zip`, `Tutorial.mp4`, `Guide.md`, `Storyboard.html` | Made on request (see above). |
| `narration.wav`, `narration.vtt` | With `--audio`: the recording and timed transcript (`[step N]` tags). |
| `Recording.mht`, `RecordingXML.xml`, `Recording.html` | psr-compatible formats. |
| `screenshots/` | One per step (`full/` with `--capture both`). |

## Knowledge transfer: from recording to training

The recording is the start. Typical flow with a subject-matter expert:

1. **Record** with narration (`--audio`) and `--record-text`. During the recording the toolbar's
   **Why…** and **Decision…** buttons attach the expert's reasons to the step just done (it turns amber
   after a choice until a reason is given).
2. **Enhance**: `& $rec enhance <recording>` sends the steps and redacted screenshots to the AI chosen in
   the app's Settings (`--engine claude-code|codex|claude-api|openai-api` overrides, also `--model`;
   `& $rec ai` shows which are set up, `& $rec ai test` tries one). It writes
   `aiInstruction` per step (hand-written `instruction` still wins), fills empty `why`, `expected`,
   `warning`, `decision`, the recording's `summary`, `audience`, `prerequisites`, `mistakes`, `glossary`,
   `tags`, `parameters` (typed values that change per run) and **suggested** `redactions` (areas that
   look personal or confidential). Existing content is kept unless `--overwrite`. Tell the user it
   sends the screenshots (redacted) and the step text to Claude before running it. Redactions cover
   pixels only: typed text, window titles, notes and narration are text, and `--no-typed-text` keeps
   them on the machine (typing steps then keep their generated wording).
3. **Review** in the Step Recorder app (Studio window): edit wording, reorder/merge/hide steps, accept or
   remove suggested redactions, draw boxes/arrows/labels, edit inputs. Or edit `steps.json` and run
   `& $rec guide <recording>`. `& $rec redact <recording> --burn` writes redactions into the files.
4. **Publish**:
   - `Guide.html` (always current after edits), `& $rec export <recording> --format md` (Guide.md + images).
   - `& $rec train <recording> [--scorm] [--pass 80]`: `Training.html` (Learn with the control highlighted,
     a quiz: click-the-spot, next step, put in order, why; flashcards) and a SCORM 1.2 zip for an LMS.
   - `& $rec video <recording> [--voice tts|narration|none] [--size 1920x1080]`: `Tutorial.mp4` (needs ffmpeg).
   - `& $rec skill <recording> --name n [--install]`: a skill with Inputs, the procedure, and `procedure.json`.
5. **Practise and assess**: `& $rec practice <recording> [--assess]` opens a coach panel and outlines the
   next control in the real application; it moves on when the learner does the step. With `--assess` the
   attempt is recorded and scored (`Assessment.html`). `& $rec assess <reference> <attempt>` scores any
   two recordings (matched / out of order / missed / extra).
6. **Keep it current**: `& $rec verify <recording>` (app running) checks each control can still be found and
   flags a changed app version. `& $rec replay <recording|skill dir> --param name=value ... [--dry-run]`
   runs the procedure in the live app (real mouse and keyboard; Esc stops it; it stops at the first control
   it cannot find) and marks it verified when every step ran. Ask before replaying: it takes over the input.
7. **Find and combine**: `& $rec search "<words>"` searches every recording (titles, steps, reasons, notes,
   narration, typed text). `& $rec merge <main> <other>... --output <dir>` makes one procedure: shared steps
   once, steps only one recording has labelled as that variant ("Only when: ...").

## Turning a recording into things

- **Refine the guide.** Edit `steps.json`: set `instruction` on vague steps (markup: `**UI name**`,
  `` `typed text` ``, `[[Ctrl+S]]`), `"hidden": true` on noise, fix `title`. Then `& $rec guide <recording>`.
- **Storyboard for a tutorial video.** `& $rec storyboard <recording>` writes `Storyboard.html`
  (shots with frame, on-screen action, voiceover, caption, camera direction, timing) and
  `storyboard.json` (the same with normalized zoom rectangles and cursor positions, for video tools
  such as HyperFrames). Voiceover uses the recorded narration when there is some.
- **Make a skill.** `& $rec skill <recording> [--name my-skill] [--install]` writes
  `<recording>\skill\<name>\SKILL.md`, `procedure.json` (for `steprec replay`) and `reference/`
  (redacted screenshots, Guide.html); typed values that are parameters appear as `{name}` inputs;
  `--install` also copies it to `~/.claude/skills`. The draft has the procedure, data tables,
  narration, notes, and a UI Automation table (Name, ControlType, AutomationId, ClassName) per step.
  Then improve it with the user: turn recorded values into inputs, add checks and failure handling,
  remove session-specific details, and tighten the description so it triggers correctly.
- **Narration recorded separately** (e.g. on a phone): `& $rec narrate <recording> --audio-file f.m4a [--offset <sec after the recording started>]`.
- **Library.** `& $rec library` lists past recordings; `& $rec library add <folder>` adds one made elsewhere.
  The app's library window does the same with buttons (Open guide, Make storyboard, Make skill, Rename, Delete).

Defaults come from a settings file (`& $rec settings` shows which one and its values; the user's
is `%APPDATA%\StepRecorder\settings.json`, created with `& $rec settings init --user`). Flags override it;
`--no-record-text` / `--no-audio` turn off settings that are on.

Other options: `--session`, `--no-screenshots`, `--max-screenshots <n>`, `--all-screens`,
`--no-highlight`, `--format png`, `--quality`, `--duration <sec>` / `--max-steps <n>` (auto-stop),
`record` (foreground). psr syntax works too: `/start /output x.zip /sc 0 /maxsc 25 /recordpid N`, `/stop`.

## Limits

- Input into elevated (admin) windows is invisible unless steprec also runs elevated (UIPI), as with psr.
- Controls are identified from where the cursor rested before a click; very fast clicks fall back to
  a lookup after the click. Click screenshots are taken before the application reacts (the open menu
  with the item being chosen); typing and scrolling are captured just after. `--no-pre-click` (or
  `"preClickScreenshots": false`) captures clicks afterwards instead.
- Instructions are English and generated from UI Automation data; unnamed custom-drawn controls
  become "the highlighted area of the <app> window". Rewrite those in `steps.json`.
- Narration is attached by timing (speech just before an action goes with it) and can be misheard, so check
  it. The user can retype it on each step in the Studio; that also updates the transcript. Editing
  `steps.json` directly, change both the step's `narration` and the matching text in the top-level `narration` list.
  Local transcription downloads the model on first use and runs on the CPU here.
- The exe is locked while a recording or the app runs; close them before reinstalling the skill.
- Replay and practice find controls again by UI Automation id or name; custom-drawn controls without
  names fall back to the recorded position in the window. Replay cannot type text that was not recorded.
  It prefers the window whose title matches the recording, and it stops (`not-found`, `not-in-front`,
  `covered`) rather than send input anywhere else. Before replaying, close other documents in that
  program, or make sure the recorded window title is the one open.
- Screenshots taken after a click (when pre-click capture was off) do not show menus that closed; the
  quiz's click-the-spot questions for those steps are not meaningful: hide them in the Studio.
