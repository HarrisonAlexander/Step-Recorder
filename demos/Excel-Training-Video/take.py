"""The take: Step Recorder records an Excel task while Recordly films the screen.

    python take.py            rehearsal: drives everything, no filming, a screenshot per beat in footage/dryrun
    python take.py --record   the take: Recordly films the primary monitor, paced to vo/vo.json

It uses the real mouse and keyboard (rig.py from demos/Video). Moving the mouse stops it.
For the run: primary monitor at 1920x1080, taskbar hidden, the tray copy of Step Recorder closed. All undone at the end."""
import atexit, ctypes, json, os, re, shutil, subprocess, sys, time
from ctypes import wintypes
from pathlib import Path

HERE = Path(__file__).parent; ROOT = HERE.parent.parent
RECORD = "--record" in sys.argv
FOOT = HERE / "footage"; SNAP = FOOT / "dryrun"
DEMO = Path.home() / "Documents" / "Step Recorder Excel Demo"
BOOK = DEMO / "Sales report.xlsx"
CTL = os.environ.get("RECORDLY_CTL", r"recordly-ctl.cmd")
URL = "https://raw.githubusercontent.com/plotly/datasets/master/supermarket_Sales.csv"
TITLE = "How to chart sales data from the web"
WHY = "A thousand rows is too many to read. A PivotTable adds them up."
W, H = 1920, 1080

# ---------------------------------------------------------------- screen (before rig is imported: it reads the metrics)
u32 = ctypes.WinDLL("user32")
try: ctypes.windll.shcore.SetProcessDpiAwareness(2)
except OSError: pass

class DEVMODE(ctypes.Structure):
    _fields_ = [("name", ctypes.c_wchar * 32), ("spec", wintypes.WORD), ("drv", wintypes.WORD), ("size", wintypes.WORD), ("extra", wintypes.WORD),
                ("fields", wintypes.DWORD), ("x", ctypes.c_long), ("y", ctypes.c_long), ("orient", wintypes.DWORD), ("fixed", wintypes.DWORD),
                ("color", ctypes.c_short), ("duplex", ctypes.c_short), ("yres", ctypes.c_short), ("tt", ctypes.c_short), ("collate", ctypes.c_short),
                ("form", ctypes.c_wchar * 32), ("logpix", wintypes.WORD), ("bpp", wintypes.DWORD), ("w", wintypes.DWORD), ("h", wintypes.DWORD),
                ("flags", wintypes.DWORD), ("hz", wintypes.DWORD)] + [(f"r{i}", wintypes.DWORD) for i in range(8)]

class MONINFO(ctypes.Structure):
    _fields_ = [("cb", wintypes.DWORD), ("mon", wintypes.RECT), ("work", wintypes.RECT), ("flags", wintypes.DWORD), ("dev", ctypes.c_wchar * 32)]

def primary():
    u32.MonitorFromPoint.restype = ctypes.c_void_p; u32.MonitorFromPoint.argtypes = [wintypes.POINT, wintypes.DWORD]
    u32.GetMonitorInfoW.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
    mi = MONINFO(); mi.cb = ctypes.sizeof(mi); u32.GetMonitorInfoW(u32.MonitorFromPoint(wintypes.POINT(5, 5), 1), ctypes.byref(mi)); return mi.dev

DEV = primary()
undo = []
@atexit.register
def restore():
    while undo:
        name, fn = undo.pop()
        try: fn(); print("restored:", name, flush=True)
        except Exception as e: print("COULD NOT RESTORE", name, repr(e), flush=True)

def set_screen():
    dm = DEVMODE(); dm.size = ctypes.sizeof(dm); u32.EnumDisplaySettingsW(DEV, -1, ctypes.byref(dm))
    if (dm.w, dm.h) == (W, H): return
    print(f"screen {DEV}: {dm.w}x{dm.h} -> {W}x{H}")
    dm.w, dm.h, dm.fields = W, H, 0x80000 | 0x100000
    undo.append(("screen", lambda: u32.ChangeDisplaySettingsExW(DEV, None, None, 0, None)))   # back to the saved mode
    r = u32.ChangeDisplaySettingsExW(DEV, ctypes.byref(dm), None, 4, None)                     # 4: temporary, nothing saved
    if r: raise SystemExit(f"could not set {W}x{H} ({r})")
    time.sleep(4)

