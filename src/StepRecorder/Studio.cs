using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace StepRecorder;

public static class Studio
{
    // The WebView2 runtime ships with Windows 11 and current Edge; on machines without it the app
    // falls back to the classic library window.
    public static bool Available()
    {
        try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
        catch { return false; }
    }

    internal static string DataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StepRecorder");

    // The page (studio/*.html|css|js, embedded in the exe) is written out on every start so a new
    // build always serves its own copy.
    internal static string WriteApp()
    {
        var dir = Path.Combine(DataRoot, "studio-app");
        Directory.CreateDirectory(dir);
        var asm = Assembly.GetExecutingAssembly();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("studio/")))
        {
            using var src = asm.GetManifestResourceStream(name)!;
            using var dst = File.Create(Path.Combine(dir, name["studio/".Length..]));
            src.CopyTo(dst);
        }
        return dir;
    }
}

// The Studio: the app's main window when WebView2 is available. A web page (studio/index.html)
// lists recordings and edits them; this form hosts it and answers its requests. The page sends
// {id, cmd, args} and gets {id, ok, result|error} back; the form also pushes {event: ...} messages
// (recording status, library changes). Slow work (AI, video, skills) runs `steprec <command>` as a
// child process so the window never blocks and every output is exactly what the CLI makes.
internal sealed class StudioForm : Form, ILibraryView
{
    private const string AppHost = "app.steprec", RecHost = "rec.steprec";
    private static readonly HashSet<string> CliVerbs = new(StringComparer.OrdinalIgnoreCase)
        { "enhance", "ai", "storyboard", "skill", "train", "video", "export", "verify", "search", "merge", "assess", "guide", "replay" };

