<p align="center">
  <img src="./assets/readme/hero.webp" width="100%" alt="Step Recorder. You do the task once. It does the explaining. A red record button sends light out to a guide, a quiz and an agent skill.">
</p>

<p align="center">
  <b>Step Recorder turns a task you do in Windows into a guide, a training module, a tutorial video and a skill an AI agent can run.</b><br>
  A standalone replacement for Windows Steps Recorder (<code>psr.exe</code>), which Microsoft is <a href="https://support.microsoft.com/en-us/windows/apps/steps-recorder-deprecation">phasing out</a>.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-111318?style=flat-square" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/.NET-9-4c8dff?style=flat-square" alt=".NET 9">
  <img src="https://img.shields.io/badge/C%23-WinForms%20%2B%20WebView2-4c8dff?style=flat-square" alt="C# with WinForms and WebView2">
  <img src="https://img.shields.io/badge/CLI-JSON%20output-111318?style=flat-square" alt="Command line with JSON output">
  <img src="https://img.shields.io/badge/speech--to--text-on%20your%20PC-dc2626?style=flat-square" alt="Speech to text runs on your PC">
</p>

<p align="center">
  <a href="#watch-the-film">Film</a> ·
  <a href="#what-you-get">What you get</a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="#how-it-works">How it works</a> ·
  <a href="#command-line">Command line</a> ·
  <a href="#inside-psrexe">Inside psr.exe</a>
</p>

## Watch the film

<p align="center">
  <a href="./assets/readme/step-recorder-film.mp4">
    <img src="./assets/readme/film-preview.gif" width="100%" alt="Silent preview of the film: 13 steps are captured in Excel, a reason is added, the recording is published, and Claude repeats the task from the skill.">
  </a>
</p>

<p align="center">
  <b><a href="./assets/readme/step-recorder-film.mp4">▶ Play the film with sound</a></b> (1:43) ·
  <a href="./demos/Promo-Video/renders/Step%20Recorder%20Promo.mp4">1080p version</a>
</p>

One person charts 1,000 rows of sales data in Excel while Step Recorder watches. The recording becomes a skill. Claude then loads that skill, takes the mouse, and builds the same chart in a blank workbook.

<p align="center">
  <img src="./assets/readme/same-result.webp" width="100%" alt="Side by side: the chart a person made once and the chart Claude made after. Both took 13 steps and both total 322966.749.">
</p>

<p align="center"><sub>A real run. The film cuts the waits and speeds up the footage.</sub></p>

## What you get

<p align="center">
  <img src="./assets/readme/outputs.webp" width="100%" alt="One recording, six ways to publish it: training, SCORM, video, storyboard, skill and Markdown.">
</p>

Press Stop and `Guide.html` is already written. The other formats are one click away in the Publish menu.

<table>
  <tr>
    <td width="50%" valign="top">
      <img src="./assets/readme/proof-guide.webp" alt="Guide step 8, Click the OK button, with the reason: A thousand rows is too many to read. A PivotTable adds them up."><br>
      <b>Guide</b><br>Numbered steps, a screenshot and close-up of each control, and the reason behind the step.
    </td>
    <td width="50%" valign="top">
      <img src="./assets/readme/proof-training.webp" alt="Quiz question: Click where you would click to select the Data tab. The answer is marked correct."><br>
      <b>Training module</b><br>Learn mode, flashcards, and a quiz answered on the real screenshot. Exports to SCORM 1.2 for an LMS.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <img src="./assets/readme/proof-video.webp" alt="Tutorial video frame, step 2 of 13: Click the From Web button."><br>
      <b>Tutorial video</b><br>An MP4 that zooms to each control, with captions and either your narration or a Windows voice.
    </td>
    <td width="50%" valign="top">
      <img src="./assets/readme/proof-skill.webp" alt="SKILL.md listing the recorded procedure, including the reason attached to step 8."><br>
      <b>Agent skill</b><br><code>SKILL.md</code> plus a replayable <code>procedure.json</code>, with typed values turned into inputs.
    </td>
  </tr>
</table>

The [recording behind the film](./demos/chart-sales-data) is in this repository, with its guide, training module, tutorial video and skill. Download a page and open it in your browser to try it.

### Capture the part a screenshot misses

<p align="center">
  <img src="./assets/readme/why.webp" width="100%" alt="A screenshot shows what. An expert knows why. The recording toolbar has Pause, Mic, Comment, Why, Decision and Stop.">
</p>

A small toolbar stays with you while you work. Use **Why…** to give the reason for a step and **Decision…** to explain a choice, or turn on the microphone and talk. After a choice, the Why button turns amber until you give the reason.

### Edit it in the Studio

<p align="center">
  <img src="./assets/readme/studio.webp" width="100%" alt="The Studio: a library of recordings, editable steps beside their screenshots, redaction and annotation tools, and the open Publish menu.">
