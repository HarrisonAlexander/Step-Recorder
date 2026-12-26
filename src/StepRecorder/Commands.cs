using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StepRecorder;

// Commands that work on finished recordings: AI enhancement, training, practice and assessment,
// replay, verification, merging, search and export. Each prints one JSON object.
public static partial class Program
{
    private static int? Extra(string cmd, List<string> rest, RecorderOptions opt) => cmd switch
    {
        "enhance" => Enhance(rest),
        "ai" => AiCommand(rest),
        "redact" => Redact(rest),
        "train" => Train(rest),
        "practice" => PracticeCommand(rest),
        "assess" => Assess(rest),
        "replay" => ReplayCommand(rest),
        "verify" => Verify(rest),
        "merge" => Merge(rest, opt),
        "search" => Search(rest),
        "export" => Export(rest),
        "video" => Video(rest, opt),
        _ => null,
    };

    private static int Ok(object o)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(o, OutputWriter.Json));
        return 0;
    }

    // Removes "--name value" from rest and returns value (or null).
    private static string? Take(List<string> rest, string name)
    {
        int i = rest.IndexOf(name);
        if (i < 0) return null;
        if (i + 1 >= rest.Count) throw new ArgumentException($"{name} needs a value");
        var v = rest[i + 1];
        rest.RemoveRange(i, 2);
        return v;
    }

    private static List<string> TakeAll(List<string> rest, string name)
    {
        var all = new List<string>();
        while (Take(rest, name) is string v) all.Add(v);
        return all;
    }

    private static bool Flag(List<string> rest, string name) => rest.Remove(name);

    private static string One(List<string> rest, string usage)
    {
        if (rest.Count != 1 || rest[0].StartsWith("--")) throw new ArgumentException("usage: " + usage);
        return rest[0];
    }

    private static int Enhance(List<string> rest)
    {
        var o = new EnhanceOptions
        {
            Engine = Take(rest, "--engine") ?? Environment.GetEnvironmentVariable("STEPREC_AI_ENGINE") ?? Settings.Current.AiEngine,
            Model = Take(rest, "--model") ?? Environment.GetEnvironmentVariable("STEPREC_AI_MODEL") ,
            Overwrite = Flag(rest, "--overwrite"),
            NoImages = Flag(rest, "--no-images"),
            NoTypedText = Flag(rest, "--no-typed-text"),
        };
        if (Take(rest, "--chunk") is string c) o.ChunkSize = int.Parse(c, CultureInfo.InvariantCulture);
        var (r, dir) = RecordingStore.Load(One(rest, "steprec enhance <recording> [--engine auto|claude-code|codex|claude-api|openai-api] [--model m] [--overwrite] [--no-images] [--no-typed-text] [--chunk n]"));
        var (changed, notes) = Enhancer.Run(r, dir, o);
        RecordingStore.SaveAndRebuildGuide(r, dir);
        Library.Register(dir);
        return Ok(new
        {
            ok = true, recording = dir, engine = r.Enhanced!.Engine, model = r.Enhanced.Model, stepsChanged = changed,
            parameters = r.Parameters?.Select(p => p.Name), suggestedRedactions = r.Steps.Sum(s => s.Redactions?.Count(x => x.Suggested) ?? 0),
            notes, guide = Path.Combine(dir, "Guide.html"),
        });
    }

    // `ai` shows which AIs are ready; `ai test` sends a tiny request to one of them.
    private static int AiCommand(List<string> rest)
    {
        bool test = rest.Remove("test");
        string engine = Take(rest, "--engine") ?? Settings.Current.AiEngine;
        string? model = Take(rest, "--model");
        if (rest.Count != 0) throw new ArgumentException("usage: steprec ai [test] [--engine e] [--model m]");
        if (test)
        {
            engine = Ai.Resolve(engine);
            model ??= Ai.ModelFor(engine, Settings.Current);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Ai.Test(engine, model);
            return Ok(new { ok = true, engine, model = model.Length > 0 ? model : "default", seconds = Math.Round(clock.Elapsed.TotalSeconds, 1) });
        }
        string? auto = null;
        try { auto = Ai.Resolve("auto"); } catch (InvalidOperationException) { }
        return Ok(new { ok = true, selected = Settings.Current.AiEngine, auto, engines = Ai.Status() });
    }

    private static int Redact(List<string> rest)
    {
        bool burn = Flag(rest, "--burn");
        var (r, dir) = RecordingStore.Load(One(rest, "steprec redact <recording> --burn"));
        if (!burn)
            return Ok(new { ok = true, recording = dir, redactions = r.Steps.Where(s => s.Redactions is { Count: > 0 }).Select(s => new { step = s.Number, s.Redactions }) });
        var (n, notes) = RecordingStore.BurnRedactions(r, dir);
        return Ok(new { ok = true, recording = dir, burned = n, notes });
    }

    private static int Train(List<string> rest)
    {
        bool scorm = Flag(rest, "--scorm");
        int pass = Take(rest, "--pass") is string p ? int.Parse(p, CultureInfo.InvariantCulture) : 80;
        var (r, dir) = RecordingStore.Load(One(rest, "steprec train <recording> [--scorm] [--pass 80]"));
        var html = TrainingWriter.Write(r, dir, pass);
        string? package = scorm ? TrainingWriter.WriteScorm(r, dir, pass) : null;
        return Ok(new { ok = true, training = html, scorm = package, passMark = pass });
    }

    private static int PracticeCommand(List<string> rest)
    {
        bool assess = Flag(rest, "--assess");
        string path = One(rest, "steprec practice <recording> [--assess]");
        // WinForms wants an STA thread; Main runs on MTA.
        Practice.Outcome? o = null;
        Exception? error = null;
        var ui = new System.Threading.Thread(() => { try { o = Practice.Run(path, assess); } catch (Exception ex) { error = ex; } });
        ui.SetApartmentState(System.Threading.ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (error != null) throw error;
        return Ok(new { ok = true, finished = o!.Finished, done = o.Done, total = o.Total, attempt = o.Attempt, assessment = o.Assessment, score = o.Score });
    }

    private static int Assess(List<string> rest)
    {
        int pass = Take(rest, "--pass") is string p ? int.Parse(p, CultureInfo.InvariantCulture) : 80;
        if (rest.Count != 2) throw new ArgumentException("usage: steprec assess <reference recording> <attempt recording> [--pass 80]");
        var (reference, refDir) = RecordingStore.Load(rest[0]);
        var (attempt, attDir) = RecordingStore.Load(rest[1]);
        var res = Assessment.Compare(reference, refDir, attempt, attDir, pass);
        var (html, json) = Assessment.Write(res, attempt, attDir);
        return Ok(new { ok = true, score = res.Score, passed = res.Passed, res.Matched, res.OutOfOrder, res.Missed, res.Extra, assessment = html, json });
    }

    private static int ReplayCommand(List<string> rest)
    {
        var o = new ReplayOptions { DryRun = Flag(rest, "--dry-run"), UseRecorded = Flag(rest, "--use-recorded"), Launch = Flag(rest, "--launch") };
        if (Take(rest, "--delay") is string d) o.DelayMs = int.Parse(d, CultureInfo.InvariantCulture);
        foreach (var kv in TakeAll(rest, "--param"))
        {
            int i = kv.IndexOf('=');
            if (i <= 0) throw new ArgumentException($"--param needs name=value, got '{kv}'");
            o.Params[kv[..i].Trim()] = kv[(i + 1)..];
        }
        var (r, dir, skill) = Replay.Load(One(rest, "steprec replay <recording|skill dir> [--param name=value]... [--dry-run] [--use-recorded] [--delay ms] [--launch]"));
        var (ok, steps) = Replay.Run(r, o, m => Console.Error.WriteLine(m));
        if (ok && !o.DryRun) Replay.MarkVerified(r, dir, skill, steps.Count);
        Console.Out.WriteLine(JsonSerializer.Serialize(new
        {
            ok, dryRun = o.DryRun, source = dir, skill, steps,
            error = ok ? null : steps.LastOrDefault(s => s.Status is not ("done" or "found" or "skipped"))?.Detail,
        }, OutputWriter.Json));
        return ok ? 0 : 1;
    }

    private static int Verify(List<string> rest)
    {
        var (r, dir) = RecordingStore.Load(One(rest, "steprec verify <recording>"));
        var (info, steps, note) = Knowledge.Verify(r);
        r.Verified = info;
        RecordingStore.Save(r, dir);
        return Ok(new { ok = true, recording = dir, appVersion = info.AppVersion, versionChanged = info.VersionChanged, info.Checked, info.Found, info.NotVisible, note, steps });
    }

    private static int Merge(List<string> rest, RecorderOptions opt)
    {
        if (rest.Count < 2 || string.IsNullOrWhiteSpace(opt.Output)) throw new ArgumentException("usage: steprec merge <recording> <recording>... --output <dir> [--title T]");
        var sources = rest.Select(RecordingStore.Load).ToList();
        var outDir = Path.GetFullPath(opt.Output);
        if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any()) throw new ArgumentException($"output folder is not empty: {outDir}");
        var merged = Knowledge.Merge(sources, outDir);
        if (opt.Title != null) { merged.Title = opt.Title; RecordingStore.SaveAndRebuildGuide(merged, outDir); }
        Library.Register(outDir);
        return Ok(new
        {
            ok = true, recording = outDir, guide = Path.Combine(outDir, "Guide.html"), steps = RecordingStore.ActionCount(merged),
            shared = merged.Steps.Count(s => s.SeenIn == sources.Count), variantSteps = merged.Steps.Count(s => s.Variant != null), variants = merged.Variants,
        });
    }

    private static int Search(List<string> rest)
    {
        int limit = Take(rest, "--limit") is string l ? int.Parse(l, CultureInfo.InvariantCulture) : 50;
        if (rest.Count == 0) throw new ArgumentException("usage: steprec search <text> [--limit n]");
        var hits = Knowledge.Search(string.Join(" ", rest), Library.List(), limit);
        return Ok(new { ok = true, query = string.Join(" ", rest), count = hits.Count, hits });
    }

    private static int Export(List<string> rest)
    {
        string format = (Take(rest, "--format") ?? "md").ToLowerInvariant();
        var (r, dir) = RecordingStore.Load(One(rest, "steprec export <recording> --format md|html"));
        string file = format switch
        {
            "md" or "markdown" => Knowledge.ExportMarkdown(r, dir),
            "html" => WriteLinkedGuide(r, dir),
            _ => throw new ArgumentException("--format must be md or html"),
        };
        return Ok(new { ok = true, file, images = Path.Combine(dir, format == "html" ? "guide-images" : "md-images") });
    }

    private static string WriteLinkedGuide(RecordingResult r, string dir)
    {
        var path = Path.Combine(dir, "Guide-linked.html");
        File.WriteAllText(path, GuideWriter.Build(r, dir, linked: true), new System.Text.UTF8Encoding(false));
        return path;
    }

    private static int Video(List<string> rest, RecorderOptions opt)
    {
        var o = new VideoOptions { Voice = (Take(rest, "--voice") ?? "tts").ToLowerInvariant(), TtsVoice = Take(rest, "--tts-voice") };
        if (o.Voice is not ("tts" or "narration" or "none")) throw new ArgumentException("--voice must be tts, narration or none");
        if (Take(rest, "--size") is string size)
        {
            var parts = size.ToLowerInvariant().Split('x');
            if (parts.Length != 2 || !int.TryParse(parts[0], out o.Width) || !int.TryParse(parts[1], out o.Height))
                throw new ArgumentException("--size must look like 1920x1080");
        }
        if (Take(rest, "--fps") is string fps) o.Fps = int.Parse(fps, CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(opt.Output)) o.Output = Path.GetFullPath(opt.Output);
        var (r, dir) = RecordingStore.Load(One(rest, "steprec video <recording> [--voice tts|narration|none] [--size WxH] [--fps n] [--output f.mp4]"));
        var (mp4, seconds, shots) = VideoWriter.Write(r, dir, o);
        return Ok(new { ok = true, video = mp4, seconds, shots });
    }
}
