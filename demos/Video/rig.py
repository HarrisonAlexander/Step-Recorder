"""Filming rig for the Step Recorder demo: real mouse and keyboard input, a fixed 16:9 stage captured
by ffmpeg, and a log of marks and clicks (seconds from the first captured frame) that edit.py uses.

It takes over the mouse and keyboard. Safeguards: it stops when someone moves the mouse, and it only
clicks or types into the demo's own windows (Step Recorder, Notepad, its clean Chrome, its console)."""
import ctypes, json, math, os, random, shutil, subprocess, threading, time
from ctypes import wintypes
from pathlib import Path

import uiautomation as auto
import websocket
from urllib.request import urlopen

HERE = Path(__file__).parent
ROOT = HERE.parent.parent
OUT = HERE / "build" / "takes"; OUT.mkdir(parents=True, exist_ok=True)
DEMO = Path.home() / "Documents" / "Step Recorder Demo"
TEAM = Path.home() / "Documents" / "Team Notes"
REC = str(ROOT / "app" / "steprec.exe")
ENV = dict(os.environ, STEPREC_SETTINGS=str(DEMO / "demo.settings.json"),
           WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS="--remote-debugging-port=9333 --remote-allow-origins=*")
u = ctypes.WinDLL("user32", use_last_error=True)
u.SetWindowPos.argtypes = [ctypes.c_void_p, ctypes.c_void_p] + [ctypes.c_int] * 4 + [ctypes.c_uint]
try: ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception: pass
auto.SetGlobalSearchTimeout(8)

W, H = 2432, 1368                           # 16:9 above the taskbar of a 3440x1440 monitor
SX = (u.GetSystemMetrics(0) - W) // 2     # the recorder's toolbar opens top centre, so centre the stage
SY = 0


# ---------------------------------------------------------------- capture and log
class Film:
    def __init__(self):
        self.p = None; self.t0 = 0.0; self.log = []

    def start(self, name):
        self.name = name; self.log = []
        self.err = open(OUT / f"{name}.ffmpeg.log", "wb")
        self.p = subprocess.Popen(
            ["ffmpeg", "-y", "-loglevel", "info", "-f", "lavfi", "-i",
             f"ddagrab=output_idx=0:framerate=30:offset_x={SX}:offset_y={SY}:video_size={W}x{H}:draw_mouse=0,hwdownload,format=bgra",
             "-c:v", "libx264", "-preset", "veryfast", "-crf", "14", "-pix_fmt", "yuv444p", str(OUT / f"{name}.mkv")],
            stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=self.err)
        # Sync: cover the stage with green, note when it goes away; edit.py finds that frame.
        import tkinter as tk
        r = tk.Tk(); r.overrideredirect(True); r.attributes("-topmost", True); r.configure(bg="#00ff00")
        r.geometry(f"{W}x{H}+{SX}+{SY}"); r.update()
        end = time.perf_counter() + 2.5
        while time.perf_counter() < end: r.update(); time.sleep(0.02)
        r.destroy(); self.t0 = time.perf_counter()
        for x, y in ((SX + 10, 700), (SX + W - 10, 700), (SX + 300, H - 20)):      # nothing of the user's may show
            t = ctypes.create_unicode_buffer(99); u.GetWindowTextW(u.GetAncestor(u.WindowFromPoint(wintypes.POINT(x, y)), 2), t, 99)
            if t.value != "Demo backdrop": raise Abort(f"the backdrop is not up (found {t.value!r})")
        self.cur = []; threading.Thread(target=self._cursor, args=(self.p,), daemon=True).start(); time.sleep(0.6)

    def _cursor(self, p):
        class CI(ctypes.Structure): _fields_ = [("cb", wintypes.DWORD), ("flags", wintypes.DWORD), ("h", wintypes.HANDLE), ("pt", wintypes.POINT)]
        u.LoadCursorW.restype = wintypes.HANDLE
        names = {u.LoadCursorW(None, ctypes.c_void_p(i)): n for i, n in ((32512, "arrow"), (32513, "ibeam"), (32649, "hand"), (32514, "arrow"))}
        while self.p is p:
            c = CI(); c.cb = ctypes.sizeof(CI); u.GetCursorInfo(ctypes.byref(c))
            row = [self.now(), c.pt.x - SX, c.pt.y - SY, names.get(c.h, "arrow") if c.flags & 1 else "none"]
            if not self.cur or row[1:] != self.cur[-1][1:]: self.cur.append(row)
            time.sleep(0.01)

    def now(self): return round(time.perf_counter() - self.t0, 3)

    def mark(self, name, rect=None):
        e = {"t": self.now(), "mark": name}
        if rect: e["rect"] = [rect[0] - SX, rect[1] - SY, rect[2], rect[3]]
        self.log.append(e); print(e, flush=True)

    def stop(self):
        if not self.p: return
        time.sleep(0.5)
        self.p.stdin.write(b"q"); self.p.stdin.flush(); self.p.wait(60); self.p = None
        (OUT / f"{self.name}.json").write_text(json.dumps({"log": self.log, "cursor": self.cur}), encoding="utf-8")


