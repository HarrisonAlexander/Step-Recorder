using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Interop.UIAutomationClient;

namespace StepRecorder;

// Finds a recorded step's control in the application as it is running now: in any visible
// top-level window of the same program (menus and flyouts are their own windows), by AutomationId
// plus control type when the id is stable, else by Name plus control type, preferring the candidate
// whose parent matches and that sits closest to where the control was when recorded.
public sealed class Locator
{
    private const int UIA_AutomationIdPropertyId = 30011, UIA_NamePropertyId = 30005, UIA_ControlTypePropertyId = 30003;
    private readonly IUIAutomation _uia = new CUIAutomation8();

    public sealed record Found(IUIAutomationElement Element, Rectangle Bounds, IntPtr Window, bool Exact);

    // The window a replay or practice session is working in, once known: a program often has several
    // windows open (Notepad restores every tab of the last session), and the procedure must stay in one.
    public IntPtr Preferred { get; set; }

    // How likely a top-level window is the one the step was recorded in.
    public static double WindowScore(IntPtr h, Step s, IntPtr preferred = default)
    {
        double score = 0;
        if (h == preferred && h != IntPtr.Zero) score += 40;
        string title = Native.WindowText(h).TrimStart('*').Trim();
        string want = (s.WindowTitle ?? "").TrimStart('*').Trim();
        if (want.Length > 0 && string.Equals(title, want, StringComparison.OrdinalIgnoreCase)) score += 30;
        if (h == Native.GetForegroundWindow()) score += 8;   // an open menu or dialog is in front
        if (s.WindowClass != null && Native.ClassName(h) == s.WindowClass) score += 3;
        return score;
    }

    public static List<IntPtr> Windows(string? processName)
    {
        var list = new List<IntPtr>();
        if (string.IsNullOrEmpty(processName)) return list;
        var pids = new HashSet<uint>(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(processName)).Select(p => (uint)p.Id));
        if (pids.Count == 0) return list;
        var fg = Native.GetForegroundWindow();
        Native.EnumWindows((h, _) =>
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pids.Contains(pid) && Native.IsWindowVisible(h) && !Native.IsIconic(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        // Popups (menus) are usually on top of the z-order already; keep the foreground window early.
        return list.OrderBy(h => h == fg ? 0 : 1).ToList();
    }

    public static bool Running(string? processName) =>
        !string.IsNullOrEmpty(processName) && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(processName)).Length > 0;

    private static bool StableId(string? id) => !string.IsNullOrEmpty(id) && !id.All(c => char.IsDigit(c) || c == '.' || c == '-') && !Guid.TryParse(id, out _);

    // Waits up to `timeoutMs` for the control to appear (a menu that is still opening).
    public Found? Find(Step s, int timeoutMs = 3000)
    {
        if (s.Element is not { } e) return null;
        var deadline = DateTime.Now.AddMilliseconds(timeoutMs);
        do
        {
            var hit = RunWithTimeout(() => FindOnce(s, e), Math.Max(500, (int)(deadline - DateTime.Now).TotalMilliseconds));
            if (hit != null) return hit;
            Thread.Sleep(250);
        } while (DateTime.Now < deadline);
        return null;
    }

