using System.Diagnostics;
using StepRecorder;

namespace StepRecorder.Tests;

public class VideoTests
{
    private static string Probe(string mp4)
    {
        var psi = new ProcessStartInfo("ffprobe", $"-v error -show_entries stream=codec_type,width,height:format=duration -of default=nw=1 \"{mp4}\"")
        { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return o;
    }

    [Fact]
    public void Renders_a_silent_mp4_with_a_video_stream()
    {
        if (!VideoWriter.FfmpegAvailable()) return;   // ffmpeg is optional on build machines
        var dir = TestData.Copy(TestData.Notepad);
        var (r, _) = RecordingStore.Load(dir);
        var (mp4, seconds, shots) = VideoWriter.Write(r, dir, new VideoOptions { Voice = "none", Width = 640, Height = 360, Fps = 10 });
        Assert.True(File.Exists(mp4));
        Assert.True(shots >= 3);
        var probe = Probe(mp4);
        Assert.Contains("codec_type=video", probe);
        Assert.Contains("width=640", probe);
        Assert.DoesNotContain("codec_type=audio", probe);
        var dur = double.Parse(probe.Split('\n').First(l => l.StartsWith("duration=")).Split('=')[1], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(dur, seconds - 0.5, seconds + 0.5);
    }

    [Fact]
    public void Narration_voice_needs_a_transcribed_recording()
    {
        if (!VideoWriter.FfmpegAvailable()) return;
        var (r, dir) = RecordingStore.Load(TestData.Notepad);
        var ex = Assert.Throws<ArgumentException>(() => VideoWriter.Write(r, dir, new VideoOptions { Voice = "narration", Width = 320, Height = 180 }));
        Assert.Contains("narration", ex.Message);
    }

    [Fact]
    public void Easing_starts_slow_and_lands_exactly()
    {
        Assert.Equal(0, VideoWriter.Ease(-1));
        Assert.Equal(1, VideoWriter.Ease(2));
        Assert.True(VideoWriter.Ease(0.1) < 0.1);
        Assert.Equal(0.5, VideoWriter.Ease(0.5), 6);
    }

    // Opt-in full render for looking at the result: set STEPREC_VIDEO_DEMO to an output folder.
    [Fact]
    public void Demo_render_when_asked()
    {
        var outDir = Environment.GetEnvironmentVariable("STEPREC_VIDEO_DEMO");
        if (string.IsNullOrEmpty(outDir) || !VideoWriter.FfmpegAvailable()) return;
        var dir = TestData.Copy(TestData.Excel);
        var (r, _) = RecordingStore.Load(dir);
        var voice = Environment.GetEnvironmentVariable("STEPREC_VIDEO_VOICE") ?? "tts";
        var sw = Stopwatch.StartNew();
        var (mp4, seconds, shots) = VideoWriter.Write(r, dir, new VideoOptions { Voice = voice, Width = 1280, Height = 720, Output = Path.Combine(outDir, $"excel-{voice}.mp4") });
        File.WriteAllText(Path.Combine(outDir, $"excel-{voice}.txt"), $"{mp4} {seconds}s {shots} shots rendered in {sw.Elapsed.TotalSeconds:0.0}s");
    }
}
