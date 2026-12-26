using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StepRecorder;

// A shot list for turning a recording into a tutorial video: one shot per step plus title and end
// cards. Storyboard.html is for people (frames, action, voiceover, camera, timing); storyboard.json
// is the same plan for video tools (frame paths, normalized zoom rectangles, durations, captions).
public static class StoryboardWriter
{
    public sealed class Zoom { public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; } }

    public sealed class Shot
    {
        public int Number { get; set; }
        public string Type { get; set; } = "step";       // title | step | note | end
        public int? Step { get; set; }                   // source step number
        public double Start { get; set; }                // seconds from the start of the video
        public double Duration { get; set; }
        public string? Frame { get; set; }               // screenshots/screenshotNNNN.jpeg
        public int[]? FrameSize { get; set; }            // w, h in pixels
        public string Action { get; set; } = "";         // what happens on screen
        public string Voiceover { get; set; } = "";      // what the narrator says
        public string Caption { get; set; } = "";        // on-screen text
        public string Camera { get; set; } = "";         // human-readable camera direction
        public Zoom? ZoomTo { get; set; }                // normalized (0..1) rectangle of the frame to push in on
        public double[]? Cursor { get; set; }            // normalized cursor position, if known
        public string? Narration { get; set; }           // what the recorder actually said
    }

    public sealed class Board
    {
        public string Title { get; set; } = "";
        public string? App { get; set; }
        public DateTime Recorded { get; set; }
        public double TotalSeconds { get; set; }
        public int[] Resolution { get; set; } = { 1920, 1080 };
        public List<Shot> Shots { get; set; } = new();
    }

    private static string Plain(string s) => Regex.Replace(Regex.Replace(s, @"\[\[(.+?)\]\]", "$1"), @"\*\*|`", "");

    // Voiceover reads better with keys spelled out: "Ctrl+S" -> "Control S".
    private static string Spoken(string s) => Regex.Replace(Plain(s), @"\bCtrl\+", "Control ").Replace("+", " ");

    public static Board Build(RecordingResult r, string dir)
    {
        var steps = r.Steps.Where(s => !s.Hidden).ToList();
        var actions = steps.Where(s => s.Action != "User Comment").ToList();
        string app = actions.Count > 0 ? Instructions.AppName(actions[0]) : "the application";
        string title = r.Title ?? $"How to complete the task in {app}";
        var board = new Board { Title = title, App = app, Recorded = r.Started };
        double t = 0;
        int n = 0;
        void Add(Shot s) { s.Number = ++n; s.Start = Math.Round(t, 2); t += s.Duration; board.Shots.Add(s); }

        Add(new Shot
        {
            Type = "title", Duration = 3, Action = $"Title card over the first frame of {app}.",
            Voiceover = $"In this video: {title.TrimEnd('.')}.", Caption = title, Camera = "Static title card",
            Frame = actions.FirstOrDefault(s => s.Screenshot != null)?.Screenshot is string f0 ? "screenshots/" + f0 : null,
        });

        int stepNo = 0;
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            if (s.Action == "User Comment")
            {
                Add(new Shot
                {
                    Type = "note", Step = s.Number, Duration = Math.Clamp(Words(s.Comment) / 2.6, 2.5, 8),
                    Action = "Callout card.", Voiceover = s.Comment ?? "", Caption = s.Comment ?? "", Camera = "Hold on the previous frame with a callout",
                    Frame = board.Shots.LastOrDefault(x => x.Frame != null)?.Frame,
                });
                continue;
            }
            stepNo++;
            string instr = Instructions.Text(s);
            string voice = !string.IsNullOrWhiteSpace(s.Narration) ? s.Narration! : Spoken(instr);
            var next = steps.Skip(i + 1).FirstOrDefault(x => x.Action != "User Comment");
            double gap = next != null ? (next.Time - s.Time).TotalSeconds : 3;
            double duration = Math.Clamp(Math.Max(gap, Words(voice) / 2.6 + 0.8), 2.5, 12);

            var shot = new Shot
            {
                Step = s.Number, Duration = Math.Round(duration, 1), Action = Plain(instr), Voiceover = voice,
                Caption = $"{stepNo}. {Plain(instr)}", Narration = s.Narration,
                Frame = s.Screenshot != null ? "screenshots/" + s.Screenshot : null,
            };
            if (s.ScreenshotBounds is { } b && b[2] > 0 && b[3] > 0)
            {
                shot.FrameSize = new[] { b[2], b[3] };
                if (s.Cursor is { } c) shot.Cursor = new[] { Math.Round((c[0] - b[0]) / (double)b[2], 4), Math.Round((c[1] - b[1]) / (double)b[3], 4) };
                if (s.Element?.BoundingRectangle is { } e && (double)e[2] * e[3] < 0.25 * b[2] * b[3])
                {
                    // Push in on the control with context around it, keeping 16:9.
                    double cx = (e[0] - b[0] + e[2] / 2.0) / b[2], cy = (e[1] - b[1] + e[3] / 2.0) / b[3];
                    double w = Math.Clamp(Math.Max(e[2] * 4.0 / b[2], 0.35), 0.35, 1), h = Math.Min(1, w * b[2] / b[3] * 9 / 16);
                    shot.ZoomTo = new Zoom
                    {
                        X = Math.Round(Math.Clamp(cx - w / 2, 0, 1 - w), 4), Y = Math.Round(Math.Clamp(cy - h / 2, 0, 1 - h), 4),
                        W = Math.Round(w, 4), H = Math.Round(h, 4),
                    };
                    string what = s.Element.Name is string nm ? $"\"{nm}\"" : "the highlighted control";
                    shot.Camera = s.Action == "Keyboard Input"
                        ? $"Push in on {what} while the keystrokes appear as captions"
                        : $"Start wide, push in on {what}; show the click";
                }
            }
            if (shot.Camera.Length == 0) shot.Camera = s.Action == "Keyboard Input" ? "Hold wide while the keystrokes appear as captions" : "Wide on the window; show the click";
            Add(shot);
        }

        Add(new Shot
        {
            Type = "end", Duration = 3, Action = "End card over the final frame.",
            Voiceover = "And that's it.", Caption = $"Done: {title.TrimEnd('.')}", Camera = "Static end card",
            Frame = board.Shots.LastOrDefault(x => x.Frame != null)?.Frame,
        });
        board.TotalSeconds = Math.Round(t, 1);
        return board;
    }

    private static int Words(string? s) => string.IsNullOrWhiteSpace(s) ? 0 : s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    public static (string html, string json) Write(RecordingResult r, string dir)
    {
        var board = Build(r, dir);
        string json = JsonSerializer.Serialize(board, OutputWriter.Json);
        File.WriteAllText(Path.Combine(dir, "storyboard.json"), json, new UTF8Encoding(false));
        string html = Html(board, r, dir);
        File.WriteAllText(Path.Combine(dir, "Storyboard.html"), html, new UTF8Encoding(false));
        return (Path.Combine(dir, "Storyboard.html"), Path.Combine(dir, "storyboard.json"));
    }

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string Time(double s) => $"{(int)s / 60}:{(int)s % 60:00}";

    private static string Html(Board b, RecordingResult r, string dir)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append($"<title>Storyboard: {H(b.Title)}</title>\n");
        sb.Append("""
<style>
:root{--ink:#1d2330;--muted:#5d6675;--line:#e3e6ec;--accent:#c2410c;--bg:#f6f7f9}
*{box-sizing:border-box}
body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.5 "Segoe UI",system-ui,sans-serif}
main{max-width:1280px;margin:0 auto;padding:36px 24px 60px}
h1{font-size:28px;margin:0 0 4px} .meta{color:var(--muted);margin:0 0 24px}
.shot{display:grid;grid-template-columns:minmax(0,420px) 1fr;gap:20px;background:#fff;border:1px solid var(--line);border-radius:10px;padding:16px;margin-bottom:14px;break-inside:avoid}
.frame{position:relative;align-self:start;border-radius:6px;overflow:hidden;border:1px solid var(--line);background:#111}
.frame img{display:block;width:100%}
.frame .zoom{position:absolute;border:2px dashed #ff8a3d;box-shadow:0 0 0 9999px rgba(0,0,0,.28)}
.frame .cursor{position:absolute;width:14px;height:14px;margin:-7px 0 0 -7px;border-radius:50%;background:rgba(255,138,61,.9);border:2px solid #fff}
.frame .card{position:absolute;inset:0;display:grid;place-items:center;background:rgba(15,20,30,.72);color:#fff;font-size:20px;font-weight:600;text-align:center;padding:20px}
.head{display:flex;gap:10px;align-items:baseline;margin-bottom:6px}
.num{font-weight:700;color:var(--accent)} .type{font-size:12px;text-transform:uppercase;letter-spacing:.05em;color:var(--muted)}
.time{margin-left:auto;color:var(--muted);font-variant-numeric:tabular-nums}
dl{margin:0;display:grid;grid-template-columns:100px 1fr;gap:6px 12px} dt{color:var(--muted);font-size:13px;padding-top:1px} dd{margin:0}
dd.vo{font-style:italic}
@media (max-width:760px){.shot{grid-template-columns:1fr}}
@media print{body{background:#fff}.shot{border-color:#ccc}}
</style></head><body><main>
""");
        var byFrame = r.Steps.Where(x => x.Screenshot != null).GroupBy(x => "screenshots/" + x.Screenshot).ToDictionary(g => g.Key, g => g.First());
        sb.Append($"<h1>{H(b.Title)}</h1><p class=\"meta\">Storyboard &middot; {b.Shots.Count} shots &middot; about {Time(b.TotalSeconds)} &middot; from a recording made {b.Recorded:g}</p>\n");
        foreach (var s in b.Shots)
        {
            sb.Append("<section class=\"shot\"><div class=\"frame\">");
            if (s.Frame != null && File.Exists(Path.Combine(dir, s.Frame)))
            {
                sb.Append($"<img alt=\"Frame for shot {s.Number}\" src=\"{Thumb(dir, s.Frame, byFrame)}\">");
                if (s.ZoomTo is { } z)
                    sb.Append($"<div class=\"zoom\" style=\"left:{z.X * 100:0.##}%;top:{z.Y * 100:0.##}%;width:{z.W * 100:0.##}%;height:{z.H * 100:0.##}%\"></div>");
                if (s.Cursor is { } c) sb.Append($"<div class=\"cursor\" style=\"left:{c[0] * 100:0.##}%;top:{c[1] * 100:0.##}%\"></div>");
                if (s.Type is "title" or "end" or "note") sb.Append($"<div class=\"card\">{H(s.Caption)}</div>");
            }
            else sb.Append($"<div class=\"card\" style=\"position:static;min-height:200px\">{H(s.Caption)}</div>");
            sb.Append("</div><div>");
            sb.Append($"<div class=\"head\"><span class=\"num\">Shot {s.Number}</span><span class=\"type\">{H(s.Type)}{(s.Step is int st ? $" &middot; step {st}" : "")}</span>");
            sb.Append($"<span class=\"time\">{Time(s.Start)} &ndash; {Time(s.Start + s.Duration)} ({s.Duration:0.#} s)</span></div><dl>");
            sb.Append($"<dt>On screen</dt><dd>{H(s.Action)}</dd>");
            sb.Append($"<dt>Voiceover</dt><dd class=\"vo\">&ldquo;{H(s.Voiceover)}&rdquo;{(s.Narration != null ? " <span style=\"color:var(--muted);font-style:normal\">(recorded narration)</span>" : "")}</dd>");
            sb.Append($"<dt>Caption</dt><dd>{H(s.Caption)}</dd>");
            sb.Append($"<dt>Camera</dt><dd>{H(s.Camera)}</dd>");
            sb.Append("</dl></div></section>\n");
        }
        sb.Append("<p class=\"meta\">The same plan is in storyboard.json (normalized zoom rectangles and cursor positions, durations, captions) for video tools.</p></main></body></html>\n");
        return sb.ToString();
    }

    // Frames are shown as published: redactions and annotations applied.
    private static string Thumb(string dir, string frame, Dictionary<string, Step> byFrame)
    {
        if (byFrame.TryGetValue(frame, out var st))
            return "data:image/jpeg;base64," + Convert.ToBase64String(ImageRender.Thumbnail(dir, st, 840));
        using var img = Image.FromFile(Path.Combine(dir, frame));
        double scale = Math.Min(1.0, 840.0 / img.Width);
        using var bmp = new Bitmap(Math.Max(1, (int)(img.Width * scale)), Math.Max(1, (int)(img.Height * scale)));
        using (var g = Graphics.FromImage(bmp)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(img, 0, 0, bmp.Width, bmp.Height); }
        return "data:image/jpeg;base64," + Convert.ToBase64String(ImageRender.Encode(bmp, false, 82));
    }
}
