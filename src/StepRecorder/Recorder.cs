using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Interop.UIAutomationClient;
using System.Windows.Forms;

namespace StepRecorder;

// Re-implementation of uireng.dll's CHookEngine: a hook thread that only enqueues raw input,
// and a worker that turns raw input into steps (UI Automation lookup, screenshot, description).
public sealed class Recorder
{
    private enum Kind { Down, Up, Wheel, KeyDown, KeyUp, Comment, Knowledge }
    private enum Button { Left, Right, Middle }

    private sealed record RawEvent(Kind Kind, int X, int Y, Button Button, int Delta, uint Vk, bool Injected, string? Text, DateTime Time)
    {
        public Shot? Pre { get; init; }   // screenshot taken inside the hook, before the app saw the button press
    }

    private readonly RecorderOptions _opt;
    private readonly BlockingCollection<RawEvent> _queue = new();
    private readonly List<Step> _steps = new();
    private readonly object _lock = new();
    private readonly string _workDir;
    private readonly string _shotDir;
    private readonly ImageCodecInfo? _jpeg = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
    private readonly uint _selfPid = (uint)Environment.ProcessId;
    private readonly IUIAutomation _uia = new CUIAutomation8();

    private Thread? _hookThread, _worker, _hover;
    private uint _hookThreadId;
    private Native.HookProc? _mouseProc, _keyProc;   // keep delegates alive while hooked
    private volatile bool _paused;
    private volatile bool _stopping;   // input is ignored from here on
    private int _stopCalled;
    private int _missed;
    private DateTime _started;
    private readonly ManualResetEventSlim _hooksReady = new();
    private string? _hookError;
    private AudioRecorder? _audio;
    private volatile bool _micWanted;
    private volatile bool _preCapture;
    private int _slowCaptures;

    public event Action? AutoStopRequested;
    public event Action<Step>? StepCommitted;   // raised on the worker thread after each step (practice mode)

    public Recorder(RecorderOptions opt)
    {
        _opt = opt;
        _preCapture = opt.PreClick;
        _workDir = Path.Combine(Path.GetTempPath(), "StepRecorder", $"{opt.Session}-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}");
        _shotDir = Path.Combine(_workDir, "screenshots");
        Directory.CreateDirectory(_shotDir);
        Directory.CreateDirectory(Path.Combine(_shotDir, "full"));
    }

    public bool Paused => _paused;
    public int StepCount { get { lock (_lock) return _steps.Count; } }
    public DateTime Started => _started;

    public void Start()
    {
        _started = DateTime.Now;
        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "steprec-worker" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();

        _hover = new Thread(HoverLoop) { IsBackground = true, Name = "steprec-hover" };
        _hover.SetApartmentState(ApartmentState.MTA);
        _hover.Start();

        _hookThread = new Thread(HookLoop) { IsBackground = true, Name = "steprec-hooks" };
        _hookThread.Start();
        _hooksReady.Wait();
        if (_hookError != null) throw new InvalidOperationException(_hookError);
        if (_opt.Audio) SetMic(true);
    }

    public void Pause() { _paused = true; if (_audio != null) _audio.Muted = true; }
    public void Resume() { _paused = false; if (_audio != null) _audio.Muted = !_micWanted; }
    public bool MicOn => _audio != null && _micWanted;

    // Narration can be switched on at any point; the WAV starts at the first switch-on.
    public void SetMic(bool on)
    {
        lock (_lock)
        {
            _micWanted = on;
            if (on && _audio == null)
            {
                if (!AudioRecorder.MicrophoneAvailable) { _micWanted = false; throw new InvalidOperationException("no microphone found"); }
                _audio = new AudioRecorder(Path.Combine(_workDir, "narration.wav"));
                _audio.Start();
                if (_opt.Transcriber == "local") BuiltInWhisper.Prefetch(_opt.WhisperModel);
            }
            if (_audio != null) _audio.Muted = !on || _paused;
        }
    }

    public void IgnorePid(uint pid) { lock (_opt.IgnorePids) _opt.IgnorePids.Add(pid); }
    private bool Ignored(uint pid) { lock (_opt.IgnorePids) return _opt.IgnorePids.Contains(pid); }
    public void AddComment(string text) => _queue.Add(new RawEvent(Kind.Comment, 0, 0, Button.Left, 0, 0, false, text, DateTime.Now));

    // Knowledge about the step just done (toolbar Why / Decision / Watch out buttons): queued like
    // input, so it lands on the step the person had finished when they pressed the button.
    public void AddKnowledge(string field, string text) =>
        _queue.Add(new RawEvent(Kind.Knowledge, 0, 0, Button.Left, 0, 0, false, field + "|" + text, DateTime.Now));

    // The most recent action step, for the toolbar's prompt to explain choices.
    public Step? LastAction { get { lock (_lock) return _steps.LastOrDefault(s => s.Action != "User Comment"); } }