film = Film()
mark = film.mark


# ---------------------------------------------------------------- safeguards
class Abort(RuntimeError): pass
OURS = set()                       # pids this rig started (Chrome, console)
_last = [None]                     # where the rig last put the cursor

def exe_of(pid):
    k = ctypes.windll.kernel32; h = k.OpenProcess(0x1000, False, pid)
    if not h: return ""
    b = ctypes.create_unicode_buffer(500); n = wintypes.DWORD(500)
    k.QueryFullProcessImageNameW(h, 0, b, ctypes.byref(n)); k.CloseHandle(h)
    return os.path.basename(b.value).lower()

def allowed(h):
    pid = wintypes.DWORD(); u.GetWindowThreadProcessId(h, ctypes.byref(pid))
    return pid.value in OURS or exe_of(pid.value) in ("steprec.exe", "notepad.exe", "pickerhost.exe", "msedgewebview2.exe")

def hands_off():
    if _last[0]:
        x, y = pos()
        if math.hypot(x - _last[0][0], y - _last[0][1]) > 25: raise Abort(f"someone moved the mouse ({x},{y} vs {_last[0]})")

def check_click(x, y):
    h = u.WindowFromPoint(wintypes.POINT(int(x), int(y)))
    if not allowed(h): raise Abort(f"the window at {x},{y} is not part of the demo")

def check_keys():
    hands_off(); h = u.GetForegroundWindow()
    if not allowed(h): raise Abort("the active window is not part of the demo")

def countdown(sec=5):
    import tkinter as tk
    r = tk.Tk(); r.overrideredirect(True); r.attributes("-topmost", True); r.configure(bg="#14171f")
    r.geometry(f"760x220+{SX + W // 2 - 380}+{H // 2 - 110}")
    l = tk.Label(r, fg="#fff", bg="#14171f", font=("Segoe UI Semibold", 22), justify="center"); l.pack(expand=True)
    for i in range(sec, 0, -1):
        l.config(text=f"Filming the Step Recorder demo in {i}\nHands off, please. Move the mouse to stop."); r.update(); time.sleep(1)
    r.destroy(); time.sleep(0.3); backdrop(); time.sleep(0.3)


# ---------------------------------------------------------------- input
def pos():
    p = wintypes.POINT(); u.GetCursorPos(ctypes.byref(p)); return p.x, p.y

VX, VY, VW, VH = (u.GetSystemMetrics(i) for i in (76, 77, 78, 79))
def move(x, y):
    """A real absolute mouse move (SetCursorPos alone does not count as input to WinUI menus)."""
    u.mouse_event(0x8000 | 0x4000 | 1, int(((x - VX) * 65536 + 32768) / VW), int(((y - VY) * 65536 + 32768) / VH), 0, 0)

def glide(x, y, speed=1500):
    hands_off(); x0, y0 = pos(); d = math.hypot(x - x0, y - y0)
    if d < 2: return
    T = max(0.28, min(1.0, d / speed + 0.2)); t0 = time.perf_counter()
    bow = min(40, d * 0.06) * random.choice((-1, 1))          # a slight arc, like a hand
    while True:
        k = min(1, (time.perf_counter() - t0) / T); e = k * k * k * (k * (6 * k - 15) + 10)
        off = math.sin(math.pi * e) * bow
        move(int(x0 + (x - x0) * e - (y - y0) / d * off), int(y0 + (y - y0) * e + (x - x0) / d * off))
        if k >= 1: time.sleep(0.02); _last[0] = pos(); return
        time.sleep(0.008)

def down(): u.mouse_event(2, 0, 0, 0, 0)
def up(): u.mouse_event(4, 0, 0, 0, 0)

def click(x, y, rest=0.35, after=0.5, what=""):
    glide(x, y); time.sleep(rest)
    film.log.append({"t": film.now(), "click": [int(x) - SX, int(y) - SY], "what": what})
    hands_off(); check_click(x, y); down(); time.sleep(0.07); up(); time.sleep(after)