    private Found? FindOnce(Step s, ElementInfo e)
    {
        IUIAutomationCondition? cond = null;
        var type = _uia.CreatePropertyCondition(UIA_ControlTypePropertyId, e.ControlTypeId);
        bool exact = false;
        if (StableId(e.AutomationId)) { cond = _uia.CreateAndCondition(_uia.CreatePropertyCondition(UIA_AutomationIdPropertyId, e.AutomationId), type); exact = true; }
        else if (e.Name != null) cond = _uia.CreateAndCondition(_uia.CreatePropertyCondition(UIA_NamePropertyId, e.Name), type);
        if (cond == null) return null;

        var candidates = new List<(IUIAutomationElement el, Rectangle r, IntPtr w)>();
        var windows = Windows(s.ProcessName);
        foreach (var hwnd in windows) Search(hwnd, hwnd);
        // Office can drop the ribbon out of its main window's tree (Excel does once a side pane has
        // opened), though it is on screen: look inside the ribbon's and panes' own windows then.
        if (candidates.Count == 0)
            foreach (var hwnd in windows)
                foreach (var part in OfficeParts(hwnd)) Search(part, hwnd);
        if (candidates.Count == 0) return null;
        var best = candidates.OrderByDescending(c => Rank(c.el, c.r, c.w, s)).First();
        return new Found(best.el, best.r, best.w, exact || candidates.Count == 1);

        void Search(IntPtr from, IntPtr hwnd)
        {
            IUIAutomationElement root;
            try { root = _uia.ElementFromHandle(from); } catch (COMException) { return; }
            if (root == null) return;
            IUIAutomationElementArray all;
            try { all = root.FindAll(TreeScope.TreeScope_Subtree, cond); } catch (COMException) { return; }
            for (int i = 0; i < Math.Min(all.Length, 25); i++)
            {
                var el = all.GetElement(i);
                try
                {
                    if (el.CurrentIsOffscreen != 0) continue;
                    var b = el.CurrentBoundingRectangle;
                    var r = Rectangle.FromLTRB(b.left, b.top, b.right, b.bottom);
                    if (r.Width <= 0 || r.Height <= 0) continue;
                    candidates.Add((el, r, hwnd));
                }
                catch (COMException) { }
            }
        }
    }

    private static List<IntPtr> OfficeParts(IntPtr window)
    {
        var list = new List<IntPtr>();
        Native.EnumChildWindows(window, (h, _) =>
        {
            if (Native.IsWindowVisible(h) && Native.ClassName(h).StartsWith("NetUI", StringComparison.Ordinal)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private double Rank(IUIAutomationElement el, Rectangle r, IntPtr window, Step s)
    {
        double score = WindowScore(window, s, Preferred);
        try
        {
            var parent = _uia.ControlViewWalker.GetParentElement(el);
            if (parent != null && s.Element?.ParentName != null && parent.CurrentName == s.Element.ParentName) score += 10;
        }
        catch (COMException) { }
        // Closer to the recorded position (relative to the window) is better.
        if (Expected(s, window) is Rectangle want)
        {
            double dx = r.X + r.Width / 2.0 - (want.X + want.Width / 2.0), dy = r.Y + r.Height / 2.0 - (want.Y + want.Height / 2.0);
            score -= Math.Sqrt(dx * dx + dy * dy) / 100.0;
        }
        return score;
    }

    // Where the control should be now if the window layout is the same as when recorded:
    // the recorded control rectangle moved with the window.
    public static Rectangle? Expected(Step s, IntPtr window)
    {
        if (s.Element?.BoundingRectangle is not { } e || s.ScreenshotBounds is not { } b || window == IntPtr.Zero) return null;
        if (Native.VisibleBounds(window) is not { } wr) return null;
        return new Rectangle(wr.Left + (e[0] - b[0]), wr.Top + (e[1] - b[1]), e[2], e[3]);
    }

    // The main window of the recorded program (the one with the recorded window class, if any).
    public static IntPtr MainWindow(Step s, IntPtr preferred = default) =>
        Windows(s.ProcessName).OrderByDescending(h => WindowScore(h, s, preferred)).FirstOrDefault();

    // UI Automation blocks on a hung program. One worker at a time per Locator: while an earlier
    // lookup is still stuck, new ones return nothing instead of piling up more blocked threads.
    private Thread? _worker;

    private T? RunWithTimeout<T>(Func<T?> f, int ms) where T : class
    {
        if (_worker is { IsAlive: true } && !_worker.Join(ms)) return null;
        T? result = null;
        var t = new Thread(() => { try { result = f(); } catch { } }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.MTA);
        _worker = t;
        t.Start();
        return t.Join(ms) ? result : null;
    }
}
