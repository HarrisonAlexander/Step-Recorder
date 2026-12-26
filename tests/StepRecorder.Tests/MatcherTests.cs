using StepRecorder;

namespace StepRecorder.Tests;

public class MatcherTests
{
    private static Step Click(int n, string name, int type = 50000, string? id = null, string exe = "EXCEL.EXE") => new()
    {
        Number = n, Action = "Mouse Left Click", ProcessName = exe,
        Element = new ElementInfo { Name = name, ControlTypeId = type, AutomationId = id },
    };

    [Fact]
    public void Same_control_by_id_or_name_matches()
    {
        Assert.Equal(1.0, Matcher.Similarity(Click(1, "Insert", 50019, "TabInsert"), Click(9, "Einfügen", 50019, "TabInsert")));
        Assert.True(Matcher.Similarity(Click(1, "Save"), Click(2, "save")) >= Matcher.Threshold);
        Assert.True(Matcher.Similarity(Click(1, "Save"), Click(2, "Open")) < Matcher.Threshold);
        Assert.Equal(0, Matcher.Similarity(Click(1, "Save"), Click(2, "Save", exe: "notepad.exe")));
    }

    [Fact]
    public void Runtime_ids_are_not_trusted()
    {
        Assert.True(Matcher.Similarity(Click(1, "A", id: "42.17.3"), Click(2, "B", id: "42.17.3")) < Matcher.Threshold);
    }

    [Fact]
    public void Alignment_finds_missed_extra_and_out_of_order()
    {
        var reference = new List<Step> { Click(1, "Home"), Click(2, "Insert"), Click(3, "Chart"), Click(4, "Save") };
        var attempt = new List<Step> { Click(1, "Insert"), Click(2, "Home"), Click(3, "Help"), Click(4, "Save") };
        var pairs = Matcher.Align(reference, attempt);
        Assert.Equal("matched", pairs.Single(p => p.Reference?.Element?.Name == "Save").Status);
        Assert.Equal("missed", pairs.Single(p => p.Reference?.Element?.Name == "Chart").Status);
        Assert.Contains(pairs, p => p.Status == "out-of-order");
        Assert.Equal("Help", pairs.Single(p => p.Status == "extra").Attempt!.Element!.Name);
        Assert.Equal(4, pairs.Count(p => p.Reference != null));
    }

    [Fact]
    public void A_recording_assessed_against_itself_scores_100()
    {
        var (r, dir) = TestData.Load(TestData.Excel);
        var res = Assessment.Compare(r, dir, r, dir);
        Assert.Equal(100, res.Score);
        Assert.True(res.Passed);
        Assert.Equal(0, res.Missed + res.Extra + res.OutOfOrder);
    }

    [Fact]
    public void Different_tasks_score_low()
    {
        var (excel, ed) = TestData.Load(TestData.Excel);
        var (notepad, nd) = TestData.Load(TestData.Notepad);
        var res = Assessment.Compare(excel, ed, notepad, nd);
        Assert.True(res.Score < 30, $"score {res.Score}");
        Assert.False(res.Passed);
    }

    [Theory]
    [InlineData(10, 10, 0, 0, 100)]
    [InlineData(10, 8, 2, 0, 90)]
    [InlineData(10, 10, 0, 3, 91)]
    [InlineData(10, 0, 0, 20, 0)]
    public void Scoring(int refCount, int matched, int ooo, int extra, int score) =>
        Assert.Equal(score, Assessment.Score(refCount, matched, ooo, extra));
}
