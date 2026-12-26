using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace StepRecorder;

// Turns recorded steps into imperative, training-style instructions.
// Instructions use a tiny markup that Guide.html renders: **bold** for UI names,
// `code` for text to type, [[Ctrl+S]] for keys. Hand-edited instructions in steps.json use the same.
public static class Instructions
{
    private const int Button = 50000, CheckBox = 50002, ComboBox = 50003, Edit = 50004, Hyperlink = 50005,
        ListItem = 50007, Menu = 50009, MenuBar = 50010, MenuItem = 50011, RadioButton = 50013, TabItem = 50019,
        TreeItem = 50024, DataItem = 50029, Document = 50030, SplitButton = 50031, Window = 50032, Pane = 50033;

    private static readonly Dictionary<string, string> Shortcuts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl+S"] = "save", ["Ctrl+Shift+S"] = "save as", ["Ctrl+C"] = "copy", ["Ctrl+V"] = "paste",
        ["Ctrl+X"] = "cut", ["Ctrl+Z"] = "undo", ["Ctrl+Y"] = "redo", ["Ctrl+A"] = "select all",
        ["Ctrl+F"] = "find", ["Ctrl+H"] = "replace", ["Ctrl+P"] = "print", ["Ctrl+N"] = "new",
        ["Ctrl+O"] = "open", ["Ctrl+W"] = "close the tab", ["Ctrl+T"] = "new tab", ["Alt+F4"] = "close the window",
        ["Alt+Tab"] = "switch windows", ["F5"] = "refresh", ["F2"] = "rename", ["Ctrl+B"] = "bold",
        ["Ctrl+I"] = "italic", ["Ctrl+U"] = "underline", ["Ctrl+Home"] = "go to the first cell",
    };

    public static string AppName(Step s)
    {
        var t = s.WindowTitle;
        if (!string.IsNullOrWhiteSpace(t))
        {
            int i = t.LastIndexOf(" - ", StringComparison.Ordinal);
            return (i >= 0 ? t[(i + 3)..] : t).Trim();
        }
        return s.ProcessName != null ? Path.GetFileNameWithoutExtension(s.ProcessName) : "the application";
    }

    // The programs used, one entry each: a program's dialogs have titles of their own.
    public static List<(string name, string exe, string? ver)> Apps(IEnumerable<Step> steps) =>
        steps.Where(s => s.ProcessName != null)
            .GroupBy(s => s.ProcessName!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (AppName(g.First()), g.Key, g.First().ProcessVersion))
            .ToList();

    private static string Target(Step s)
    {
        var e = s.Element;
        string? n = e?.Name;
        if (n == null || n == s.WindowTitle)
            return $"the highlighted area of the **{AppName(s)}** window";
        return (e!.ControlTypeId) switch
        {
            Button or SplitButton => $"the **{n}** button",
            MenuItem when e.ParentControlTypeId == MenuBar => $"the **{n}** menu",
            Edit => $"the **{n}** box",
            Document => $"the **{n}**",
            TabItem => $"the **{n}** tab",
            CheckBox => $"the **{n}** check box",
            RadioButton => $"the **{n}** option",
            ComboBox => $"the **{n}** drop-down list",
            Hyperlink => $"the **{n}** link",
            ListItem or TreeItem or DataItem when e.ParentName != null => $"**{n}** in the **{e.ParentName}** list",
            Pane or Window => $"the **{n}** area",
            _ => $"**{n}**",
        };
    }

    public static string For(Step s)
    {
        var e = s.Element;
        int ct = e?.ControlTypeId ?? 0;
        string t = Target(s);
        switch (s.Action)
        {
            case "Mouse Left Click":
                if (e?.Name == null || e.Name == s.WindowTitle) return $"Click {t}.";
                return ct switch
                {
                    MenuItem when e.ParentControlTypeId == MenuBar => $"Open {t}.",
                    MenuItem when e.ParentControlTypeId == Menu => $"Select **{e.Name}** from the menu.",
                    MenuItem => $"Click the **{e.Name}** button.",
                    TabItem or CheckBox or RadioButton => $"Select {t}.",
                    ListItem or TreeItem or DataItem => $"Select {t}.",
                    Edit or Document or ComboBox => $"Click in {t}.",
                    _ => $"Click {t}.",
                };
            case "Mouse Left Double Click": return $"Double-click {t}.";
            case "Mouse Right Click": return $"Right-click {t}.";
            case "Mouse Right Double Click": return $"Double-click {t} with the right mouse button.";
            case "Mouse Middle Click": return $"Click {t} with the middle mouse button.";
            case "Mouse Drag Start": return $"Press and hold the mouse button on {t}, then drag.";
            case "Mouse Drag End": return $"Release the mouse button over {t}.";
            case "Mouse Wheel up": return $"Scroll up in {t}.";
            case "Mouse Wheel down": return $"Scroll down in {t}.";
            case "Keyboard Input": return Keyboard(s, t, ct);
            case "User Comment": return s.Comment ?? "";
            default: return s.Description;
        }
    }

    public static List<string> Tokens(Step s) => s.KeyTokens
        ?? (s.Keys != null ? Regex.Matches(s.Keys, "\"[^\"]*\"|\\[[^\\]]*\\]").Select(m => m.Value).ToList() : new List<string>());

    // Typing laid out as cells: values separated by [Tab] (next column) and [Enter] (next row),
    // optionally after navigation keys. Returns the leading navigation keys and the rows.
    public static (List<string> lead, List<List<string>> rows)? DataGrid(Step s)
    {
        var t = Tokens(s);
        int i = 0;
        var lead = new List<string>();
        while (i < t.Count && t[i].StartsWith('[') && t[i] is not ("[Tab]" or "[Enter]")) lead.Add(t[i++][1..^1]);
        var rows = new List<List<string>>();
        var row = new List<string>();
        string? cell = null;
        int tabs = 0;
        for (; i < t.Count; i++)
        {
            var tok = t[i];
            if (tok.Length >= 2 && tok[0] == '"' && tok[^1] == '"') cell = (cell ?? "") + tok[1..^1];
            else if (tok == "[Tab]") { row.Add(cell ?? ""); cell = null; tabs++; }
            else if (tok == "[Enter]") { row.Add(cell ?? ""); cell = null; rows.Add(row); row = new List<string>(); }
            else return null;
        }
        if (cell != null) row.Add(cell);
        if (row.Count > 0) rows.Add(row);
        return tabs >= 1 && rows.Count >= 2 ? (lead, rows) : null;
    }

    private static string Keyboard(Step s, string target, int ct)
    {
        if (DataGrid(s) is var (lead, rows))
        {
            string start = s.Element?.Name is { } cellName && Regex.IsMatch(cellName, @"^[A-Z]{1,3}\d+$") && lead.Count == 0
                ? $"Starting in cell **{cellName}**, enter" : "Enter";
            string nav = lead.Count == 0 ? ""
                : string.Join(", then ", lead.Select(k => Shortcuts.TryGetValue(k, out var w) ? $"press [[{k}]] ({w})" : $"press [[{k}]]")) + ". ";
            if (nav.Length > 0) nav = char.ToUpperInvariant(nav[0]) + nav[1..];
            return $"{nav}{start} the data below ({rows.Count} rows): type each value, press [[Tab]] to move to the next column and [[Enter]] at the end of each row.";
        }
        var tokens = Tokens(s);
        var phrases = new List<string>();
        foreach (var tok in tokens)
        {
            if (tok.Length >= 2 && tok[0] == '"' && tok[^1] == '"')
                phrases.Add($"type `{tok[1..^1]}`");
            else if (Regex.Match(tok, @"^\[(\d+) characters?\]$") is { Success: true } m)
                phrases.Add($"type the required text ({m.Groups[1].Value} character{(m.Groups[1].Value == "1" ? "" : "s")})");
            else if (tok.StartsWith('[') && tok.EndsWith(']'))
            {
                var key = tok[1..^1];
                phrases.Add(Shortcuts.TryGetValue(key, out var what) ? $"press [[{key}]] ({what})" : $"press [[{key}]]");
            }
            else phrases.Add(tok);
        }
        // "press [[A]], then press [[B]]" -> "press [[A]], then [[B]]"
        for (int i = 1; i < phrases.Count; i++)
            if (phrases[i].StartsWith("press ") && phrases[i - 1].Contains("press ")) phrases[i] = phrases[i][6..];

        string body = phrases.Count switch
        {
            0 => "use the keyboard",
            1 => phrases[0],
            _ => string.Join(", ", phrases.Take(phrases.Count - 1)) + ", then " + phrases[^1],
        };
        bool field = s.Element?.Name != null && ct is Edit or Document or ComboBox;
        return field ? $"In {target}, {body}." : char.ToUpperInvariant(body[0]) + body[1..] + ".";
    }

    // The instruction shown for a step: hand-written, else rewritten by `steprec enhance`, else generated.
    public static string Text(Step s) => s.Instruction ?? s.AiInstruction ?? s.GeneratedInstruction ?? For(s);

    // Typed values that are parameters, as placeholders: "type `1200`" -> "type `{monthly_sales}`".
    public static string WithPlaceholders(string text, IEnumerable<Parameter>? ps)
    {
        if (ps == null) return text;
        foreach (var p in ps.Where(p => p.Value.Length > 0))
            text = text.Replace("`" + p.Value + "`", "`{" + p.Name + "}`");
        return text;
    }

    // Mini markup -> HTML. Typed values that are parameters get a label naming the input.
    public static string ToHtml(string text, IEnumerable<Parameter>? ps = null)
    {
        var h = WebUtility.HtmlEncode(text);
        h = Regex.Replace(h, @"\[\[(.+?)\]\]", m => string.Join("+", m.Groups[1].Value.Split('+').Select(k => $"<kbd>{k}</kbd>")));
        h = Regex.Replace(h, @"\*\*(.+?)\*\*", "<b>$1</b>");
        var byValue = (ps ?? Enumerable.Empty<Parameter>()).Where(p => p.Value.Length > 0)
            .GroupBy(p => WebUtility.HtmlEncode(p.Value)).ToDictionary(g => g.Key, g => g.First());
        h = Regex.Replace(h, @"`(.+?)`", m => byValue.TryGetValue(m.Groups[1].Value, out var p)
            ? $"<code class=\"param\" title=\"{WebUtility.HtmlEncode(p.Description ?? "")}\">{m.Groups[1].Value}</code><span class=\"ptag\">{WebUtility.HtmlEncode(p.Name)}</span>"
            : $"<code>{m.Groups[1].Value}</code>");
        return h;
    }
}