    public RecordingResult Stop()
    {
        if (Interlocked.Exchange(ref _stopCalled, 1) != 0) throw new InvalidOperationException("already stopping");
        _stopping = true;
        if (_hookThreadId != 0) Native.PostThreadMessageW(_hookThreadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _hookThread?.Join(3000);
        _queue.CompleteAdding();
        _worker?.Join(30000);

        var result = new RecordingResult
        {
            Output = _opt.Output,
            Started = _started,
            Stopped = DateTime.Now,
            MissedCount = _missed,
            Title = _opt.Title,
        };
        lock (_lock) result.Steps.AddRange(_steps);
        result.StepCount = result.Steps.Count;
        if (_audio != null)
        {
            _audio.Dispose();
            result.Audio = "narration.wav";
            result.AudioStarted = _audio.Started;
            if (_opt.Transcriber != "none")
            {
                try
                {
                    var (segs, used) = Transcriber.Run(_audio.Path, _opt.Transcriber, _opt.WhisperModel);
                    result.Transcriber = used;
                    result.Narration = Transcriber.Align(segs, _audio.Started, result.Steps);
                }
                catch (Exception ex) { (result.Warnings ??= new()).Add("narration was recorded but not transcribed: " + ex.Message
                    + $"\nTo try again: steprec narrate \"{_opt.Output}\" --audio-file \"{Path.Combine(_opt.Output, "narration.wav")}\""); }
            }
        }
        OutputWriter.Write(result, _workDir, _opt);
        try { Directory.Delete(_workDir, true); } catch { /* temp cleanup is best effort */ }
        return result;
    }

    // ---------------------------------------------------------------- hook thread

    private void HookLoop()
    {
        _hookThreadId = Native.GetCurrentThreadId();
        _mouseProc = MouseHook;
        _keyProc = KeyHook;
        var hMod = Native.GetModuleHandleW(null);
        var hm = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _mouseProc, hMod, 0);
        var hk = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, _keyProc, hMod, 0);
        if (hm == IntPtr.Zero || hk == IntPtr.Zero)
            _hookError = $"SetWindowsHookEx failed (error {Marshal.GetLastWin32Error()})";
        _hooksReady.Set();
        if (_hookError != null) return;

        while (Native.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0) { }

