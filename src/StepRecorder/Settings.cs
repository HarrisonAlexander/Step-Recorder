using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StepRecorder;

// User preferences: defaults for the app and the CLI (command-line flags still win). Read from the
// first file that exists:
//   1. the path in STEPREC_SETTINGS
//   2. steprec.settings.json next to steprec.exe (a portable copy, e.g. the standalone app folder)
//   3. %APPDATA%\StepRecorder\settings.json
// The file is JSON and may contain // comments. Missing keys keep their defaults.
public sealed class Settings
{
    // Where the app saves new recordings. %ENVIRONMENT% variables are expanded.
    public string RecordingsFolder { get; set; } = @"%USERPROFILE%\Documents\Step Recordings";
    // The list of past recordings. Give a test copy its own file to keep its library separate.
    public string LibraryFile { get; set; } = @"%LOCALAPPDATA%\StepRecorder\library.json";
    // Session name the app controls; two copies of the app with different sessions can run side by side.
    public string Session { get; set; } = "default";

    public string Capture { get; set; } = "window";        // window | screen | both
    public bool RecordText { get; set; } = false;          // record what is typed (passwords never)
    public bool Narrate { get; set; } = false;             // microphone on when a recording starts
    public string Transcriber { get; set; } = "local";     // local | python | openai | none
    public string WhisperModel { get; set; } = "base";     // tiny | base | small | medium | large-v3
    public string? Python { get; set; }                    // python with faster-whisper, for "python" or as fallback (default: on PATH)
    public string ImageFormat { get; set; } = "jpeg";      // jpeg | png
    public int JpegQuality { get; set; } = 80;
    public bool Highlight { get; set; } = true;            // outline the clicked control
    public bool AllScreens { get; set; } = false;          // with capture "screen": every monitor
    public int MaxScreenshots { get; set; } = 0;           // 0 = unlimited
    public bool PreClickScreenshots { get; set; } = true;  // capture before the app reacts to a click
    public bool OpenGuideWhenDone { get; set; } = true;    // app: open Guide.html after Stop
    public bool ShowToolbar { get; set; } = true;          // app: floating toolbar while recording
    public bool UseStudio { get; set; } = true;            // app: the Studio window (WebView2) instead of the classic library
    public string AiEngine { get; set; } = "auto";         // `enhance`: auto | claude-code | codex | claude-api | openai-api
    public string AiModel { get; set; } = "claude-opus-5-5";      // for claude-code and claude-api
    public string? CodexModel { get; set; }                        // null = Codex's own default
    public string OpenAiModel { get; set; } = "gpt-6.3-astra";     // for openai-api

    [JsonIgnore] public string? LoadedFrom { get; private set; }
    [JsonIgnore] public string? Error { get; private set; }

    private static readonly JsonSerializerOptions Read = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string PortablePath =>
        Path.Combine(AppContext.BaseDirectory, "steprec.settings.json");

    public static string UserPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StepRecorder", "settings.json");

    // The file that is (or would be) used.
    public static string ActivePath()
    {
        var env = Environment.GetEnvironmentVariable("STEPREC_SETTINGS");
        if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(Environment.ExpandEnvironmentVariables(env));
        if (File.Exists(PortablePath)) return PortablePath;
        return UserPath;
    }

    private static Settings? _current;
    private static DateTime _stamp;

    // Re-read when the file changes, so edits apply to the next recording without a restart.
    public static Settings Current
    {
        get
        {
            var path = ActivePath();
            var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            if (_current == null || stamp != _stamp) { _current = Load(path); _stamp = stamp; }
            return _current;
        }
    }

