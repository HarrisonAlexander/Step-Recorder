using System.Drawing;
using StepRecorder;

namespace StepRecorder.Tests;

public class StoreAndRenderTests
{
    [Fact]
    public void Schema_1_files_are_upgraded_on_load()
    {
        var r = RecordingStore.Parse("""{"title":"t","steps":[{"number":1,"action":"Mouse Left Click","description":"d"}]}""");
        Assert.Equal(RecordingResult.CurrentSchema, r.SchemaVersion);
        Assert.Single(r.Steps);
    }

    [Fact]
    public void Newer_schemas_are_refused()
    {
        var ex = Assert.Throws<ArgumentException>(() => RecordingStore.Parse("""{"schemaVersion":99,"steps":[]}"""));
        Assert.Contains("update steprec", ex.Message);
    }

    [Fact]
    public void Save_then_load_keeps_knowledge_fields()
    {
        var dir = TestData.Copy(TestData.Notepad);
        var (r, _) = RecordingStore.Load(dir);
        r.Summary = "Insert the date.";
        r.Parameters = new() { new Parameter { Name = "note", Value = "Step Recorder demo" } };
        r.Steps[1].Why = "So the reader knows when.";
        r.Steps[1].Redactions = new() { new Region { X = 1, Y = 2, W = 30, H = 40, Reason = "name" } };
        RecordingStore.Save(r, dir);
        var (back, _) = RecordingStore.Load(dir);
        Assert.Equal("Insert the date.", back.Summary);
        Assert.Equal("note", back.Parameters![0].Name);
        Assert.Equal("So the reader knows when.", back.Steps[1].Why);
        Assert.Equal(30, back.Steps[1].Redactions![0].W);
    }

    [Fact]
    public void Redaction_changes_the_published_pixels_only_inside_the_region()
    {
        var (r, dir) = TestData.Load(TestData.Excel);
        var s = r.Steps.First(x => x.Screenshot != null);
        using var plain = ImageRender.Load(dir, s);
        s.Redactions = new() { new Region { X = 10, Y = 10, W = 120, H = 60 } };
        using var red = ImageRender.Load(dir, s);
        int changedInside = 0;
        for (int x = 10; x < 130; x += 7) for (int y = 10; y < 70; y += 7)
            if (plain.GetPixel(x, y) != red.GetPixel(x, y)) changedInside++;
        Assert.True(changedInside > 20, $"only {changedInside} pixels changed inside the redaction");
        Assert.Equal(plain.GetPixel(plain.Width - 5, plain.Height - 5), red.GetPixel(red.Width - 5, red.Height - 5));
    }

    [Fact]
    public void Guide_shows_knowledge_and_never_the_unredacted_image()
    {
        var dir = TestData.Copy(TestData.Excel);
        var (r, _) = RecordingStore.Load(dir);
        var s = r.Steps.First(x => x.Screenshot != null && x.Action != "User Comment");
        s.Why = "Charts need a header row.";
        s.Decision = "Pick a line chart for trends.";
        s.Redactions = new() { new Region { X = 0, Y = 0, W = 200, H = 100 } };
        r.Mistakes = new() { "Selecting only the numbers." };
        var raw = Convert.ToBase64String(File.ReadAllBytes(RecordingStore.ShotPath(dir, s)));
        var html = GuideWriter.Build(r, dir);
        Assert.Contains("Charts need a header row.", html);
        Assert.Contains("Decision point", html);
        Assert.Contains("Common mistakes", html);
        Assert.DoesNotContain(raw.Substring(raw.Length / 2, 200), html);   // the middle: JPEG headers are shared
    }

    [Fact]
    public void Linked_guide_writes_images_next_to_it()
    {
        var dir = TestData.Copy(TestData.Notepad);
        var (r, _) = RecordingStore.Load(dir);
        var html = GuideWriter.Build(r, dir, linked: true);
        Assert.Contains("src=\"guide-images/step01", html);
        Assert.DoesNotContain("data:image/jpeg;base64", html);
        Assert.True(Directory.GetFiles(Path.Combine(dir, "guide-images")).Length >= 4);
    }

