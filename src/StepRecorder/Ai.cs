using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace StepRecorder;

// API keys entered in the Studio's settings. Encrypted with Windows data protection, so only this
// Windows user on this PC can read them, and kept out of the settings file, which people copy and share.
// A key saved here is used before one in the environment.
public static class AiKeys
{
    public static readonly IReadOnlyDictionary<string, string> Variables = new Dictionary<string, string>
    { ["anthropic"] = "ANTHROPIC_API_KEY", ["openai"] = "OPENAI_API_KEY" };

    public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StepRecorder", "keys.json");
    private static readonly byte[] Salt = Encoding.UTF8.GetBytes("StepRecorder.AiKeys");

    public static string? Get(string provider) => Saved(provider) ?? FromEnvironment(provider);

    public static string? FromEnvironment(string provider) =>
        Environment.GetEnvironmentVariable(Variables[provider]) is { Length: > 0 } v ? v : null;

    public static string? Saved(string provider)
    {
        try
        {
            if (Read()[provider]?.GetValue<string>() is not string b64) return null;
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(b64), Salt, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or InvalidOperationException) { return null; } // from another user or PC
    }

    // An empty key removes the saved one.
    public static void Save(string provider, string? key)
    {
        if (!Variables.ContainsKey(provider)) throw new ArgumentException($"unknown provider '{provider}'");
        key = key?.Trim();
        var all = Read();
        if (string.IsNullOrEmpty(key)) all.Remove(provider);
        else
        {
            if (key.Length < 20 || key.Any(c => char.IsWhiteSpace(c) || c > 126)) throw new ArgumentException("that does not look like an API key");
            bool claude = key.StartsWith("sk-ant-", StringComparison.Ordinal);
            if (provider == "anthropic" && !claude) throw new ArgumentException("Claude API keys start with sk-ant-");
            if (provider == "openai" && claude) throw new ArgumentException("this is a Claude key; enter it under Claude API key");
            all[provider] = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Salt, DataProtectionScope.CurrentUser));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, all.ToJsonString(), new UTF8Encoding(false));
    }

    private static JsonObject Read()
    {
        try { return File.Exists(FilePath) ? JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject ?? new() : new(); }
        catch (JsonException) { return new(); }
    }
}

// The AI behind `enhance`: a subscription through its command-line tool (Claude Code or Codex) or an
// API key (Claude or OpenAI). Each takes a prompt with screenshots and returns JSON matching a schema.
public static class Ai
{
    public sealed record Shot(int Step, byte[] Jpeg, int Width, int Height, double Scale);

    public static readonly string[] Engines = { "claude-code", "codex", "claude-api", "openai-api" };
    public static string Usage => "auto, " + string.Join(", ", Engines);

