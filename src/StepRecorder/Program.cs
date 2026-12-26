using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace StepRecorder;

public static partial class Program
{
    private const string Usage = """
steprec - standalone Steps Recorder (psr.exe re-implementation)

Session control (each prints one JSON object on stdout):
  steprec start   --output <file.zip|dir> [options]   start recording in the background
  steprec stop    [--timeout <sec>]                   stop, write output, print result
  steprec pause | resume | status
  steprec comment "<text>"                            add a "User Comment" step (+ screenshot)
  steprec why|decision|warning|expected "<text>"      attach knowledge to the step just recorded
  steprec mic on|off                                  start/stop narration during a recording

Working with recordings:
  steprec app                                         Step Recorder app: tray icon, recording toolbar, library
  steprec install-shortcuts                           add Step Recorder to the Start menu and desktop
  steprec settings [init [--user|--portable] | edit]  show or create the settings file (defaults for app and CLI)
  steprec library [add <recording>]                   list past recordings (JSON), or add an existing one
  steprec storyboard <recording>                      Storyboard.html + storyboard.json for a tutorial video
  steprec skill <recording> [--name n] [--output dir] [--install]
                                                      draft an agent skill (SKILL.md + references)
  steprec narrate <recording> --audio-file f [--offset s]   add narration recorded separately
  steprec record  --output <file.zip|dir> [options]   record in the foreground (Ctrl+C stops)
  steprec guide   <recording dir|zip> [--title T] [--output file.html] [--linked]
                                                      rebuild Guide.html from steps.json (after editing it)

Knowledge and training (see Commands.cs):
  steprec ai [test] [--engine e]             which AI is set up for enhance; test sends it a tiny request
  steprec enhance <recording> [--engine auto|claude-code|codex|claude-api|openai-api] [--model m] [--overwrite] [--no-images] [--no-typed-text]
                                                      Claude rewrites steps, adds why/expected/pitfalls, inputs,
                                                      glossary and suggested redactions
  steprec train   <recording> [--scorm] [--pass 80]   Training.html (learn, click-the-spot quiz, flashcards);
                                                      --scorm also writes a SCORM 1.2 package
  steprec practice <recording> [--assess]             coach the learner live in the real app (overlay)
  steprec assess  <reference> <attempt>               score an attempt recording against the reference
  steprec replay  <recording|skill dir> [--param name=value]... [--dry-run] [--delay ms] [--launch]
                                                      run the procedure in the live app (UI Automation)
  steprec verify  <recording>                         check the controls still exist in the installed app
  steprec merge   <recording> <recording>... --output <dir>   one procedure with variants
  steprec search  <text>                              search every recording's steps, notes and narration
  steprec export  <recording> --format md             Guide.md with images
  steprec video   <recording> [--voice tts|narration|none] [--size WxH] [--fps n] [--output f.mp4]
  steprec redact  <recording> --burn                  write redactions into the screenshot files

Options:
  --session <name>        session name (default "default"); lets several recordings coexist
  --title <text>          title of the generated Guide.html
  --capture window|screen|both
                          screenshot the application window (default), the monitor, or both
  --no-screenshots        psr /sc 0
  --max-screenshots <n>   psr /maxsc: keep only the most recent n screenshots (0 = all)
  --all-screens           capture the whole virtual desktop, not just the clicked monitor
  --pid <pid>             psr /recordpid: only record actions in this process
  --record-text           include typed characters and control values (off by default, like psr)
  --audio                 record the microphone as narration; transcribed when the recording stops
  --transcriber local|python|openai|none
                          speech-to-text: built-in Whisper (default), faster-whisper in Python,
                          OpenAI (sends audio), or none
  --whisper-model <size>  Whisper model: tiny, base (default), small, medium, large-v3 (downloaded on first use)
  --no-highlight          do not draw a box around the target element
  --format jpeg|png       screenshot format (default jpeg)
  --quality <1-100>       JPEG quality (default 80)
  --duration <sec>        stop automatically after this many seconds
  --max-steps <n>         stop automatically after n steps
  --no-record-text, --no-audio, --highlight, --pre-click, --no-pre-click
                          override the settings file (--no-pre-click: screenshot after the click)
  --no-settings           ignore the settings file

Settings: STEPREC_SETTINGS, else steprec.settings.json next to steprec.exe, else
%APPDATA%\StepRecorder\settings.json (JSON with // comments; see `steprec settings init`).

psr.exe syntax is also accepted: /start /output x.zip /sc 1 /maxsc 25 /recordpid 123, then /stop.

Output (.zip, or a folder): Guide.html (step-by-step instructions), Recording.mht, RecordingXML.xml,
steps.json, Recording.html, screenshots/.
""";