if subprocess.run(["tasklist", "/fi", "imagename eq EXCEL.EXE", "/nh"], capture_output=True, text=True).stdout.lower().count("excel.exe"):
    raise SystemExit("Excel is open. Close it first, so no workbook of yours is touched.")

sys.path.insert(0, str(ROOT / "demos" / "Video"))
import rig                                                    # noqa: E402  (metrics are re-read below)
import uiautomation as auto                                   # noqa: E402
from PIL import ImageGrab                                     # noqa: E402
from rig import u, glide, click, key, typ, wheel, hwnd, front, win, tap, center, rect, Page, Abort   # noqa: E402

rig.ENV = dict(os.environ, STEPREC_SETTINGS=str(DEMO / "demo.settings.json"),
               WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS="--remote-debugging-port=9335 --remote-allow-origins=*")   # 9333 is Recordly's
rig.REC = str(HERE / ".build" / "steprec.exe")                 # built from this source: typed text keeps shifted symbols (: _ @)
_allowed = rig.allowed
def allowed(h):
    pid = wintypes.DWORD(); u.GetWindowThreadProcessId(h, ctypes.byref(pid)); e = rig.exe_of(pid.value)
    return _allowed(h) or e == "excel.exe" or e.startswith("microsoft.mashup")
rig.allowed = allowed


# ---------------------------------------------------------------- filming
VO = {v["id"]: v["duration"] for v in json.loads((HERE / "vo" / "vo.json").read_text(encoding="utf-8"))}

def ctl(*a, check=True):
    r = subprocess.run(["cmd", "/c", CTL, *a], capture_output=True, text=True, timeout=90)
    print("  recordly:", (r.stdout + r.stderr).strip().replace("\n", " | "), flush=True)
    if check and r.returncode: raise Abort(f"recordly-ctl {a[0]} failed")
    return r.returncode

class Film:
    log = []; t0 = 0.0; marks = {}; on = False; n = 0
    def now(self): return round(time.perf_counter() - self.t0, 3)
    def start(self):
        if RECORD: ctl("select", "primary"); ctl("start"); self.on = True
        self.t0 = time.perf_counter()
    def mark(self, name, rect=None):
        self.marks[name] = self.now(); print(f"{self.now():7.2f}  {name}", flush=True); self.snap(name)
    def snap(self, name):
        if not RECORD: ImageGrab.grab((0, 0, W, H)).save(SNAP / f"{self.n:02d}-{name}.png"); self.n += 1
    def stop(self):
        self.marks["_stop"] = self.now()
        if self.on: self.on = False; ctl("stop", check=False)
        (FOOT / ("markers-driver.json" if RECORD else "markers-dry.json")).write_text(json.dumps(self.marks, indent=1))
film = Film(); rig.film = film; mark, snap = film.mark, film.snap

def until(id, extra=0.5):
    """Hold until the line has been spoken (skipped in a rehearsal)."""
    if RECORD:
        while film.now() < film.marks[id] + VO[id] + extra: rig.hands_off(); time.sleep(.05)
    else: time.sleep(.4); snap(id + "~end")


# ---------------------------------------------------------------- finding Excel's controls
IUIA = auto.uiautomation._AutomationClient.instance().IUIAutomation
def windows_of(pid):
    out = []
    P = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(h, _):
        p = wintypes.DWORD(); u.GetWindowThreadProcessId(h, ctypes.byref(p))
        if u.IsWindowVisible(h) and (p.value == pid or rig.exe_of(p.value).startswith("microsoft.mashup")): out.append(h)
        return True
    u.EnumWindows(P(cb), 0)
    kids = []                                                   # the ribbon can drop out of the main window's tree: search its own window too
    def kid(h, _):
        c = ctypes.create_unicode_buffer(60); u.GetClassNameW(h, c, 60)
        if c.value.startswith("NetUI") and u.IsWindowVisible(h): kids.append(h)
        return True
    for h in list(out): u.EnumChildWindows(h, P(kid), 0)
    return out + kids

