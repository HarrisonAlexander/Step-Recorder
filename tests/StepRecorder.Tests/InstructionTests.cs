using StepRecorder;

namespace StepRecorder.Tests;

public class InstructionTests
{
    [Fact]
    public void Excel_demo_instructions_read_like_training_material()
    {
        var (r, _) = TestData.Load(TestData.Excel);
        var generated = r.Steps.Where(s => s.Action != "User Comment").Select(Instructions.For).ToList();
        Assert.Contains("Select the **Insert** tab.", generated);
        Assert.Contains("Click the **Insert Column or Bar Chart** button.", generated);
        Assert.Contains("Select **Clustered Column** in the **2-D Column** list.", generated);
        Assert.Contains("Press [[Ctrl+S]] (save).", generated);
    }

    [Fact]
    public void Notepad_menu_steps_name_the_menu()
    {
        var (r, _) = TestData.Load(TestData.Notepad);
        var generated = r.Steps.Select(Instructions.For).ToList();
        Assert.Contains("Open the **Edit** menu.", generated);
        Assert.Contains("Select **Time/Date** from the menu.", generated);
    }

    [Fact]
    public void Typing_in_a_grid_is_recognised_as_a_table()
    {
        var (r, _) = TestData.Load(TestData.Excel);
        var typing = r.Steps.First(s => s.Action == "Keyboard Input");
        var grid = Instructions.DataGrid(typing);
        Assert.NotNull(grid);
        var (lead, rows) = grid!.Value;
        Assert.Equal(new[] { "Ctrl+Home" }, lead);
        Assert.Equal(7, rows.Count);
        Assert.Equal(new[] { "Month", "Sales" }, rows[0]);
        Assert.Equal(new[] { "Jun", "2150" }, rows[^1]);
    }

    [Fact]
    public void Instruction_precedence_is_hand_written_then_ai_then_generated()
    {
        var s = new Step { Action = "Mouse Left Click", GeneratedInstruction = "gen" };
        Assert.Equal("gen", Instructions.Text(s));
        s.AiInstruction = "ai";
        Assert.Equal("ai", Instructions.Text(s));
        s.Instruction = "mine";
        Assert.Equal("mine", Instructions.Text(s));
    }

    [Fact]
    public void Parameters_become_placeholders_and_labelled_code()
    {
        var ps = new List<Parameter> { new() { Name = "amount", Value = "1200", Description = "January sales" } };
        Assert.Equal("Type `{amount}`, then press [[Enter]].", Instructions.WithPlaceholders("Type `1200`, then press [[Enter]].", ps));
        var html = Instructions.ToHtml("Type `1200` and `other`.", ps);
        Assert.Contains("<code class=\"param\" title=\"January sales\">1200</code><span class=\"ptag\">amount</span>", html);
        Assert.Contains("<code>other</code>", html);
    }

    [Fact]
    public void Markup_renders_keys_bold_and_code()
    {
        Assert.Equal("Press <kbd>Ctrl</kbd>+<kbd>S</kbd> on <b>Save</b> and type <code>x &lt; y</code>.",
            Instructions.ToHtml("Press [[Ctrl+S]] on **Save** and type `x < y`."));
    }

    [Theory]
    [InlineData("How to chart monthly sales in Excel", "chart-monthly-sales-in-excel")]
    [InlineData("  !!! ", "recorded-task")]
    [InlineData("How to submit an expense report for a very long and detailed reason", "submit-an-expense-report-for-a-very-long-and-det")]
    public void Slugs_are_short_and_safe(string title, string slug) => Assert.Equal(slug, SkillWriter.Slug(title));
}
