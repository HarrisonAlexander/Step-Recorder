"""Part 2 take: publish the part 1 recording as a video and a skill, then Claude Code builds a workbook with the skill.

    python take.py            rehearsal, a screenshot per beat in footage/dryrun
    python take.py --record   the take, filmed by Recordly and paced to vo/vo.json

Run with ../Excel-Training-Video/.venv. It uses part 1's take.py (screen, safeguards, Excel) with this film's folders.
Claude Code really runs here. It is told one thing the viewer does not see (FILMING): leave other windows alone, so the
user's own windows are never listed or captured on camera. Everything else it decides itself."""
import ctypes, json, os, shutil, subprocess, sys, time
from ctypes import wintypes
from pathlib import Path

HERE = Path(__file__).resolve().parent; HOME = Path.home()
sys.path.insert(0, str(HERE.parent / "Excel-Training-Video"))
import take as base                                             # noqa: E402  (refuses to run while Excel is open)
from take import rig, u, film, mark, snap, until, glide, front, hwnd, hwnd_any, wheel, typ, key, W, H, RECORD, ctl, undo, Abort  # noqa: E402

base.HERE = HERE; base.FOOT = HERE / "footage"; base.SNAP = base.FOOT / "dryrun"
base.DEMO = DEMO = HOME / "Documents" / "Step Recorder Publish Demo"
base.BOOK = BOOK = DEMO / "Sales summary.xlsx"
base.VO.clear(); base.VO.update({v["id"]: v["duration"] for v in json.loads((HERE / "vo" / "vo.json").read_text(encoding="utf-8"))})
VO = base.VO
rig.ENV["STEPREC_SETTINGS"] = str(DEMO / "demo.settings.json")
rig.REC = str(rig.ROOT / "app" / "steprec.exe")
SOURCE = HOME / "Documents" / "Step Recordings" / "2026-12-25 1521 chart-sales-data-from-the-web"
REC = DEMO / "Recordings" / SOURCE.name
SKILL = HOME / ".claude" / "skills" / "chart-sales-data-from-the-web"
WORK = DEMO / "Work"
ASK = "The workbook I have open is blank. Chart the sales data from the web in it. You can use my mouse and keyboard."

FILMING = "This session is being filmed. Do not list, name or capture any window other than the open Excel workbook, and do not take full-screen screenshots."

STAGE = set()                                                   # window handles of the terminal and the video player
_allowed = rig.allowed
rig.allowed = lambda h: _allowed(h) or u.GetAncestor(h, 2) in STAGE

def behind(h):
    """Put the backdrop directly behind this window, so nothing of the user's shows around it."""
    b = u.FindWindowW(None, "Demo backdrop")
    if not b: raise Abort("the backdrop is gone")
    u.SetWindowPos(b, h, 0, 0, 0, 0, 0x13); time.sleep(.1)

def quiet(sec):                                                 # hold while something else may move the mouse
    rig._last[0] = None; time.sleep(sec)

def visible_windows():
    out = set(); P = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(h, _):
        if u.IsWindowVisible(h) and u.GetWindowTextLengthW(h): out.add(h)
        return True
    u.EnumWindows(P(cb), 0); return out

def titled():
    """Terminal windows named Claude Code (ours is the one that appears after we start it)."""
    out = []; P = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(h, _):
        c = ctypes.create_unicode_buffer(60); t = ctypes.create_unicode_buffer(60); u.GetClassNameW(h, c, 60); u.GetWindowTextW(h, t, 60)
        if c.value == "CASCADIA_HOSTING_WINDOW_CLASS" and t.value == "Claude Code": out.append(h)
        return True
    u.EnumWindows(P(cb), 0); return out