def dump(names):
    """Why a control was not found: every match with its state, per window."""
    for h in windows_of(XL[0]):
        c = ctypes.create_unicode_buffer(99); u.GetClassNameW(h, c, 99); print("window", h, c.value)
        try:
            a = IUIA.ElementFromHandle(h).FindAll(7, IUIA.CreateTrueCondition()); print("  elements", a.Length)
            for i in range(a.Length):
                e = a.GetElement(i); n = e.CurrentName or ""
                if any(x.lower() in n.lower() for x in names) or e.CurrentControlType == 50019: print("  ", repr(n), e.CurrentControlType, "off" if e.CurrentIsOffscreen else "on", box(e))
        except Exception as x: print("  error", repr(x))

def look(names, types=None, timeout=10, enabled=False):
    """First on-screen control of Excel with one of these names (UI Automation control types: 50000 button...)."""
    names = [names] if isinstance(names, str) else names; types = [types] if isinstance(types, int) else types
    end = time.time() + timeout
    while True:
        for h in windows_of(XL[0]):
            for n in names:
                try:
                    a = IUIA.ElementFromHandle(h).FindAll(7, IUIA.CreatePropertyCondition(30005, n))
                    for i in range(a.Length):
                        e = a.GetElement(i); r = e.CurrentBoundingRectangle
                        if e.CurrentIsOffscreen or r.right <= r.left or types and e.CurrentControlType not in types: continue
                        if enabled and not e.CurrentIsEnabled: continue
                        return e
                except Exception: pass                          # the window closed meanwhile
        if time.time() > end: dump(names); raise RuntimeError(f"not found in Excel: {names}")
        time.sleep(.2)
