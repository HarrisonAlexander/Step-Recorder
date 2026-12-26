using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StepRecorder;

// Reads and writes a recording's steps.json in one place, upgrading older files to the current
// schema on the way in. Every command and the Studio go through here.
public static class RecordingStore
{
    // Loads a recording folder (or a zip, extracted next to itself). Regenerates the rule-based
    // instruction of every step, which is what `instruction` and `aiInstruction` override.
    public static (RecordingResult r, string dir) Load(string path)
    {
        string dir = Path.GetFullPath(path);
        if (dir.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            // Work on an extracted copy next to the zip, so storyboards and skills have a folder to live in.
            var target = Path.Combine(Path.GetDirectoryName(dir)!, Path.GetFileNameWithoutExtension(dir));
            if (!File.Exists(Path.Combine(target, "steps.json"))) ZipFile.ExtractToDirectory(dir, target, true);
            dir = target;
        }
        var json = Path.Combine(dir, "steps.json");
        if (!File.Exists(json)) throw new ArgumentException($"not a recording (no steps.json): {dir}");
        var r = Parse(File.ReadAllText(json));
        foreach (var s in r.Steps) s.GeneratedInstruction = Instructions.For(s);
        return (r, dir);
    }

    public static RecordingResult Parse(string json)
    {
        var node = JsonNode.Parse(json)?.AsObject() ?? throw new ArgumentException("steps.json is empty");
        int version = node["schemaVersion"]?.GetValue<int>() ?? 1;
        if (version > RecordingResult.CurrentSchema)
            throw new ArgumentException($"steps.json is schema {version}; this steprec understands up to {RecordingResult.CurrentSchema} (update steprec)");
        Migrate(node, version);
        return node.Deserialize<RecordingResult>(OutputWriter.Json) ?? throw new ArgumentException("steps.json is empty");
    }

    // v1 -> v2: only additions, so nothing moves; the version stamp is what changes. Later
    // migrations add a step here and keep the earlier ones.
    private static void Migrate(JsonObject node, int from)
    {
        if (from < 2) node["schemaVersion"] = 2;
    }

    public static void Save(RecordingResult r, string dir)
    {
        r.SchemaVersion = RecordingResult.CurrentSchema;
        r.StepCount = r.Steps.Count;
        File.WriteAllText(Path.Combine(dir, "steps.json"), JsonSerializer.Serialize(r, OutputWriter.Json), new UTF8Encoding(false));
    }

    // Saves steps.json and rebuilds the files every edit has to keep in step: Guide.html and the transcript.
    public static void SaveAndRebuildGuide(RecordingResult r, string dir)
    {
        Save(r, dir);
        File.WriteAllText(Path.Combine(dir, "Guide.html"), GuideWriter.Build(r, dir), new UTF8Encoding(false));
        if (r.Narration != null && r.AudioStarted is DateTime origin)
            File.WriteAllText(Path.Combine(dir, "narration.vtt"), Transcriber.ToVtt(r.Narration, origin), new UTF8Encoding(false));
    }

    // Steps renumbered 1..n in their current order (after the Studio reorders, merges or deletes).
    // Narration segments follow their step; those of a deleted step are no longer attached to one.
    public static void Renumber(RecordingResult r)
    {
        var moved = new Dictionary<int, int>();
        for (int i = 0; i < r.Steps.Count; i++)
        {
            moved.TryAdd(r.Steps[i].Number, i + 1);
            r.Steps[i].Number = i + 1;
        }
        foreach (var s in r.Narration ?? new())
            s.Step = s.Step is int n && moved.TryGetValue(n, out int to) ? to : null;
        r.StepCount = r.Steps.Count;
    }

    // Writes redactions into the screenshots and removes every other copy of the raw pixels in the
    // folder: psr's Recording.mht/.html (written at stop time) and earlier exports. Returns how many
    // screenshots changed and anything the user must still deal with (a source zip outside the folder).
    public static (int burned, List<string> notes) BurnRedactions(RecordingResult r, string dir)
    {
        int n = ImageRender.Burn(r, dir);
        var notes = new List<string>();
        foreach (var f in new[] { "Recording.mht", "Recording.html", "Guide-linked.html", "Guide.md" })
        {
            var p = Path.Combine(dir, f);
            if (File.Exists(p)) { File.Delete(p); notes.Add($"removed {f} (it held unredacted screenshots; export again)"); }
        }
        foreach (var d in new[] { "guide-images", "md-images" })
        {
            var p = Path.Combine(dir, d);
            if (Directory.Exists(p)) { Directory.Delete(p, true); notes.Add($"removed {d} (made before the redactions were burned)"); }
        }
        // A skill draft may have been edited by hand: point it out rather than delete it.
        if (Directory.Exists(Path.Combine(dir, "skill")))
            notes.Add("skill drafts in skill/ were made before this: run Make skill again so their screenshots are redacted");
        var zip = dir.TrimEnd('\\', '/') + ".zip";
        if (File.Exists(zip)) notes.Add($"the original archive {zip} still has the unredacted screenshots: delete it before sharing");
        SaveAndRebuildGuide(r, dir);
        return (n, notes);
    }

    public static string ShotPath(string dir, Step s) => Path.Combine(dir, "screenshots", s.Screenshot!);

    public static bool HasShot(string dir, Step s) => s.Screenshot != null && File.Exists(ShotPath(dir, s));

    public static int ActionCount(RecordingResult r) => r.Steps.Count(s => !s.Hidden && s.Action != "User Comment");
}
