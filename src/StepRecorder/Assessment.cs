using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;

namespace StepRecorder;

// `steprec assess <reference> <attempt>`: how closely a learner's recording follows the reference.
// Every reference step is matched, done out of order, or missed; anything else the learner did is an
// extra step. Writes Assessment.html (for the learner and trainer) and assessment.json into the attempt.
public static class Assessment
{
    public sealed class Result
    {
        public string Reference { get; set; } = "";
        public string Attempt { get; set; } = "";
        public string Title { get; set; } = "";
        public int Score { get; set; }                // 0-100
        public bool Passed { get; set; }
        public int PassMark { get; set; }
        public int Matched { get; set; }
        public int OutOfOrder { get; set; }
        public int Missed { get; set; }
        public int Extra { get; set; }
        public double ReferenceSeconds { get; set; }
        public double AttemptSeconds { get; set; }
        public List<Item> Items { get; set; } = new();
    }

    public sealed class Item
    {
        public string Status { get; set; } = "";     // matched | out-of-order | missed | extra
        public int? ReferenceStep { get; set; }
        public int? AttemptStep { get; set; }
        public string Expected { get; set; } = "";
        public string? Done { get; set; }
        public double Similarity { get; set; }
        public string? Why { get; set; }
    }

    // Full marks per matched step, half for out of order; each extra step costs 3 points (at most 20).
    public static int Score(int refCount, int matched, int outOfOrder, int extra)
    {
        if (refCount == 0) return 0;
        double s = 100.0 * (matched + 0.5 * outOfOrder) / refCount - Math.Min(20, 3 * extra);
        return (int)Math.Round(Math.Clamp(s, 0, 100));
    }

    public static Result Compare(RecordingResult reference, string refDir, RecordingResult attempt, string attDir, int passMark = 80)
    {
        var refSteps = Matcher.Actions(reference);
        var pairs = Matcher.Align(refSteps, Matcher.Actions(attempt));
        // A merged procedure's variant steps ("only when ...") are optional: credit when done, no
        // penalty when not.
        pairs = pairs.Where(p => !(p.Status == "missed" && p.Reference?.Variant != null)).ToList();
        int required = refSteps.Count(s => s.Variant == null) + pairs.Count(p => p.Reference?.Variant != null && p.Status is "matched" or "out-of-order");
        var res = new Result
        {
            Reference = refDir, Attempt = attDir, PassMark = passMark,
            Title = reference.Title ?? "Recorded procedure",
            ReferenceSeconds = Math.Round((reference.Stopped - reference.Started).TotalSeconds),
            AttemptSeconds = Math.Round((attempt.Stopped - attempt.Started).TotalSeconds),
        };
        foreach (var p in pairs)
            res.Items.Add(new Item
            {
                Status = p.Status, ReferenceStep = p.Reference?.Number, AttemptStep = p.Attempt?.Number,
                Expected = p.Reference != null ? Instructions.Text(p.Reference) : "",
                Done = p.Attempt != null ? p.Attempt.GeneratedInstruction ?? Instructions.For(p.Attempt) : null,
                Similarity = p.Score, Why = p.Reference?.Why,
            });
        res.Matched = pairs.Count(p => p.Status == "matched");
        res.OutOfOrder = pairs.Count(p => p.Status == "out-of-order");
        res.Missed = pairs.Count(p => p.Status == "missed");
        res.Extra = pairs.Count(p => p.Status == "extra");
        res.Score = Score(required, res.Matched, res.OutOfOrder, res.Extra);
        res.Passed = res.Score >= passMark;
        return res;
    }

