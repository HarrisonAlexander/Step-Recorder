using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace StepRecorder;

// Speech-to-text for narration. "local" is the built-in Whisper (BuiltInWhisper), with
// faster-whisper through Python as its fallback; "python" uses faster-whisper only. For all of these
// the audio never leaves this machine. "openai" sends the WAV to OpenAI's transcription API and is used only when asked for.
public static class Transcriber
{
    public sealed record Segment(double Start, double End, string Text);

    private const string LocalScript = """
import json, sys
from faster_whisper import WhisperModel
path, size = sys.argv[1], sys.argv[2]
model = WhisperModel(size, device="cpu", compute_type="int8")
segments, info = model.transcribe(path, vad_filter=True)
out = [{"start": s.start, "end": s.end, "text": s.text.strip()} for s in segments if s.text.strip()]
sys.stdout.write(json.dumps({"language": info.language, "segments": out}))
""";

    public static readonly string[] Engines = { "local", "python", "openai", "none" };

    // Used: the engine and model that did the work, as shown in the recording's details.
    public static (List<Segment> Segments, string Used) Run(string wav, string engine, string model)
    {
        switch (engine)
        {
            case "local":
                try { return (BuiltInWhisper.Run(wav, model), $"Whisper {model} (built in)"); }
                catch (Exception ex)
                {
                    try { return Python(wav, model); }
                    catch { throw new InvalidOperationException(ex.Message, ex); } // the built-in engine's problem is the one to fix
                }
            case "python": return Python(wav, model);
            case "openai": return (OpenAI(wav), "OpenAI whisper-1");
            default: throw new ArgumentException($"unknown transcriber '{engine}' ({string.Join(", ", Engines)})");
        }
    }

    private static (List<Segment>, string) Python(string wav, string model) =>
        (FasterWhisper(wav, model), $"faster-whisper {model} (local)");

    private static List<Segment> FasterWhisper(string wav, string model)
    {
        // One script file per run: two sessions stopping at once must not overwrite each other's.
        string script = Path.Combine(Path.GetTempPath(), $"steprec-transcribe-{Environment.ProcessId}-{Guid.NewGuid():N}.py");
        File.WriteAllText(script, LocalScript, new UTF8Encoding(false));
        try { return RunLocal(script, wav, model); }
        finally { try { File.Delete(script); } catch { } }
    }

    private static List<Segment> RunLocal(string script, string wav, string model)
    {
        string python = Environment.GetEnvironmentVariable("STEPREC_PYTHON") ?? Settings.Current.Python ?? "python";
        var psi = new ProcessStartInfo(python)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add(script);
        psi.ArgumentList.Add(wav);
        psi.ArgumentList.Add(model);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"could not start {python}");
        var stderr = p.StandardError.ReadToEndAsync();
        string stdout = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(30 * 60 * 1000)) { try { p.Kill(true); } catch { } throw new TimeoutException("local transcription took more than 30 minutes"); }
        if (p.ExitCode != 0)
        {
            var err = stderr.Result.Trim();
            if (err.Contains("No module named 'faster_whisper'"))
                throw new InvalidOperationException("faster-whisper is not installed (pip install faster-whisper), or use --transcriber local");
            throw new InvalidOperationException("local transcription failed: " + err.Split('\n').LastOrDefault());
        }
        using var doc = JsonDocument.Parse(stdout);
        return doc.RootElement.GetProperty("segments").EnumerateArray()
            .Select(e => new Segment(e.GetProperty("start").GetDouble(), e.GetProperty("end").GetDouble(), e.GetProperty("text").GetString() ?? ""))
            .ToList();
    }

    private static List<Segment> OpenAI(string wav)
    {
        var key = AiKeys.Get("openai");
        if (string.IsNullOrEmpty(key)) throw new InvalidOperationException("no OpenAI API key: enter one in Settings or set OPENAI_API_KEY");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(File.ReadAllBytes(wav));
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "narration.wav");
        form.Add(new StringContent("whisper-1"), "model");
        form.Add(new StringContent("verbose_json"), "response_format");
        form.Add(new StringContent("segment"), "timestamp_granularities[]");
        var resp = http.PostAsync("https://api.openai.com/v1/audio/transcriptions", form).GetAwaiter().GetResult();
        var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"OpenAI transcription failed ({(int)resp.StatusCode}): {body}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("segments").EnumerateArray()
            .Select(e => new Segment(e.GetProperty("start").GetDouble(), e.GetProperty("end").GetDouble(), (e.GetProperty("text").GetString() ?? "").Trim()))
            .Where(s => s.Text.Length > 0)
            .ToList();
    }

    // Attach each spoken segment to a step. Speech that starts within a second of an action is a
    // reaction to it. Otherwise people usually say what they are about to do, so speech that ends
    // shortly before an action belongs to that action; failing that, it explains the step already
    // on screen. Comments are skipped as targets.
    public static List<NarrationSegment> Align(List<Segment> segments, DateTime audioStart, List<Step> steps)
    {
        var actions = steps.Where(s => s.Action != "User Comment").OrderBy(s => s.Time).ToList();
        var result = new List<NarrationSegment>();
        foreach (var seg in segments)
        {
            var start = audioStart.AddSeconds(seg.Start);
            var end = audioStart.AddSeconds(seg.End);
            var next = actions.FirstOrDefault(s => s.Time >= start);
            var prev = actions.LastOrDefault(s => s.Time < start);
            Step? target =
                prev != null && (start - prev.Time).TotalSeconds <= 1.0 ? prev
                : next != null && (next.Time - end).TotalSeconds <= 4 ? next
                : prev ?? next;
            result.Add(new NarrationSegment { Start = start, End = end, Text = seg.Text, Step = target?.Number });
            if (target != null) target.Narration = string.IsNullOrEmpty(target.Narration) ? seg.Text : target.Narration + " " + seg.Text;
        }
        return result;
    }

    public static string ToVtt(List<NarrationSegment> segs, DateTime origin)
    {
        static string T(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
        var sb = new StringBuilder("WEBVTT\n\n");
        foreach (var s in segs.Where(s => !string.IsNullOrWhiteSpace(s.Text)))   // emptied in the Studio
        {
            var a = s.Start - origin; var b = s.End - origin;
            if (a < TimeSpan.Zero) a = TimeSpan.Zero;
            sb.Append($"{T(a)} --> {T(b)}\n{(s.Step is int n ? $"[step {n}] " : "")}{s.Text}\n\n");
        }
        return sb.ToString();
    }
}