    // What "auto" means: a Claude key, then whichever subscription tool is installed, then an OpenAI key.
    public static string Resolve(string engine)
    {
        engine = engine.Trim().ToLowerInvariant();
        if (engine != "auto")
            return Engines.Contains(engine) ? engine : throw new ArgumentException($"unknown engine '{engine}' ({Usage})");
        if (AiKeys.Get("anthropic") != null || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN"))) return "claude-api";
        if (FindCli("claude") != null) return "claude-code";
        if (FindCli("codex") != null) return "codex";
        if (AiKeys.Get("openai") != null) return "openai-api";
        throw new InvalidOperationException("no AI is set up: open Settings and sign in with Claude Code or Codex, or enter an API key");
    }

    // Empty = the tool's own default (Codex picks one the ChatGPT plan includes).
    public static string ModelFor(string engine, Settings s) => engine switch
    {
        "codex" => s.CodexModel ?? "",
        "openai-api" => string.IsNullOrWhiteSpace(s.OpenAiModel) ? new Settings().OpenAiModel : s.OpenAiModel,
        _ => string.IsNullOrWhiteSpace(s.AiModel) ? new Settings().AiModel : s.AiModel,
    };

    public static JsonObject Ask(string engine, string model, string system, string prompt, IReadOnlyList<Shot> shots, JsonObject schema)
    {
        model = model.Trim();
        if (model.Length > 0 && !Regex.IsMatch(model, @"^[A-Za-z0-9][\w.\-:/@\[\]]*$")) throw new ArgumentException($"bad model name '{model}'");
        return engine switch
        {
            "claude-code" => ClaudeCode(model, system, prompt, shots, schema),
            "codex" => Codex(model, system, prompt, shots, schema),
            "claude-api" => ClaudeApi(model, system, prompt, shots, schema),
            "openai-api" => OpenAiApi(model, system, prompt, shots, schema),
            _ => throw new ArgumentException($"unknown engine '{engine}' ({Usage})"),
        };
    }

    // A tiny real request through the same path `enhance` uses.
    public static void Test(string engine, string model)
    {
        var schema = new JsonObject
        {
            ["type"] = "object", ["properties"] = new JsonObject { ["reply"] = new JsonObject { ["type"] = "string" } },
            ["required"] = new JsonArray("reply"), ["additionalProperties"] = false,
        };
        var r = Ask(engine, model, "You answer connection tests.", "Return the word ready as the reply.", Array.Empty<Shot>(), schema);
        if (r["reply"] == null) throw new InvalidOperationException("the AI answered, but not in the expected form");
    }

    // ---------------------------------------------------------------- status, for the settings panel

    public sealed record State(string Engine, bool Ready, string Detail);

    public static List<State> Status()
    {
        var claude = Task.Run(ClaudeCodeState);
        var codex = Task.Run(CodexState);
        return new() { claude.Result, codex.Result, KeyState("claude-api", "anthropic"), KeyState("openai-api", "openai") };
    }

    private static State KeyState(string engine, string provider)
    {
        static string End(string k) => "ending in " + k[^Math.Min(4, k.Length)..];
        if (AiKeys.Saved(provider) is string s) return new(engine, true, "Key saved, " + End(s));
        if (AiKeys.FromEnvironment(provider) is string e) return new(engine, true, $"Using {AiKeys.Variables[provider]} from Windows, {End(e)}");
        return new(engine, false, "No key entered");
    }

    private static State ClaudeCodeState()
    {
        const string e = "claude-code";
        if (FindCli("claude") is not string exe) return new(e, false, "Claude Code is not installed");
        try
        {
            var r = RunCli(exe, new[] { "auth", "status" }, null, Path.GetTempPath(), 30);
            int a = r.Out.IndexOf('{');
            if (a < 0) return new(e, false, "Installed; run claude once to sign in");
            var o = Enhancer.ParseObject(r.Out);
            if (o["loggedIn"]?.GetValue<bool>() != true) return new(e, false, "Not signed in: run claude auth login in a terminal");
            var plan = o["subscriptionType"]?.GetValue<string>();
            return new(e, true, string.IsNullOrEmpty(plan) ? "Signed in" : $"Signed in, {char.ToUpperInvariant(plan[0])}{plan[1..]} plan");
        }
        catch (Exception ex) { return new(e, false, "Could not check: " + ex.Message); }
    }

    private static State CodexState()
    {
        const string e = "codex";
        if (FindCli("codex") is not string exe) return new(e, false, "Codex is not installed");
        try
        {
            var r = RunCli(exe, new[] { "login", "status" }, null, Path.GetTempPath(), 30);
            var line = (r.Out + "\n" + r.Err).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("Logged in", StringComparison.OrdinalIgnoreCase));
            if (r.Exit != 0 || line == null) return new(e, false, "Not signed in: run codex login in a terminal");
            return new(e, true, line.Contains("ChatGPT") ? "Signed in with ChatGPT" : "Signed in with an API key (billed to that key)");
        }
        catch (Exception ex) { return new(e, false, "Could not check: " + ex.Message); }
    }

    // ---------------------------------------------------------------- command-line tools