    public static int Main(string[] argv)
    {
        Native.SetProcessDpiAwarenessContext(Native.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            var args = TranslatePsrSyntax(argv);
            if (args.Count == 0 || args[0] is "-h" or "--help" or "help" or "/?") { Console.Out.Write(Usage); return 0; }
            string cmd = args[0].ToLowerInvariant();
            // A broken settings file falls back to defaults (the library, folders and session too): say so.
            if (cmd != "settings" && !args.Contains("--no-settings") && Settings.Current.Error is string bad)
                Console.Error.WriteLine($"steprec: warning: ignoring the settings file ({Settings.ActivePath()}): {bad}");
            var (opt, rest, timeout) = Parse(args.Skip(1).ToList());
            return cmd switch
            {
                "record" => Record(opt),
                "start" => StartBackground(opt, argv),
                "stop" => Emit(Send(opt.Session, "stop", timeout ?? 120)),
                "pause" or "resume" or "status" => Emit(Send(opt.Session, cmd, 10)),
                "comment" => Emit(Send(opt.Session, "comment " + string.Join(" ", rest), 15)),
                "why" or "decision" or "warning" or "expected" => Emit(Send(opt.Session, cmd + " " + string.Join(" ", rest), 15)),
                "guide" => Guide(rest, opt),
                "mic" => Emit(Send(opt.Session, "mic " + string.Join(" ", rest), 15)),
                "narrate" => Narrate(rest, opt),
                "storyboard" => Storyboard(rest, opt),
                "skill" => Skill(rest, opt),
                "library" => LibraryList(rest),
                "app" => App.Run(opt),
                "install-shortcuts" => InstallShortcuts(),
                "settings" => SettingsCommand(rest),
                _ when Extra(cmd, rest, opt) is int code => code,
                _ => Fail($"unknown command '{args[0]}' (try --help)"),
            };
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    // ---------------------------------------------------------------- argument handling

    private static List<string> TranslatePsrSyntax(string[] argv)
    {
        if (argv.Length == 0 || !argv[0].StartsWith('/') || argv[0] == "/?") return argv.ToList();
        var outp = new List<string>();
        for (int i = 0; i < argv.Length; i++)
        {
            string a = argv[i].ToLowerInvariant();
            string? Next() => i + 1 < argv.Length ? argv[++i] : null;
            switch (a)
            {
                case "/start": outp.Insert(0, "start"); break;
                case "/stop": outp.Insert(0, "stop"); break;
                case "/output": outp.Add("--output"); outp.Add(Next() ?? ""); break;
                case "/sc": if (Next() == "0") outp.Add("--no-screenshots"); break;
                case "/maxsc": outp.Add("--max-screenshots"); outp.Add(Next() ?? "0"); break;
                case "/recordpid": outp.Add("--pid"); outp.Add(Next() ?? ""); break;
                case "/sketch": if (Next() == "0") outp.Add("--no-highlight"); break;
                case "/gui": case "/slides": case "/exitonsave": case "/arcxml": case "/arcmht": case "/arcetl":
                case "/stopevent": case "/maxlogsize": Next(); break; // accepted, no effect here
                case "/noarc": break;
                default: throw new ArgumentException($"unsupported psr option '{argv[i]}'");
            }
        }
        return outp;
    }

    private static (RecorderOptions, List<string>, double?) Parse(List<string> a)
    {
        // Settings supply the defaults; the background recorder gets every value explicitly
        // (ToArgs) and is told to skip them so a settings edit cannot change a running start.
        var o = a.Remove("--no-settings") ? new RecorderOptions() : Settings.Current.ToOptions();
        var rest = new List<string>();
        double? timeout = null;
        for (int i = 0; i < a.Count; i++)
        {
            string Val() => i + 1 < a.Count ? a[++i] : throw new ArgumentException($"{a[i]} needs a value");
            switch (a[i])
            {
                case "--output": case "-o": o.Output = Val(); break;
                case "--session": o.Session = Val(); break;
                case "--no-screenshots": o.Screenshots = false; break;
                case "--max-screenshots": o.MaxScreenshots = int.Parse(Val()); break;
                case "--all-screens": o.AllScreens = true; break;
                case "--pid": o.RecordPid = uint.Parse(Val()); break;
                case "--record-text": o.RecordText = true; break;
                case "--no-record-text": o.RecordText = false; break;
                case "--no-audio": o.Audio = false; break;
                case "--pre-click": o.PreClick = true; break;
                case "--no-pre-click": o.PreClick = false; break;
                case "--highlight": o.Highlight = true; break;
                case "--no-highlight": o.Highlight = false; break;
                case "--format": o.ImageFormat = Val().ToLowerInvariant() is "png" ? "png" : "jpeg"; break;
                case "--quality": o.JpegQuality = Math.Clamp(int.Parse(Val()), 1, 100); break;
                case "--duration": o.DurationSeconds = double.Parse(Val(), CultureInfo.InvariantCulture); break;
                case "--max-steps": o.MaxSteps = int.Parse(Val()); break;
                case "--title": o.Title = Val(); break;
                case "--audio": o.Audio = true; break;
                case "--transcriber":
                    o.Transcriber = Val().ToLowerInvariant();
                    if (Array.IndexOf(Transcriber.Engines, o.Transcriber) < 0) throw new ArgumentException("--transcriber must be local, python, openai or none");
                    break;
                case "--whisper-model": o.WhisperModel = Val(); break;
                case "--ignore-pid": o.IgnorePids.Add(uint.Parse(Val())); break;
                case "--name": o.Name = Val(); break;
                case "--install": o.Install = true; break;
                case "--audio-file": o.AudioFile = Val(); break;
                case "--offset": o.AudioOffset = double.Parse(Val(), CultureInfo.InvariantCulture); break;
                case "--capture":
                    o.Capture = Val().ToLowerInvariant();
                    if (o.Capture is not ("window" or "screen" or "both")) throw new ArgumentException("--capture must be window, screen or both");
                    break;
                case "--timeout": timeout = double.Parse(Val(), CultureInfo.InvariantCulture); break;
                default: rest.Add(a[i]); break;
            }
        }
        return (o, rest, timeout);
    }

    private static void RequireOutput(RecorderOptions o)
    {
        if (string.IsNullOrWhiteSpace(o.Output)) throw new ArgumentException("--output <file.zip|dir> is required");
        o.Output = Path.GetFullPath(o.Output);
        if (o.RecordPid is uint pid)
        {
            try { Process.GetProcessById((int)pid); }
            catch { throw new ArgumentException($"process {pid} does not exist"); }
        }
    }

    // ---------------------------------------------------------------- output helpers

    private static int Emit(string json) { Console.Out.WriteLine(json); return json.Contains("\"ok\": false") ? 1 : 0; }

    private static int Fail(string message)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(new { ok = false, error = message }, OutputWriter.Json));
        return 1;
    }