</p>

Reword, reorder, merge or hide steps. Cover private details, and add boxes, arrows and labels. **Enhance with AI** can draft clearer wording, prerequisites, common mistakes and suggested redactions. It never overwrites what a person wrote.

### Keep it useful

| | |
|---|---|
| **Practice** | Coaches a learner in the real app, outlining the next control and moving on as they work. |
| **Assess** | Scores an attempt against the original: done, out of order, missed or extra. |
| **Replay** | Runs the procedure in the live app with real input. <kbd>Esc</kbd> stops it. |
| **Verify** | Checks that the recorded controls still exist and flags a changed app version. |
| **Merge** | Combines several recordings into one procedure with "only when" variants. |
| **Search** | Looks through every recording's steps, reasons, notes and narration. |

## Quick start

You need Windows 10 or 11 (x64) and the [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0). Tutorial videos also need [ffmpeg](https://ffmpeg.org/).

1. Clone or download this repository.
2. Double-click **`Start Step Recorder.cmd`**.
3. Choose **New recording**, give it a title, and do the task.
4. Press **Stop**. The recording is saved to your library with its guide.

> [!TIP]
> Rest the cursor on each control for a moment before you click. That is how Step Recorder identifies it.

### Give the skill to Claude Code

```powershell
.\build.ps1 -Install    # tests, builds, and installs to ~\.claude\skills\step-recorder
```

This needs the .NET 9 SDK. To skip the build, copy the `skill\step-recorder` folder into `~\.claude\skills\`. Then ask Claude to "record my steps" or "turn this recording into a skill".

## How it works

```mermaid
flowchart LR
    A["You do the task"] --> B["Mouse and keyboard hooks"]
    A --> C["Microphone (optional)"]
    B --> D["UI Automation names the control"]
    B --> E["Screenshot of the app window"]
    C --> F["Whisper, on this PC"]
    D --> G[("steps.json")]
    E --> G
    F --> G
    G --> H["Studio and AI enhance"]
    H --> G
    G --> I["Guide, training, SCORM, video, storyboard, Markdown"]
    G --> J["Agent skill"]
    J --> K["Replay in the live app"]
```

Each click is matched to the control under the cursor through Windows UI Automation, so a step reads "Click the **From Web** button" and not "click at 412, 180". Everything is saved in `steps.json`, and every output is built from that file.

### What stays private

- **Typed text** is recorded only if you ask for it. Password fields are never read.
- **Narration** is transcribed on your PC by the built-in Whisper engine. The speech model (148 MB) downloads once, on first use.
- **Pause** stops capture until you resume.
- **Enhance with AI** sends step text and redacted screenshots to the AI you chose. `--no-typed-text` keeps typed text, window titles, notes and narration on your PC.
- **Redactions** cover pixels in screenshots, not text. `steprec redact <rec> --burn` writes them into the image files.

## Command line

You can record, publish and replay without opening the app. Session commands print one JSON object, so scripts and agents can drive them.

```powershell
$rec = ".\app\steprec.exe"

& $rec start --output C:\temp\task --title "How to submit an expense report" --record-text --audio
& $rec why "Finance reconciles by cost centre"
& $rec stop

& $rec train C:\temp\task --scorm
& $rec skill C:\temp\task --install
```

<details>
<summary><b>All commands</b></summary>
<br>

| Command | What it does |
|---|---|
| `start`, `stop`, `pause`, `resume`, `status` | Control a recording. |
| `comment`, `why`, `decision`, `warning`, `expected` | Attach knowledge while recording. |
| `mic on`, `mic off` | Turn narration on or off mid-recording. |
| `app` | Open the tray app and Studio. |
| `library` | List past recordings, or add one with `library add <rec>`. |
| `enhance <rec>` | Rewrite unclear steps and fill in reasons, pitfalls, glossary and inputs. Works with Claude Code, Codex, or a Claude or OpenAI API key. |
| `guide <rec>` | Rebuild `Guide.html` after editing `steps.json`. |
| `train <rec> [--scorm]` | Make `Training.html`, and a SCORM 1.2 package. |
| `video <rec>` | Make `Tutorial.mp4`. |
| `storyboard <rec>` | Make a shot list for editing a video by hand. |
| `skill <rec> [--install]` | Make an agent skill. |
| `export <rec> --format md` | Make `Guide.md` with images. |
| `practice <rec> [--assess]` | Coach a learner in the live app. |
| `assess <ref> <attempt>` | Score one recording against another. |
| `replay <rec or skill> --param k=v` | Run the procedure. Add `--dry-run` to check it first. |
| `verify <rec>` | Check the controls in the installed app. |
| `merge <a> <b> --output <dir>` | Combine recordings. |
| `search <words>` | Search every recording. |
| `redact <rec> --burn` | Write redactions into the screenshot files. |
| `narrate <rec> --audio-file <f>` | Add narration recorded separately. |
| `ai test` | Check which AI is set up. |
| `settings` | Show the settings in use and where they come from. |

Run `steprec --help` for every option. The original `psr` switches, such as `/start /output x.zip` and `/stop`, also work.

</details>

<details>
<summary><b>Settings</b></summary>
<br>

`steprec.exe` reads the first file it finds:

1. `%STEPREC_SETTINGS%`
2. `steprec.settings.json` next to the exe
3. `%APPDATA%\StepRecorder\settings.json`

It is JSON with `//` comments and covers folders, screenshots, narration, transcription and the AI engine. Create a commented template with `steprec settings init`. Command-line flags override it.

The copy in `app\` uses its own session, so it can run beside the copy an agent uses.

</details>

<details>
<summary><b>Build, sign and deploy</b></summary>
<br>

| Command | Result |
|---|---|
| `.\build.ps1` | Runs the tests, then updates the exe in `app\` and in the skill. |
| `.\build.ps1 -SelfContained` | Bundles .NET, so the target PC needs no runtime. |
| `.\build.ps1 -WithModel` | Adds the speech model for PCs without internet. |
| `.\build.ps1 -Sign -CertThumbprint <sha1>` | Signs the exe. |

Exit Step Recorder before building, because a running exe can't be replaced.

> [!IMPORTANT]
> Sign the exe before rolling it out to a team. Endpoint protection is quick to block unsigned programs that install keyboard and mouse hooks.

</details>

<details>
<summary><b>Repository layout</b></summary>
<br>

```text
app/                    standalone app and its settings
skill/step-recorder/    agent skill, with its own steprec.exe
src/StepRecorder/       C# source and the Studio page
tests/                  xUnit tests
demos/                  the demo recording, films and their build scripts
docs/playbook.html      recipes for passing on what experts know
build.ps1               test, build, sign, install
```

</details>

## Inside psr.exe

<p align="center">
  <img src="./assets/readme/teardown.webp" width="100%" alt="psr.exe, taken apart: an illustrated exploded view of a recording device.">
</p>

Step Recorder was written from scratch, guided by static analysis of `psr.exe` 10.0.26100.8521 and `uireng.dll`. It has no dependency on either file.

- **The program you see is only a shell.** Recording lives in `uireng.dll`, behind 12 exported functions.
- **It listens with a hook thread**, using `SetWindowsHookExW`, raw input and `SetWinEventHook`.
- **Each step keeps its place in the interface**, as a stack of UI Automation ancestors.
- **Sentences come from templates**, such as `User left click on "%ws" in "%ws"`.

<details>
<summary><b>Findings and evidence</b></summary>
<br>

| Finding | Evidence |
|---|---|
| `psr.exe` is only the UI and command line. The engine's exports include `UirInitializeEngine`, `UirStartRecordingSession`, `UirPause/Resume/StopRecordingSession`, `UirWriteRecordedActionListXml`, `UirWriteRecordedActionAndCommentListMht` and `UirOutCreateOutputFile` | psr.exe import table |
| Capture uses `CHookEngine::InstallHooks/HookThreadProc` with `SetWindowsHookExW`, plus raw input and `SetWinEventHook` | uireng.dll imports and strings |
| Each step stores `<UIAStack><Level>AutomationId:…, ClassName:…, ControlType:…, FrameworkId:…, Name:…, LocalizedControlType:…, BoundingRectangle:…</Level>` | uireng.dll format strings |
| Screenshots use GDI `BitBlt`, are saved through GDI+, and are named `screenshot%04d.<ext>` | uireng.dll imports and strings |
| Step text has template variants for double, right and middle click, drag, wheel and keyboard input | uireng.dll.mui |
| XML layout is `Report/UserActionData/RecordSession/EachAction` with `Description`, `Action`, `CursorCoordsXY`, `ScreenshotFileName`, `ActionCount`, `MissedActionCount` | uireng.dll strings |
| Flags: `/start /stop /output /sc /maxsc /sketch /slides /gui /arcxml /arcmht /arcetl /noarc /recordpid /waitonpid /stopevent /exitonsave /maxlogsize` | psr.exe strings and MUI errors |

</details>

## Limits

- Windows hides input to administrator windows unless Step Recorder also runs as administrator.
- MHT and XML files follow psr's structure but are not byte-identical to it.
- Touch and pen gestures, psr's slideshow view, ETL output and its drag-to-select comment tool are not included.
- Replay uses the real mouse and keyboard. It stops at the first control it can't find.

---

<p align="center">
  <img src="https://img.shields.io/badge/record%20once-reuse%20everywhere-dc2626?style=flat-square" alt="Record once, reuse everywhere"><br>
  <sub>Interface images are captures of the real app. The photographic scenes were generated with Nano Banana 3; <a href="./assets/readme/source">prompts and layouts</a> are in the repository.</sub>
</p>
