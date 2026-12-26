using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace StepRecorder;

// Keeping recorded knowledge current and findable: verify a recording against the installed app,
// merge several recordings of one task into a procedure with variants, search across all
// recordings, and export a guide as Markdown.
public static class Knowledge
{
    // ---------------------------------------------------------------- verify

    public sealed record VerifyStep(int Step, string Status, string? Control);   // found | not-visible | no-target

    // Checks every step's control can be found in the program as it runs now. Controls inside menus
    // or dialogs only exist once they are open, so "not-visible" is not a failure on its own; a
    // changed program version or controls missing from the main window are what to look at.
    public static (VerifyInfo info, List<VerifyStep> steps, string? note) Verify(RecordingResult r)
    {
        var actions = Matcher.Actions(r);
        var first = actions.FirstOrDefault(s => s.ProcessName != null) ?? throw new InvalidOperationException("the recording has no application steps");
        if (!Locator.Running(first.ProcessName))
            throw new InvalidOperationException($"{first.ProcessName} is not running: open it (with the recording's starting window) and verify again");
        string? version = null;
        try
        {
            var p = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(first.ProcessName)).First();
            version = p.MainModule?.FileVersionInfo.FileVersion;
        }
        catch { }
        var locator = new Locator();
        var list = new List<VerifyStep>();
        foreach (var s in actions)
        {
            if (s.Element?.Name == null && s.Element?.AutomationId == null) { list.Add(new(s.Number, "no-target", null)); continue; }
            var f = locator.Find(s, 1500);
            list.Add(new(s.Number, f != null ? "found" : "not-visible", s.Element.Name ?? s.Element.AutomationId));
        }
        var info = new VerifyInfo
        {
            Time = DateTime.Now, AppVersion = version, Checked = list.Count(x => x.Status != "no-target"),
            Found = list.Count(x => x.Status == "found"), NotVisible = list.Count(x => x.Status == "not-visible"),
            VersionChanged = version != null && first.ProcessVersion != null && version != first.ProcessVersion,
            ReplayPassed = r.Verified?.ReplayPassed == true && r.Verified.AppVersion == version,
        };
        string? note = info.VersionChanged ? $"{first.ProcessName} changed from {first.ProcessVersion} to {version}: check the guide's screenshots and wording" : null;
        return (info, list, note);
    }

    // ---------------------------------------------------------------- merge

    // The first recording is the main path. Steps the others share are counted (seenIn); steps only
    // another recording has are inserted where they happened, labelled with that recording's variant
    // (its title), with their screenshots copied in.
    public static RecordingResult Merge(List<(RecordingResult r, string dir)> sources, string outDir)
    {
        if (sources.Count < 2) throw new ArgumentException("merge needs at least two recordings");
        var (baseRec, baseDir) = sources[0];
        Directory.CreateDirectory(Path.Combine(outDir, "screenshots"));
        var merged = RecordingStore.Parse(System.Text.Json.JsonSerializer.Serialize(baseRec, OutputWriter.Json));
        merged.Output = outDir;
        merged.Verified = null;   // a new procedure: nothing about it has been replayed or verified yet
        merged.Enhanced = null;
        merged.Variants = sources.Select((s, i) => s.r.Title ?? $"Recording {i + 1}").ToList();
        foreach (var s in merged.Steps) { s.SeenIn = 1; CopyShot(baseDir, outDir, s, ""); }

        for (int k = 1; k < sources.Count; k++)
        {
            var (other, otherDir) = sources[k];
            string label = other.Title ?? $"Recording {k + 1}";
            var mainActions = Matcher.Actions(merged);
            var pairs = Matcher.Align(mainActions, Matcher.Actions(other));
            Step? anchor = null;   // the merged step the next inserted step goes after
            var inserts = new List<(Step? after, Step step)>();
            foreach (var p in pairs)
            {
                if (p.Status is "matched" or "out-of-order" && p.Reference != null)
                {
                    p.Reference.SeenIn = (p.Reference.SeenIn ?? 1) + 1;
                    // A step only another variant had, found again here: it belongs to both.
                    if (p.Reference.Variant != null && !p.Reference.Variant.Split(" or ").Contains(label)) p.Reference.Variant += " or " + label;
                    anchor = p.Reference;
                }
                else if (p.Status == "missed") anchor = p.Reference;
                else if (p.Status == "extra") inserts.Add((anchor, p.Attempt!));
            }
            foreach (var group in inserts.GroupBy(x => x.after))
            {
                int at = group.Key == null ? 0 : merged.Steps.IndexOf(group.Key) + 1;
                foreach (var (_, st) in group)
                {
                    var copy = RecordingStore.Parse(System.Text.Json.JsonSerializer.Serialize(new RecordingResult { Steps = { st } }, OutputWriter.Json)).Steps[0];
                    copy.Variant = label;
                    copy.SeenIn = 1;
                    CopyShot(otherDir, outDir, copy, $"v{k + 1}-");
                    merged.Steps.Insert(at++, copy);
                }
            }
            merged.Narration = null;
        }
        // Steps every recording shares are the backbone; the rest belong to one variant or another.
        RecordingStore.Renumber(merged);
        foreach (var s in merged.Steps) s.GeneratedInstruction = Instructions.For(s);
        merged.Audio = null;
        merged.Files = new();
        RecordingStore.SaveAndRebuildGuide(merged, outDir);
        return merged;
    }

    private static void CopyShot(string fromDir, string toDir, Step s, string prefix)
    {
        if (s.Screenshot == null) return;
        var src = Path.Combine(fromDir, "screenshots", s.Screenshot);
        if (!File.Exists(src)) { s.Screenshot = null; return; }
        string name = prefix + s.Screenshot;
        File.Copy(src, Path.Combine(toDir, "screenshots", name), true);
        s.Screenshot = name;
        s.FullScreenshot = null;
    }

    // ---------------------------------------------------------------- search

    public sealed record Hit(string Recording, string Title, int? Step, string Field, string Snippet, double Score);

    // Every term must appear (case-insensitive) in the field; titles and instructions rank above notes.
    public static List<Hit> Search(string query, IEnumerable<Library.Entry> entries, int limit = 50)
    {
        var terms = Regex.Split(query.ToLowerInvariant(), @"\s+").Where(t => t.Length > 0).ToArray();
        if (terms.Length == 0) return new();
        var hits = new List<Hit>();
        foreach (var e in entries)
        {
            RecordingResult r;
            string dir;
            try { (r, dir) = RecordingStore.Load(e.Path); } catch { continue; }
            void Try(int? step, string field, string? text, double weight)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                var low = text.ToLowerInvariant();
                if (!terms.All(t => low.Contains(t))) return;
                int i = low.IndexOf(terms[0], StringComparison.Ordinal);
                int a = Math.Max(0, i - 50), b = Math.Min(text.Length, i + 110);
                string snip = (a > 0 ? "…" : "") + text[a..b].Replace('\n', ' ') + (b < text.Length ? "…" : "");
                hits.Add(new Hit(dir, r.Title ?? e.Title, step, field, StripMarkup(snip), weight * terms.Length));
            }
            Try(null, "title", r.Title ?? e.Title, 5);
            Try(null, "summary", r.Summary, 3);
            Try(null, "tags", r.Tags != null ? string.Join(" ", r.Tags) : null, 3);
            foreach (var g in r.Glossary ?? new()) Try(null, "glossary", $"{g.Term}: {g.Meaning}", 2);
            foreach (var s in r.Steps.Where(s => !s.Hidden))
            {
                Try(s.Number, "instruction", Instructions.Text(s), 2);
                Try(s.Number, "why", s.Why, 1.5);
                Try(s.Number, "warning", s.Warning, 1.5);
                Try(s.Number, "decision", s.Decision, 1.5);
                Try(s.Number, "note", s.Comment, 1.2);
                Try(s.Number, "narration", s.Narration, 1);
                Try(s.Number, "control", s.Element?.Name, 1);
                Try(s.Number, "typed", s.Keys, 0.8);
                Try(s.Number, "window", s.WindowTitle, 0.5);
            }
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Title).ThenBy(h => h.Step).Take(limit).ToList();
    }

    private static string StripMarkup(string s) => Regex.Replace(s, @"\*\*|`|\[\[|\]\]", "");

    // ---------------------------------------------------------------- export

    // Guide.md plus md-images/ (redacted), for wikis, SharePoint, Confluence or a repository.
    public static string ExportMarkdown(RecordingResult r, string dir)
    {
        var imgDir = Path.Combine(dir, "md-images");
        if (Directory.Exists(imgDir)) Directory.Delete(imgDir, true);   // no stale images of removed steps
        Directory.CreateDirectory(imgDir);
        var ps = r.Parameters;
        var md = new StringBuilder();
        var actions = Matcher.Actions(r);
        string app = actions.Count > 0 ? Instructions.AppName(actions[0]) : "the application";
        md.Append($"# {r.Title ?? $"How to complete the task in {app}"}\n\n");
        md.Append($"*{actions.Count} steps · recorded {r.Started:MMMM d, yyyy}*\n\n");
        if (r.Summary != null) md.Append(r.Summary).Append("\n\n");
        var pre = new List<string>();
        if (r.Audience != null) pre.Add($"For: {r.Audience}");
        pre.AddRange(r.Prerequisites ?? new());
        if (pre.Count > 0) { md.Append("## Before you start\n\n"); foreach (var p in pre) md.Append($"- {Keys(p)}\n"); md.Append('\n'); }
        if (ps is { Count: > 0 })
        {
            md.Append("## Information you need\n\n| Input | Example | What it is |\n|---|---|---|\n");
            foreach (var p in ps) md.Append($"| {p.Name} | `{p.Value}` | {p.Description} |\n");
            md.Append('\n');
        }
        md.Append("## Steps\n\n");
        int n = 0;
        foreach (var s in r.Steps.Where(s => !s.Hidden))
        {
            if (s.Action == "User Comment") { md.Append($"> **Note:** {Keys(s.Instruction ?? s.Comment ?? "")}\n\n"); continue; }
            n++;
            md.Append($"{n}. {Keys(Instructions.Text(s))}{(s.Variant != null ? $" *(only when: {s.Variant})*" : "")}\n");
            if (s.Instruction == null && s.Action == "Keyboard Input" && Instructions.DataGrid(s) is var (_, rows))
            {
                md.Append("\n   | " + string.Join(" | ", rows[0]) + " |\n   |" + string.Concat(rows[0].Select(_ => "---|")) + "\n");
                foreach (var row in rows.Skip(1)) md.Append("   | " + string.Join(" | ", row) + " |\n");
                md.Append('\n');
            }
            if (s.Why != null) md.Append($"   - *Why:* {Keys(s.Why)}\n");
            if (s.Decision != null) md.Append($"   - **Decision point:** {Keys(s.Decision)}\n");
            if (s.Expected != null) md.Append($"   - *You should see:* {Keys(s.Expected)}\n");
            if (s.Warning != null) md.Append($"   - ⚠️ {Keys(s.Warning)}\n");
            if (RecordingStore.HasShot(dir, s))
            {
                var name = $"step{n:D2}{Path.GetExtension(s.Screenshot)}";
                File.WriteAllBytes(Path.Combine(imgDir, name), ImageRender.Bytes(dir, s, out _));
                md.Append($"\n   ![Step {n}](md-images/{name})\n");
            }
            md.Append('\n');
        }
        if (r.Mistakes is { Count: > 0 }) { md.Append("## Common mistakes\n\n"); foreach (var m in r.Mistakes) md.Append($"- {Keys(m)}\n"); md.Append('\n'); }
        if (r.Glossary is { Count: > 0 }) { md.Append("## Glossary\n\n"); foreach (var g in r.Glossary) md.Append($"- **{g.Term}**: {g.Meaning}\n"); md.Append('\n'); }
        var path = Path.Combine(dir, "Guide.md");
        File.WriteAllText(path, md.ToString(), new UTF8Encoding(false));
        return path;
    }

    // [[Ctrl+S]] -> <kbd>Ctrl</kbd>+<kbd>S</kbd>, which GitHub, Azure DevOps and most wikis render.
    private static string Keys(string s) => Regex.Replace(s, @"\[\[(.+?)\]\]", m => string.Join("+", m.Groups[1].Value.Split('+').Select(k => $"<kbd>{k}</kbd>")));
}