    internal static string StateDir()
    {
        var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StepRecorder");
        Directory.CreateDirectory(d);
        return d;
    }

    private static string PipeName(string session) => $"StepRecorder.{Environment.UserName}.{session}";

    // ---------------------------------------------------------------- background start

    private static int StartBackground(RecorderOptions opt, string[] originalArgs)
    {
        var (ok, json) = StartSession(opt);
        Console.Out.WriteLine(json);
        return ok ? 0 : 1;
    }

    // Launches the background recorder and waits until it answers. Returns its status JSON
    // (or an error JSON). Used by `start` and by the Step Recorder app.
    internal static (bool ok, string json) StartSession(RecorderOptions opt)
    {
        string Err(string m) => JsonSerializer.Serialize(new { ok = false, error = m }, OutputWriter.Json);
        RequireOutput(opt);
        if (TrySend(opt.Session, "status", 1) is string existing)
            return (false, Err($"session '{opt.Session}' is already recording: {existing}"));

        var self = Environment.ProcessPath ?? throw new InvalidOperationException("cannot locate steprec.exe");
        var args = new List<string> { "record" };
        args.AddRange(ToArgs(opt));
        // ShellExecute so the recorder never inherits the caller's stdout handles
        // (otherwise a shell waiting on our output would wait for the whole recording).
        var psi = new ProcessStartInfo(self)
        {
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            Arguments = string.Join(" ", args.Select(Quote)),
        };
        var p = Process.Start(psi) ?? throw new InvalidOperationException("failed to launch recorder");

        var deadline = DateTime.Now.AddSeconds(15);
        while (DateTime.Now < deadline)
        {
            if (p.HasExited)
                return (false, Err($"recorder exited (code {p.ExitCode})"));
            if (TrySend(opt.Session, "status", 1) is string s) return (true, s);
            Thread.Sleep(200);
        }
        return (false, Err("recorder did not become ready within 15 s"));
    }

