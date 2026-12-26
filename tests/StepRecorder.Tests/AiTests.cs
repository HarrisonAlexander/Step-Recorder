using System.Text.Json.Nodes;
using StepRecorder;

namespace StepRecorder.Tests;

public class AiTests
{
    [Fact]
    public void Saved_keys_are_encrypted_checked_and_removable()
    {
        var was = AiKeys.FilePath;
        AiKeys.FilePath = Path.Combine(Path.GetTempPath(), "steprec-keys-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            const string key = "sk-ant-not-a-real-key-0000";
            AiKeys.Save("anthropic", "  " + key + "\n");
            Assert.Equal(key, AiKeys.Saved("anthropic"));
            Assert.DoesNotContain("sk-ant", File.ReadAllText(AiKeys.FilePath));
            Assert.Throws<ArgumentException>(() => AiKeys.Save("openai", key));                       // wrong box
            Assert.Throws<ArgumentException>(() => AiKeys.Save("anthropic", "sk-proj-not-a-real-key-00"));
            AiKeys.Save("anthropic", "");
            Assert.Null(AiKeys.Saved("anthropic"));
        }
        finally { File.Delete(AiKeys.FilePath); AiKeys.FilePath = was; }
    }

    [Fact]
    public void Each_engine_has_its_own_model()
    {
        var s = new Settings { AiModel = "claude-sonnet-5-5", OpenAiModel = "gpt-x" };
        Assert.Equal("claude-sonnet-5-5", Ai.ModelFor("claude-code", s));
        Assert.Equal("claude-sonnet-5-5", Ai.ModelFor("claude-api", s));
        Assert.Equal("gpt-x", Ai.ModelFor("openai-api", s));
        Assert.Equal("", Ai.ModelFor("codex", s));   // Codex's own default
    }

    [Fact]
    public void Unknown_engines_and_unsafe_model_names_are_refused()
    {
        Assert.Contains("codex", Assert.Throws<ArgumentException>(() => Ai.Resolve("gemini")).Message);
        Assert.Throws<ArgumentException>(() => Ai.Ask("codex", "x & calc", "", "", Array.Empty<Ai.Shot>(), new JsonObject()));
    }

    [Fact]
    public void OpenAi_replies_errors_and_refusals_are_read()
    {
        var ok = Ai.ReadOpenAi(200, """{"status":"completed","output":[{"type":"reasoning"},{"type":"message","content":[{"type":"output_text","text":"{\"a\":1}"}]}]}""");
        Assert.Equal(1, ok["a"]!.GetValue<int>());
        string Fails(int code, string body) => Assert.Throws<InvalidOperationException>(() => Ai.ReadOpenAi(code, body)).Message;
        Assert.Contains("bad key", Fails(401, """{"error":{"message":"bad key"}}"""));
        Assert.Contains("declined", Fails(200, """{"status":"completed","output":[{"type":"message","content":[{"type":"refusal","refusal":"no"}]}]}"""));
        Assert.Contains("cut off", Fails(200, """{"status":"incomplete","output":[]}"""));
        Assert.Contains("502", Fails(502, "<html>"));
    }
}
