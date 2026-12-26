using StepRecorder;

namespace StepRecorder.Tests;

public class NarrationTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 10, 0, 0);

    private static List<Step> Steps() => new()
    {
        new Step { Number = 1, Action = "Mouse Left Click", Time = T0.AddSeconds(5) },
        new Step { Number = 2, Action = "User Comment", Time = T0.AddSeconds(8) },
        new Step { Number = 3, Action = "Mouse Left Click", Time = T0.AddSeconds(12) },
    };

    [Fact]
    public void Speech_just_after_an_action_is_a_reaction_to_it()
    {
        var steps = Steps();
        var segs = Transcriber.Align(new() { new(5.4, 7, "that opened the menu") }, T0, steps);
        Assert.Equal(1, segs[0].Step);
    }

    [Fact]
    public void Speech_shortly_before_an_action_announces_it_and_skips_comments()
    {
        var steps = Steps();
        var segs = Transcriber.Align(new() { new(8.5, 10, "now I click save") }, T0, steps);
        Assert.Equal(3, segs[0].Step);
        Assert.Equal("now I click save", steps[2].Narration);
    }

    [Fact]
    public void Vtt_is_relative_to_the_recording_start()
    {
        var segs = new List<NarrationSegment> { new() { Start = T0.AddSeconds(61.5), End = T0.AddSeconds(63), Text = "hi", Step = 2 } };
        Assert.Contains("00:01:01.500 --> 00:01:03.000\n[step 2] hi", Transcriber.ToVtt(segs, T0));
    }

    [Fact]
    public void Segments_follow_their_step_when_steps_are_reordered_or_deleted()
    {
        var s = Steps();
        var r = new RecordingResult
        {
            Steps = new() { s[2], s[0] },   // step 2 deleted, 3 moved first
            Narration = new() { new() { Text = "a", Step = 1 }, new() { Text = "b", Step = 2 }, new() { Text = "c", Step = 3 } },
        };
        RecordingStore.Renumber(r);
        Assert.Equal(new int?[] { 2, null, 1 }, r.Narration.Select(n => n.Step));
    }

    [Fact]
    public void Saving_an_edit_rewrites_the_transcript_without_emptied_segments()
    {
        var dir = TestData.Copy(TestData.Notepad);
        try
        {
            var (r, _) = RecordingStore.Load(dir);
            r.AudioStarted = T0;
            r.Narration = new()
            {
                new() { Start = T0, End = T0.AddSeconds(1), Text = "mount the Butcher Drive", Step = 1 },
                new() { Start = T0.AddSeconds(2), End = T0.AddSeconds(3), Text = "", Step = 1 },
            };
            RecordingStore.SaveAndRebuildGuide(r, dir);
            Assert.Equal("WEBVTT\n\n00:00:00.000 --> 00:00:01.000\n[step 1] mount the Butcher Drive\n\n", File.ReadAllText(Path.Combine(dir, "narration.vtt")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
