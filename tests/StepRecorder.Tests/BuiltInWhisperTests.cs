using System.Reflection;
using StepRecorder;

namespace StepRecorder.Tests;

public class BuiltInWhisperTests
{
    [Fact]
    public void Speech_less_than_a_second_apart_is_one_remark()
    {
        var parts = BuiltInWhisper.Merge(new() { (1, 2), (2.5, 3), (8, 9) }, 9.1);
        Assert.Equal(2, parts.Count);
        Assert.Equal(0.8, parts[0].Start, 3);
        Assert.Equal(3.2, parts[0].End, 3);
        Assert.Equal(9.1, parts[1].End, 3); // never past the end of the audio
    }

    [Theory]
    [InlineData("[BLANK_AUDIO]", true)]
    [InlineData("(keyboard clicking)", true)]
    [InlineData("(Optional) click Save", false)]
    [InlineData("click Save", false)]
    public void Sound_descriptions_are_not_narration(string text, bool tag) => Assert.Equal(tag, BuiltInWhisper.IsSoundTag(text));

    [Fact]
    public void An_unknown_model_names_the_choices()
    {
        var ex = Assert.Throws<ArgumentException>(() => BuiltInWhisper.EnsureModel("huge"));
        Assert.Contains("large-v3", ex.Message);
    }

    [Fact]
    public void The_exe_carries_the_engine_and_the_runtime_it_needs()
    {
        var names = typeof(BuiltInWhisper).Assembly.GetManifestResourceNames();
        foreach (var kind in new[] { "avx", "noavx" })
            foreach (var dll in new[] { "whisper", "ggml-whisper", "ggml-base-whisper", "ggml-cpu-whisper" })
                Assert.Contains($"whisper/{kind}/{dll}.dll", names);
        foreach (var dll in new[] { "vcruntime140", "vcruntime140_1", "msvcp140", "vcomp140" })
            Assert.Contains($"whisper/vcrt/{dll}.dll", names);
        Assert.Contains("whisper/ggml-silero-v6.2.0.bin", names);
    }
}