def box(e): r = e.CurrentBoundingRectangle; return r.left, r.top, r.right - r.left, r.bottom - r.top
def press(e, fx=.5, **k): x, y, w, h = box(e); click(int(x + w * fx), y + h // 2, what=e.CurrentName, **k)
def rest_on(e, hold=.6): x, y, w, h = box(e); glide(x + w // 2, y + h // 2); time.sleep(hold)

def loaded(timeout=60):
    """Wait for the imported table, by the sheet Excel names after the query."""
    end = time.time() + timeout
    while time.time() < end:
        for h in windows_of(XL[0]):
            try:
                a = IUIA.ElementFromHandle(h).FindAll(4, IUIA.CreateTrueCondition())
                names = {a.GetElement(i).CurrentName or "" for i in range(a.Length)}
                if any(n.startswith(("Table Design", "1,000 rows loaded")) for n in names): return
            except Exception: pass
        time.sleep(.5)
    print("names seen:", sorted(names)[:200]); raise RuntimeError("the table did not load")
def tip():
    """Close Excel's teaching tip if one shows (without the mouse, so it is not recorded as a step)."""
    try: e = look("Got it", 50000, 2)
    except RuntimeError: return
    import comtypes.gen.UIAutomationClient as C
    e.GetCurrentPattern(10000).QueryInterface(C.IUIAutomationInvokePattern).Invoke(); print("closed a teaching tip")

def kill(p): subprocess.run(["taskkill", "/pid", str(p), "/t", "/f"], capture_output=True)
def patch(x, y, w, h):
    """Cover the Office account name and photo with a small strip in the title bar's own colour."""
    c = "#%02x%02x%02x" % ImageGrab.grab((x - 6, y + 4, x - 5, y + 5)).getpixel((0, 0))[:3]
    code = ("import tkinter as t,ctypes;ctypes.windll.shcore.SetProcessDpiAwareness(2);r=t.Tk();r.overrideredirect(1);r.attributes('-topmost',1);"
            f"r.configure(bg='{c}');r.geometry('{w}x{h}+{x}+{y}');r.mainloop()")
    p = subprocess.Popen([sys.executable, "-c", code], creationflags=0x08000000); time.sleep(1); return p


# ---------------------------------------------------------------- stage
XL = [0]
def studio():
    try: h = hwnd("Step Recorder", timeout=.5)
    except RuntimeError:
        subprocess.Popen([rig.REC, "app"], env=rig.ENV, creationflags=0x08000000); h = hwnd("Step Recorder", timeout=25); time.sleep(2)
    u.ShowWindow(h, 9); u.SetWindowPos(h, 0, 160, 60, 1600, 960, 0x0040); front(h)
    return h, Page(9335, "app.steprec").bind(h)

def prepare():
    shutil.rmtree(SNAP, ignore_errors=True); SNAP.mkdir(parents=True, exist_ok=True)
    shutil.rmtree(DEMO, ignore_errors=True); DEMO.mkdir(parents=True)       # this script's own folder
    (DEMO / "demo.settings.json").write_text(json.dumps(dict(recordingsFolder=str(DEMO / "Recordings"), libraryFile=str(DEMO / "library.json"),
        session="exceldemo", recordText=False, narrate=False, openGuideWhenDone=False), indent=2))
    tray = [l for l in subprocess.run(["powershell", "-NoProfile", "-c", "(Get-Process steprec -EA 0).Path"], capture_output=True, text=True).stdout.splitlines() if l.strip()]
    if tray:
        def back():
            subprocess.run(["taskkill", "/im", "steprec.exe", "/f"], capture_output=True)
            subprocess.Popen([tray[0].strip(), "app"], creationflags=0x08000000 | 0x8, stdin=-3, stdout=-3, stderr=-3)
        undo.append(("tray Step Recorder", back))
        subprocess.run(["taskkill", "/im", "steprec.exe", "/f"], capture_output=True)
    subprocess.run(["powershell", "-NoProfile", "-c",
        f"$x=New-Object -ComObject Excel.Application;$x.DisplayAlerts=$false;$w=$x.Workbooks.Add();$w.SaveAs('{BOOK}',51);$w.Close($false);$x.Quit();"
        "[void][Runtime.InteropServices.Marshal]::ReleaseComObject($x)"], check=True, timeout=90)
    if RECORD:
        if ctl("status", check=False) == 3:
            subprocess.Popen(["cmd", "/c", CTL, "launch"], creationflags=0x08000000, stdin=-3, stdout=-3, stderr=-3)   # detached from our pipes
            for _ in range(30):
                time.sleep(1)
                if ctl("status", check=False) == 0: break
            else: raise SystemExit("Recordly did not start")
    set_screen()
    rig.W, rig.H, rig.SX, rig.SY = W, H, 0, 0
    rig.VX, rig.VY, rig.VW, rig.VH = (u.GetSystemMetrics(i) for i in (76, 77, 78, 79))
    for cls in ("Shell_TrayWnd",):
        t = u.FindWindowW(cls, None); u.ShowWindow(t, 0); undo.append(("taskbar", lambda t=t: u.ShowWindow(t, 5)))
    fl = []
    P = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def flow(h, _):
        q = wintypes.DWORD(); u.GetWindowThreadProcessId(h, ctypes.byref(q))
        if u.IsWindowVisible(h) and rig.exe_of(q.value) == "wispr flow.exe": fl.append(h)
        return True
    u.EnumWindows(P(flow), 0)                                                 # its small bar floats over every window
    for h in fl: u.ShowWindow(h, 0)
    if fl: undo.append(("Wispr Flow bar", lambda: [u.ShowWindow(h, 8) for h in fl]))
    rig.countdown(8 if "--quick" not in sys.argv else 4)                     # also raises the backdrop
    undo.append(("backdrop", lambda: u.PostMessageW(u.FindWindowW(None, "Demo backdrop"), 0x10, 0, 0)))

def open_excel():
    os.startfile(BOOK)
    h = hwnd("Sales report", "XLMAIN", timeout=40); p = wintypes.DWORD(); u.GetWindowThreadProcessId(h, ctypes.byref(p)); XL[0] = p.value
    undo.append(("Excel closed", lambda: kill(XL[0])))                       # only the instance this script opened
    time.sleep(3); u.ShowWindow(h, 9); u.SetWindowPos(h, 0, 32, 70, 1856, 1002, 0x0040); time.sleep(1); front(h); return h

def account_strip(xh):
    """The account photo: left of the window buttons in the title bar (seen in rehearsal)."""
    r = wintypes.RECT(); u.GetWindowRect(xh, ctypes.byref(r)); return r.right - 200, r.top + 8, 48, 34

# ---------------------------------------------------------------- the take
def run():
    prepare()
    sh, pg = studio(); time.sleep(1)
    xh = open_excel(); strip = account_strip(xh); print("account strip:", strip)
    cover = patch(*strip) if strip else None
    if cover: undo.append(("cover strip", cover.kill))
    elif RECORD: raise Abort("the Office account was not found in Excel's title bar, so it can't be covered")
    snap("excel-ready"); front(sh)
    if cover: u.ShowWindow(hwnd_any("tk"), 0)
    glide(960, 700); film.start()
    if RECORD: front(sh); rig._last[0] = rig.pos(); time.sleep(1)

    mark("intro"); pg.hover("h1", hold=1.2); until("intro")
    mark("task"); front(xh)
    if cover: u.ShowWindow(hwnd_any("tk"), 8)
    glide(620, 520); until("task")
    mark("new"); front(sh)
    if cover: u.ShowWindow(hwnd_any("tk"), 0)
    time.sleep(.6); pg.tap("#btn-new", after=1.0); typ(TITLE, 20); until("new")
    mark("typed"); pg.tap(".modal .check", text="Record typed text", rest=.6, after=1.2); snap("dialog")
    pg.hover(".modal .btn-record", hold=.2); until("typed", 0)
    pg.tap(".modal .btn-record", after=.2)
    th = hwnd("Step Recorder: How", timeout=20); tb = win(th); front(xh)
    if cover: u.ShowWindow(hwnd_any("tk"), 8)
    time.sleep(.8)
    B = lambda n: tb.ButtonControl(RegexName=n)
    mark("toolbar")
    for b in ("Pause", "Comment", "Why", "Stop"): glide(*center(B(b + ".*"))); time.sleep(.7)
    until("toolbar")

    mark("from-web"); press(look("Data", 50019), after=1.0); snap("data-tab")
    rest_on(look("From Web", [50000, 50031, 50011]), .5); until("from-web", 0)
    press(look("From Web", [50000, 50031, 50011]), after=1.5)
    mark("url"); ok = look("OK", 50000, 20); snap("web-dialog")
    typ(URL, 26); time.sleep(.8); snap("url-typed"); until("url", 0)
    press(ok, after=1.0)
    mark("url-sent"); load = look("Load", [50000, 50031, 50011], 60, enabled=True); time.sleep(1.5)
    mark("load"); x, y, w, h = box(load); glide(x - 250, y - 330); time.sleep(1.4); until("load", -1.2); press(load, fx=.35, after=.5)
    mark("load-sent"); loaded(); time.sleep(1.5); tip(); time.sleep(1)
    mark("loaded"); glide(700, 560); time.sleep(1.2); glide(1080, 620); until("loaded")

    mark("pivot"); press(look("Insert", 50019), after=1.0); snap("insert-tab")
    pv = look("PivotTable", [50000, 50031, 50011]); x, y, w, h = box(pv); click(x + w // 2, y + min(h // 2, 26), after=1.4)
    ok = look("OK", 50000, 15); snap("pivot-dialog"); time.sleep(1.2); press(ok, rest=.8, after=2.0); until("pivot")
    mark("why"); tap(B("Why.*"), rest=.8, after=.3); rig.ask("Why this step?", WHY, 20); until("why"); front(xh)
    mark("fields"); press(look("Product line", [50002, 50024, 50007]), after=1.6); snap("field1")
    press(look("Total", [50002, 50024, 50007]), after=1.8); until("fields")
    mark("chart"); press(look("Insert", 50019), after=1.0)
    press(look(["Insert Column or Bar Chart", "Column or Bar Chart", "Insert Column Chart"]), after=1.2); snap("gallery")
    press(look("Clustered Column"), rest=.7, after=2.5); until("chart")
    mark("read"); snap("chart-made"); glide(1000, 640); time.sleep(1.0); glide(1120, 660); until("read")
    mark("stop"); tap(B("Stop"), rest=.9, after=.1); u.ShowWindow(xh, 0)
    if cover: cover.kill()
    until("stop", 0)

    mark("saving"); end = time.time() + 60
    while not list(DEMO.glob("Recordings/*/Guide.html")):
        if time.time() > end: raise RuntimeError("no guide")
        time.sleep(.3)
    hwnd("Step Recorder", timeout=30); time.sleep(2.5)
    rec = next(DEMO.glob("Recordings/*/Guide.html")).parent
    subprocess.run([rig.REC, "train", str(rec)], env=rig.ENV, capture_output=True)
    print("recording:", rec, "steps:", len(json.loads((rec / "steps.json").read_text(encoding="utf-8-sig"))["steps"]))
    u.ShowWindow(xh, 0)                                                       # Excel off the stage
    g = rig.chrome((rec / "Guide.html").as_uri(), port=9444, w=1500, h=1040, y=20); undo.append(("guide window", g.proc.kill))
    front(g.h); time.sleep(1.5); rig._last[0] = None
    mark("guide"); glide(960, 640); time.sleep(1.2)
    for _ in range(5): wheel(-2, .06); time.sleep(.45)
    g.scroll(".why", ms=1200); g.hover(".why", hold=1.0); until("guide")
    u.PostMessageW(g.h, 0x10, 0, 0); time.sleep(.6)
    sh, pg = studio(); mark("studio")
    if not pg.js("!!S.cur"): pg.tap(".lib-item", after=1.4)
    else: pg.hover(".lib-item", hold=.6)
    pg.hover(".step .instr-view", nth=1, hold=1.6); pg.hover('.step [aria-label="Toggle hidden"]', nth=1, hold=1.4)
    pg.hover('.step [data-tool="redact"]', nth=0, hold=1.2); until("studio")
    mark("training"); pg.tap('[data-menu="publish"]', after=.8); pg.hover('[data-action="training"]', hold=1.2); snap("publish")
    mark("training-open"); t = rig.chrome((rec / "Training.html").as_uri(), port=9445, w=1500, h=1040, y=20); undo.append(("training window", t.proc.kill))
    front(t.h); time.sleep(1.2); mark("training-shown")
    t.tap("#go", after=1.4); t.tap("#next", after=1.2); t.tap('[data-tab="quiz"]', after=1.8); until("training")
    mark("recap"); glide(1500, 900); time.sleep(VO["recap"] + 1.5 if RECORD else .5)
    mark("end-of-take"); time.sleep(1)

def hwnd_any(title):
    """Like hwnd(), but finds hidden windows too."""
    return u.FindWindowW("TkTopLevel", title)

if __name__ == "__main__":
    ok = False
    try: run(); ok = True
    except BaseException as e:
        print("FAILED:", repr(e), flush=True)
        try: ImageGrab.grab((0, 0, W, H)).save(SNAP / "zz-failed.png")
        except Exception: pass
        raise
    finally:
        film.stop(); restore(); print("take complete" if ok else "take did not finish", "- mouse and keyboard are free", flush=True)