    private static IEnumerable<string> ToArgs(RecorderOptions o)
    {
        yield return "--no-settings";
        yield return "--output"; yield return o.Output;
        if (!o.PreClick) yield return "--no-pre-click";
        yield return "--session"; yield return o.Session;
        if (!o.Screenshots) yield return "--no-screenshots";
        if (o.MaxScreenshots > 0) { yield return "--max-screenshots"; yield return o.MaxScreenshots.ToString(); }
        if (o.AllScreens) yield return "--all-screens";
        if (o.RecordPid is uint pid) { yield return "--pid"; yield return pid.ToString(); }
        if (o.RecordText) yield return "--record-text";
        if (!o.Highlight) yield return "--no-highlight";
        yield return "--format"; yield return o.ImageFormat;
        yield return "--quality"; yield return o.JpegQuality.ToString();
        if (o.DurationSeconds is double d) { yield return "--duration"; yield return d.ToString(CultureInfo.InvariantCulture); }
        if (o.MaxSteps is int m) { yield return "--max-steps"; yield return m.ToString(); }
        yield return "--capture"; yield return o.Capture;
        if (o.Title != null) { yield return "--title"; yield return o.Title; }
        if (o.Audio) yield return "--audio";
        yield return "--transcriber"; yield return o.Transcriber;
        yield return "--whisper-model"; yield return o.WhisperModel;
        foreach (var p in o.IgnorePids) { yield return "--ignore-pid"; yield return p.ToString(); }
    }

    private static string Quote(string s) => s.Length > 0 && !s.Any(c => c is ' ' or '"' or '\t') ? s : "\"" + s.Replace("\"", "\\\"") + "\"";

    // ---------------------------------------------------------------- guide regeneration

