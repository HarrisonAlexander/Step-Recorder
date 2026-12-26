using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;

namespace StepRecorder;

// Produces psr's artifacts (Recording.mht, RecordingXML.xml, zip archive) plus two
// additions for programmatic use: steps.json and a plain Recording.html.
public static class OutputWriter
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Write(RecordingResult r, string workDir, RecorderOptions opt)
    {
        string shots = Path.Combine(workDir, "screenshots");
        // Every step carries its generated instruction; set `instruction` in steps.json to override it.
        foreach (var s in r.Steps) s.GeneratedInstruction = Instructions.For(s);
        RecordingStore.Save(r, workDir);
        WriteXml(r, Path.Combine(workDir, "RecordingXML.xml"));
        File.WriteAllText(Path.Combine(workDir, "Recording.html"), BuildHtml(r, "screenshots/"), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(workDir, "Guide.html"), GuideWriter.Build(r, workDir), new UTF8Encoding(false));
        WriteMht(r, shots, Path.Combine(workDir, "Recording.mht"));

        var files = new List<string> { "Guide.html", "Recording.mht", "RecordingXML.xml", "steps.json", "Recording.html" };
        files.AddRange(r.Steps.Where(s => s.Screenshot != null).Select(s => "screenshots/" + s.Screenshot));
        files.AddRange(r.Steps.Where(s => s.FullScreenshot != null).Select(s => "screenshots/full/" + s.FullScreenshot));
        if (r.Audio != null && File.Exists(Path.Combine(workDir, r.Audio))) files.Add(r.Audio);
        if (r.Narration is { Count: > 0 } && r.AudioStarted is DateTime a0)
        {
            File.WriteAllText(Path.Combine(workDir, "narration.vtt"), Transcriber.ToVtt(r.Narration, a0), new UTF8Encoding(false));
            files.Add("narration.vtt");
        }

        string output = Path.GetFullPath(opt.Output);
        if (output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            if (File.Exists(output)) File.Delete(output);
            using var zip = ZipFile.Open(output, ZipArchiveMode.Create);
            foreach (var f in files) zip.CreateEntryFromFile(Path.Combine(workDir, f), f, CompressionLevel.Optimal);
        }
        else
        {
            foreach (var f in files)
            {
                var dest = Path.Combine(output, f);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Path.Combine(workDir, f), dest, true);
            }
        }
        r.Output = output;
        r.Files = files;
    }

    // ------------------------------------------------------------------ XML (psr RecordingXML.xml shape)

    private static void WriteXml(RecordingResult r, string path)
    {
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        using var w = XmlWriter.Create(path, settings);
        w.WriteStartElement("Report");
        w.WriteStartElement("UserActionData");
        w.WriteStartElement("RecordSession");
        w.WriteAttributeString("ActionCount", r.StepCount.ToString());
        w.WriteAttributeString("MissedActionCount", r.MissedCount.ToString());
        w.WriteAttributeString("StartTime", r.Started.ToString("o"));
        w.WriteAttributeString("StopTime", r.Stopped.ToString("o"));
        foreach (var s in r.Steps)
        {
            w.WriteStartElement("EachAction");
            w.WriteAttributeString("ActionNumber", s.Number.ToString());
            w.WriteAttributeString("Time", s.Time.ToString("o"));
            w.WriteAttributeString("Pid", s.ProcessId.ToString());
            if (s.ProcessName != null) w.WriteAttributeString("FileName", s.ProcessName);
            if (s.ProcessVersion != null) w.WriteAttributeString("FileVersion", s.ProcessVersion);
            w.WriteElementString("Description", s.Description);
            w.WriteElementString("Action", s.Action);
            if (s.Cursor != null) w.WriteElementString("CursorCoordsXY", $"{s.Cursor[0]},{s.Cursor[1]}");
            if (s.Element?.BoundingRectangle is { } b) w.WriteElementString("ScreenCoordsXYWH", string.Join(",", b));
            if (s.Keys != null) w.WriteElementString("Keys", s.Keys);
            if (s.Comment != null) w.WriteElementString("Comment", s.Comment);
            if (s.UiaStack is { Count: > 0 })
            {
                w.WriteStartElement("UIAStack");
                foreach (var l in s.UiaStack) w.WriteElementString("Level", l);
                w.WriteEndElement();
            }
            if (s.Screenshot != null) w.WriteElementString("ScreenshotFileName", s.Screenshot);
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    }

    // ------------------------------------------------------------------ HTML / MHT

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string BuildHtml(RecordingResult r, string imgPrefix)
    {
        var sb = new StringBuilder();
        sb.Append("""
<!DOCTYPE html>
<html><head><meta charset="utf-8"><title>Recorded Steps</title>
<style>
body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#1b1b1b;background:#fff}
h1{font-weight:400;color:#0b5394} .meta{color:#555}
.step{border-top:1px solid #ddd;padding:16px 0}
.step h2{font-size:16px;margin:0 0 6px} .time{color:#777;font-weight:400}
.desc{margin:4px 0 10px} .keys{font-family:Consolas,monospace;background:#f3f3f3;padding:2px 6px}
.comment{background:#fff8d6;border-left:4px solid #e0b400;padding:6px 10px;margin:8px 0}
img.screenshot{max-width:100%;border:1px solid #ccc;cursor:zoom-in} img.screenshot.zoom{max-width:none;cursor:zoom-out}
details{margin-top:24px} pre{white-space:pre-wrap;font-size:12px;background:#f7f7f7;padding:8px}
</style></head><body>
<h1>Recorded Steps</h1>
""");
        sb.Append($"<p class=\"meta\">Recording session: {r.Started:g} &ndash; {r.Stopped:g} &middot; {r.StepCount} steps &middot; {r.MissedCount} missed</p>\n");
        sb.Append("<!--StepsBegin-->\n");
        foreach (var s in r.Steps)
        {
            sb.Append($"<div class=\"step\" id=\"Step{s.Number}\"><h2>Step {s.Number}: <span class=\"time\">({s.Time:G})</span></h2>\n");
            sb.Append($"<div class=\"desc\">{H(s.Description)}</div>\n");
            if (s.Comment != null) sb.Append($"<div class=\"comment\">{H(s.Comment)}</div>\n");
            if (s.Screenshot != null)
                sb.Append($"<img class=\"screenshot\" onclick=\"this.classList.toggle('zoom')\" alt=\"Step {s.Number} screenshot.\" src=\"{imgPrefix}{s.Screenshot}\">\n");
            sb.Append("</div>\n");
        }
        sb.Append("<!--StepsEnd-->\n<details><summary>Additional details</summary>\n");
        foreach (var s in r.Steps)
        {
            sb.Append($"<p><b>Step {s.Number}:</b> {H(s.Description)}<br>Program: {H(s.ProcessName)} {H(s.ProcessVersion)} (pid {s.ProcessId})<br>Window: {H(s.WindowTitle)} [{H(s.WindowClass)}]</p>");
            if (s.UiaStack is { Count: > 0 }) sb.Append($"<pre>{H(string.Join("\n", s.UiaStack))}</pre>");
        }
        sb.Append("</details>\n</body></html>\n");
        return sb.ToString();
    }

    private static void WriteMht(RecordingResult r, string shotDir, string path)
    {
        string boundary = "=_NextPart_SMP_" + Guid.NewGuid().ToString("N");
        using var w = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\r\n" };
        w.WriteLine("MIME-Version: 1.0");
        w.WriteLine($"Content-Type: multipart/related; boundary=\"{boundary}\"; type=\"text/html\"");
        w.WriteLine();
        Part(w, boundary, "text/html; charset=\"utf-8\"", "main.htm", Encoding.UTF8.GetBytes(BuildHtml(r, "")));
        foreach (var s in r.Steps.Where(s => s.Screenshot != null))
        {
            string mime = s.Screenshot!.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
            Part(w, boundary, mime, s.Screenshot, File.ReadAllBytes(Path.Combine(shotDir, s.Screenshot)));
        }
        w.WriteLine($"--{boundary}--");
    }

    private static void Part(StreamWriter w, string boundary, string type, string location, byte[] data)
    {
        w.WriteLine($"--{boundary}");
        w.WriteLine($"Content-Type: {type}");
        w.WriteLine("Content-Transfer-Encoding: base64");
        w.WriteLine($"Content-Location: {location}");
        w.WriteLine();
        w.WriteLine(Convert.ToBase64String(data, Base64FormattingOptions.InsertLineBreaks));
        w.WriteLine();
    }
}