        Native.UnhookWindowsHookEx(hm);
        Native.UnhookWindowsHookEx(hk);
    }

    private IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_paused && !_stopping)
        {
            var s = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
            int m = (int)wParam;
            bool inj = (s.flags & Native.LLMHF_INJECTED) != 0;
            RawEvent? e = m switch
            {
                Native.WM_LBUTTONDOWN => new(Kind.Down, s.pt.X, s.pt.Y, Button.Left, 0, 0, inj, null, DateTime.Now),
                Native.WM_RBUTTONDOWN => new(Kind.Down, s.pt.X, s.pt.Y, Button.Right, 0, 0, inj, null, DateTime.Now),
                Native.WM_MBUTTONDOWN => new(Kind.Down, s.pt.X, s.pt.Y, Button.Middle, 0, 0, inj, null, DateTime.Now),
                Native.WM_LBUTTONUP => new(Kind.Up, s.pt.X, s.pt.Y, Button.Left, 0, 0, inj, null, DateTime.Now),
                Native.WM_RBUTTONUP => new(Kind.Up, s.pt.X, s.pt.Y, Button.Right, 0, 0, inj, null, DateTime.Now),
                Native.WM_MBUTTONUP => new(Kind.Up, s.pt.X, s.pt.Y, Button.Middle, 0, 0, inj, null, DateTime.Now),
                Native.WM_MOUSEWHEEL => new(Kind.Wheel, s.pt.X, s.pt.Y, Button.Middle, (short)(s.mouseData >> 16), 0, inj, null, DateTime.Now),
                _ => null,
            };
            if (e is { Kind: Kind.Down }) e = e with { Pre = PreClickShot(s.pt) };
            if (e != null && !(!_queue.IsAddingCompleted && _queue.TryAdd(e))) Drop(e?.Pre);
        }
        return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private IntPtr KeyHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_paused && !_stopping)
        {
            var s = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            int m = (int)wParam;
            bool inj = (s.flags & Native.LLKHF_INJECTED) != 0;
            var kind = m is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN ? Kind.KeyDown : Kind.KeyUp;
            if (!_queue.IsAddingCompleted) _queue.TryAdd(new RawEvent(kind, 0, 0, Button.Left, 0, s.vkCode, inj, null, DateTime.Now));
        }
        return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    // Runs on the hook thread while the button press is held back from the application, so the
    // picture shows the screen as the user saw it when clicking (the open menu with the item about
    // to be chosen, not the menu already closed). Input waits for this, so it gives up for the rest
    // of the recording if capturing is slow enough to make the mouse lag.
    private Shot? PreClickShot(Native.POINT pt)
    {
        if (!_opt.Screenshots || !_preCapture) return null;
        var sw = Stopwatch.StartNew();
        try
        {
            var root = FindProbe(pt.X, pt.Y, DateTime.Now)?.Root ?? IntPtr.Zero;
            if (root == IntPtr.Zero)
            {
                if (!ShouldRecordAt(pt.X, pt.Y)) return null;
                root = Native.GetAncestor(Native.WindowFromPoint(pt), Native.GA_ROOT);
            }
            return Grab(new Point(pt.X, pt.Y), root);
        }
        catch (Exception ex) { Trace.WriteLine($"steprec: pre-click capture failed: {ex.Message}"); return null; }
        finally
        {
            if (sw.ElapsedMilliseconds > 120 && ++_slowCaptures >= 3)
            {
                _preCapture = false;
                Trace.WriteLine("steprec: pre-click capture is too slow; capturing after the click from now on");
            }
        }
    }

    private static void Drop(Shot? shot) => shot?.Bmp.Dispose();

    // ---------------------------------------------------------------- worker

    private RawEvent? _lastDown;
    private Step? _lastDownStep;
    private Step? _lastWheelStep;
    private int _wheelCount;
    private readonly HashSet<uint> _mods = new();
    private KeyGroup? _keys;

    private sealed class KeyGroup
    {
        public IntPtr Foreground;
        public ElementSnapshot? Focused;   // captured at the first key, before focus can move
        public DateTime Last;
        public readonly List<string> Tokens = new();
        public readonly StringBuilder Text = new();
        public int HiddenChars;
        public void FlushText()
        {
            if (Text.Length > 0) { Tokens.Add($"\"{Text}\""); Text.Clear(); }
            if (HiddenChars > 0) { Tokens.Add($"[{HiddenChars} character{(HiddenChars == 1 ? "" : "s")}]"); HiddenChars = 0; }
        }
    }

    private void WorkerLoop()
    {
        while (!_queue.IsCompleted)
        {
            RawEvent? e;
            try { _queue.TryTake(out e, 500); }
            catch (InvalidOperationException) { break; }

            try
            {
                if (e == null)
                {
                    if (_keys != null && (DateTime.Now - _keys.Last).TotalSeconds > 2.5) FlushKeys();
                }
                else Handle(e);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _missed);
                Trace.WriteLine($"steprec: missed event: {ex}");
            }

            if (!_stopping && ((_opt.MaxSteps is int ms && StepCount >= ms) ||
                               (_opt.DurationSeconds is double d && (DateTime.Now - _started).TotalSeconds >= d)))
            {
                _stopping = true;
                ThreadPool.QueueUserWorkItem(_ => AutoStopRequested?.Invoke());
            }
        }
        try { FlushKeys(); } catch { Interlocked.Increment(ref _missed); }
    }

    private void Handle(RawEvent e)
    {
        switch (e.Kind)
        {
            case Kind.Down: OnDown(e); break;
            case Kind.Up: OnUp(e); break;
            case Kind.Wheel: OnWheel(e); break;
            case Kind.KeyDown: OnKeyDown(e); break;
            case Kind.KeyUp: _mods.Remove(NormalizeMod(e.Vk)); break;
            case Kind.Comment: OnComment(e); break;
            case Kind.Knowledge: OnKnowledge(e); break;
        }
    }

    private void OnDown(RawEvent e)
    {
        if (!Recordable(e.X, e.Y, e.Time)) { Drop(e.Pre); _lastDown = null; _lastDownStep = null; return; }
        FlushKeys();
        _lastWheelStep = null;

        // Double click: same button, inside the system double-click time and rectangle.
        if (_lastDown is { } p && _lastDownStep != null && p.Button == e.Button &&
            (e.Time - p.Time).TotalMilliseconds <= Native.GetDoubleClickTime() &&
            Math.Abs(e.X - p.X) <= Native.GetSystemMetrics(Native.SM_CXDOUBLECLK) &&
            Math.Abs(e.Y - p.Y) <= Native.GetSystemMetrics(Native.SM_CYDOUBLECLK))
        {
            var s = _lastDownStep;
            s.Action = $"Mouse {e.Button} Double Click";
            s.Description = Describe($"{e.Button.ToString().ToLowerInvariant()} double click", s.Element?.Name, s.Element?.ControlType, s.WindowTitle);
            Drop(e.Pre);
            _lastDown = null;
            _lastDownStep = null;
            return;
        }

        var step = BuildPointerStep(e.X, e.Y, e.Time, $"Mouse {e.Button} Click", $"{e.Button.ToString().ToLowerInvariant()} click", e.Pre);
        if (step == null) { _lastDown = null; _lastDownStep = null; return; }
        _lastDown = e;
        _lastDownStep = step;
    }

    private void OnUp(RawEvent e)
    {
        if (_lastDown is not { } d || d.Button != e.Button || _lastDownStep == null) return;
        if (Math.Abs(e.X - d.X) < 10 && Math.Abs(e.Y - d.Y) < 10) return;

        var start = _lastDownStep;
        start.Action = "Mouse Drag Start";
        start.Description = Describe("mouse drag start", start.Element?.Name, start.Element?.ControlType, start.WindowTitle);
        BuildPointerStep(e.X, e.Y, e.Time, "Mouse Drag End", "mouse drag end");
        _lastDown = null;
        _lastDownStep = null;
    }

    private void OnWheel(RawEvent e)
    {
        // Scrolling does not end a typing group (it used to split typed text into fragments).
        if (!Recordable(e.X, e.Y, e.Time)) return;
        string dir = e.Delta > 0 ? "up" : "down";
        if (_lastWheelStep is { } w && w.Action == $"Mouse Wheel {dir}" && (DateTime.Now - w.Time).TotalSeconds < 2)
        {
            _wheelCount++;
            w.Keys = $"{_wheelCount} notches";
            w.Time = DateTime.Now;
            return;
        }
        _lastWheelStep = BuildPointerStep(e.X, e.Y, e.Time, $"Mouse Wheel {dir}", $"mouse wheel {dir}");
        _wheelCount = 1;
        if (_lastWheelStep != null) _lastWheelStep.Keys = "1 notch";
    }

    private void OnKnowledge(RawEvent e)
    {
        FlushKeys();
        var parts = (e.Text ?? "").Split('|', 2);
        if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1])) return;
        string field = parts[0], text = parts[1].Trim();
        lock (_lock)
        {
            var step = _steps.LastOrDefault(s => s.Action != "User Comment");
            if (step != null)
            {
                static string Add(string? cur, string t) => string.IsNullOrEmpty(cur) ? t : cur + " " + t;
                switch (field)
                {
                    case "why": step.Why = Add(step.Why, text); return;
                    case "decision": step.Decision = Add(step.Decision, text); return;
                    case "warning": step.Warning = Add(step.Warning, text); return;
                    case "expected": step.Expected = Add(step.Expected, text); return;
                }
            }
        }
        OnComment(e with { Text = text });   // nothing recorded yet: keep it as a note
    }

    private void OnComment(RawEvent e)
    {
        FlushKeys();
        var fg = Native.GetForegroundWindow();
        var step = NewStep("User Comment", $"User Comment: \"{e.Text}\"", fg);
        step.Comment = e.Text;
        Capture(step, Cursor.Position, null, fg);
        Commit(step);
    }

    private static readonly Dictionary<uint, string> Named = new()
    {
        [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x1B] = "Esc", [0x20] = "Space",
        [0x21] = "PgUp", [0x22] = "PgDn", [0x23] = "End", [0x24] = "Home", [0x25] = "Left", [0x26] = "Up",
        [0x27] = "Right", [0x28] = "Down", [0x2C] = "PrtScn", [0x2D] = "Insert", [0x2E] = "Delete",
        [0x5D] = "Apps", [0x14] = "CapsLock", [0x90] = "NumLock", [0x91] = "ScrollLock", [0x13] = "Pause",
    };

    private static uint NormalizeMod(uint vk) => vk switch
    {
        0xA0 or 0xA1 or 0x10 => 0x10,  // shift
        0xA2 or 0xA3 or 0x11 => 0x11,  // ctrl
        0xA4 or 0xA5 or 0x12 => 0x12,  // alt
        0x5B or 0x5C => 0x5B,          // win
        _ => vk,
    };

    // What a key types on a keyboard layout. Shift is not just upper case: Shift+; is ":" and Shift+- is "_" (US).
    public static char? TypedChar(uint vk, bool shift, IntPtr layout)
    {
        var state = new byte[256];
        if (shift) state[0x10] = 0x80;
        var buf = new char[8];
        // 4: leave the keyboard state alone, so accents (dead keys) being typed are not disturbed
        if (Native.ToUnicodeEx(vk, Native.MapVirtualKeyW(vk, 0), state, buf, buf.Length, 4, layout) > 0 && !char.IsControl(buf[0])) return buf[0];
        char ch = (char)Native.MapVirtualKeyW(vk, 2);
        return ch == '\0' ? null : shift ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch);
    }

    private void OnKeyDown(RawEvent e)
    {
        uint vk = NormalizeMod(e.Vk);
        if (vk is 0x10 or 0x11 or 0x12 or 0x5B) { _mods.Add(vk); return; }

        var fg = Native.GetForegroundWindow();
        uint fgPid = PidOf(fg);
        if (fgPid == _selfPid || Ignored(fgPid) || (_opt.RecordPid is uint want && fgPid != want)) return;
        if (_keys != null && _keys.Foreground != fg) FlushKeys();
        _keys ??= new KeyGroup { Foreground = fg, Focused = WithTimeout(() => Snap(_uia.GetFocusedElement()), 1500) };
        _keys.Last = DateTime.Now;

        bool chord = _mods.Contains(0x11) || _mods.Contains(0x12) || _mods.Contains(0x5B);
        string keyName = Named.TryGetValue(vk, out var n) ? n
            : vk is >= 0x70 and <= 0x87 ? $"F{vk - 0x6F}"
            : ((char)Native.MapVirtualKeyW(vk, 2)) is var c && c != '\0' ? char.ToUpperInvariant(c).ToString()
            : $"VK{vk:X2}";

        if (chord || Named.ContainsKey(vk) && vk != 0x20 || vk is >= 0x70 and <= 0x87)
        {
            _keys.FlushText();
            var parts = new List<string>();
            if (_mods.Contains(0x11)) parts.Add("Ctrl");
            if (_mods.Contains(0x12)) parts.Add("Alt");
            if (_mods.Contains(0x10)) parts.Add("Shift");
            if (_mods.Contains(0x5B)) parts.Add("Win");
            parts.Add(keyName);
            _keys.Tokens.Add($"[{string.Join("+", parts)}]");
            return;
        }

        // Printable input. Typed text is only kept with --record-text (psr itself never keeps it).
        if (_opt.RecordText)
        {
            if (TypedChar(vk, _mods.Contains(0x10), Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(fg, out _))) is char ch)
                _keys.Text.Append(ch);
        }
        else _keys.HiddenChars++;
    }

    private void FlushKeys()
    {
        var g = _keys;
        _keys = null;
        if (g == null) return;
        g.FlushText();
        if (g.Tokens.Count == 0) return;

        var step = NewStep("Keyboard Input", "", g.Foreground);
        FillElement(step, g.Focused);
        step.Keys = string.Join(" ", g.Tokens);
        step.KeyTokens = g.Tokens.ToList();
        step.Description = Describe("keyboard input", step.Element?.Name, step.Element?.ControlType, step.WindowTitle) + " " + step.Keys;
        Capture(step, Cursor.Position, step.Element?.BoundingRectangle, g.Foreground);
        Commit(step);
    }

    // ---------------------------------------------------------------- step construction

    private Step? BuildPointerStep(int x, int y, DateTime when, string action, string verb, Shot? pre = null)
    {
        // Prefer what was under the cursor just before the input: by the time this runs the click
        // may already have opened or closed a menu, and a live hit test would describe the wrong control.
        var probe = FindProbe(x, y, when);
        IntPtr root;
        if (probe != null) root = probe.Root;
        else
        {
            if (!ShouldRecordAt(x, y)) { Drop(pre); return null; }
            root = Native.GetAncestor(Native.WindowFromPoint(new Native.POINT { X = x, Y = y }), Native.GA_ROOT);
        }

        var step = NewStep(action, "", root);
        if (probe?.Title is { Length: > 0 } title) step.WindowTitle = title;
        step.Cursor = new[] { x, y };

        // Button presses come with pixels captured in the hook, before the application reacted.
        // Otherwise grab them now, before any (slower) live UI Automation lookup; the highlight
        // is drawn once the element is known.
        var shot = pre ?? Grab(new Point(x, y), root);
        var snap = probe != null ? probe.Snap : WithTimeout(() => Snap(HitTest(x, y)), 2000);
        FillElement(step, snap);
        Save(step, shot, step.Element?.BoundingRectangle);
        step.Description = Describe(verb, step.Element?.Name, step.Element?.ControlType, step.WindowTitle);
        Commit(step);
        return step;
    }

    // ---------------------------------------------------------------- hover probes

    private sealed record Probe(int X, int Y, DateTime Time, IntPtr Root, string? Title, ElementSnapshot? Snap);
    private readonly Probe?[] _probes = new Probe?[8];
    private int _probeNext;
    private readonly object _probeLock = new();

    // Whenever the cursor comes to rest, record what is under it (re-checked every 400 ms while
    // it stays put). A click then uses the newest probe taken at that point before the click.
    private void HoverLoop()
    {
        var last = new Native.POINT { X = int.MinValue };
        var probed = last;
        DateTime stillSince = DateTime.Now, lastProbe = DateTime.MinValue;
        while (!_stopping)
        {
            Thread.Sleep(40);
            if (_paused || !Native.GetCursorPos(out var p)) continue;
            var now = DateTime.Now;
            if (p.X != last.X || p.Y != last.Y) { last = p; stillSince = now; continue; }
            if ((now - stillSince).TotalMilliseconds < 60) continue;
            if (probed.X == p.X && probed.Y == p.Y && (now - lastProbe).TotalMilliseconds < 400) continue;
            probed = p;
            lastProbe = now;
            try
            {
                if (!ShouldRecordAt(p.X, p.Y)) continue;
                var root = Native.GetAncestor(Native.WindowFromPoint(p), Native.GA_ROOT);
                var probe = new Probe(p.X, p.Y, now, root, Native.WindowText(TitleWindow(root, PidOf(root))), Snap(HitTest(p.X, p.Y)));
                lock (_probeLock) _probes[_probeNext++ % _probes.Length] = probe;
            }
            catch (COMException) { }
        }
    }

    private Probe? FindProbe(int x, int y, DateTime before)
    {
        lock (_probeLock)
            return _probes.Where(p => p != null && Math.Abs(p.X - x) <= 2 && Math.Abs(p.Y - y) <= 2 &&
                                      p.Time <= before && (before - p.Time).TotalSeconds < 3)
                          .OrderByDescending(p => p!.Time).FirstOrDefault();
    }

    private bool Recordable(int x, int y, DateTime when) => FindProbe(x, y, when) != null || ShouldRecordAt(x, y);

    private Step NewStep(string action, string description, IntPtr root)
    {
        uint pid = PidOf(root);
        var path = pid != 0 ? Native.ProcessImagePath(pid) : null;
        string? version = null;
        if (path != null)
        {
            try { version = FileVersionInfo.GetVersionInfo(path).FileVersion; } catch { }
        }
        return new Step
        {
            Time = DateTime.Now,
            Action = action,
            Description = description,
            WindowTitle = root != IntPtr.Zero ? Native.WindowText(TitleWindow(root, pid)) : null,
            WindowClass = root != IntPtr.Zero ? Native.ClassName(root) : null,
            ProcessId = pid,
            ProcessPath = path,
            ProcessName = path != null ? Path.GetFileName(path) : null,
            ProcessVersion = version,
        };
    }

    private const int UIA_ValuePatternId = 10002;

    private static int[]? Rect(tagRECT r) =>
        r.right <= r.left || r.bottom <= r.top ? null : new[] { r.left, r.top, r.right - r.left, r.bottom - r.top };

    public sealed record ElementSnapshot(ElementInfo Info, List<string> Stack);

    private static void FillElement(Step step, ElementSnapshot? snap)
    {
        if (snap == null) return;
        step.Element = snap.Info;
        step.UiaStack = snap.Stack;
    }

    // Reads everything needed from a live element at once, so later steps never touch an
    // element that may have disappeared (closed menus, dismissed flyouts).
    private ElementSnapshot? Snap(IUIAutomationElement? el)
    {
        if (el == null) return null;
        try
        {
            var info = new ElementInfo
            {
                Name = NullIfEmpty(el.CurrentName),
                ControlType = NullIfEmpty(el.CurrentLocalizedControlType),
                AutomationId = NullIfEmpty(el.CurrentAutomationId),
                ClassName = NullIfEmpty(el.CurrentClassName),
                FrameworkId = NullIfEmpty(el.CurrentFrameworkId),
                BoundingRectangle = Rect(el.CurrentBoundingRectangle),
                ControlTypeId = el.CurrentControlType,
            };
            if (_opt.RecordText && el.CurrentIsPassword == 0 &&
                el.GetCurrentPattern(UIA_ValuePatternId) is IUIAutomationValuePattern vp)
                info.Value = vp.CurrentValue;

            // psr's <UIAStack>: element, then each ancestor up to (not including) the desktop.
            var stack = new List<string>();
            var walker = _uia.ControlViewWalker;
            var root = _uia.GetRootElement();
            var cur = el;
            for (int i = 0; cur != null && _uia.CompareElements(cur, root) == 0 && i < 16; i++)
            {
                var b = Rect(cur.CurrentBoundingRectangle) ?? new[] { 0, 0, 0, 0 };
                stack.Add($"AutomationId:{cur.CurrentAutomationId}, ClassName:{cur.CurrentClassName}, ControlType:{cur.CurrentControlType}, " +
                          $"FrameworkId:{cur.CurrentFrameworkId}, Name:{cur.CurrentName}, LocalizedControlType:{cur.CurrentLocalizedControlType}, " +
                          $"BoundingRectangle:{string.Join(",", b)}");
                cur = walker.GetParentElement(cur);
                if (i == 0 && cur != null && _uia.CompareElements(cur, root) == 0)
                {
                    info.ParentControlTypeId = cur.CurrentControlType;
                    info.ParentName = NullIfEmpty(cur.CurrentName);
                }
            }
            return new ElementSnapshot(info, stack);
        }
        catch (COMException) { return null; }
    }

    // Native IUIAutomation hit test (what psr/uireng uses), with two corrections:
    //  - an open XAML flyout puts an invisible "Light Dismiss" layer (PopupRoot) over the window;
    //    look through it to the control actually under the cursor;
    //  - an unnamed host (e.g. a WinUI 3 DesktopChildSiteBridge) is drilled into, choosing the
    //    smallest child that contains the point.
    private IUIAutomationElement? HitTest(int x, int y) => Promote(HitTestRaw(x, y));

    // A click on the label or icon inside a menu item, button, list item... is a click on that control.
    private static readonly HashSet<int> Clickable = new() { 50000, 50002, 50005, 50007, 50011, 50013, 50019, 50024, 50029, 50031 };
    private IUIAutomationElement? Promote(IUIAutomationElement? el)
    {
        if (el == null || el.CurrentControlType is not (50020 or 50006)) return el;   // text, image
        var parent = _uia.ControlViewWalker.GetParentElement(el);
        return parent != null && Clickable.Contains(parent.CurrentControlType) ? parent : el;
    }

    private IUIAutomationElement? HitTestRaw(int x, int y)
    {
        var el = _uia.ElementFromPoint(new tagPOINT { x = x, y = y });
        if (el == null) return null;
        if (IsLightDismiss(el))
        {
            var parent = _uia.ControlViewWalker.GetParentElement(el);
            return parent == null ? el : Drill(parent, x, y) ?? el;
        }
        return string.IsNullOrEmpty(el.CurrentName) ? Drill(el, x, y) ?? el : el;
    }

    private static bool IsLightDismiss(IUIAutomationElement e) =>
        e.CurrentAutomationId == "Light Dismiss" || e.CurrentClassName == "PopupRoot";

    private IUIAutomationElement? Drill(IUIAutomationElement start, int x, int y)
    {
        var walker = _uia.ControlViewWalker;
        IUIAutomationElement? found = null, cur = start;
        for (int depth = 0; depth < 30; depth++)
        {
            IUIAutomationElement? best = null;
            long bestArea = long.MaxValue;
            for (var c = walker.GetFirstChildElement(cur); c != null; c = walker.GetNextSiblingElement(c))
            {
                if (IsLightDismiss(c)) continue;
                var r = c.CurrentBoundingRectangle;
                if (x < r.left || x >= r.right || y < r.top || y >= r.bottom) continue;
                long area = (long)(r.right - r.left) * (r.bottom - r.top);
                if (area < bestArea) { best = c; bestArea = area; }
            }
            if (best == null) break;
            found = cur = best;
            if (!string.IsNullOrEmpty(found.CurrentName)) break;
        }
        return found;
    }

    // Menus and flyouts live in their own top-level popup windows ("PopupHost"); describe them
    // with the title of the application window they belong to.
    private static IntPtr TitleWindow(IntPtr root, uint pid)
    {
        var title = Native.WindowText(root);
        if (title.Length > 0 && title != "PopupHost") return root;
        for (var w = Native.GetWindow(root, Native.GW_OWNER); w != IntPtr.Zero; w = Native.GetWindow(w, Native.GW_OWNER))
            if (Native.WindowText(w).Length > 0) return w;
        var fg = Native.GetForegroundWindow();
        return fg != IntPtr.Zero && PidOf(fg) == pid && Native.WindowText(fg).Length > 0 ? fg : root;
    }

    private bool ShouldRecordAt(int x, int y)
    {
        var root = Native.GetAncestor(Native.WindowFromPoint(new Native.POINT { X = x, Y = y }), Native.GA_ROOT);
        uint pid = PidOf(root);
        return pid != _selfPid && !Ignored(pid) && (_opt.RecordPid is not uint want || pid == want);
    }

    // Mirrors the uireng.dll.mui templates: 'User left click on "%ws" in "%ws"' etc.,
    // where the first %ws is "Name (localized control type)".
    internal static string Describe(string verb, string? name, string? controlType, string? window)
    {
        string? on = name == null ? null : controlType == null ? name : $"{name} ({controlType})";
        string? inWin = string.IsNullOrEmpty(window) ? null : window;
        if (on != null && inWin != null && name != inWin) return $"User {verb} on \"{on}\" in \"{inWin}\"";
        if (on != null) return $"User {verb} on \"{on}\"";
        if (inWin != null) return $"User {verb} in \"{inWin}\"";
        return $"User {verb}";
    }

    private void Commit(Step step)
    {
        lock (_lock)
        {
            step.Number = _steps.Count + 1;
            _steps.Add(step);
            RenameShot(step);
            EnforceMaxScreenshots();
        }
        try { StepCommitted?.Invoke(step); } catch { /* a listener must never break recording */ }
    }

    // ---------------------------------------------------------------- screenshots

    private int _shotSeq;
    private void Capture(Step step, Point focus, int[]? highlight, IntPtr appRoot) => Save(step, Grab(focus, appRoot), highlight);

    private sealed record Shot(Bitmap Bmp, Rectangle Bounds, Rectangle? Window);

    private Shot? Grab(Point focus, IntPtr appRoot)
    {
        if (!_opt.Screenshots) return null;
        var virt = SystemInformation.VirtualScreen;
        Rectangle? win = _opt.Capture == "screen" ? null : AppBounds(appRoot);
        Rectangle bounds = _opt.AllScreens ? virt : Screen.FromPoint(focus).Bounds;
        if (win is Rectangle w) bounds = _opt.Capture == "window" ? w : Rectangle.Intersect(Rectangle.Union(bounds, w), virt);
        if (bounds.Width <= 0 || bounds.Height <= 0) return null;

        var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
        var ci = new Native.CURSORINFO { cbSize = Marshal.SizeOf<Native.CURSORINFO>() };
        if (Native.GetCursorInfo(ref ci) && ci.flags != 0)
        {
            var hdc = g.GetHdc();
            Native.DrawIconEx(hdc, ci.ptScreenPos.X - bounds.X, ci.ptScreenPos.Y - bounds.Y, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3);
            g.ReleaseHdc(hdc);
        }
        return new Shot(bmp, bounds, win);
    }

    // The application's window plus any of its open menus/flyouts/popups (no margin, so
    // neighbouring windows do not show at the edges).
    private static Rectangle? AppBounds(IntPtr root)
    {
        if (root == IntPtr.Zero) return null;
        uint pid = PidOf(root);
        var main = TitleWindow(root, pid);
        Rectangle? acc = null;
        void Add(IntPtr h)
        {
            if (Native.VisibleBounds(h) is not { } r) return;
            var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            acc = acc is Rectangle a ? Rectangle.Union(a, rect) : rect;
        }
        Add(main);
        if (root != main) Add(root);
        Native.EnumWindows((h, _) =>
        {
            if (h != main && h != root && PidOf(h) == pid && Native.IsWindowVisible(h))
            {
                var cls = Native.ClassName(h);
                if (Native.GetWindow(h, Native.GW_OWNER) == main || cls == "#32768" || cls.Contains("Popup", StringComparison.OrdinalIgnoreCase))
                    Add(h);
            }
            return true;
        }, IntPtr.Zero);
        if (acc is not Rectangle res) return null;
        res.Intersect(SystemInformation.VirtualScreen);
        return res.Width > 0 && res.Height > 0 ? res : null;
    }

    private void Save(Step step, Shot? shot, int[]? highlight)
    {
        if (shot == null) return;
        using var bmp = shot.Bmp;
        var bounds = shot.Bounds;
        if (_opt.Highlight && highlight != null)
        {
            using var g = Graphics.FromImage(bmp);
            using var pen = new Pen(Color.FromArgb(0, 200, 0), 3) { Alignment = PenAlignment.Outset };
            g.DrawRectangle(pen, highlight[0] - bounds.X, highlight[1] - bounds.Y, highlight[2], highlight[3]);
        }

        if (shot.Window is Rectangle w && _opt.Capture != "screen")
        {
            var crop = Rectangle.Intersect(new Rectangle(w.X - bounds.X, w.Y - bounds.Y, w.Width, w.Height), new Rectangle(Point.Empty, bmp.Size));
            using var win = bmp.Clone(crop, bmp.PixelFormat);
            step.Screenshot = SaveImage(win, "");
            step.ScreenshotBounds = new[] { crop.X + bounds.X, crop.Y + bounds.Y, crop.Width, crop.Height };
            if (_opt.Capture == "both") step.FullScreenshot = SaveImage(bmp, "full");
        }
        else
        {
            step.Screenshot = SaveImage(bmp, "");
            step.ScreenshotBounds = new[] { bounds.X, bounds.Y, bounds.Width, bounds.Height };
        }
    }

    private string SaveImage(Bitmap bmp, string subdir)
    {
        string ext = _opt.ImageFormat == "png" ? "png" : "jpeg";
        string name = $"pending{Interlocked.Increment(ref _shotSeq):D5}.{ext}";
        string path = Path.Combine(_shotDir, subdir, name);
        if (ext == "png" || _jpeg == null) bmp.Save(path, ImageFormat.Png);
        else
        {
            using var ep = new EncoderParameters(1);
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)_opt.JpegQuality);
            bmp.Save(path, _jpeg, ep);
        }
        return name;
    }

    // psr names screenshots "screenshot%04d.<ext>" by step number.
    private void RenameShot(Step step)
    {
        string Final(string pending) => $"screenshot{step.Number:D4}{Path.GetExtension(pending)}";
        if (step.Screenshot != null)
        {
            var f = Final(step.Screenshot);
            File.Move(Path.Combine(_shotDir, step.Screenshot), Path.Combine(_shotDir, f), true);
            step.Screenshot = f;
        }
        if (step.FullScreenshot != null)
        {
            var f = Final(step.FullScreenshot);
            File.Move(Path.Combine(_shotDir, "full", step.FullScreenshot), Path.Combine(_shotDir, "full", f), true);
            step.FullScreenshot = f;
        }
    }

    private void EnforceMaxScreenshots()
    {
        if (_opt.MaxScreenshots <= 0) return;
        var withShots = _steps.Where(s => s.Screenshot != null).ToList();
        foreach (var s in withShots.Take(Math.Max(0, withShots.Count - _opt.MaxScreenshots)))
        {
            try { File.Delete(Path.Combine(_shotDir, s.Screenshot!)); } catch { }
            if (s.FullScreenshot != null) try { File.Delete(Path.Combine(_shotDir, "full", s.FullScreenshot)); } catch { }
            s.Screenshot = null;
            s.FullScreenshot = null;
            s.ScreenshotBounds = null;
        }
    }

    // ---------------------------------------------------------------- helpers

    private static uint PidOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return 0;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    // UI Automation calls block on hung target apps; never let one stall the recorder.
    private static T? WithTimeout<T>(Func<T?> f, int ms) where T : class
    {
        try
        {
            var t = Task.Run(f);
            return t.Wait(ms) ? t.Result : null;
        }
        catch { return null; }
    }
}
