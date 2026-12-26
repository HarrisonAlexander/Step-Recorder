using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StepRecorder;

// Builds an agent skill from a recording: SKILL.md with the procedure in plain language, its inputs
// (the recording's parameters), the reasons, expected results and pitfalls captured in the Studio or
// by `steprec enhance`, the UI Automation target of every step (so an agent can find the same
// control), and procedure.json, which `steprec replay <skill dir> --param name=value` runs against
// the live application. Screenshots are copied redacted.
public static class SkillWriter
{
    private static readonly Dictionary<int, string> TypeNames = new()
    {
        [50000] = "Button", [50002] = "CheckBox", [50003] = "ComboBox", [50004] = "Edit", [50005] = "Hyperlink",
        [50006] = "Image", [50007] = "ListItem", [50008] = "List", [50009] = "Menu", [50010] = "MenuBar",
        [50011] = "MenuItem", [50013] = "RadioButton", [50018] = "Tab", [50019] = "TabItem", [50020] = "Text",
        [50021] = "ToolBar", [50024] = "TreeItem", [50025] = "Custom", [50026] = "Group", [50028] = "DataGrid",
        [50029] = "DataItem", [50030] = "Document", [50031] = "SplitButton", [50032] = "Window", [50033] = "Pane",
    };

    public static string TypeName(int id) => TypeNames.TryGetValue(id, out var n) ? n : id.ToString();

    public static string Slug(string s)
    {
        s = Regex.Replace(s.ToLowerInvariant(), @"^how to\s+", "");
        s = Regex.Replace(s, @"[^a-z0-9]+", "-").Trim('-');
        return s.Length > 48 ? s[..48].TrimEnd('-') : s.Length == 0 ? "recorded-task" : s;
    }

    private static string Plain(string s) => Regex.Replace(s, @"\[\[(.+?)\]\]", "**$1**");

