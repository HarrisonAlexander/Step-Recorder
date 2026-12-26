using StepRecorder;

namespace StepRecorder.Tests;

// Regression tests for the code review of the knowledge-platform branch.
public class ReviewFixTests
{
    [Fact]
    public void Substitution_is_one_pass_and_whole_values_only()
    {
        var map = new Dictionary<string, string> { ["1"] = "7", ["7"] = "9", ["Jan"] = "Feb" };
        Assert.Equal("7", Replay.Substitute("1", map));                  // whole token
        Assert.Equal("2150 and 7", Replay.Substitute("2150 and 1", map));  // "1" inside 2150 untouched
        Assert.Equal("Feb 7", Replay.Substitute("Jan 1", map));            // 1 -> 7, and that 7 is not turned into 9
        Assert.Equal("January", Replay.Substitute("January", map));        // not inside a word
    }

    [Fact]
    public void Inputs_that_share_a_recorded_value_are_refused()
    {
        var r = new RecordingResult { Parameters = new() { new() { Name = "a", Value = "5" }, new() { Name = "b", Value = "5" } } };
        var o = new ReplayOptions { Params = { ["a"] = "1", ["b"] = "2" } };
        Assert.Throws<ArgumentException>(() => Replay.Substitutions(r, o, out _));
    }

    [Fact]
    public void Hidden_steps_stay_out_of_the_procedure_and_the_guide()
    {
        var dir = TestData.Copy(TestData.Excel);
        var (r, _) = RecordingStore.Load(dir);
        var secret = r.Steps.First(s => s.Action == "Keyboard Input");
        secret.Hidden = true;
        Assert.DoesNotContain(SkillWriter.Procedure(r).Steps, s => s.Description == secret.Description);
        Assert.DoesNotContain(System.Net.WebUtility.HtmlEncode(secret.Description), GuideWriter.Build(r, dir));
    }

    [Fact]
    public void Variant_steps_are_optional_when_assessing()
    {
        var (r, dir) = TestData.Load(TestData.Excel);
        var attempt = RecordingStore.Parse(System.Text.Json.JsonSerializer.Serialize(r, OutputWriter.Json));
        var reference = RecordingStore.Parse(System.Text.Json.JsonSerializer.Serialize(r, OutputWriter.Json));
        reference.Steps.Insert(2, new Step { Number = 99, Action = "Mouse Left Click", ProcessName = "EXCEL.EXE", Variant = "Only for EU",
            Element = new ElementInfo { Name = "Currency", ControlTypeId = 50000 } });
        var res = Assessment.Compare(reference, dir, attempt, dir);
        Assert.Equal(100, res.Score);
    }

    [Fact]
    public void Merged_procedures_are_not_marked_verified()
    {
        var a = TestData.Copy(TestData.Notepad);
        var (ra, _) = RecordingStore.Load(a);
        ra.Verified = new VerifyInfo { ReplayPassed = true };
        RecordingStore.Save(ra, a);
        var outDir = Path.Combine(Path.GetTempPath(), "steprec-tests", Guid.NewGuid().ToString("N"));
        var merged = Knowledge.Merge(new() { RecordingStore.Load(a), RecordingStore.Load(TestData.Copy(TestData.Excel)) }, outDir);
        Assert.Null(merged.Verified);
        Assert.NotNull(merged.Variants);
    }

    [Fact]
    public void Burning_removes_other_copies_of_the_raw_screenshots()
    {
        var dir = TestData.Copy(TestData.Notepad);
        var (r, _) = RecordingStore.Load(dir);
        r.Steps.First(s => s.Screenshot != null).Redactions = new() { new Region { X = 0, Y = 0, W = 50, H = 20 } };
        Assert.True(File.Exists(Path.Combine(dir, "Recording.mht")));
        var (n, notes) = RecordingStore.BurnRedactions(r, dir);
        Assert.Equal(1, n);
        Assert.False(File.Exists(Path.Combine(dir, "Recording.mht")));
        Assert.Contains(notes, x => x.Contains("Recording.mht"));
    }
}