def terminal():
    WORK.mkdir(); plugins = json.loads((HOME / ".claude" / "settings.json").read_text(encoding="utf-8-sig")).get("enabledPlugins", {})
    cfg = DEMO / "claude-film.json"
    cfg.write_text(json.dumps({"disableAllHooks": True, "enabledPlugins": {k: False for k in plugins}, "permissions": {"allow": ["Skill", "Read", "Glob", "PowerShell"]}}))
    ps = DEMO / "claude-film.ps1"
    ps.write_text(f"""Get-ChildItem env: | Where-Object Name -match '^(CLAUDE|NO_COLOR|FORCE_COLOR|STEPREC)' | Remove-Item
$env:CLAUDE_CODE_HIDE_ACCOUNT_INFO='1'; $env:COLORTERM='truecolor'; $env:PATH="{HOME}\\.claude\\skills\\step-recorder\\bin;$env:PATH"
Set-Location '{WORK}'; Clear-Host
claude --settings '{cfg}' --strict-mcp-config --permission-mode dontAsk --append-system-prompt '{FILMING}'
""")
    old = set(titled()); subprocess.Popen(f'wt.exe -w new --title "Claude Code" --suppressApplicationTitle pwsh -NoProfile -NoLogo -File "{ps}"')
    end = time.time() + 25; h = 0
    while not h and time.time() < end: time.sleep(.3); h = next(iter(set(titled()) - old), 0)
    if not h: raise RuntimeError("the terminal did not open")
    STAGE.add(h); undo.append(("Claude Code window", lambda: u.PostMessageW(h, 0x10, 0, 0)))
    time.sleep(10); u.SetWindowPos(h, 0, 330, 330, 1260, 690, 0x40); front(h)
    for _ in range(4):                                          # larger text
        u.keybd_event(0x11, 0x1D, 0, 0); u.keybd_event(0xBB, 0x0D, 0, 0); u.keybd_event(0xBB, 0x0D, 2, 0); u.keybd_event(0x11, 0x1D, 2, 0); time.sleep(.15)
    time.sleep(1); return h

def session():
    """The lines of the filmed Claude Code session's own log."""
    out = []
    for f in (HOME / ".claude" / "projects").glob("*Step-Recorder-Publish-Demo-Work/*.jsonl"):
        if f.stat().st_mtime < T0: continue
        for l in f.read_text(encoding="utf-8", errors="replace").splitlines():
            try: out.append(json.loads(l))
            except ValueError: pass
    return out
T0 = time.time()
def used(name):
    return any(c.get("type") == "tool_use" and c["name"] == name for m in session() if m.get("type") == "assistant" for c in m["message"]["content"])
def finished():
    a = [m for m in session() if m.get("type") == "assistant"]
    return bool(a) and a[-1]["message"].get("stop_reason") == "end_turn"
def ours(h):
    p = wintypes.DWORD(); u.GetWindowThreadProcessId(h, ctypes.byref(p)); e = rig.exe_of(p.value)
    return not h or h in STAGE or rig.allowed(h) or e in ("python.exe", "pwsh.exe", "conhost.exe", "openconsole.exe", "windowsterminal.exe")
def wait(cond, sec, what, stage=False):
    """stage: nobody but the demo should be active, so another window in front means the user is back: stop."""
    end = time.time() + sec; other = 0
    while not cond():
        other = other + 1 if stage and not ours(u.GetForegroundWindow()) else 0
        if other > 8: raise Abort("another window is in front: someone is using the PC")
        if time.time() > end: raise RuntimeError("timeout: " + what)
        time.sleep(.25)