    public static string Write(RecordingResult r, string recordingDir, string outRoot, string? name)
    {
        var steps = r.Steps.Where(s => !s.Hidden).ToList();
        var actions = steps.Where(s => s.Action != "User Comment").ToList();
        if (actions.Count == 0) throw new InvalidOperationException("the recording has no actions to turn into a skill");
        var first = actions[0];
        string app = Instructions.AppName(first);
        string title = r.Title ?? $"Complete the task in {app}";
        string slug = Slug(name ?? title);
        string dir = Path.Combine(outRoot, slug);
        var shotDir = Path.Combine(dir, "reference", "screenshots");
        if (Directory.Exists(shotDir)) Directory.Delete(shotDir, true);
        Directory.CreateDirectory(shotDir);
        var ps = r.Parameters ?? new();

        string task = Regex.Replace(title, @"^how to\s+", "", RegexOptions.IgnoreCase).TrimEnd('.');
        var apps = Instructions.Apps(actions);

        var md = new StringBuilder();
        md.Append("---\n");
        md.Append($"name: {slug}\n");
        string inApp = task.Contains(app, StringComparison.OrdinalIgnoreCase) ? "" : $" in {app}";
        string what = r.Summary is { Length: > 0 } sum ? Regex.Replace(sum, @"\s+", " ").TrimEnd('.') + ". " : $"{Cap(task)}{inApp}, following a procedure recorded from a real session. ";
        md.Append($"description: {Yaml($"{what}Use when asked to {task.ToLowerInvariant()}, or to explain or document how to do it in {app}.")}\n");
        md.Append("---\n\n");
        md.Append($"# {Cap(task)}\n\n");
        if (r.Summary is { Length: > 0 }) md.Append(r.Summary.Trim()).Append("\n\n");
        bool verified = r.Verified?.ReplayPassed == true;
        md.Append($"> Built by steprec from a recording made {r.Started:yyyy-MM-dd HH:mm} ({actions.Count} actions)");
        md.Append(r.Enhanced != null ? $", reviewed by {r.Enhanced.Engine}" : "");
        md.Append(verified ? $"; replay verified {r.Verified!.Time:yyyy-MM-dd}" : "; not yet verified by replay");
        md.Append(". Check the inputs and the result before relying on it.\n\n");

        if (ps.Count > 0)
        {
            md.Append("## Inputs\n\n| Input | Example (recorded) | What it is |\n|---|---|---|\n");
            foreach (var p in ps) md.Append($"| `{p.Name}` | `{Cell(p.Value)}` | {Cell(p.Description ?? "")} |\n");
            md.Append("\nAsk for any input you were not given. Do not reuse the recorded example unless the user says to.\n\n");
        }

        md.Append("## Before you start\n\n");
        foreach (var (a, exe, ver) in apps) md.Append($"- {a} (`{exe}`{(ver != null ? $" {ver}" : "")}) is installed and open.\n");
        if (first.WindowTitle is { Length: > 0 } w0) md.Append($"- The recording started in the window \"{w0.TrimStart('*')}\".\n");
        foreach (var p in r.Prerequisites ?? new()) md.Append($"- {Plain(p)}\n");
        md.Append('\n');

        md.Append("## Procedure\n\n");
        int n = 0;
        var selectors = new StringBuilder();
        string? lastShot = null;
        foreach (var s in steps)
        {
            if (s.Action == "User Comment") { md.Append($"   > Note: {s.Instruction ?? s.Comment}\n\n"); continue; }
            n++;
            string instr = Instructions.WithPlaceholders(Instructions.Text(s), ps);
            md.Append($"{n}. {Plain(instr)}{(s.Variant != null ? $" *(only when: {s.Variant})*" : "")}\n");
            if (s.Action == "Keyboard Input" && s.Instruction == null && Instructions.DataGrid(s) is var (_, rows))
            {
                md.Append('\n');
                md.Append("   | " + string.Join(" | ", rows[0].Select(Cell)) + " |\n");
                md.Append("   |" + string.Concat(rows[0].Select(_ => "---|")) + "\n");
                foreach (var row in rows.Skip(1)) md.Append("   | " + string.Join(" | ", row.Select(Cell)) + " |\n");
                md.Append('\n');
            }
            if (s.Why != null) md.Append($"   - Why: {Plain(s.Why)}\n");
            if (s.Decision != null) md.Append($"   - **Decision:** {Plain(s.Decision)}\n");
            if (s.Expected != null) md.Append($"   - Expect: {Plain(s.Expected)}\n");
            if (s.Warning != null) md.Append($"   - Watch out: {Plain(s.Warning)}\n");
            if (!string.IsNullOrWhiteSpace(s.Narration)) md.Append($"   - The person recording said: \"{s.Narration}\"\n");
            if (RecordingStore.HasShot(recordingDir, s))
            {
                string shot = $"step{n:D2}{Path.GetExtension(s.Screenshot)}";
                File.WriteAllBytes(Path.Combine(shotDir, shot), ImageRender.Bytes(recordingDir, s, out _));
                md.Append($"   - Screenshot: [reference/screenshots/{shot}](reference/screenshots/{shot})\n");
                lastShot = shot;
            }
            md.Append('\n');

            var e = s.Element;
            string type = e != null ? TypeName(e.ControlTypeId) : "";
            selectors.Append($"| {n} | {Cell(ActionWord(s))} | {Cell(e?.Name ?? "")} | {type} | {Cell(e?.AutomationId ?? "")} | {Cell(e?.ClassName ?? "")} | {Cell(s.WindowTitle?.TrimStart('*') ?? "")} | {Cell(Instructions.WithPlaceholders(s.Keys ?? "", ps))} |\n");
        }

        var notes = steps.Where(s => s.Action == "User Comment" && !string.IsNullOrWhiteSpace(s.Comment)).Select(s => s.Comment!).ToList();
        if (notes.Count > 0 || r.Mistakes is { Count: > 0 })
        {
            md.Append("## Context from the recording\n\n");
            foreach (var c in notes) md.Append($"- {c}\n");
            foreach (var m in r.Mistakes ?? new()) md.Append($"- Common mistake: {Plain(m)}\n");
            md.Append('\n');
        }
        if (r.Glossary is { Count: > 0 })
        {
            md.Append("## Terms\n\n");
            foreach (var g in r.Glossary) md.Append($"- **{g.Term}**: {g.Meaning}\n");
            md.Append('\n');
        }

        md.Append("## Run it\n\n");
        md.Append("`procedure.json` is the recorded procedure. The step-recorder skill's `steprec.exe` can run it against the open application, ");
        md.Append("finding each control by UI Automation and typing the inputs:\n\n```powershell\n");
        md.Append($"steprec replay \"<this skill's folder>\"{string.Concat(ps.Select(p => $" --param {p.Name}=\"...\""))}\n");
        md.Append("steprec replay \"<this skill's folder>\" --dry-run     # only check every control can be found\n```\n\n");
        md.Append("Replay stops at the first control it cannot find and reports it as JSON. Then do the remaining steps by hand ");
        md.Append("(or with computer use) from the procedure above.\n\n");

        md.Append("## Finding the controls (UI Automation)\n\n");
        md.Append("When driving the application yourself (UI Automation, pywinauto, FlaUI, or computer use), locate each target in the application window by ");
        md.Append("AutomationId when it has one, otherwise by Name plus ControlType. Window titles include the document name, so match them by the application part. ");
        md.Append("Keyboard steps send the keys listed; `\"text\"` is typed literally and `{input}` means the value of that input.\n\n");
        md.Append("| Step | Action | Name | ControlType | AutomationId | ClassName | Window | Keys |\n|---|---|---|---|---|---|---|---|\n");
        md.Append(selectors);
        md.Append("\nThe full UI Automation ancestry of every target is in `procedure.json` (`uiaStack`).\n\n");

        var last = actions[^1];
        md.Append("## Check the result\n\n");
        md.Append("- Compare the application with the final screenshot of the recording");
        if (lastShot != null) md.Append($" ([reference/screenshots/{lastShot}](reference/screenshots/{lastShot}))");
        md.Append(".\n- Confirm the last action took effect: " + Plain(last.Expected ?? Instructions.Text(last)) + "\n\n");

        md.Append("## Source\n\n");
        md.Append($"Recorded with steprec on {r.Started:yyyy-MM-dd} ({(r.Stopped - r.Started).TotalSeconds:0} s). ");
        md.Append("`reference/Guide.html` is the human-readable guide.\n");

        File.WriteAllText(Path.Combine(dir, "SKILL.md"), md.ToString(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "procedure.json"), JsonSerializer.Serialize(Procedure(r), OutputWriter.Json), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "reference", "Guide.html"), GuideWriter.Build(r, recordingDir), new UTF8Encoding(false));
        var stale = Path.Combine(dir, "reference", "steps.json");   // written by older versions, unredacted
        if (File.Exists(stale)) File.Delete(stale);
        return dir;
    }

    // The recording without what a replay does not need and a skill should not carry
    // (screenshot file names, raw narration, process ids).
    public static RecordingResult Procedure(RecordingResult r)
    {
        var json = JsonSerializer.Serialize(r, OutputWriter.Json);
        var p = RecordingStore.Parse(json);
        p.Output = "";
        p.Files = new();
        p.Audio = null;
        p.Narration = null;
        p.Steps.RemoveAll(s => s.Hidden);   // hidden = left out on purpose (noise, or something private)
        foreach (var s in p.Steps)
        {
            s.Screenshot = null; s.FullScreenshot = null; s.ScreenshotBounds = null;
            s.Redactions = null; s.Annotations = null; s.ProcessId = 0;
        }
        return p;
    }

    private static string ActionWord(Step s) => s.Action switch
    {
        "Mouse Left Click" => "click", "Mouse Left Double Click" => "double-click", "Mouse Right Click" => "right-click",
        "Keyboard Input" => "keys", "Mouse Drag Start" => "drag from", "Mouse Drag End" => "drop on",
        _ => s.Action.ToLowerInvariant(),
    };

    private static string Cell(string s) => s.Replace("|", "\\|").Replace("\n", " ");
    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static string Yaml(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