def drag(x1, y1, x2, y2, T=0.8, after=0.4):
    glide(x1, y1); time.sleep(0.2); check_click(x1, y1); down(); t0 = time.perf_counter()
    while True:
        k = min(1, (time.perf_counter() - t0) / T); e = k * k * (3 - 2 * k)
        move(int(x1 + (x2 - x1) * e), int(y1 + (y2 - y1) * e))
        if k >= 1: break
        time.sleep(0.012)
    _last[0] = pos(); time.sleep(0.15); up(); time.sleep(after)

def wheel(notches, gap=0.12):
    check_click(*pos())
    for _ in range(abs(notches)):
        u.mouse_event(0x0800, 0, 0, ctypes.c_uint32(120 if notches > 0 else -120).value, 0); time.sleep(gap)

VK = dict(enter=0x0D, esc=0x1B, tab=9, ctrl=0x11, shift=0x10, alt=0x12, home=0x24, end=0x23, win=0x5B, delete=0x2E, down=0x28, up=0x26)
def key(*names, after=0.15):
    check_keys(); ks = [VK.get(n) or ord(n.upper()) for n in names]
    for k in ks: u.keybd_event(k, u.MapVirtualKeyW(k, 0), 0, 0); time.sleep(0.02)
    for k in reversed(ks): u.keybd_event(k, u.MapVirtualKeyW(k, 0), 2, 0)
    time.sleep(after)

def typ(s, cps=16):
    for c in s:
        check_keys(); k = u.VkKeyScanW(ord(c)); vk, sh = k & 0xFF, (k >> 8) & 1
        if sh: u.keybd_event(0x10, 0x2A, 0, 0)
        sc = u.MapVirtualKeyW(vk, 0); u.keybd_event(vk, sc, 0, 0); u.keybd_event(vk, sc, 2, 0)
        if sh: u.keybd_event(0x10, 0x2A, 2, 0)
        time.sleep(random.uniform(0.6, 1.4) / cps)


# ---------------------------------------------------------------- windows
def rect(c):
    r = c.BoundingRectangle; return r.left, r.top, r.width(), r.height()
def center(c):
    x, y, w, h = rect(c); return x + w // 2, y + h // 2
def tap(c, **k): click(*center(c), what=k.pop("what", c.Name), **k)

def hwnd(title=None, cls=None, timeout=10):
    """Visible top-level window whose title contains `title` / class is `cls`."""
    end = time.time() + timeout; found = []
    P = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(h, _):
        if u.IsWindowVisible(h):
            t = ctypes.create_unicode_buffer(300); u.GetWindowTextW(h, t, 300)
            c = ctypes.create_unicode_buffer(100); u.GetClassNameW(h, c, 100)
            if (title is None or title.lower() in t.value.lower()) and (cls is None or cls == c.value): found.append(h)
        return True
    while time.time() < end:
        found.clear(); u.EnumWindows(P(cb), 0)
        if found: return found[0]
        time.sleep(0.15)
    raise RuntimeError(f"no window {title!r} {cls!r}")

def place(h, x, y, w, hh):
    """Put a window at stage coordinates."""
    u.ShowWindow(h, 9); u.SetWindowPos(h, 0, SX + x, SY + y, w, hh, 0x0040)
def front(h):
    me = ctypes.windll.kernel32.GetCurrentThreadId(); fg = u.GetWindowThreadProcessId(u.GetForegroundWindow(), None)
    u.AttachThreadInput(me, fg, True)                       # lets us take the foreground without a key press
    u.ShowWindow(h, 9); u.BringWindowToTop(h); u.SetForegroundWindow(h)
    u.AttachThreadInput(me, fg, False); time.sleep(0.4)
    if u.GetForegroundWindow() != h: raise Abort("could not bring the demo window to the front")
def win(h): return auto.ControlFromHandle(h)