    [Fact]
    public void Burn_writes_redactions_into_the_file()
    {
        var dir = TestData.Copy(TestData.Notepad);
        var (r, _) = RecordingStore.Load(dir);
        var s = r.Steps.First(x => x.Screenshot != null);
        var before = File.ReadAllBytes(RecordingStore.ShotPath(dir, s));
        s.Redactions = new() { new Region { X = 0, Y = 0, W = 100, H = 50 } };
        Assert.Equal(1, ImageRender.Burn(r, dir));
        Assert.Null(s.Redactions);
        Assert.NotEqual(before, File.ReadAllBytes(RecordingStore.ShotPath(dir, s)));
    }

    [Fact]
    public void Skill_has_inputs_placeholders_and_a_procedure()
    {
        var dir = TestData.Copy(TestData.Excel);
        var (r, _) = RecordingStore.Load(dir);
        r.Parameters = new() { new Parameter { Name = "file_name", Value = "demo-sales.xlsx", Description = "workbook" } };
        var skill = SkillWriter.Write(r, dir, Path.Combine(dir, "skill"), "chart-sales");
        var md = File.ReadAllText(Path.Combine(skill, "SKILL.md"));
        Assert.Contains("## Inputs", md);
        Assert.Contains("`file_name`", md);
        Assert.Contains("steprec replay", md);
        Assert.StartsWith("---\nname: chart-sales\ndescription: \"", md);
        var proc = RecordingStore.Parse(File.ReadAllText(Path.Combine(skill, "procedure.json")));
        Assert.All(proc.Steps, s => Assert.Null(s.Screenshot));
        Assert.Equal(r.Steps.Count, proc.Steps.Count);
    }

    // A program's dialogs ("From Web", "Save As") have their own titles, but are not more programs to install.
    [Fact]
    public void Skill_lists_each_program_once_not_its_dialogs()
    {
        var dir = TestData.Copy(TestData.Excel);
        var (r, _) = RecordingStore.Load(dir);
        var actions = r.Steps.Where(s => s.ProcessName != null && s.Action != "User Comment").ToList();
        Assert.Single(actions.Select(s => s.ProcessName).Distinct());
        actions[1].WindowTitle = "From Web";
        var skill = SkillWriter.Write(r, dir, Path.Combine(dir, "skill"), "chart-sales");
        var needs = File.ReadAllLines(Path.Combine(skill, "SKILL.md")).Where(l => l.EndsWith("is installed and open.")).ToList();
        Assert.StartsWith("- Excel (", Assert.Single(needs));
    }
}

public class HighlightTests
{
    private static int Green(System.Drawing.Bitmap b, System.Drawing.Rectangle r)
    {
        int n = 0;
        for (int x = r.Left - 4; x <= r.Right + 4; x++)
            for (int y = r.Top - 4; y <= r.Bottom + 4; y++)
            {
                if (x < 0 || y < 0 || x >= b.Width || y >= b.Height) continue;
                var c = b.GetPixel(x, y);
                if (c.G > 150 && c.R < 90 && c.B < 90) n++;
            }
        return n;
    }

    [Fact]
    public void Quiz_images_lose_the_green_outline()
    {
        var (r, dir) = TestData.Load(TestData.Excel);
        var s = r.Steps.First(x => x.Element?.Name == "Insert" && x.Action == "Mouse Left Click");
        var rect = ImageRender.TargetRect(s)!.Value;
        using var bmp = ImageRender.Load(dir, s);
        int before = Green(bmp, rect);
        ImageRender.RemoveHighlight(bmp, rect);
        int after = Green(bmp, rect);
        Assert.True(before > 50, $"expected a green outline, found {before} green pixels");
        Assert.True(after < before / 10, $"{after} of {before} green pixels left");
    }
}