// Guide.html: a self-contained (images embedded) step-by-step document for training and
// technical documentation, built from a recording's steps.json and screenshots/.
public static class GuideWriter
{
    // linked: screenshots are written to guide-images/ and referenced, instead of embedded (smaller
    // HTML for long recordings; the folder must travel with the guide).
    public static string Build(RecordingResult r, string recordingDir, bool linked = false)
    {
        string? imgDir = linked ? Path.Combine(recordingDir, "guide-images") : null;
        if (imgDir != null) { if (Directory.Exists(imgDir)) Directory.Delete(imgDir, true); Directory.CreateDirectory(imgDir); }
        string Img(Step st, int num, string kind, Func<string> dataUri, Func<byte[]> bytes)
        {
            if (imgDir == null) return dataUri();
            bool png = kind != "" || st.Screenshot!.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            string name = $"step{num:D2}{kind}.{(png ? "png" : "jpg")}";
            File.WriteAllBytes(Path.Combine(imgDir, name), bytes());
            return "guide-images/" + name;
        }
        var ps = r.Parameters;
        var shown = r.Steps.Where(s => !s.Hidden).ToList();
        var actions = shown.Where(s => s.Action != "User Comment").ToList();
        var first = actions.FirstOrDefault() ?? shown.FirstOrDefault();
        string app = first != null ? Instructions.AppName(first) : "the application";
        string title = r.Title ?? $"How to complete the task in {app}";
        var apps = Instructions.Apps(actions);
        var duration = r.Stopped - r.Started;

        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append($"<title>{H(title)}</title>\n");
        sb.Append("""
<style>
:root{--ink:#1d2330;--muted:#5d6675;--line:#e3e6ec;--accent:#1f6feb;--note:#fff7e0;--note-line:#e9b949;--card:#fff;--bg:#f6f7f9}
*{box-sizing:border-box}
body{margin:0;background:var(--bg);color:var(--ink);font:16px/1.55 "Segoe UI",system-ui,sans-serif}
main{max-width:1180px;margin:0 auto;padding:40px 24px 64px}
h1{font-size:30px;line-height:1.2;margin:0 0 8px}
.meta{color:var(--muted);margin:0 0 28px}
section.intro{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:18px 22px;margin-bottom:28px}
section.intro h2{font-size:17px;margin:0 0 8px}
section.intro ul{margin:0;padding-left:20px}
ol.steps{list-style:none;margin:0;padding:0;counter-reset:step}
.step{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:20px 22px;margin:0 0 18px;break-inside:avoid}
.step .head{display:flex;gap:14px;align-items:flex-start}
.num{flex:0 0 34px;height:34px;border-radius:50%;background:var(--accent);color:#fff;font-weight:600;display:grid;place-items:center}
.instr{font-size:18px;padding-top:3px}
.where{color:var(--muted);font-size:14px;margin:4px 0 0}
.shots{display:flex;flex-direction:column;gap:10px;align-items:flex-start;margin-top:14px}
.shots .main{max-width:100%}
.shots img{display:block;max-width:100%;max-height:70vh;width:auto;border:1px solid var(--line);border-radius:6px;cursor:zoom-in}
.shots img.full{max-height:none;cursor:zoom-out}
.shots .zoom{max-width:420px}
.shots .zoom figcaption{color:var(--muted);font-size:13px;margin-top:4px}
figure{margin:0}
table.data{border-collapse:collapse;margin:10px 0 2px;font:15px Consolas,monospace}
table.data td{border:1px solid #c9ced8;padding:3px 12px;background:#fff}
table.data tr:first-child td{background:#eef1f5;font-weight:600}
blockquote.narr{margin:8px 0 2px;padding:6px 12px;border-left:3px solid #8fb3ff;background:#f1f6ff;color:#2a3b5c;font-style:italic;border-radius:4px}
blockquote.narr::before{content:"Narration  ";font-style:normal;font-size:12px;font-weight:600;letter-spacing:.04em;text-transform:uppercase;color:#4a6db5}
.note{background:var(--note);border-left:4px solid var(--note-line);border-radius:6px;padding:12px 16px;margin:0 0 18px;break-inside:avoid}
.note b.label{display:block;font-size:13px;text-transform:uppercase;letter-spacing:.04em;color:#8a6500;margin-bottom:2px}
kbd{font:600 13px/1 "Segoe UI",sans-serif;border:1px solid #c5cad3;border-bottom-width:2px;border-radius:4px;padding:2px 6px;background:#fafbfc;margin:0 1px}
code{font:15px Consolas,monospace;background:#eef1f5;border-radius:4px;padding:1px 5px}
details{margin-top:36px;color:var(--muted);font-size:14px}
details table{border-collapse:collapse;width:100%;margin-top:10px}
details td,details th{border-top:1px solid var(--line);padding:6px 8px;text-align:left;vertical-align:top}
footer{color:var(--muted);font-size:13px;margin-top:28px}
.summary{font-size:17px;margin:0 0 22px;max-width:860px}
code.param{background:#e7f0ff;outline:1px dashed #7aa2f7}
.ptag{font-size:11px;font-weight:600;color:#3a5fb0;background:#e7f0ff;border-radius:8px;padding:1px 6px;margin-left:3px;vertical-align:2px}
.facts{margin:8px 0 0;display:grid;gap:4px}
.facts div{font-size:15px}
.facts b{font-size:12px;text-transform:uppercase;letter-spacing:.04em;margin-right:6px}
.facts .why b{color:#5b6b8c} .facts .exp b{color:#1f7a3f} .facts .warn{color:#8a3b00} .facts .warn b{color:#b54700}
.decision{margin:10px 0 0;padding:8px 12px;border-radius:6px;background:#f3ecff;border-left:4px solid #8a5cf6}
.decision b{color:#6a3fd6;font-size:12px;text-transform:uppercase;letter-spacing:.04em;display:block}
.variant{display:inline-block;font-size:12px;font-weight:600;color:#7a4b00;background:#ffefcc;border-radius:10px;padding:1px 8px;margin-left:8px;vertical-align:3px}
section.extra{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:18px 22px;margin-top:22px}
section.extra h2{font-size:17px;margin:0 0 8px}
section.extra dl{margin:0;display:grid;grid-template-columns:minmax(120px,max-content) 1fr;gap:6px 16px} section.extra dt{font-weight:600} section.extra dd{margin:0}
table.params{border-collapse:collapse;margin-top:10px;font-size:15px} table.params td,table.params th{border-top:1px solid var(--line);padding:5px 10px;text-align:left}
@media print{body{background:#fff}main{padding:0}.step,section.intro{border-color:#ccc}details{display:none}}
</style></head><body><main>
""");
        sb.Append($"<h1>{H(title)}</h1>\n");
        sb.Append($"<p class=\"meta\">{actions.Count} steps &middot; recorded {r.Started:MMMM d, yyyy} &middot; about {Minutes(duration)}</p>\n");

        if (!string.IsNullOrWhiteSpace(r.Summary)) sb.Append($"<p class=\"summary\">{Instructions.ToHtml(r.Summary!)}</p>\n");
        sb.Append("<section class=\"intro\"><h2>Before you start</h2><ul>");
        if (!string.IsNullOrWhiteSpace(r.Audience)) sb.Append($"<li>For: {H(r.Audience)}</li>");
        foreach (var p in r.Prerequisites ?? new()) sb.Append($"<li>{Instructions.ToHtml(p)}</li>");
        foreach (var a in apps)
            sb.Append($"<li>You need <b>{H(a.name)}</b>{(a.ver != null ? $" <span style=\"color:var(--muted)\">({H(a.exe)} {H(a.ver)})</span>" : "")}.</li>");
        if (first?.WindowTitle is { Length: > 0 } startWin)
            sb.Append($"<li>Start with <b>{H(startWin.TrimStart('*'))}</b> open.</li>");
        sb.Append("</ul>");
        if (ps is { Count: > 0 })
        {
            sb.Append("<h2 style=\"margin-top:14px\">Information you need</h2><table class=\"params\"><tr><th>Input</th><th>Example from the recording</th><th>What it is</th></tr>");
            foreach (var p in ps) sb.Append($"<tr><td><span class=\"ptag\">{H(p.Name)}</span></td><td><code>{H(p.Value)}</code></td><td>{H(p.Description)}</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("</section>\n<ol class=\"steps\">\n");

        int n = 0;
        foreach (var s in shown)
        {
            if (s.Action == "User Comment")
            {
                sb.Append($"<li class=\"note\"><b class=\"label\">Note</b>{Instructions.ToHtml(s.Instruction ?? s.Comment ?? "", ps)}</li>\n");
                continue;
            }
            n++;
            string instr = Instructions.Text(s);
            sb.Append($"<li class=\"step\" id=\"step-{n}\"><div class=\"head\"><span class=\"num\">{n}</span><div>");
            string variant = s.Variant != null ? $"<span class=\"variant\">Only when: {H(s.Variant)}</span>" : "";
            sb.Append($"<div class=\"instr\">{Instructions.ToHtml(instr, ps)}{variant}</div>");
            if (s.Instruction == null && s.Action == "Keyboard Input" && Instructions.DataGrid(s) is var (_, rows))
            {
                sb.Append("<table class=\"data\">");
                foreach (var row in rows) sb.Append("<tr>" + string.Concat(row.Select(c => $"<td>{H(c)}</td>")) + "</tr>");
                sb.Append("</table>");
            }
            if (s.Why != null || s.Expected != null || s.Warning != null)
            {
                sb.Append("<div class=\"facts\">");
                if (s.Why != null) sb.Append($"<div class=\"why\"><b>Why</b>{Instructions.ToHtml(s.Why, ps)}</div>");
                if (s.Expected != null) sb.Append($"<div class=\"exp\"><b>Result</b>{Instructions.ToHtml(s.Expected, ps)}</div>");
                if (s.Warning != null) sb.Append($"<div class=\"warn\"><b>Watch out</b>{Instructions.ToHtml(s.Warning, ps)}</div>");
                sb.Append("</div>");
            }
            if (s.Decision != null) sb.Append($"<div class=\"decision\"><b>Decision point</b>{Instructions.ToHtml(s.Decision, ps)}</div>");
            if (s.Narration is { Length: > 0 } said) sb.Append($"<blockquote class=\"narr\">&ldquo;{H(said)}&rdquo;</blockquote>");
            if (s.WindowTitle is { Length: > 0 } w) sb.Append($"<p class=\"where\">In: {H(w.TrimStart('*'))}</p>");
            sb.Append("</div></div>");

            if (RecordingStore.HasShot(recordingDir, s))
            {
                int num = n;
                string main = Img(s, num, "", () => ImageRender.DataUri(recordingDir, s), () => ImageRender.Bytes(recordingDir, s, out _));
                sb.Append("<div class=\"shots\"><figure class=\"main\">");
                sb.Append($"<img onclick=\"this.classList.toggle('full')\" alt=\"Step {n}: {H(StripMarkup(instr))}\" src=\"{main}\"></figure>");
                if (ZoomInset(recordingDir, s) is byte[] zoom)
                {
                    string z = Img(s, num, "-zoom", () => "data:image/png;base64," + Convert.ToBase64String(zoom), () => zoom);
                    sb.Append($"<figure class=\"zoom\"><img alt=\"Close-up of the control for step {n}\" src=\"{z}\"><figcaption>Close-up</figcaption></figure>");
                }
                sb.Append("</div>");
            }
            sb.Append("</li>\n");
        }
        sb.Append("</ol>\n");
        if (r.Mistakes is { Count: > 0 })
        {
            sb.Append("<section class=\"extra\"><h2>Common mistakes</h2><ul>");
            foreach (var m in r.Mistakes) sb.Append($"<li>{Instructions.ToHtml(m, ps)}</li>");
            sb.Append("</ul></section>\n");
        }
        if (r.Glossary is { Count: > 0 })
        {
            sb.Append("<section class=\"extra\"><h2>Glossary</h2><dl>");
            foreach (var g in r.Glossary) sb.Append($"<dt>{H(g.Term)}</dt><dd>{H(g.Meaning)}</dd>");
            sb.Append("</dl></section>\n");
        }

        sb.Append("<details><summary>Recording details</summary><table><tr><th>#</th><th>Time</th><th>Recorded action</th></tr>");
        foreach (var s in r.Steps.Where(s => !s.Hidden))   // hidden steps stay out of every output
            sb.Append($"<tr><td>{s.Number}</td><td>{s.Time:HH:mm:ss}</td><td>{H(s.Description)}</td></tr>");
        sb.Append("</table></details>\n");
        sb.Append($"<footer>Generated by steprec from a recording made {r.Started:g}.</footer>\n</main></body></html>\n");
        return sb.ToString();
    }

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string StripMarkup(string s) => Regex.Replace(s, @"\*\*|`|\[\[|\]\]", "");