    public static (string html, string json) Write(Result res, RecordingResult attempt, string attDir)
    {
        var json = Path.Combine(attDir, "assessment.json");
        File.WriteAllText(json, JsonSerializer.Serialize(res, OutputWriter.Json), new UTF8Encoding(false));
        var html = Path.Combine(attDir, "Assessment.html");
        File.WriteAllText(html, Html(res, attempt, attDir), new UTF8Encoding(false));
        return (html, json);
    }

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string Html(Result res, RecordingResult attempt, string attDir)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append($"<title>Assessment: {H(res.Title)}</title>");
        sb.Append("""
<style>
:root{--bg:#f5f6f8;--card:#fff;--ink:#1b2130;--muted:#5f6878;--line:#e2e5eb;--ok:#16803c;--ok-soft:#e5f6ec;--bad:#c2341d;--bad-soft:#fdecea;--amber:#a55400;--amber-soft:#fff3e0;--gray-soft:#eef0f4}
@media (prefers-color-scheme:dark){:root{--bg:#0f1218;--card:#171b23;--ink:#e7eaf0;--muted:#98a1b2;--line:#272d39;--ok:#4cc27a;--ok-soft:#14281c;--bad:#ff7a66;--bad-soft:#32171a;--amber:#f3a64a;--amber-soft:#2e2112;--gray-soft:#20252f}}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--ink);font:16px/1.5 "Segoe UI",system-ui,sans-serif}
main{max-width:1000px;margin:0 auto;padding:36px 20px 60px}
.top{display:grid;grid-template-columns:auto 1fr;gap:28px;align-items:center;background:var(--card);border:1px solid var(--line);border-radius:14px;padding:26px 30px}
.score{font-size:64px;font-weight:700;line-height:1}.pass{color:var(--ok)}.fail{color:var(--bad)}
h1{font-size:24px;margin:0 0 4px}.meta{color:var(--muted);margin:0}
.chips{display:flex;gap:8px;flex-wrap:wrap;margin-top:12px}.chip{font-size:13px;font-weight:600;padding:3px 10px;border-radius:20px}
.matched{background:var(--ok-soft);color:var(--ok)}.missed{background:var(--bad-soft);color:var(--bad)}.out-of-order{background:var(--amber-soft);color:var(--amber)}.extra{background:var(--gray-soft);color:var(--muted)}
table{width:100%;border-collapse:collapse;margin-top:22px;background:var(--card);border:1px solid var(--line);border-radius:14px;overflow:hidden}
th,td{text-align:left;padding:11px 14px;border-top:1px solid var(--line);vertical-align:top;font-size:15px}th{font-size:12px;text-transform:uppercase;letter-spacing:.05em;color:var(--muted);border-top:0}
td small{display:block;color:var(--muted)}
kbd{font:600 12px "Segoe UI";border:1px solid var(--line);border-bottom-width:2px;border-radius:4px;padding:1px 5px}code{font:13px Consolas,monospace;background:var(--gray-soft);border-radius:4px;padding:1px 4px}
</style></head><body><main>
""");
        string cls = res.Passed ? "pass" : "fail";
        sb.Append($"<div class=\"top\"><div class=\"score {cls}\">{res.Score}%</div><div><h1>{H(res.Title)}</h1>");
        sb.Append($"<p class=\"meta\">{(res.Passed ? "Passed" : "Not passed")} (pass mark {res.PassMark}%) &middot; attempt took {Dur(res.AttemptSeconds)}, the reference {Dur(res.ReferenceSeconds)} &middot; {attempt.Started:g}</p>");
        sb.Append("<div class=\"chips\">");
        sb.Append($"<span class=\"chip matched\">{res.Matched} done right</span>");
        if (res.OutOfOrder > 0) sb.Append($"<span class=\"chip out-of-order\">{res.OutOfOrder} out of order</span>");
        if (res.Missed > 0) sb.Append($"<span class=\"chip missed\">{res.Missed} missed</span>");
        if (res.Extra > 0) sb.Append($"<span class=\"chip extra\">{res.Extra} extra</span>");
        sb.Append("</div></div></div>");
        sb.Append("<table><tr><th>Status</th><th>Expected step</th><th>What was done</th></tr>");
        foreach (var it in res.Items)
        {
            string label = it.Status switch { "matched" => "Done", "missed" => "Missed", "out-of-order" => "Out of order", _ => "Extra" };
            string exp = it.ReferenceStep is int rs ? $"<b>{rs}.</b> {Instructions.ToHtml(it.Expected)}{(it.Why != null ? $"<small>Why: {H(it.Why)}</small>" : "")}" : "<small>not in the procedure</small>";
            string done = it.Done != null ? $"{Instructions.ToHtml(it.Done)}<small>step {it.AttemptStep}</small>" : "<small>&mdash;</small>";
            sb.Append($"<tr><td><span class=\"chip {it.Status}\">{label}</span></td><td>{exp}</td><td>{done}</td></tr>");
        }
        sb.Append("</table><p class=\"meta\" style=\"margin-top:14px\">Steps are matched by the control used (UI Automation id or name and type) and the action. Values typed may differ.</p></main></body></html>");
        return sb.ToString();
    }

    private static string Dur(double s) => s < 60 ? $"{s:0} s" : $"{(int)s / 60} min {(int)s % 60} s";
}
