using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace StepRecorder;

// Past recordings: every recording that finishes is registered in
// the library file (default %LOCALAPPDATA%\StepRecorder\library.json; see Settings), whoever started
// it (the app, the CLI or an agent), and everything in the recordings folder is picked up as well.
public static class Library
{
    public sealed class Entry
    {
        public string Path { get; set; } = "";
        public string Title { get; set; } = "";
        public DateTime Started { get; set; }
        public double Seconds { get; set; }
        public string? App { get; set; }
        public int Steps { get; set; }
        public bool Narration { get; set; }
        public bool HasStoryboard { get; set; }
        public bool HasSkill { get; set; }
        public string? Guide { get; set; }
    }

    public static string DefaultFolder => Settings.Expand(Settings.Current.RecordingsFolder);

    private static string RegistryPath
    {
        get
        {
            var p = Settings.Expand(Settings.Current.LibraryFile);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
            return p;
        }
    }

    // Null when the file exists but cannot be read right now (locked, half written): callers must
    // then leave it alone rather than write back an empty list.
    private static List<string>? ReadRegistry()
    {
        if (!File.Exists(RegistryPath)) return new();
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(RegistryPath)) ?? new(); }
            catch (IOException) { System.Threading.Thread.Sleep(60); }
            catch (JsonException) { return null; }
        }
        return null;
    }

    // Temp file then replace, so a reader never sees a half-written list.
    private static void WriteRegistry(IEnumerable<string> paths)
    {
        var tmp = RegistryPath + "." + Environment.ProcessId + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), OutputWriter.Json), new UTF8Encoding(false));
        File.Move(tmp, RegistryPath, true);
    }

    // The app, its Studio and the commands it starts can all register at once: one at a time.
    private static void Update(Action<List<string>> change)
    {
        // string.GetHashCode differs per process; the name must be the same in every process.
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(RegistryPath.ToLowerInvariant())))[..16];
        using var mutex = new System.Threading.Mutex(false, @"Local\StepRecorder.Library." + hash);
        bool owned = false;
        try
        {
            try { owned = mutex.WaitOne(5000); } catch (System.Threading.AbandonedMutexException) { owned = true; }
            if (!owned) return;
            var all = ReadRegistry();
            if (all == null) return;
            change(all);
            WriteRegistry(all);
        }
        finally { if (owned) mutex.ReleaseMutex(); }
    }

    public static void Register(string path)
    {
        try
        {
            var full = System.IO.Path.GetFullPath(path);
            Update(all => { all.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase)); all.Insert(0, full); });
        }
        catch { /* the library is a convenience; never fail a recording over it */ }
    }

    public static void Forget(string path) =>
        Update(all => all.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)));

    public static List<Entry> List()
    {
        var paths = ReadRegistry() ?? new();
        if (Directory.Exists(DefaultFolder))
            paths.AddRange(Directory.GetDirectories(DefaultFolder).Where(d => File.Exists(System.IO.Path.Combine(d, "steps.json"))));
        var list = new List<Entry>();
        foreach (var p in paths.Distinct(StringComparer.OrdinalIgnoreCase))
            if (Load(p) is Entry e) list.Add(e);
        return list.OrderByDescending(e => e.Started).ToList();
    }

    public static Entry? Load(string path)
    {
        try
        {
            string? json = null;
            bool zip = path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            if (zip && File.Exists(path))
            {
                using var a = ZipFile.OpenRead(path);
                using var sr = new StreamReader(a.GetEntry("steps.json")!.Open());
                json = sr.ReadToEnd();
            }
            else if (File.Exists(System.IO.Path.Combine(path, "steps.json"))) json = File.ReadAllText(System.IO.Path.Combine(path, "steps.json"));
            if (json == null) return null;
            var r = RecordingStore.Parse(json);
            if (r == null) return null;
            var actions = r.Steps.Where(s => s.Action != "User Comment" && !s.Hidden).ToList();
            string app = actions.Count > 0 ? Instructions.AppName(actions[0]) : "";
            return new Entry
            {
                Path = path,
                Title = r.Title ?? (app.Length > 0 ? $"Steps in {app}" : System.IO.Path.GetFileName(path)),
                Started = r.Started,
                Seconds = Math.Round((r.Stopped - r.Started).TotalSeconds),
                App = app,
                Steps = actions.Count,
                Narration = r.Narration is { Count: > 0 },
                HasStoryboard = !zip && File.Exists(System.IO.Path.Combine(path, "Storyboard.html")),
                HasSkill = !zip && Directory.Exists(System.IO.Path.Combine(path, "skill")),
                Guide = zip ? null : System.IO.Path.Combine(path, "Guide.html"),
            };
        }
        catch { return null; }
    }

    // A new folder under Documents\Step Recordings for a recording titled `title`.
    public static string NewFolder(string? title)
    {
        string name = $"{DateTime.Now:yyyy-MM-dd HHmm}" + (string.IsNullOrWhiteSpace(title) ? "" : " " + SkillWriter.Slug(title));
        return System.IO.Path.Combine(DefaultFolder, name);
    }
}