    // PATH first, then the usual install folders: an app started from Explorer can have an older PATH.
    public static string? FindCli(string name)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(Path.Combine(home, ".local", "bin"))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
        foreach (var d in dirs)
            foreach (var ext in new[] { ".cmd", ".exe" })
            {
                try { var p = Path.Combine(d.Trim('"'), name + ext); if (File.Exists(p)) return p; } catch (ArgumentException) { }
            }
        return null;
    }

    // API keys are taken out of the tool's environment: both tools prefer a key over the signed-in
    // subscription, which would bill the key behind the user's back.
    private static readonly string[] KeyVariables = { "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "OPENAI_API_KEY", "CODEX_API_KEY" };

    private static (int Exit, string Out, string Err) RunCli(string exe, IEnumerable<string> args, string? stdin, string dir, int seconds)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var v in KeyVariables) psi.Environment.Remove(v);
        string name = Path.GetFileNameWithoutExtension(exe);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"could not start {name}");
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        try { if (stdin != null) p.StandardInput.Write(stdin); p.StandardInput.Close(); }
        catch (IOException) { } // it stopped early; the exit code and its message say why
        if (!p.WaitForExit(seconds * 1000))
        {
            try { p.Kill(true); } catch { }
            throw new TimeoutException($"{name} took more than {(seconds >= 120 ? seconds / 60 + " minutes" : seconds + " seconds")}");
        }
        return (p.ExitCode, output.Result, error.Result);
    }

    private static T InTempFolder<T>(Func<string, T> work)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "steprec-ai-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try { return work(tmp); }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    private static string WriteShot(string dir, Shot s)
    {
        var f = Path.Combine(dir, $"step{s.Step:D3}.jpg");
        File.WriteAllBytes(f, s.Jpeg);
        return f;
    }

    private static string Label(Shot s) => $"Screenshot for step {s.Step} ({s.Width}x{s.Height} pixels)";
    private static string Last(string s) => s.Trim().Split('\n').LastOrDefault()?.Trim() ?? "";

    // Claude Code in print mode: screenshots are written to a temp folder it may read.
    private static JsonObject ClaudeCode(string model, string system, string prompt, IReadOnlyList<Shot> shots, JsonObject schema) => InTempFolder(tmp =>
    {
        var exe = FindCli("claude") ?? throw new InvalidOperationException("Claude Code is not installed");
        var sb = new StringBuilder(system).Append('\n');
        if (shots.Count > 0)
        {
            sb.Append("\nScreenshots (read each one with the Read tool before answering):\n");
            foreach (var s in shots) sb.Append($"- {Label(s)}: {WriteShot(tmp, s)}\n");
        }
        sb.Append('\n').Append(prompt);
        var args = new List<string> { "-p", "--output-format", "json", "--allowedTools", "Read", "--add-dir", tmp,
            "--json-schema", schema.ToJsonString(), "--no-session-persistence" };
        if (model.Length > 0) { args.Add("--model"); args.Add(model); }
        var r = RunCli(exe, args, sb.ToString(), tmp, 30 * 60);
        JsonObject? outer = null;
        try { outer = JsonNode.Parse(r.Out) as JsonObject; } catch (JsonException) { }
        if (r.Exit != 0 || outer == null || outer["is_error"]?.GetValue<bool>() == true)
            throw new InvalidOperationException("Claude Code: " + (outer?["result"]?.ToString() is { Length: > 0 } why ? why : $"failed ({r.Exit}) {Last(r.Err)} {Last(r.Out)}".Trim()));
        return outer["structured_output"] as JsonObject is { } so ? so.DeepClone().AsObject() : Enhancer.ParseObject(outer["result"]?.GetValue<string>() ?? "");
    });

    // Codex without the user's config, so none of their MCP servers or hooks run, and read-only.
    private static JsonObject Codex(string model, string system, string prompt, IReadOnlyList<Shot> shots, JsonObject schema) => InTempFolder(tmp =>
    {
        var exe = FindCli("codex") ?? throw new InvalidOperationException("Codex is not installed");
        string schemaFile = Path.Combine(tmp, "schema.json"), reply = Path.Combine(tmp, "reply.json");
        File.WriteAllText(schemaFile, schema.ToJsonString(), new UTF8Encoding(false));
        var args = new List<string> { "exec", "--skip-git-repo-check", "--ephemeral", "--ignore-user-config", "--ignore-rules",
            "--sandbox", "read-only", "--color", "never", "--output-schema", schemaFile, "--output-last-message", reply };
        if (model.Length > 0) { args.Add("--model"); args.Add(model); }
        var sb = new StringBuilder(system).Append("\nEverything you need is in this message; do not run commands.\n");
        if (shots.Count > 0)
        {
            sb.Append("\nThe attached images, in order:\n");
            foreach (var s in shots) { sb.Append($"- {Label(s)}\n"); args.Add("--image"); args.Add(WriteShot(tmp, s)); }
        }
        sb.Append('\n').Append(prompt);
        var r = RunCli(exe, args, sb.ToString(), tmp, 30 * 60);
        var text = File.Exists(reply) ? File.ReadAllText(reply) : "";
        if (r.Exit != 0 || text.Trim().Length == 0) throw new InvalidOperationException($"Codex failed ({r.Exit}): {Last(r.Err)}");
        return Enhancer.ParseObject(text);
    });

    // ---------------------------------------------------------------- API keys

    private static JsonObject ClaudeApi(string model, string system, string prompt, IReadOnlyList<Shot> shots, JsonObject schema)
    {
        // Without a key of ours the SDK looks for its own sign-in (ANTHROPIC_AUTH_TOKEN, `ant auth login`).
        var client = AiKeys.Get("anthropic") is string key ? new AnthropicClient { ApiKey = key } : new AnthropicClient();
        var content = new List<BetaContentBlockParam>();
        foreach (var s in shots)
        {
            content.Add(new BetaTextBlockParam { Text = Label(s) + ":" });
            content.Add(new BetaImageBlockParam { Source = new BetaBase64ImageSource { Data = Convert.ToBase64String(s.Jpeg), MediaType = MediaType.ImageJpeg } });
        }
        content.Add(new BetaTextBlockParam { Text = prompt });
        var parameters = new MessageCreateParams
        {
            Model = model,
            MaxTokens = 32000,
            System = system,
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
            OutputConfig = new BetaOutputConfig { Effort = Effort.High, Format = new BetaJsonOutputFormat { Schema = schema.Deserialize<Dictionary<string, JsonElement>>()! } },
            Messages = [new BetaUserMessageParam { Content = content }],
        };
        BetaMessage msg;
        try { msg = Task.Run(() => client.Beta.Messages.Create(parameters)).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex.Message.StartsWith("401", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(AiKeys.Get("anthropic") == null
                ? "no Claude API key: enter one in Settings or set ANTHROPIC_API_KEY"
                : "Anthropic did not accept the Claude API key; check it in Settings", ex);
        }
        if (msg.StopReason == "refusal") throw new InvalidOperationException("Claude declined to process this recording");
        if (msg.StopReason == "max_tokens") throw new InvalidOperationException("the reply was cut off; try a smaller --chunk");
        return Enhancer.ParseObject(string.Concat(msg.Content.Select(b => b.TryPickText(out var t) ? t.Text : "")));
    }

    private static JsonObject OpenAiApi(string model, string system, string prompt, IReadOnlyList<Shot> shots, JsonObject schema)
    {
        var key = AiKeys.Get("openai") ?? throw new InvalidOperationException("no OpenAI API key: enter one in Settings or set OPENAI_API_KEY");
        var content = new JsonArray();
        foreach (var s in shots)
        {
            content.Add(new JsonObject { ["type"] = "input_text", ["text"] = Label(s) + ":" });
            content.Add(new JsonObject { ["type"] = "input_image", ["detail"] = "high", ["image_url"] = "data:image/jpeg;base64," + Convert.ToBase64String(s.Jpeg) });
        }
        content.Add(new JsonObject { ["type"] = "input_text", ["text"] = prompt });
        var body = new JsonObject
        {
            ["model"] = model,
            ["instructions"] = system,
            ["store"] = false,
            ["input"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = content }),
            ["text"] = new JsonObject { ["format"] = new JsonObject { ["type"] = "json_schema", ["name"] = "reply", ["strict"] = true, ["schema"] = schema.DeepClone() } },
        };
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var resp = http.Send(req);
        var text = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        return ReadOpenAi((int)resp.StatusCode, text);
    }

    public static JsonObject ReadOpenAi(int status, string text)
    {
        JsonObject? o = null;
        try { o = JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
        if (status is < 200 or > 299 || o == null)
            throw new InvalidOperationException($"OpenAI ({status}): {(o?["error"] as JsonObject)?["message"]?.ToString() ?? "no details"}");
        if (o["status"]?.ToString() == "incomplete") throw new InvalidOperationException("the reply was cut off; try a smaller --chunk");
        var parts = (o["output"] as JsonArray ?? new()).OfType<JsonObject>().Where(x => x["type"]?.ToString() == "message")
            .SelectMany(x => (x["content"] as JsonArray ?? new()).OfType<JsonObject>()).ToList();
        if (parts.Any(p => p["type"]?.ToString() == "refusal")) throw new InvalidOperationException("OpenAI declined to process this recording");
        return Enhancer.ParseObject(string.Concat(parts.Where(p => p["type"]?.ToString() == "output_text").Select(p => p["text"]?.ToString())));
    }
}