def run():
    base.prepare()
    shutil.copytree(SOURCE, REC, ignore=shutil.ignore_patterns("*.mp4", "skill", "Training.html"))
    os.startfile(BOOK); xh = hwnd("Sales summary", "XLMAIN", timeout=40); p = wintypes.DWORD(); u.GetWindowThreadProcessId(xh, ctypes.byref(p)); base.XL[0] = p.value
    undo.append(("Excel closed", lambda: base.kill(base.XL[0])))
    time.sleep(4); u.ShowWindow(xh, 9); u.SetWindowPos(xh, 0, 32, 70, 1856, 1002, 0x40); time.sleep(1); front(xh); time.sleep(1)
    cover = base.patch(*base.account_strip(xh)); undo.append(("cover strip", cover.kill)); snap("excel-ready")
    strip = lambda on: u.ShowWindow(hwnd_any("tk"), 8 if on else 0)
    strip(False); u.ShowWindow(xh, 0)
    th = terminal(); snap("terminal-ready"); u.ShowWindow(th, 0)
    sh, pg = base.studio(); time.sleep(1.5)
    glide(960, 760); film.start()
    if RECORD: front(sh); rig._last[0] = rig.pos(); time.sleep(1)

    mark("intro"); pg.hover(".lib-item", hold=1.0); until("intro")
    mark("open"); pg.tap(".lib-item", after=1.4); glide(1000, 560); time.sleep(.6)
    for _ in range(4): wheel(-2, .06); time.sleep(.5)
    until("open")
    mark("publish"); pg.tap('[data-menu="publish"]', after=.8)
    for a in ("training", "video", "skill"): pg.hover(f'[data-action="{a}"]', hold=.9)
    until("publish")
    mark("video"); pg.tap('[data-action="video"]', after=1.0); pg.hover(".modal .seg button", nth=1, hold=.8); pg.hover(".modal .seg button", nth=0, hold=.8)
    until("video", -1.5); pg.tap(".modal .btn-primary", after=.6)
    mark("render"); glide(1100, 620); until("render")
    pg.wait("!document.querySelector('#btn-watch').hidden", 400); time.sleep(.5); mark("rendered"); time.sleep(1)
    before = visible_windows()
    mark("watch"); pg.tap("#btn-watch", after=.3); mark("player-asked")
    wait(lambda: visible_windows() - before, 25, "the video player"); time.sleep(2.5); vh = u.GetForegroundWindow()
    if vh not in visible_windows() - before: vh = next(iter(visible_windows() - before))
    STAGE.add(vh)                                               # not in undo: the user may open a video of their own in it later
    u.SetWindowPos(vh, 0, 160, 60, 1600, 960, 0x40); front(vh); time.sleep(.5); mark("player")
    for i in range(6): time.sleep(3); snap(f"player{i}")
    mark("player-end"); front(sh); behind(sh); u.PostMessageW(vh, 0x10, 0, 0); STAGE.discard(vh); time.sleep(1); front(sh); behind(sh)

    mark("skill"); pg.hover("#rec-title", hold=2.5); pg.tap('[data-menu="publish"]', after=.8); pg.hover('[data-action="skill"]', hold=.5); until("skill", -.6)
    pg.tap('[data-action="skill"]', after=.8)
    mark("install"); pg.hover("#sk-name", hold=1.0); pg.tap(".modal .check", rest=.5, after=.8); snap("skill-dialog")
    old = (SKILL / "SKILL.md").stat().st_mtime if SKILL.exists() else 0
    until("install", -1.2); pg.tap(".modal .btn-primary", after=.2)
    wait(lambda: (SKILL / "SKILL.md").exists() and (SKILL / "SKILL.md").stat().st_mtime > old, 30, "the skill"); time.sleep(2)
    g = rig.chrome((SKILL / "SKILL.md").as_uri(), port=9446, w=1500, h=1000, y=40); undo.append(("skill window", g.proc.kill))
    g.js("""(()=>{const s=document.createElement('style');s.textContent='body{margin:28px 48px;background:#fff}pre{white-space:pre-wrap!important;font:21px/1.5 Consolas!important;color:#1f2328}';document.head.append(s);return 1})()""")
    front(g.h); time.sleep(.8); rig._last[0] = None
    mark("inside"); glide(960, 560); time.sleep(1.4)
    for _ in range(9): wheel(-2, .05); time.sleep(.55)
    until("inside"); u.ShowWindow(xh, 8); front(xh); behind(xh); strip(True)       # Excel first: hiding the front window raises the user's own
    u.PostMessageW(g.h, 0x10, 0, 0); u.ShowWindow(sh, 0); time.sleep(.6); front(xh); behind(xh)
    mark("blank"); glide(700, 520); until("blank", -2.2); u.ShowWindow(th, 8); strip(False); strip(True); front(th); behind(xh); time.sleep(1.6)
    mark("ask"); x = 330 + 630; glide(x, 800); typ(ASK, 24); until("ask")
    key("enter"); quiet(.1); mark("finds")
    wait(lambda: used("Skill"), 90, "the skill to load", True); mark("skill-loaded"); quiet(3)
    wait(lambda: u.GetForegroundWindow() == xh or finished(), 240, "Excel to come forward", True)
    if u.GetForegroundWindow() != xh: raise RuntimeError("Claude finished without running the steps")
    mark("import")
    base.loaded(90); mark("build")
    wait(lambda: len(list_steprec()) <= 1, 120, "the replay to end", True); quiet(1.5); mark("replayed"); snap("replayed")
    front(xh); rig._last[0] = None; mark("result"); glide(1000, 700); time.sleep(1.2); glide(1130, 640); until("result")
    rig._last[0] = None; wait(finished, 240, "Claude to finish"); front(th); quiet(1); mark("check"); snap("summary"); glide(1000, 640); until("check")
    mark("recap"); front(xh); glide(1500, 900); time.sleep(VO["recap"] + 1.5 if RECORD else .5)
    mark("end-of-take"); time.sleep(1)
    print("tools used:", [(c["name"], str(c["input"])[:160]) for m in session() if m.get("type") == "assistant" for c in m["message"]["content"] if c.get("type") == "tool_use"])

def list_steprec():
    return [l for l in subprocess.run(["tasklist", "/fi", "imagename eq steprec.exe", "/nh"], capture_output=True, text=True).stdout.splitlines() if "steprec" in l.lower()]

if __name__ == "__main__":
    ok = False
    try: run(); ok = True
    except BaseException as e:
        print("FAILED:", repr(e), flush=True)
        try: base.ImageGrab.grab((0, 0, W, H)).save(base.SNAP / "zz-failed.png")
        except Exception: pass
        raise
    finally:
        film.stop(); base.restore(); print("take complete" if ok else "take did not finish", "- mouse and keyboard are free", flush=True)

