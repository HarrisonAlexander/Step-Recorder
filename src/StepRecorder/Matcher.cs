using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StepRecorder;

// Compares steps from two recordings of the same task: is this the same action on the same control?
// Used by `assess` (score an attempt), `practice` (did the learner do the expected step?) and
// `merge` (which steps two recordings share).
public static class Matcher
{
    public const double Threshold = 0.6;

    private static string Kind(Step s) => s.Action switch
    {
        "Mouse Left Click" or "Mouse Left Double Click" => "click",
        "Mouse Right Click" or "Mouse Right Double Click" => "right",
        "Mouse Middle Click" => "middle",
        "Keyboard Input" => "keys",
        "Mouse Wheel up" or "Mouse Wheel down" => "wheel",
        "Mouse Drag Start" or "Mouse Drag End" => "drag",
        _ => s.Action,
    };

    private static string Exe(Step s) => Path.GetFileNameWithoutExtension(s.ProcessName ?? "").ToLowerInvariant();

    public static List<string> TextTokens(Step s) => Instructions.Tokens(s).Select(t => t.Trim('"').ToLowerInvariant()).ToList();

    // 0 = unrelated, 1 = the same action on the same control.
    public static double Similarity(Step a, Step b)
    {
        if (a.Action == "User Comment" || b.Action == "User Comment") return 0;
        string ka = Kind(a), kb = Kind(b);
        if (ka != kb) return 0;
        if (Exe(a) != Exe(b) && Exe(a).Length > 0 && Exe(b).Length > 0) return 0;
        double el = ElementSimilarity(a.Element, b.Element, a, b);
        double score = el;
        if (a.Action != b.Action) score *= 0.85;   // a click where a double click was recorded, wheel up vs down
        if (ka == "keys")
        {
            var ta = TextTokens(a); var tb = TextTokens(b);
            double keys = ta.Count == 0 && tb.Count == 0 ? 1 : (double)ta.Intersect(tb).Count() / Math.Max(1, ta.Union(tb).Count());
            // Typing into the same field with different values still counts as the step (values are inputs).
            score = 0.7 * el + 0.3 * Math.Max(keys, el >= 0.9 ? 0.6 : 0);
        }
        return Math.Round(score, 3);
    }

    private static double ElementSimilarity(ElementInfo? x, ElementInfo? y, Step a, Step b)
    {
        if (x == null || y == null)
            return x == null && y == null && a.WindowClass == b.WindowClass ? 0.5 : 0.2;
        bool sameType = x.ControlTypeId == y.ControlTypeId;
        if (x.AutomationId != null && x.AutomationId == y.AutomationId && !LooksGenerated(x.AutomationId))
            return sameType ? 1.0 : 0.85;
        if (x.Name != null && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase))
        {
            double s = sameType ? 0.92 : 0.72;
            if (x.ParentName != null && y.ParentName != null && x.ParentName != y.ParentName) s -= 0.12;
            return s;
        }
        if (x.Name == null && y.Name == null && sameType && x.ClassName == y.ClassName) return 0.55;
        return 0.1;
    }

    // Runtime ids like "42.1234.5" or GUIDs change between sessions and say nothing.
    private static bool LooksGenerated(string id) => id.All(c => char.IsDigit(c) || c == '.' || c == '-') || Guid.TryParse(id, out _);

    public sealed record Pair(Step? Reference, Step? Attempt, double Score, string Status);   // matched | missed | extra | out-of-order

    // Global alignment (Needleman-Wunsch) that keeps the order of both recordings, then pairs
    // leftover steps that match out of order.
    public static List<Pair> Align(IReadOnlyList<Step> reference, IReadOnlyList<Step> attempt)
    {
        int n = reference.Count, m = attempt.Count;
        var sim = new double[n, m];
        for (int i = 0; i < n; i++) for (int j = 0; j < m; j++) sim[i, j] = Similarity(reference[i], attempt[j]);
        var best = new double[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
            for (int j = m - 1; j >= 0; j--)
            {
                double take = sim[i, j] >= Threshold ? sim[i, j] + best[i + 1, j + 1] : double.MinValue;
                best[i, j] = Math.Max(take, Math.Max(best[i + 1, j], best[i, j + 1]));
            }
        var pairs = new List<Pair>();
        int a = 0, b = 0;
        while (a < n && b < m)
        {
            if (sim[a, b] >= Threshold && Math.Abs(best[a, b] - (sim[a, b] + best[a + 1, b + 1])) < 1e-9)
            { pairs.Add(new Pair(reference[a], attempt[b], sim[a, b], "matched")); a++; b++; }
            else if (Math.Abs(best[a, b] - best[a + 1, b]) < 1e-9) { pairs.Add(new Pair(reference[a], null, 0, "missed")); a++; }
            else { pairs.Add(new Pair(null, attempt[b], 0, "extra")); b++; }
        }
        for (; a < n; a++) pairs.Add(new Pair(reference[a], null, 0, "missed"));
        for (; b < m; b++) pairs.Add(new Pair(null, attempt[b], 0, "extra"));

        // A missed step that was done elsewhere is out of order, not missed.
        var extras = pairs.Where(p => p.Status == "extra").ToList();
        var used = new HashSet<Pair>();
        for (int i = 0; i < pairs.Count; i++)
        {
            if (pairs[i].Status != "missed") continue;
            var r = pairs[i].Reference!;
            var hit = extras.Where(e => !used.Contains(e)).Select(e => (e, s: Similarity(r, e.Attempt!)))
                .Where(x => x.s >= Threshold).OrderByDescending(x => x.s).FirstOrDefault();
            if (hit.e == null) continue;
            pairs[i] = new Pair(r, hit.e.Attempt, hit.s, "out-of-order");
            used.Add(hit.e);
        }
        return pairs.Where(p => !used.Contains(p)).ToList();
    }

    public static List<Step> Actions(RecordingResult r) => r.Steps.Where(s => !s.Hidden && s.Action != "User Comment").ToList();
}
