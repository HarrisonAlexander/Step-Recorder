using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace StepRecorder;

public sealed class ReplayOptions
{
    public Dictionary<string, string> Params = new();
    public bool DryRun;
    public bool UseRecorded;          // run with the recorded example values when an input is not given
    public bool Launch;               // start the program first if it is not running
    public int DelayMs = 600;
    public int FindTimeoutMs = 5000;
}

// `steprec replay`: runs a recording or a skill's procedure.json in the live application. Each
// control is found again by UI Automation (Locator), then clicked or typed into with real input, as
// the person did. Inputs replace the recorded values. It stops at the first control it cannot find
// (and Esc stops it at any time), reporting exactly how far it got.
public static class Replay
{
    public sealed record StepResult(int Step, string Action, string Status, string? Detail);

    public static (RecordingResult r, string dir, bool skill) Load(string path)
    {
        var full = Path.GetFullPath(path);
        var proc = Path.Combine(full, "procedure.json");
        if (File.Exists(proc)) return (RecordingStore.Parse(File.ReadAllText(proc)), full, true);
        var (r, dir) = RecordingStore.Load(full);
        return (r, dir, false);
    }

    // Recorded value -> value to type, for every parameter.
    public static Dictionary<string, string> Substitutions(RecordingResult r, ReplayOptions o, out List<string> missing)
    {
        missing = new();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in r.Parameters ?? new())
        {
            if (string.IsNullOrEmpty(p.Value)) throw new ArgumentException($"input '{p.Name}' has no recorded value to replace");
            if (!o.Params.TryGetValue(p.Name, out var v)) { if (!o.UseRecorded) missing.Add(p.Name); continue; }
            if (map.ContainsKey(p.Value)) throw new ArgumentException($"inputs share the recorded value '{p.Value}': give them different example values");
            map[p.Value] = v;
        }
        foreach (var k in o.Params.Keys.Where(k => r.Parameters?.Any(p => p.Name == k) != true))
            throw new ArgumentException($"unknown input '{k}' (this procedure takes: {string.Join(", ", r.Parameters?.Select(p => p.Name) ?? new[] { "none" })})");
        return map;
    }

    public static string Substitute(string text, Dictionary<string, string> map)
    {
        if (map.Count == 0) return text;
        if (map.TryGetValue(text, out var whole)) return whole;
        // One pass, longest value first, whole values only: "1" must not rewrite the 1 in "2150", and
        // a replacement is never itself replaced again.
        var alternatives = string.Join("|", map.Keys.OrderByDescending(k => k.Length).Select(System.Text.RegularExpressions.Regex.Escape));
        return System.Text.RegularExpressions.Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}])(?:{alternatives})(?![\p{{L}}\p{{N}}])", m => map[m.Value]);
    }

    public static (bool ok, List<StepResult> steps) Run(RecordingResult r, ReplayOptions o, Action<string>? log = null)
    {
        var map = Substitutions(r, o, out var missing);
        if (missing.Count > 0 && !o.DryRun)
            throw new ArgumentException($"missing inputs: {string.Join(", ", missing)} (pass --param name=value, or --use-recorded to reuse the recorded values)");
        var steps = Matcher.Actions(r);
        var results = new List<StepResult>();
        var locator = new Locator();

        if (o.Launch && !o.DryRun && steps.FirstOrDefault(s => s.ProcessName != null) is { } first && !Locator.Running(first.ProcessName))
        {
            if (first.ProcessPath == null || !File.Exists(first.ProcessPath)) throw new InvalidOperationException($"{first.ProcessName} is not running and its path is unknown");
            Process.Start(new ProcessStartInfo(first.ProcessPath) { UseShellExecute = true });
            var until = DateTime.Now.AddSeconds(20);
            while (Locator.MainWindow(first) == IntPtr.Zero && DateTime.Now < until) Thread.Sleep(500);
            Thread.Sleep(1500);
        }

        Point? dragFrom = null;
        foreach (var s in steps)
        {
            if (!o.DryRun && Input.EscapePressed()) { results.Add(new(s.Number, s.Action, "stopped", "Esc pressed")); return (false, results); }
            log?.Invoke($"step {s.Number}: {Instructions.Text(s)}");
            if (!Locator.Running(s.ProcessName))
            {
                results.Add(new(s.Number, s.Action, "not-running", $"{s.ProcessName} is not running (use --launch, or open it first)"));
                return (false, results);
            }

            if (s.Action == "Keyboard Input")
            {
                var tokens = Instructions.Tokens(s);
                if (tokens.Any(t => t.EndsWith("characters]") || t.EndsWith("character]")))
                {
                    results.Add(new(s.Number, s.Action, "cannot-replay", "the typed text was not recorded (record with --record-text)"));
                    return (false, results);
                }
                // Typing went into a named field: it must be found again, or the keys (Enter, Delete,
                // the inputs) would land in whichever field happens to have focus.
                bool namedField = s.Element != null && s.Element.ControlTypeId is not (50032 or 50033)
                    && (s.Element.Name != null || s.Element.AutomationId != null);
                var target = namedField ? locator.Find(s, o.DryRun ? 1000 : o.FindTimeoutMs) : null;
                if (o.DryRun) { results.Add(new(s.Number, s.Action, target != null ? "found" : namedField ? "not-visible" : "approximate", s.Element?.Name)); continue; }
                if (namedField && target == null)
                {
                    results.Add(new(s.Number, s.Action, "not-found", $"could not find {Describe(s)} to type into; nothing was typed"));
                    return (false, results);
                }
                var win = target?.Window ?? Locator.MainWindow(s, locator.Preferred);
                if (!Input.Focus(win))
                {
                    results.Add(new(s.Number, s.Action, "not-in-front", $"could not bring \"{Native.WindowText(win)}\" to the front; nothing was typed"));
                    return (false, results);
                }
                if (target != null) { try { target.Element.SetFocus(); } catch { } }
                if (!Input.InFront(win))
                {
                    results.Add(new(s.Number, s.Action, "not-in-front", "the application lost focus; nothing was typed"));
                    return (false, results);
                }
                Keep(locator, win, s);
                foreach (var t in tokens)
                {
                    if (!Input.InFront(win))
                    {
                        results.Add(new(s.Number, s.Action, "not-in-front", "the application lost focus while typing; stopped"));
                        return (false, results);
                    }
                    if (t.Length >= 2 && t[0] == '"' && t[^1] == '"') Input.Type(Substitute(t[1..^1], map));
                    else if (t.StartsWith('[') && t.EndsWith(']')) Input.Chord(t[1..^1]);
                }
                results.Add(new(s.Number, s.Action, "done", target != null ? "typed into " + s.Element?.Name : "typed into the focused window"));
            }
            else
            {
                Point? at = null;
                string how;
                var found = s.Element?.Name != null || s.Element?.AutomationId != null ? locator.Find(s, o.DryRun ? 1000 : o.FindTimeoutMs) : null;
                var into = found?.Window ?? Locator.MainWindow(s, locator.Preferred);
                if (found != null) { at = new Point(found.Bounds.X + found.Bounds.Width / 2, found.Bounds.Y + found.Bounds.Height / 2); how = found.Exact ? "by id" : "by name"; }
                else if (s.Element?.Name == null && s.Element?.AutomationId == null && s.Cursor is { } c && s.ScreenshotBounds is { } b && Native.VisibleBounds(into) is { } wr)
                { at = new Point(wr.Left + c[0] - b[0], wr.Top + c[1] - b[1]); how = "at the recorded position in the window"; }
                else how = "";

                if (o.DryRun) { results.Add(new(s.Number, s.Action, found != null ? "found" : at != null ? "approximate" : "not-visible", s.Element?.Name)); continue; }
                if (at is not Point p)
                {
                    results.Add(new(s.Number, s.Action, "not-found", $"could not find {Describe(s)}"));
                    return (false, results);
                }
                if (!Input.Focus(into))
                {
                    results.Add(new(s.Number, s.Action, "not-in-front", $"could not bring \"{Native.WindowText(into)}\" to the front; nothing was clicked"));
                    return (false, results);
                }
                // Whatever is on top at that point (a topmost window, another program) would get the click.
                if (!Input.PointBelongsTo(p, into))
                {
                    results.Add(new(s.Number, s.Action, "covered", $"another window covers {Describe(s)}; nothing was clicked"));
                    return (false, results);
                }
                Keep(locator, into, s);
                switch (s.Action)
                {
                    case "Mouse Left Click": Input.Click(p); break;
                    case "Mouse Left Double Click": Input.Click(p, "left", 2); break;
                    case "Mouse Right Click": Input.Click(p, "right"); break;
                    case "Mouse Right Double Click": Input.Click(p, "right", 2); break;
                    case "Mouse Middle Click": Input.Click(p, "middle"); break;
                    case "Mouse Wheel up": Input.Wheel(p, Notches(s)); break;
                    case "Mouse Wheel down": Input.Wheel(p, -Notches(s)); break;
                    case "Mouse Drag Start": dragFrom = p; break;
                    case "Mouse Drag End": if (dragFrom is Point f) Input.Drag(f, p); dragFrom = null; break;
                    default: results.Add(new(s.Number, s.Action, "skipped", "action not replayable")); continue;
                }
                results.Add(new(s.Number, s.Action, "done", how));
            }
            Thread.Sleep(o.DelayMs);
        }
        bool ok = results.All(x => x.Status is "done" or "found" or "skipped");
        return (ok, results);
    }

    // Remember the program's main window once one is used, so later steps stay in it (menus and
    // dialogs are other windows and do not replace it).
    private static void Keep(Locator locator, IntPtr window, Step s)
    {
        if (locator.Preferred == IntPtr.Zero && s.WindowClass != null && Native.ClassName(window) == s.WindowClass) locator.Preferred = window;
    }

    // Wheel steps record how far they scrolled as "8 notches".
    private static int Notches(Step s) =>
        System.Text.RegularExpressions.Regex.Match(s.Keys ?? "", @"(\d+) notch") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 3;

    private static string Describe(Step s) => s.Element?.Name is string n ? $"\"{n}\" ({SkillWriter.TypeName(s.Element.ControlTypeId)})" : "the control";

    // After a full successful run: remember it on the recording or skill.
    public static void MarkVerified(RecordingResult r, string dir, bool skill, int steps)
    {
        r.Verified ??= new VerifyInfo();
        r.Verified.Time = DateTime.Now;
        r.Verified.ReplayPassed = true;
        r.Verified.Checked = steps;
        r.Verified.Found = steps;
        // The version that passed, so `verify` can tell when an update makes the replay stale.
        if (r.Steps.FirstOrDefault(s => s.ProcessName != null) is { } first)
        {
            try
            {
                var p = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(first.ProcessName)).FirstOrDefault();
                r.Verified.AppVersion = p?.MainModule?.FileVersionInfo.FileVersion ?? r.Verified.AppVersion;
                r.Verified.VersionChanged = r.Verified.AppVersion != null && first.ProcessVersion != null && r.Verified.AppVersion != first.ProcessVersion;
            }
            catch { }
        }
        if (skill)
        {
            File.WriteAllText(Path.Combine(dir, "procedure.json"), JsonSerializer.Serialize(r, OutputWriter.Json), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "reference", "verification.json"), JsonSerializer.Serialize(r.Verified, OutputWriter.Json), new UTF8Encoding(false));
        }
        else RecordingStore.Save(r, dir);
    }
}
