using System.Text.Json.Nodes;
using StepRecorder;

namespace StepRecorder.Tests;

// The AI reply is merged without calling a model: these use a canned reply.
public class EnhancerTests
{
    private static JsonObject Reply(int step, string instruction) => JsonNode.Parse($$"""
    {
      "title": "How to chart sales", "summary": "Makes a chart.", "audience": "Analysts", "tags": ["excel"],
      "prerequisites": ["Excel is open"], "mistakes": ["Forgetting to save"],
      "glossary": [{"term": "Ribbon", "meaning": "The toolbar"}],
      "parameters": [{"name": "Jan Sales", "value": "1200", "description": "January"}, {"name": "ghost", "value": "not typed", "description": ""}],
      "steps": [{"number": {{step}}, "instruction": "{{instruction}}", "why": "Because.", "expected": "", "warning": "",
                 "decision": "", "redactions": [{"x": 10, "y": 20, "w": 50, "h": 30, "reason": "email"}]}]
    }
    """)!.AsObject();

    [Fact]
    public void Reply_fills_knowledge_but_never_overwrites_people()
    {
        var (r, _) = TestData.Load(TestData.Excel);
        var tab = r.Steps.First(s => s.Element?.Name == "Insert");
        tab.Instruction = "Hand-written.";
        tab.Why = "Kept.";
        var rec = Reply(tab.Number, "Click the **Insert** tab on the ribbon.");
        var steps = rec["steps"]!.AsArray().OfType<JsonObject>().Select(x => { x["_scale"] = 0.5; return x; }).ToList();
        var notes = new List<string>();
        int changed = Enhancer.Apply(r, rec, steps, overwrite: false, notes);

        Assert.Equal(1, changed);
        Assert.Equal("Hand-written.", Instructions.Text(tab));          // instruction beats aiInstruction
        Assert.Equal("Click the **Insert** tab on the ribbon.", tab.AiInstruction);
        Assert.Equal("Kept.", tab.Why);
        Assert.Null(tab.Expected);                                      // empty strings are not knowledge
        Assert.Equal(new Region { X = 20, Y = 40, W = 100, H = 60 }.W, tab.Redactions![0].W);   // scaled back up
        Assert.True(tab.Redactions[0].Suggested);
        Assert.Equal("Makes a chart.", r.Summary);
        Assert.Equal("jan_sales", Assert.Single(r.Parameters!).Name);    // snake_cased; untyped value dropped
        Assert.Contains(notes, n => n.Contains("ghost"));
    }

    [Fact]
    public void Data_entry_steps_keep_their_table_wording()
    {
        var (r, _) = TestData.Load(TestData.Excel);
        var grid = r.Steps.First(s => s.Action == "Keyboard Input");
        var rec = Reply(grid.Number, "Type everything inline.");
        Enhancer.Apply(r, rec, rec["steps"]!.AsArray().OfType<JsonObject>().ToList(), false, new());
        Assert.Null(grid.AiInstruction);
        Assert.Equal("Because.", grid.Why);
    }

    [Fact]
    public void Schema_is_strict()
    {
        var s = Enhancer.Schema();
        Assert.False(s["additionalProperties"]!.GetValue<bool>());
        var step = s["properties"]!["steps"]!["items"]!.AsObject();
        Assert.Equal(7, step["required"]!.AsArray().Count);
    }

    [Fact]
    public void Json_is_found_inside_a_chatty_reply()
    {
        var o = Enhancer.ParseObject("Here you go:\n```json\n{\"a\": {\"b\": 1}}\n```");
        Assert.Equal(1, o["a"]!["b"]!.GetValue<int>());
    }

    [Fact]
    public void Outline_has_every_visible_step_and_no_screenshot_bytes()
    {
        var (r, _) = TestData.Load(TestData.Notepad);
        var outline = Enhancer.Outline(r);
        Assert.Equal(r.Steps.Count, outline.Split('\n').Count(l => l.StartsWith("{\"number\"")));
        Assert.DoesNotContain("base64", outline);
    }
}
