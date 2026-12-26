using StepRecorder;

namespace StepRecorder.Tests;

// The fixtures are real steps.json files from Notepad and Excel, with generated images in place of the screenshots.
internal static class TestData
{
    public static string Root
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "tests", "StepRecorder.Tests", "fixtures"))) d = d.Parent;
            return d?.FullName ?? throw new DirectoryNotFoundException("fixtures/ not found above the test output");
        }
    }

    public static string Excel => Path.Combine(Root, "tests", "StepRecorder.Tests", "fixtures", "Excel");
    public static string Notepad => Path.Combine(Root, "tests", "StepRecorder.Tests", "fixtures", "Notepad");

    public static (RecordingResult r, string dir) Load(string dir) => RecordingStore.Load(dir);

    // A throwaway copy of a demo recording, for tests that write files.
    public static string Copy(string src)
    {
        var dst = Path.Combine(Path.GetTempPath(), "steprec-tests", Guid.NewGuid().ToString("N"));
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(dst, Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to);
        }
        return dst;
    }
}