    private readonly TrayContext _app;
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(246, 247, 249) };
    private readonly List<string> _outbox = new();   // events sent before the page is ready
    private bool _ready;
    private string? _mapped;
    private readonly string? _selftestDir;

    public StudioForm(TrayContext app)
    {
        _app = app;
        Text = "Step Recorder";
        Icon = App.Dot(Color.FromArgb(220, 38, 38));
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1360, 860);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_web);
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };

        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--studio-selftest");
        if (i >= 0 && i + 1 < args.Length) { _selftestDir = Path.GetFullPath(args[i + 1]); Directory.CreateDirectory(_selftestDir); ClientSize = new Size(1440, 920); }
        Load += async (_, _) => await InitAsync();
        Log("studio form created");
    }

    public bool OpenGuideWhenDone => Settings.Current.OpenGuideWhenDone;

    public void RefreshList() => Push(new JsonObject { ["event"] = "library-changed" });

    public void SetBusy(bool busy, string text) => Push(new JsonObject { ["event"] = "busy", ["busy"] = busy, ["text"] = text });

    public void SetRecording(bool recording) => Push(new JsonObject { ["event"] = "status", ["recording"] = recording, ["paused"] = _app.Paused });

    private async Task InitAsync()
    {
        try
        {
            var data = Path.Combine(Studio.DataRoot, "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, data);
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = Environment.GetEnvironmentVariable("STEPREC_DEVTOOLS") == "1";
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;   // Ctrl+S, Ctrl+F, F5 belong to the page
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            // The page follows the Windows theme; STEPREC_STUDIO_THEME=light|dark forces one (screenshots, testing).
            core.Profile.PreferredColorScheme = Environment.GetEnvironmentVariable("STEPREC_STUDIO_THEME")?.ToLowerInvariant() switch
            {
                "light" => CoreWebView2PreferredColorScheme.Light,
                "dark" => CoreWebView2PreferredColorScheme.Dark,
                _ => CoreWebView2PreferredColorScheme.Auto,
            };
            core.SetVirtualHostNameToFolderMapping(AppHost, Studio.WriteApp(), CoreWebView2HostResourceAccessKind.Allow);
            core.WebMessageReceived += (_, e) => OnMessage(e.WebMessageAsJson);
            // Recording files are served from this process rather than a folder mapping: recordings
            // often live on mounted drives (rclone, network) that the browser process cannot read.
            core.AddWebResourceRequestedFilter($"https://{RecHost}/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) => e.Response = ServeRecordingFile(env, e.Request.Uri);
            // Only web links leave the page; anything else (file:, ms-settings:, ...) is refused.
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)) App.Open(u.AbsoluteUri);
            };
            core.NavigationCompleted += (_, e) =>
            {
                Log($"navigation completed: {e.IsSuccess} {e.WebErrorStatus}");
                _ready = true;
                foreach (var m in _outbox) core.PostWebMessageAsJson(m);
                _outbox.Clear();
                if (_selftestDir != null) _ = core.ExecuteScriptAsync("window.__selftest && window.__selftest()");
            };
            core.Navigate($"https://{AppHost}/index.html");
        }
        catch (Exception ex)
        {
            Log("init failed: " + ex);
            MessageBox.Show(this, "The Studio could not start (" + ex.Message + "). Set \"useStudio\": false in the settings to use the classic window.",
                "Step Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void Log(string text)
    {
        if (_selftestDir == null) return;
        try { File.AppendAllText(Path.Combine(_selftestDir, "selftest.log"), $"{DateTime.Now:HH:mm:ss.fff} {text}\n"); } catch { }
    }

    private void Push(JsonObject msg)
    {
        string json = msg.ToJsonString();
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => Push(msg)); return; }
        if (_ready && _web.CoreWebView2 != null) _web.CoreWebView2.PostWebMessageAsJson(json);
        else _outbox.Add(json);
    }

    public void ShowSettings() => Push(new JsonObject { ["event"] = "show-settings" });

    private void Reply(int id, JsonNode? result, string? error)
    {
        var msg = new JsonObject { ["id"] = id, ["ok"] = error == null };
        if (error != null) msg["error"] = error; else msg["result"] = result;
        Push(msg);
    }

    private void OnMessage(string json)
    {
        int id = 0;
        try
        {
            var m = JsonNode.Parse(json)!.AsObject();
            id = m["id"]?.GetValue<int>() ?? 0;
            string cmd = m["cmd"]?.GetValue<string>() ?? "";
            var args = m["args"] as JsonObject ?? new JsonObject();
            // UI-thread commands (they touch forms or WebView2) run here; everything else off it.
            if (cmd.StartsWith("selftest.") && _selftestDir == null) throw new ArgumentException("not in self-test mode");
            switch (cmd)
            {
                case "open": Reply(id, Open(Str(args, "path")), null); return;
                case "selftest.capture": _ = CaptureAsync(id, Str(args, "name")); return;
                case "selftest.log": Log(args["text"]?.GetValue<string>() ?? ""); Reply(id, true, null); return;
                case "selftest.done": Environment.Exit(args["ok"]?.GetValue<bool>() == false ? 1 : 0); return;
                case "startRecording": StartRecording(args); Reply(id, true, null); return;
                case "stop": _app.Stop(); Reply(id, true, null); return;
            }
            int rid = id;
            Task.Run(() => Dispatch(cmd, args)).ContinueWith(t =>
                Reply(rid, t.IsFaulted ? null : t.Result, t.IsFaulted ? t.Exception!.GetBaseException().Message : null));
        }
        catch (Exception ex) { Reply(id, null, ex.Message); }
    }

    private static string Str(JsonObject a, string key) => a[key]?.GetValue<string>() ?? throw new ArgumentException($"{key} is required");

    private static JsonNode? ToNode(object o) => JsonNode.Parse(JsonSerializer.Serialize(o, OutputWriter.Json));

    private JsonNode? Dispatch(string cmd, JsonObject args)
    {
        switch (cmd)
        {
            case "library": return LibraryList();
            case "save": return Save(Str(args, "path"), args["recording"] ?? throw new ArgumentException("recording is required"));
            case "rename":
            {
                var (r, dir) = RecordingStore.Load(Str(args, "path"));
                r.Title = Str(args, "title").Trim();
                RecordingStore.SaveAndRebuildGuide(r, dir);
                return true;
            }
            case "delete":
            {
                // Only a recording in the library: a folder with steps.json, or a recording zip.
                var p = Path.GetFullPath(Str(args, "path"));
                bool known = Library.List().Any(e => string.Equals(Path.GetFullPath(e.Path), p, StringComparison.OrdinalIgnoreCase));
                bool recording = File.Exists(Path.Combine(p, "steps.json")) || (p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(p));
                if (!known || !recording) throw new ArgumentException("only recordings in the library can be deleted here");
                if (Directory.Exists(p)) Directory.Delete(p, true);
                else if (File.Exists(p)) File.Delete(p);
                Library.Forget(p);
                return true;
            }
            case "burn":
            {
                var (r, dir) = RecordingStore.Load(Str(args, "path"));
                var (n, notes) = RecordingStore.BurnRedactions(r, dir);
                return new JsonObject { ["burned"] = n, ["notes"] = new JsonArray(notes.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()) };
            }
            case "openPath": OpenSafe(Str(args, "path")); return true;
            case "settings.get": return SettingsGet();
            case "settings.set": return SettingsSet(args["values"] as JsonObject ?? new JsonObject());
            case "settings.edit": App.EditSettings(); return true;
            case "ai.key": AiKeys.Save(Str(args, "provider"), args["key"]?.GetValue<string>()); return true;   // never on a command line
            case "status": return new JsonObject { ["recording"] = _app.Recording, ["paused"] = _app.Paused };
            case "cli": return RunSelf(StrArray(args));
            case "launch":
            {
                var a = StrArray(args);
                Check(a);
                var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
                foreach (var x in a) psi.ArgumentList.Add(x);
                Process.Start(psi);
                return true;
            }
            default: throw new ArgumentException($"unknown command '{cmd}'");
        }
    }

    // Folders and the documents steprec writes open with their usual program; nothing that runs.
    private static readonly HashSet<string> Openable = new(StringComparer.OrdinalIgnoreCase)
    { ".html", ".htm", ".md", ".mp4", ".zip", ".json", ".png", ".jpg", ".jpeg", ".txt", ".vtt", ".wav", ".mht", ".xml", ".pdf" };

    private static void OpenSafe(string path)
    {
        var p = Path.GetFullPath(path);
        if (Directory.Exists(p) || (File.Exists(p) && Openable.Contains(Path.GetExtension(p)))) App.Open(p);
        else throw new ArgumentException($"not opened: {Path.GetFileName(p)}");
    }

    private static List<string> StrArray(JsonObject args) =>
        (args["args"] as JsonArray ?? throw new ArgumentException("args is required")).Select(x => x!.GetValue<string>()).ToList();

    private static void Check(List<string> a)
    {
        if (a.Count == 0 || !(CliVerbs.Contains(a[0]) || a[0].Equals("practice", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"'{(a.Count > 0 ? a[0] : "")}' cannot be run from the Studio");
    }

    // Runs `steprec <args>` and returns the JSON object it prints.
    private static JsonNode? RunSelf(List<string> args)
    {
        Check(args);
        var psi = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start steprec");
        var err = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        int start = output.IndexOf('{');
        JsonNode? node = null;
        if (start >= 0) { try { node = JsonNode.Parse(output[start..]); } catch (JsonException) { } }
        if (node is not JsonObject obj)
            throw new InvalidOperationException($"steprec {args[0]} gave no result{(err.Result.Trim() is { Length: > 0 } e ? ": " + e.Split('\n')[^1] : "")}");
        if (obj["ok"]?.GetValue<bool>() == false) throw new InvalidOperationException(obj["error"]?.GetValue<string>() ?? $"steprec {args[0]} failed");
        return obj;
    }

    // Library entries plus what the list shows as badges (enhanced, verified, tags).
    private static JsonNode LibraryList()
    {
        var arr = new JsonArray();
        foreach (var e in Library.List())
        {
            var n = ToNode(e)!.AsObject();
            try
            {
                var json = Path.Combine(e.Path, "steps.json");
                if (File.Exists(json))
                {
                    var r = RecordingStore.Parse(File.ReadAllText(json));
                    n["enhanced"] = r.Enhanced != null;
                    n["verified"] = r.Verified?.ReplayPassed == true;
                    n["tags"] = ToNode(r.Tags ?? new List<string>());
                    n["summary"] = r.Summary;
                }
            }
            catch { /* the list still shows what Library found */ }
            arr.Add(n);
        }
        return new JsonObject { ["recordings"] = arr, ["folder"] = Library.DefaultFolder };
    }

    private JsonNode Open(string path)
    {
        var (r, dir) = RecordingStore.Load(path);
        _mapped = dir;
        return new JsonObject
        {
            ["path"] = path, ["dir"] = dir, ["base"] = $"https://{RecHost}/",
            ["recording"] = ToNode(r),
            ["files"] = new JsonObject
            {
                ["guide"] = File.Exists(Path.Combine(dir, "Guide.html")) ? Path.Combine(dir, "Guide.html") : null,
                ["storyboard"] = File.Exists(Path.Combine(dir, "Storyboard.html")) ? Path.Combine(dir, "Storyboard.html") : null,
                ["training"] = File.Exists(Path.Combine(dir, "Training.html")) ? Path.Combine(dir, "Training.html") : null,
                ["videos"] = new JsonArray(new DirectoryInfo(dir).GetFiles("*.mp4").OrderByDescending(f => f.LastWriteTime)   // newest first
                    .Select(f => (JsonNode)JsonValue.Create(f.FullName)!).ToArray()),
                ["skill"] = Directory.Exists(Path.Combine(dir, "skill")) ? Path.Combine(dir, "skill") : null,
            },
        };
    }

    private static readonly Dictionary<string, string> Mime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpeg"] = "image/jpeg", [".jpg"] = "image/jpeg", [".png"] = "image/png", [".html"] = "text/html",
        [".json"] = "application/json", [".mp4"] = "video/mp4", [".wav"] = "audio/wav", [".vtt"] = "text/vtt",
    };

    // https://rec.steprec/<relative path> -> a file inside the open recording, never outside it.
    private CoreWebView2WebResourceResponse ServeRecordingFile(CoreWebView2Environment env, string uri)
    {
        try
        {
            var rel = Uri.UnescapeDataString(new Uri(uri).AbsolutePath.TrimStart('/'));
            if (_mapped != null)
            {
                var root = Path.GetFullPath(_mapped).TrimEnd('\\') + "\\";
                var file = Path.GetFullPath(Path.Combine(root, rel.Replace('/', '\\')));
                // Screenshots and small files only: large media (videos) open in their own player.
                if (file.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(file) && new FileInfo(file).Length < 32 * 1024 * 1024)
                {
                    var bytes = new MemoryStream(File.ReadAllBytes(file));
                    string type = Mime.TryGetValue(Path.GetExtension(file), out var m) ? m : "application/octet-stream";
                    return env.CreateWebResourceResponse(bytes, 200, "OK", $"Content-Type: {type}\r\nCache-Control: no-store\r\nAccess-Control-Allow-Origin: *");
                }
            }
        }
        catch { }
        return env.CreateWebResourceResponse(null, 404, "Not Found", "");
    }

    private static JsonNode Save(string path, JsonNode recording)
    {
        var (_, dir) = RecordingStore.Load(path);   // resolves a zip to its extracted folder
        var r = RecordingStore.Parse(recording.ToJsonString());
        RecordingStore.Renumber(r);
        foreach (var s in r.Steps) s.GeneratedInstruction = Instructions.For(s);
        RecordingStore.SaveAndRebuildGuide(r, dir);
        Library.Register(dir);
        return new JsonObject { ["steps"] = r.Steps.Count, ["recording"] = ToNode(r) };
    }

    private void StartRecording(JsonObject a)
    {
        var opt = Settings.Current.ToOptions();
        var title = a["title"]?.GetValue<string>()?.Trim();
        opt.Title = string.IsNullOrWhiteSpace(title) ? null : title;
        if (a["narrate"] is JsonValue n) opt.Audio = n.GetValue<bool>();
        if (a["recordText"] is JsonValue t) opt.RecordText = t.GetValue<bool>();
        if (a["capture"]?.GetValue<string>() is "window" or "screen" or "both") opt.Capture = a["capture"]!.GetValue<string>();
        opt.Output = !string.IsNullOrWhiteSpace(_app.Prefill.Output) ? _app.Prefill.Output : Library.NewFolder(opt.Title);
        _app.Prefill.Output = "";   // a prefilled folder is used once
        _app.Start(opt);
    }

    // ---------------------------------------------------------------- settings

    private static JsonNode SettingsGet()
    {
        var s = Settings.Current;
        return new JsonObject
        {
            ["path"] = Settings.ActivePath(),
            ["exists"] = File.Exists(Settings.ActivePath()),
            ["error"] = s.Error,
            ["values"] = ToNode(s),
        };
    }

    // Writes changed values into the settings file in place, so its comments survive. Keys that
    // are not in the file yet are added before the closing brace.
    private static JsonNode SettingsSet(JsonObject values)
    {
        var path = Settings.CreateIfMissing(Settings.ActivePath());
        var text = File.ReadAllText(path);
        foreach (var (key, val) in values)
        {
            if (!Regex.IsMatch(key, "^[A-Za-z][A-Za-z0-9]*$")) throw new ArgumentException($"bad setting name '{key}'");
            string lit = val?.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "null";
            var rx = new Regex("(\"" + key + "\"\\s*:\\s*)(null|true|false|-?\\d+(?:\\.\\d+)?|\"(?:[^\"\\\\]|\\\\.)*\")", RegexOptions.IgnoreCase);
            if (rx.IsMatch(text)) text = rx.Replace(text, m => m.Groups[1].Value + lit, 1);
            else
            {
                int close = text.LastIndexOf('}');
                if (close < 0) throw new InvalidOperationException("the settings file is not a JSON object");
                var before = StripLineComments(text[..close]).TrimEnd();
                string sep = before.EndsWith(",") || before.EndsWith("{") ? "" : ",";
                int at = text[..close].TrimEnd().Length;
                text = text[..at] + sep + "\n  \"" + key + "\": " + lit + "\n" + text[close..];
            }
        }
        File.WriteAllText(path, text, new UTF8Encoding(false));
        var loaded = Settings.Load(path);
        if (loaded.Error != null) throw new InvalidOperationException(loaded.Error);
        return SettingsGet();
    }

    private static string StripLineComments(string s) => Regex.Replace(s, @"//[^\n]*", "");

    // ---------------------------------------------------------------- self test

    private async Task CaptureAsync(int id, string name)
    {
        try
        {
            var file = Path.Combine(_selftestDir ?? Path.GetTempPath(), Path.GetFileName(name) + ".png");
            using (var fs = File.Create(file))
                await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            Reply(id, file, null);
        }
        catch (Exception ex) { Reply(id, null, ex.Message); }
    }
}