# ---------------------------------------------------------------- Chromium pages (Studio, Edge)
class Page:
    """Reads element positions over DevTools; the clicks themselves are real mouse input."""
    def __init__(self, port, match, timeout=25):
        end = time.time() + timeout
        while True:
            try:
                tabs = [t for t in json.load(urlopen(f"http://127.0.0.1:{port}/json")) if t["type"] == "page" and match.lower() in (t["url"] + t["title"]).lower()]
                if tabs: break
            except OSError: pass
            if time.time() > end: raise RuntimeError(f"no page {match}")
            time.sleep(0.3)
        self.ws = websocket.create_connection(tabs[0]["webSocketDebuggerUrl"], suppress_origin=True); self.n = 0

    def js(self, code):
        self.n += 1
        self.ws.send(json.dumps({"id": self.n, "method": "Runtime.evaluate", "params": {"expression": code, "returnByValue": True, "awaitPromise": True}}))
        while True:
            m = json.loads(self.ws.recv())
            if m.get("id") == self.n:
                if "exceptionDetails" in m["result"]: raise RuntimeError(m["result"]["exceptionDetails"])
                return m["result"]["result"].get("value")

    def bind(self, h):
        """Find where the page's top-left is on screen, from the widget window that draws it."""
        found = []
        P = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
        def cb(c, _):
            b = ctypes.create_unicode_buffer(100); u.GetClassNameW(c, b, 100)
            if b.value == "Chrome_RenderWidgetHostHWND" and u.IsWindowVisible(c): found.append(c)
            return True
        u.EnumChildWindows(h, P(cb), 0); self.h = h; self.render = found
        return self

    def origin(self):
        for c in self.render:
            r = wintypes.RECT(); u.GetWindowRect(c, ctypes.byref(r))
            if r.right - r.left > 50: return r.left, r.top
        raise RuntimeError("page has no render window")

    def rect(self, sel, nth=0, text=None):
        """Screen rect of a visible element by CSS selector, optionally by the text it contains."""
        r = self.js(f"""(()=>{{let a=[...document.querySelectorAll({json.dumps(sel)})].filter(e=>e.getClientRects().length);
          const t={json.dumps(text)}; if(t) a=a.filter(e=>e.textContent.includes(t)); const e=a[{nth}]; if(!e) return null;
          const b=e.getBoundingClientRect(); return [b.x,b.y,b.width,b.height,devicePixelRatio]}})()""")
        if not r: raise RuntimeError(f"no element {sel} {text}")
        ox, oy = self.origin(); d = r[4]
        return [round(ox + r[0] * d), round(oy + r[1] * d), round(r[2] * d), round(r[3] * d)]

    def wait(self, cond, timeout=30):
        end = time.time() + timeout
        while time.time() < end:
            if self.js(f"!!({cond})"): return
            time.sleep(0.25)
        raise RuntimeError("timeout: " + cond)

    def hover(self, sel, nth=0, text=None, hold=0.5):
        x, y, w, h = self.rect(sel, nth, text); glide(x + w // 2, y + h // 2); time.sleep(hold)

    def tap(self, sel, nth=0, text=None, **k):
        x, y, w, h = self.rect(sel, nth, text); click(x + w // 2, y + h // 2, what=text or sel, **k)

    def scroll(self, sel, box=None, block="center", ms=900):
        """Smooth-scroll an element into view."""
        self.js(f"""(async()=>{{const e=[...document.querySelectorAll({json.dumps(sel)})].filter(e=>e.getClientRects().length)[0];
          e.scrollIntoView({{behavior:'smooth',block:{json.dumps(block)}}}); await new Promise(r=>setTimeout(r,{ms}))}})()""")


# ---------------------------------------------------------------- demo windows
def chrome(url, port=9444, w=1500, h=1240, x=None, y=40):
    """Open a page in a clean Chrome app window (no profile, tabs or address bar)."""
    exe = r"C:\Program Files\Google\Chrome\Application\chrome.exe"
    p = subprocess.Popen([exe, f"--user-data-dir={HERE / 'build' / ('chrome%d' % port)}", f"--remote-debugging-port={port}",
        "--remote-allow-origins=*", "--no-first-run", "--no-default-browser-check", "--disable-features=Translate",
        "--disable-session-crashed-bubble", f"--app={url}"])
    OURS.add(p.pid)
    pg = Page(port, url.split("/")[-1].split("?")[0][:20])
    end = time.time() + 10; found = []
    P = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(hw, _):
        pid = wintypes.DWORD(); u.GetWindowThreadProcessId(hw, ctypes.byref(pid))
        if pid.value == p.pid and u.IsWindowVisible(hw) and u.GetWindowTextLengthW(hw): found.append(hw)
        return True
    while not found and time.time() < end: u.EnumWindows(P(cb), 0); time.sleep(0.2)
    hw = found[0]; place(hw, (W - w) // 2 if x is None else x, y, w, h); pg.bind(hw); pg.proc = p
    return pg

def shot(name):
    """One still of the stage, for checking a rehearsal."""
    f = OUT / f"{name}.png"
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-f", "lavfi", "-i",
        f"ddagrab=output_idx=0:framerate=30:offset_x={SX}:offset_y={SY}:video_size={W}x{H}:draw_mouse=0,hwdownload,format=bgra",
        "-frames:v", "1", "-update", "1", str(f)]); return f

def backdrop():
    """Raise the backdrop above the user's own windows, without activating it."""
    h = u.FindWindowW(None, "Demo backdrop")
    if not h:
        subprocess.Popen([os.sys.executable, str(HERE / "backdrop.py")], creationflags=0x08000000); h = hwnd("Demo backdrop", timeout=15)
    for z in (-1, -2): u.SetWindowPos(h, z, 0, 0, 0, 0, 0x0013)

def notepad(x=560, y=200, w=1300, hh=900, zoom=5):
    subprocess.Popen(["notepad.exe"]); n = hwnd(None, "Notepad"); time.sleep(1.5); place(n, x, y, w, hh); front(n)
    key("ctrl", "0")
    for _ in range(zoom): u.keybd_event(0x11, 0x1D, 0, 0); u.keybd_event(0xBB, 0x0D, 0, 0); u.keybd_event(0xBB, 0x0D, 2, 0); u.keybd_event(0x11, 0x1D, 2, 0); time.sleep(.08)
    return n

NP_STATE = Path(os.environ["LOCALAPPDATA"]) / "Packages/Microsoft.WindowsNotepad_8wekyb3d8bbwe/LocalState"
def fresh_notepad(**k):
    """Close the demo Notepad, forget its tabs, open it with one empty tab."""
    if not (NP_STATE / "TabState.before-demo").exists(): raise Abort("run stage.ps1 set first: the user's Notepad tabs are not set aside")
    while True:
        try: h = hwnd(None, "Notepad", timeout=0.5)
        except RuntimeError: break
        u.PostMessageW(h, 0x10, 0, 0); time.sleep(1.5)
    subprocess.run(["taskkill", "/im", "Notepad.exe", "/f"], capture_output=True); time.sleep(0.5)
    for d in ("TabState", "WindowState"): shutil.rmtree(NP_STATE / d, ignore_errors=True)
    return notepad(**k)

def studio(show=True):
    """The demo app's Studio window and page, started if needed."""
    try: h = hwnd("Step Recorder", timeout=0.5)
    except RuntimeError:
        subprocess.Popen([REC, "app"], env=ENV, creationflags=0x08000000); h = hwnd("Step Recorder", timeout=20); time.sleep(2)
    place(h, 360, 120, 1712, 1120)
    if show: front(h)
    return Page(9333, "app.steprec").bind(h)

def save_dialog(timeout=8): return win(hwnd("Save as", "#32770", timeout))

def ask(title, text, cps=22):
    """Fill one of the toolbar's small question boxes."""
    d = win(hwnd(title, timeout=6)); time.sleep(0.5); mark("ask:" + title, rect(d))
    typ(text, cps); time.sleep(0.7); tap(d.ButtonControl(Name="OK"), after=0.6)

def restart_app():
    """Restart the demo copy of the app (its page reads the settings when it loads)."""
    subprocess.run(["taskkill", "/im", "steprec.exe", "/f"], capture_output=True); time.sleep(1)
    return studio(show=False)

def recording():
    """Folder of the demo's main recording (the one Act II made)."""
    return next(p.parent for p in sorted((DEMO / "Recordings").glob("*save-timestamped*/steps.json")) if "practice" not in p.parent.name)

def redact_avatar(keep=()):
    """Hide the Notepad account photo in the screenshots, except for step numbers in `keep`."""
    f = recording() / "steps.json"; r = json.loads(f.read_text(encoding="utf-8-sig"))
    ax, ay = SX + 1797 - 16, SY + 258 - 16
    for st in r["steps"]:
        b = st.get("screenshotBounds")
        if not st.get("screenshot") or not b or st["number"] in keep or st.get("redactions"): continue
        x, y = ax - b[0], ay - b[1]
        w, h = (b[2], b[3])
        if 0 <= x < w and 0 <= y < h: st["redactions"] = [{"x": x, "y": y, "w": 32, "h": 32}]
        print(st["number"], b, st.get("redactions"))
    f.write_text(json.dumps(r, indent=2, ensure_ascii=False), encoding="utf-8")
    print(subprocess.run([REC, "guide", str(recording())], env=ENV, capture_output=True, text=True).stdout)

def hide_studio():
    try: u.ShowWindow(hwnd("Step Recorder", timeout=0.5), 0)
    except RuntimeError: pass            # already hidden
