using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace StepRecorder;

// Synthetic mouse and keyboard input for `steprec replay` (SendInput), using the same key names the
// recorder writes: [Ctrl+S], [Enter], [F5], [Alt+Shift+Tab]...
public static class Input
{
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] private struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public UNION u; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);

    private const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
    private const uint LEFTDOWN = 0x02, LEFTUP = 0x04, RIGHTDOWN = 0x08, RIGHTUP = 0x10, MIDDLEDOWN = 0x20, MIDDLEUP = 0x40, WHEEL = 0x800;
    private const uint KEYUP = 0x02, UNICODE = 0x04, EXTENDED = 0x01;

    // An extra-info tag so a recorder running at the same time can tell replayed input apart.
    public static readonly IntPtr Tag = new(0x53545052);   // "STPR"

    public static bool EscapePressed() => (GetAsyncKeyState(0x1B) & 0x8000) != 0;

    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);

    // Brings the window to the front and reports whether it really is in front. Windows refuses
    // SetForegroundWindow to background processes, so this joins the foreground thread's input
    // queue first (and taps Alt, which also unlocks it). Replay must never type into whatever
    // happens to be in front instead.
    public static bool Focus(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var root = GetAncestor(hwnd, 2);
        if (root != IntPtr.Zero) hwnd = root;
        if (Native.IsIconic(hwnd)) ShowWindow(hwnd, 9);   // SW_RESTORE
        if (InFront(hwnd)) return true;
        for (int attempt = 0; attempt < 3 && !InFront(hwnd); attempt++)
        {
            var fg = Native.GetForegroundWindow();
            uint fgThread = Native.GetWindowThreadProcessId(fg, out _), me = Native.GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
            try
            {
                // Any keyboard input unlocks SetForegroundWindow; an unassigned key does it without
                // side effects (an Alt tap would open the menu bar of the app that has focus).
                if (attempt > 0) Send(Key(0x88, false), Key(0x88, true));
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            finally { if (attached) AttachThreadInput(me, fgThread, false); }
            Thread.Sleep(120);
        }
        return InFront(hwnd);
    }

    // The foreground window is this window, or one it owns (a menu, a dialog). Programs that keep
    // several main windows in one process (Explorer, browsers, Notepad) must not count as "in front"
    // when another of their windows is.
    public static bool InFront(IntPtr hwnd)
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || hwnd == IntPtr.Zero) return false;
        Native.GetWindowThreadProcessId(fg, out var a);
        Native.GetWindowThreadProcessId(hwnd, out var b);
        if (a != b || a == 0) return false;
        var target = GetAncestor(hwnd, 3);   // GA_ROOTOWNER
        if (GetAncestor(fg, 3) == target) return true;
        // A popup of the same process that is not another main window of the same kind (WinUI
        // flyouts and menus are unowned top-level windows of their own class).
        return Native.ClassName(GetAncestor(fg, 2)) != Native.ClassName(target);
    }

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Native.POINT p);

    // The window under the point belongs to the target window (or a popup of its process).
    public static bool PointBelongsTo(Point p, IntPtr window)
    {
        var under = WindowFromPoint(new Native.POINT { X = p.X, Y = p.Y });
        if (under == IntPtr.Zero) return false;
        Native.GetWindowThreadProcessId(under, out var a);
        Native.GetWindowThreadProcessId(window, out var b);
        if (a != b) return false;
        var root = GetAncestor(under, 3);
        return root == GetAncestor(window, 3) || Native.ClassName(GetAncestor(under, 2)) != Native.ClassName(GetAncestor(window, 2));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanW(char ch);

    private static INPUT Mouse(uint flags, uint data = 0) => new() { type = INPUT_MOUSE, u = new UNION { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data, dwExtraInfo = Tag } } };
    private static INPUT Key(ushort vk, bool up, bool extended = false) => new() { type = INPUT_KEYBOARD, u = new UNION { ki = new KEYBDINPUT { wVk = vk, dwFlags = (up ? KEYUP : 0) | (extended ? EXTENDED : 0), dwExtraInfo = Tag } } };
    private static INPUT Char(char c, bool up) => new() { type = INPUT_KEYBOARD, u = new UNION { ki = new KEYBDINPUT { wScan = c, dwFlags = UNICODE | (up ? KEYUP : 0), dwExtraInfo = Tag } } };

    private static void Send(params INPUT[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    public static void Click(Point p, string button = "left", int count = 1)
    {
        SetCursorPos(p.X, p.Y);
        Thread.Sleep(60);
        var (down, up) = button switch { "right" => (RIGHTDOWN, RIGHTUP), "middle" => (MIDDLEDOWN, MIDDLEUP), _ => (LEFTDOWN, LEFTUP) };
        for (int i = 0; i < count; i++) { Send(Mouse(down), Mouse(up)); Thread.Sleep(40); }
    }

    public static void Wheel(Point p, int notches)
    {
        SetCursorPos(p.X, p.Y);
        Send(Mouse(WHEEL, unchecked((uint)(notches * 120))));
    }

    public static void Drag(Point from, Point to)
    {
        SetCursorPos(from.X, from.Y);
        Send(Mouse(LEFTDOWN));
        for (int i = 1; i <= 12; i++) { SetCursorPos(from.X + (to.X - from.X) * i / 12, from.Y + (to.Y - from.Y) * i / 12); Thread.Sleep(20); }
        Send(Mouse(LEFTUP));
    }

    public static void Type(string text)
    {
        foreach (var c in text)
        {
            if (c == '\n') { Chord("Enter"); continue; }
            Send(Char(c, false), Char(c, true));
            Thread.Sleep(8);
        }
    }

    private static readonly Dictionary<string, ushort> Vk = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Backspace"] = 0x08, ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Esc"] = 0x1B, ["Space"] = 0x20, ["PgUp"] = 0x21, ["PgDn"] = 0x22,
        ["End"] = 0x23, ["Home"] = 0x24, ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["PrtScn"] = 0x2C,
        ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["Apps"] = 0x5D, ["CapsLock"] = 0x14, ["NumLock"] = 0x90, ["ScrollLock"] = 0x91, ["Pause"] = 0x13,
        ["Ctrl"] = 0x11, ["Alt"] = 0x12, ["Shift"] = 0x10, ["Win"] = 0x5B,
    };
    private static readonly HashSet<ushort> Extended = new() { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5D, 0x5B };

    public static ushort? KeyCode(string name)
    {
        if (Vk.TryGetValue(name, out var v)) return v;
        if (name.Length == 1 && char.IsLetterOrDigit(name[0])) return char.ToUpperInvariant(name[0]);
        if (name.Length >= 2 && name[0] is 'F' or 'f' && int.TryParse(name[1..], out var f) && f is >= 1 and <= 24) return (ushort)(0x6F + f);
        if (name.StartsWith("VK", StringComparison.OrdinalIgnoreCase) && name.Length == 4 && ushort.TryParse(name[2..], System.Globalization.NumberStyles.HexNumber, null, out var hex)) return hex;
        return name.Length == 1 ? null : null;
    }

    // "Ctrl+Shift+S": modifiers down, key down/up, modifiers up (reverse order).
    public static void Chord(string chord)
    {
        var parts = chord.Split('+');
        var codes = new List<ushort>();
        foreach (var p in parts)
        {
            if (KeyCode(p) is ushort c) codes.Add(c);
            else if (p.Length == 1 && VkKeyScanW(p[0]) is short scan && scan != -1)
            {
                // Punctuation ("Ctrl+.", "Ctrl+/"): the key that makes it on this keyboard layout,
                // plus Shift when the layout needs it.
                if ((scan & 0x100) != 0 && !codes.Contains(0x10)) codes.Insert(0, 0x10);
                codes.Add((ushort)(scan & 0xFF));
            }
            else throw new ArgumentException($"unknown key '{p}' in [{chord}]");
        }
        var seq = new List<INPUT>();
        foreach (var c in codes) seq.Add(Key(c, false, Extended.Contains(c)));
        for (int i = codes.Count - 1; i >= 0; i--) seq.Add(Key(codes[i], true, Extended.Contains(codes[i])));
        Send(seq.ToArray());
        Thread.Sleep(30);
    }
}