    private static int Guide(List<string> rest, RecorderOptions opt)
    {
        bool linked = rest.Remove("--linked");
        if (rest.Count != 1) throw new ArgumentException("usage: steprec guide <recording dir|zip> [--title T] [--output file.html]");
        string src = Path.GetFullPath(rest[0]);
        bool zip = src.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        if (zip ? !File.Exists(src) : !Directory.Exists(src)) throw new ArgumentException($"recording not found: {src}");

        string dir = src;
        string? tmp = null;
        if (zip)
        {
            tmp = Path.Combine(Path.GetTempPath(), "StepRecorder", "guide-" + Guid.NewGuid().ToString("N"));
            System.IO.Compression.ZipFile.ExtractToDirectory(src, tmp);
            dir = tmp;
        }
        try
        {
            var json = Path.Combine(dir, "steps.json");
            if (!File.Exists(json)) throw new ArgumentException("steps.json not found in the recording");
            var r = RecordingStore.Parse(File.ReadAllText(json));
            if (opt.Title != null) r.Title = opt.Title;
            foreach (var s in r.Steps) s.GeneratedInstruction = Instructions.For(s);
            RecordingStore.Save(r, dir);
            if (zip)
            {
                using var a = System.IO.Compression.ZipFile.Open(src, System.IO.Compression.ZipArchiveMode.Update);
                a.GetEntry("steps.json")?.Delete();
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(a, json, "steps.json");
            }
            var html = GuideWriter.Build(r, dir, linked && !zip);

            string written;
            if (!string.IsNullOrWhiteSpace(opt.Output))
            {
                written = Path.GetFullPath(opt.Output);
                File.WriteAllText(written, html, new UTF8Encoding(false));
            }
            else if (zip)
            {
                using var archive = System.IO.Compression.ZipFile.Open(src, System.IO.Compression.ZipArchiveMode.Update);
                archive.GetEntry("Guide.html")?.Delete();
                using (var w = new StreamWriter(archive.CreateEntry("Guide.html").Open(), new UTF8Encoding(false))) w.Write(html);
                written = src + "!Guide.html";
            }
            else
            {
                written = Path.Combine(dir, "Guide.html");
                File.WriteAllText(written, html, new UTF8Encoding(false));
            }
            Console.Out.WriteLine(JsonSerializer.Serialize(new { ok = true, guide = written, title = r.Title, steps = r.Steps.Count(s => !s.Hidden && s.Action != "User Comment") }, OutputWriter.Json));
            return 0;
        }
        finally
        {
            if (tmp != null) try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // ---------------------------------------------------------------- storyboard, skill, library

    internal static (RecordingResult r, string dir) LoadRecording(string path) => RecordingStore.Load(path);

    private static int Storyboard(List<string> rest, RecorderOptions opt)
    {
        if (rest.Count != 1) throw new ArgumentException("usage: steprec storyboard <recording dir|zip> [--title T]");
        var (r, dir) = LoadRecording(rest[0]);
        if (opt.Title != null) r.Title = opt.Title;
        var (html, json) = StoryboardWriter.Write(r, dir);
        var board = StoryboardWriter.Build(r, dir);
        Console.Out.WriteLine(JsonSerializer.Serialize(new { ok = true, storyboard = html, json, shots = board.Shots.Count, seconds = board.TotalSeconds }, OutputWriter.Json));
        return 0;
    }

    private static int Skill(List<string> rest, RecorderOptions opt)
    {
        if (rest.Count != 1) throw new ArgumentException("usage: steprec skill <recording dir|zip> [--name n] [--output dir] [--install]");
        var (r, dir) = LoadRecording(rest[0]);
        if (opt.Title != null) r.Title = opt.Title;
        string root = !string.IsNullOrWhiteSpace(opt.Output) ? Path.GetFullPath(opt.Output) : Path.Combine(dir, "skill");
        string skillDir = SkillWriter.Write(r, dir, root, opt.Name);
        string? installed = opt.Install ? InstallSkill(skillDir) : null;
        Console.Out.WriteLine(JsonSerializer.Serialize(new { ok = true, skill = skillDir, installed }, OutputWriter.Json));
        return 0;
    }

    internal static string InstallSkill(string skillDir)
    {
        var dest = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "skills", Path.GetFileName(skillDir));
        foreach (var f in Directory.GetFiles(skillDir, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(dest, Path.GetRelativePath(skillDir, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to, true);
        }
        return dest;
    }

    private static int LibraryList(List<string> rest)
    {
        if (rest.Count == 2 && rest[0] == "add")
        {
            var p = Path.GetFullPath(rest[1]);
            if (Library.Load(p) == null) throw new ArgumentException($"not a recording (no steps.json): {p}");
            Library.Register(p);
        }
        else if (rest.Count > 0) throw new ArgumentException("usage: steprec library [add <recording>]");
        Console.Out.WriteLine(JsonSerializer.Serialize(new { ok = true, recordings = Library.List() }, OutputWriter.Json));
        return 0;
    }

    private static int InstallShortcuts()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("cannot locate steprec.exe");
        var made = new List<string>();
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell unavailable");
        dynamic shell = Activator.CreateInstance(shellType)!;
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
        {
            var lnk = Path.Combine(Environment.GetFolderPath(folder), "Step Recorder.lnk");
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = exe;
            sc.Arguments = "app";
            sc.WorkingDirectory = Path.GetDirectoryName(exe);
            sc.WindowStyle = 7;   // minimized: the console window is released as soon as the app starts
            sc.Description = "Record steps and turn them into guides, storyboards and skills";
            sc.IconLocation = exe + ",0";
            sc.Save();
            made.Add(lnk);
        }
        Console.Out.WriteLine(JsonSerializer.Serialize(new { ok = true, shortcuts = made }, OutputWriter.Json));
        return 0;
    }

    // steprec settings              show the settings file in use and the effective values
    // steprec settings init [--user] write the commented template (next to the exe, or per user)
    // steprec settings edit          create it if needed and open it in Notepad
    private static int SettingsCommand(List<string> rest)
    {
        string sub = rest.Count > 0 ? rest[0].ToLowerInvariant() : "show";
        string path = Settings.ActivePath();
        if (sub == "init")
        {
            path = rest.Contains("--user") ? Settings.UserPath : rest.Contains("--portable") ? Settings.PortablePath : path;
            bool existed = File.Exists(path);
            Settings.CreateIfMissing(path);
            Console.Out.WriteLine(JsonSerializer.Serialize(new { ok = true, path, created = !existed }, OutputWriter.Json));
            return 0;
        }
        if (sub == "edit")
        {
            Settings.CreateIfMissing(path);
            Process.Start(new ProcessStartInfo("notepad.exe", Quote(path)) { UseShellExecute = true });
            Console.Out.WriteLine(JsonSerializer.Serialize(new { ok = true, path }, OutputWriter.Json));
            return 0;
        }
        if (sub != "show") throw new ArgumentException("usage: steprec settings [show | init [--user|--portable] | edit]");
        var cur = Settings.Current;
        Console.Out.WriteLine(JsonSerializer.Serialize(new
        {
            ok = cur.Error == null,
            path,
            exists = File.Exists(path),
            error = cur.Error,
            recordingsFolder = Settings.Expand(cur.RecordingsFolder),
            libraryFile = Settings.Expand(cur.LibraryFile),
            settings = cur,
        }, OutputWriter.Json));
        return cur.Error == null ? 0 : 1;
    }

    // ---------------------------------------------------------------- narration from a separate audio file

    private static int Narrate(List<string> rest, RecorderOptions opt)
    {
        if (rest.Count != 1 || opt.AudioFile == null)
            throw new ArgumentException("usage: steprec narrate <recording dir> --audio-file <audio> [--offset <sec>] [--transcriber local|python|openai] [--whisper-model size]");
        string dir = Path.GetFullPath(rest[0]);
        var json = Path.Combine(dir, "steps.json");
        if (!File.Exists(json)) throw new ArgumentException("steps.json not found (narrate works on a recording folder, not a zip)");
        var r = RecordingStore.Parse(File.ReadAllText(json));
        string audio = Path.GetFullPath(opt.AudioFile);
        if (!File.Exists(audio)) throw new ArgumentException($"audio file not found: {audio}");
        var (segs, used) = Transcriber.Run(audio, opt.Transcriber == "none" ? "local" : opt.Transcriber, opt.WhisperModel);
        foreach (var s in r.Steps) s.Narration = null;
        // The recording's own narration already knows when it started; other audio starts at the offset.
        bool own = r.Audio != null && r.AudioStarted != null && opt.AudioOffset == 0
            && string.Equals(Path.Combine(dir, r.Audio), audio, StringComparison.OrdinalIgnoreCase);
        if (!own) r.AudioStarted = r.Started.AddSeconds(opt.AudioOffset);
        r.Transcriber = used;
        r.Narration = Transcriber.Align(segs, r.AudioStarted.Value, r.Steps);
        string ext = Path.GetExtension(audio);
        string dest = Path.Combine(dir, "narration" + ext);
        if (!string.Equals(dest, audio, StringComparison.OrdinalIgnoreCase)) File.Copy(audio, dest, true);
        r.Audio = "narration" + ext;
        foreach (var s in r.Steps) s.GeneratedInstruction = Instructions.For(s);
        RecordingStore.SaveAndRebuildGuide(r, dir);
        Console.Out.WriteLine(JsonSerializer.Serialize(new { ok = true, segments = r.Narration.Count, attached = r.Steps.Count(s => s.Narration != null), narration = r.Narration }, OutputWriter.Json));
        return 0;
    }

    // ---------------------------------------------------------------- recorder host

    private static int Record(RecorderOptions opt)
    {
        RequireOutput(opt);
        var rec = new Recorder(opt);
        var stopGate = 0;
        string? resultJson = null;
        var done = new ManualResetEventSlim();
        var lastPath = Path.Combine(StateDir(), $"{opt.Session}.last.json");

        string DoStop()
        {
            if (Interlocked.Exchange(ref stopGate, 1) == 0)
            {
                try
                {
                    var r = rec.Stop();
                    resultJson = JsonSerializer.Serialize(new
                    {
                        ok = true, state = "stopped", session = opt.Session, output = r.Output, stepCount = r.StepCount,
                        missedCount = r.MissedCount, started = r.Started, stopped = r.Stopped, files = r.Files,
                        steps = r.Steps.Select(s => new { s.Number, s.Action, s.Description, s.Screenshot }),
                    }, OutputWriter.Json);
                }
                catch (Exception ex)
                {
                    resultJson = JsonSerializer.Serialize(new { ok = false, error = "failed to save recording: " + ex.Message }, OutputWriter.Json);
                }
                File.WriteAllText(lastPath, resultJson);
                if (resultJson.Contains("\"ok\": true")) Library.Register(opt.Output);
                done.Set();
            }
            done.Wait();
            return resultJson!;
        }

        string Status()
        {
            var last = rec.LastAction;
            return JsonSerializer.Serialize(new
            {
                ok = true, state = rec.Paused ? "paused" : "recording", session = opt.Session, pid = Environment.ProcessId,
                output = opt.Output, stepCount = rec.StepCount, started = rec.Started, mic = rec.MicOn, title = opt.Title,
                last = last == null ? null : new { number = last.Number, action = last.Action, controlType = last.Element?.ControlTypeId, name = last.Element?.Name, hasWhy = last.Why != null },
            }, OutputWriter.Json);
        }

        rec.AutoStopRequested += () => DoStop();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; ThreadPool.QueueUserWorkItem(_ => DoStop()); };

        rec.Start();
        var server = new Thread(() => ServePipe(opt.Session, cmd =>
        {
            var parts = cmd.Split(' ', 2);
            switch (parts[0])
            {
                case "stop": return DoStop();
                case "pause": rec.Pause(); return Status();
                case "resume": rec.Resume(); return Status();
                case "status": return Status();
                case "mic":
                    try { rec.SetMic(parts.Length > 1 && parts[1].Trim() == "on"); return Status(); }
                    catch (Exception ex) { return JsonSerializer.Serialize(new { ok = false, error = ex.Message }, OutputWriter.Json); }
                case "ignore":
                    if (parts.Length > 1 && uint.TryParse(parts[1].Trim(), out var ip)) rec.IgnorePid(ip);
                    return Status();
                case "comment":
                    if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1])) return "{\"ok\": false, \"error\": \"comment text required\"}";
                    rec.AddComment(parts[1]); return Status();
                case "why": case "decision": case "warning": case "expected":
                    if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1])) return "{\"ok\": false, \"error\": \"text required\"}";
                    rec.AddKnowledge(parts[0], parts[1]); return Status();
                default: return "{\"ok\": false, \"error\": \"unknown command\"}";
            }
        }, done)) { IsBackground = true, Name = "steprec-pipe" };
        server.Start();

        if (!Console.IsOutputRedirected || Environment.UserInteractive)
            Console.Error.WriteLine($"steprec: recording session '{opt.Session}' -> {opt.Output} (Ctrl+C or 'steprec stop' to finish)");

        done.Wait();
        Thread.Sleep(300); // let the pipe reply reach the 'stop' client
        Console.Out.WriteLine(resultJson);
        return resultJson!.Contains("\"ok\": true") ? 0 : 1;
    }

    private static void ServePipe(string session, Func<string, string> handle, ManualResetEventSlim done)
    {
        while (!done.IsSet)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName(session), PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.None);
                pipe.WaitForConnection();
                using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true };
                var line = reader.ReadLine();
                writer.WriteLine(line == null ? "{\"ok\": false}" : handle(line.Trim()));
                pipe.WaitForPipeDrain();
            }
            catch (IOException) { /* client went away */ }
        }
    }

    internal static string? TrySend(string session, string command, double timeoutSec)
    {
        var pipe = new NamedPipeClientStream(".", PipeName(session), PipeDirection.InOut);
        try
        {
            pipe.Connect((int)(timeoutSec * 1000));
            // Writer/reader are deliberately not disposed: disposing the writer flushes into a pipe
            // the server has already closed, which throws and would discard the reply.
            var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true };
            var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, true);
            writer.WriteLine(command.Replace('\n', ' ').Replace('\r', ' '));
            return reader.ReadToEnd().Trim();
        }
        catch (TimeoutException) { return null; }
        catch (IOException) { return null; }
        finally { try { pipe.Dispose(); } catch (IOException) { } }
    }

    internal static string Send(string session, string command, double timeoutSec)
    {
        if (TrySend(session, command, Math.Min(timeoutSec, 5)) is string r) return r;
        var last = Path.Combine(StateDir(), $"{session}.last.json");
        if (command == "stop" && File.Exists(last))
        {
            // Already stopped (auto-stop via --duration/--max-steps, or a second stop): hand back its result.
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(last))!.AsObject();
            node["alreadyStopped"] = true;
            return node.ToJsonString(OutputWriter.Json);
        }
        return JsonSerializer.Serialize(new { ok = false, error = $"session '{session}' is not recording" }, OutputWriter.Json);
    }
}