    public static Settings Load(string path)
    {
        if (!File.Exists(path)) return new Settings();
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Read) ?? new Settings();
            s.LoadedFrom = path;
            s.Validate();
            return s;
        }
        catch (Exception ex) { return new Settings { Error = $"{path}: {ex.Message}" }; }
    }

    private void Validate()
    {
        Capture = Capture?.ToLowerInvariant() is "screen" or "both" ? Capture.ToLowerInvariant() : "window";
        ImageFormat = ImageFormat?.ToLowerInvariant() == "png" ? "png" : "jpeg";
        Transcriber = Transcriber?.ToLowerInvariant() is "python" or "openai" or "none" ? Transcriber.ToLowerInvariant() : "local";
        JpegQuality = Math.Clamp(JpegQuality, 1, 100);
        MaxScreenshots = Math.Max(0, MaxScreenshots);
        if (string.IsNullOrWhiteSpace(Session)) Session = "default";
        if (string.IsNullOrWhiteSpace(WhisperModel)) WhisperModel = "base";
    }

    public static string Expand(string p) => Path.GetFullPath(Environment.ExpandEnvironmentVariables(p));

    // Recording defaults; the CLI then applies its flags on top.
    public RecorderOptions ToOptions() => new()
    {
        Session = Session,
        Capture = Capture,
        RecordText = RecordText,
        Audio = Narrate,
        Transcriber = Transcriber,
        WhisperModel = WhisperModel,
        ImageFormat = ImageFormat,
        JpegQuality = JpegQuality,
        Highlight = Highlight,
        AllScreens = AllScreens,
        MaxScreenshots = MaxScreenshots,
        PreClick = PreClickScreenshots,
    };

    public const string Template = """
// Step Recorder settings. JSON with // comments; delete a line to use its default.
// Command-line flags override these. Edits apply to the next recording.
{
  // Where the app saves new recordings (%ENVIRONMENT% variables work).
  "recordingsFolder": "%USERPROFILE%\\Documents\\Step Recordings",
  // The list of past recordings shown in the library.
  "libraryFile": "%LOCALAPPDATA%\\StepRecorder\\library.json",
  // Session the app controls. Use a different one to run a second copy side by side.
  "session": "default",

  // Screenshots: "window" (the app being used), "screen" (the monitor) or "both".
  "capture": "window",
  // Record what is typed (needed when the guide must say what to type). Passwords are never read.
  "recordText": false,
  // Turn the microphone on when a recording starts.
  "narrate": false,
  // Transcription: "local" (built-in Whisper, audio stays here), "python" (faster-whisper, audio stays
  // here), "openai" (sends audio to OpenAI), "none".
  "transcriber": "local",
  // tiny, base, small, medium or large-v3: larger is more accurate and slower. Downloaded once, on first use.
  "whisperModel": "base",
  // Only for "python": a Python that has faster-whisper installed; null uses "python" on PATH.
  "python": null,

  "imageFormat": "jpeg",
  "jpegQuality": 80,
  // Outline the clicked control in screenshots.
  "highlight": true,
  // With capture "screen": every monitor instead of the clicked one.
  "allScreens": false,
  // Keep only the newest N screenshots (0 = all).
  "maxScreenshots": 0,
  // Take click screenshots before the app reacts (shows the open menu, not the result).
  "preClickScreenshots": true,

  // App: open the guide after Stop, and show the floating toolbar while recording.
  "openGuideWhenDone": true,
  "showToolbar": true,
  // App: the Studio (review and edit window, needs the WebView2 runtime); false = the classic library.
  "useStudio": true,

  // `enhance` (AI review of a recording). Subscriptions: "claude-code" or "codex" (their command-line
  // tools, signed in). API keys: "claude-api" or "openai-api" (enter the key in the app's Settings, or
  // set ANTHROPIC_API_KEY / OPENAI_API_KEY; keys never go in this file). "auto": the first that is set
  // up, in the order claude-api, claude-code, codex, openai-api. Screenshots are sent redacted.
  "aiEngine": "auto",
  // Model for claude-code and claude-api; for codex (null = its default); for openai-api.
  "aiModel": "claude-opus-5-5",
  "codexModel": null,
  "openAiModel": "gpt-6.3-astra"
}
""";

    // Writes the commented template unless the file already exists. Returns the path.
    public static string CreateIfMissing(string path)
    {
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Template, new UTF8Encoding(false));
        }
        return path;
    }
}