    private static string Minutes(TimeSpan d) =>
        d.TotalMinutes < 1 ? $"{Math.Max(1, (int)Math.Round(d.TotalSeconds))} seconds"
        : $"{(int)Math.Round(d.TotalMinutes)} minute{((int)Math.Round(d.TotalMinutes) == 1 ? "" : "s")}";

    // An enlarged crop around the target control, for steps where it is small in the screenshot.
    private static byte[]? ZoomInset(string dir, Step s)
    {
        var el = s.Element?.BoundingRectangle;
        var b = s.ScreenshotBounds;
        if (el == null || b == null) return null;
        using var img = ImageRender.Load(dir, s);
        var rect = new Rectangle(el[0] - b[0], el[1] - b[1], el[2], el[3]);
        if ((double)rect.Width * rect.Height > 0.25 * img.Width * img.Height) return null;   // already obvious
        rect.Inflate(Math.Max(40, rect.Width / 3), Math.Max(30, rect.Height));
        rect.Intersect(new Rectangle(0, 0, img.Width, img.Height));
        if (rect.Width < 8 || rect.Height < 8) return null;
        double scale = Math.Min(2.0, Math.Min(600.0 / rect.Width, 360.0 / rect.Height));
        scale = Math.Max(1.0, scale);
        using var outBmp = new Bitmap((int)(rect.Width * scale), (int)(rect.Height * scale));
        using (var g = Graphics.FromImage(outBmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, new Rectangle(0, 0, outBmp.Width, outBmp.Height), rect, GraphicsUnit.Pixel);
        }
        return ImageRender.Encode(outBmp, png: true);
    }
}
