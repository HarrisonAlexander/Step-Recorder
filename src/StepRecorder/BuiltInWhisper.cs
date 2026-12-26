using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace StepRecorder;

// Speech-to-text inside steprec.exe: whisper.cpp through Whisper.net, no Python needed. The engine is
// embedded in the exe; the speech model is a separate file, found in this order:
//   1. a path given as the model name (…\my-model.bin)
//   2. models\ggml-<name>.bin next to steprec.exe (ship it there for PCs without internet)
//   3. %LOCALAPPDATA%\StepRecorder\models, downloaded on first use and checked against its SHA-256
public static class BuiltInWhisper
{
    public sealed record Model(string Name, long Size, string Sha256);

    private const string Revision = "5359861c739e955e79d9a303bcbc70fb988958b1";
    public static readonly Model[] Models =
    {
        new("tiny", 77691713, "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21"),
        new("base", 147951465, "60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe"),
        new("small", 487601967, "1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b"),
        new("medium", 1533763059, "6c14d5adee5f86394037b4e4e8b59f1673b6cee10e3cf0b11bbdbee79c156208"),
        new("large-v3", 3095033483, "64d182b440b98d5203c4f9bd541544d84c605196c4f7b845dfa11fb23594d1e2"),
    };

    private const int Rate = 16000;
    private static readonly object EngineLock = new(), ModelLock = new();
    private static string? _engineDir;

    private static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StepRecorder");

    public static List<Transcriber.Segment> Run(string audio, string model)
    {
        string modelPath = EnsureModel(model);
        string engine = EnsureEngine();
        float[] samples = ReadAudio(audio);

        // Muted and paused stretches are digital silence, and Whisper makes up words for silence, so
        // only the parts with speech are transcribed. Each part also keeps its own exact time.
        var parts = Merge(DetectSpeech(samples, Path.Combine(engine, "ggml-silero-v6.2.0.bin")), samples.Length / (double)Rate);
        var result = new List<Transcriber.Segment>();
        if (parts.Count == 0) return result;

        using var factory = WhisperFactory.FromPath(modelPath);
        using var processor = factory.CreateBuilder()
            .WithLanguage("auto")
            .WithNoContext()
            .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 1, 8))
            .Build();

        // One language for the whole recording: short remarks are too little to detect it from.
        var speech = parts.SelectMany(p => Slice(samples, p.Start, p.End)).Take(30 * Rate).ToArray();
        var language = processor.DetectLanguage(Pad(speech));
        if (!string.IsNullOrEmpty(language)) processor.ChangeLanguage(language);

        foreach (var part in parts)
        {
            foreach (var s in Collect(processor, Pad(Slice(samples, part.Start, part.End))))
            {
                var text = s.Text.Trim();
                if (text.Length == 0 || IsSoundTag(text)) continue;
                double start = Math.Min(part.Start + s.Start.TotalSeconds, part.End);
                double end = Math.Clamp(part.Start + s.End.TotalSeconds, start, part.End);
                result.Add(new Transcriber.Segment(start, end, text));
            }
        }
        return result;
    }

    private static List<SegmentData> Collect(WhisperProcessor processor, float[] samples) =>
        Task.Run(async () =>
        {
            var list = new List<SegmentData>();
            await foreach (var s in processor.ProcessAsync(samples)) list.Add(s);
            return list;
        }).GetAwaiter().GetResult();

    // Whisper writes noises as "[BLANK_AUDIO]" or "(keyboard clicking)"; that is not narration.
    public static bool IsSoundTag(string text) =>
        (text[0] == '[' && text.IndexOf(']') == text.Length - 1) || (text[0] == '(' && text.IndexOf(')') == text.Length - 1);

    private static float[] Slice(float[] samples, double start, double end)
    {
        int a = Math.Clamp((int)(start * Rate), 0, samples.Length), b = Math.Clamp((int)(end * Rate), a, samples.Length);
        return samples[a..b];
    }

    // whisper.cpp ignores input shorter than a second.
    private static float[] Pad(float[] s)
    {
        if (s.Length < Rate * 3 / 2) Array.Resize(ref s, Rate * 3 / 2);
        return s;
    }

    // ---------------------------------------------------------------- finding the speech

    private static List<(double Start, double End)> DetectSpeech(float[] samples, string vadModel)
    {
        if (samples.Length == 0) return new();
        using var factory = WhisperVadFactory.FromPath(vadModel);
        using var vad = factory.CreateBuilder().Build();
        return vad.DetectSpeech(samples).Select(s => (s.Start.TotalSeconds, s.End.TotalSeconds)).ToList();
    }

    // Joins speech separated by less than a second (a breath, not a new remark) and adds a little
    // room so first and last sounds are not cut off.
    public static List<(double Start, double End)> Merge(List<(double Start, double End)> speech, double length)
    {
        const double gap = 1.0, room = 0.2;
        var merged = new List<(double Start, double End)>();
        foreach (var (start, end) in speech.OrderBy(s => s.Start))
        {
            if (merged.Count > 0 && start - merged[^1].End < gap)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, end));
            else merged.Add((start, end));
        }
        return merged.Select(m => (Math.Max(0, m.Start - room), Math.Min(length, m.End + room))).ToList();
    }

    // Any format Windows can decode (wav, mp3, m4a, …) as 16 kHz mono samples.
    private static float[] ReadAudio(string path)
    {
        using WaveStream reader = Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase)
            ? new WaveFileReader(path) : new MediaFoundationReader(path);
        ISampleProvider source = reader.ToSampleProvider();
        int channels = source.WaveFormat.Channels;
        if (source.WaveFormat.SampleRate != Rate) source = new WdlResamplingSampleProvider(source, Rate);
        var samples = new List<float>();
        var buffer = new float[Rate * channels];
        int filled;
        do
        {
            filled = 0;
            int n;
            while (filled < buffer.Length && (n = source.Read(buffer.AsSpan(filled))) > 0) filled += n;
            for (int i = 0; i + channels <= filled; i += channels)
            {
                float sum = 0;
                for (int c = 0; c < channels; c++) sum += buffer[i + c];
                samples.Add(sum / channels);
            }
        } while (filled == buffer.Length);
        return samples.ToArray();
    }

    // ---------------------------------------------------------------- engine

    private static string EnsureEngine()
    {
        lock (EngineLock)
        {
            if (_engineDir != null) return _engineDir;
            string kind = Avx2.IsSupported && Fma.IsSupported ? "avx" : "noavx";
            string version = typeof(WhisperFactory).Assembly.GetName().Version?.ToString() ?? "0";
            // Whisper.net looks for runtimes\win-x64 (or runtimes\noavx\win-x64) below the library path's folder.
            string home = Path.Combine(DataDir, "whisper", version);
            string dir = kind == "avx" ? Path.Combine(home, "runtimes", "win-x64") : Path.Combine(home, "runtimes", "noavx", "win-x64");
            Directory.CreateDirectory(dir);
            var asm = Assembly.GetExecutingAssembly();
            foreach (var name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith("whisper/", StringComparison.Ordinal)) continue;
                if (name.StartsWith("whisper/avx/") && kind != "avx" || name.StartsWith("whisper/noavx/") && kind != "noavx") continue;
                Unpack(asm, name, Path.Combine(dir, name[(name.LastIndexOf('/') + 1)..]));
            }
            // Loaded by full path in dependency order, so each finds the ones before it already in memory
            // and a PC without the Visual C++ runtime works too.
            foreach (var dll in new[] { "vcruntime140", "vcruntime140_1", "msvcp140", "vcomp140", "ggml-base-whisper", "ggml-cpu-whisper", "ggml-whisper", "whisper" })
                NativeLibrary.Load(Path.Combine(dir, dll + ".dll"));
            RuntimeOptions.LibraryPath = Path.Combine(home, "whisper.dll");
            RuntimeOptions.RuntimeLibraryOrder = new() { kind == "avx" ? RuntimeLibrary.Cpu : RuntimeLibrary.CpuNoAvx };
            return _engineDir = dir;
        }
    }

    private static void Unpack(Assembly asm, string resource, string path)
    {
        using var stream = asm.GetManifestResourceStream(resource)!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        if (File.Exists(path) && new FileInfo(path).Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return;
        string temp = path + "." + Guid.NewGuid().ToString("N");
        File.WriteAllBytes(temp, bytes);
        try { File.Move(temp, path, true); }
        catch (Exception) when (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) { File.Delete(temp); } // another session won
    }

    // ---------------------------------------------------------------- model

    // Starts the download when the microphone is switched on, so Stop rarely has to wait for it.
    // Errors are left for Run, which tries again and reports them.
    public static void Prefetch(string model) => Task.Run(() => { try { EnsureModel(model); } catch { } });

    public static string EnsureModel(string name)
    {
        if (name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
        {
            var custom = Settings.Expand(name);
            return File.Exists(custom) ? custom : throw new FileNotFoundException($"speech model not found: {custom}");
        }
        var model = Models.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"unknown speech model '{name}' (use {string.Join(", ", Models.Select(m => m.Name))}, or the path of a ggml .bin file)");
        string file = $"ggml-{model.Name}.bin";
        string shipped = Path.Combine(AppContext.BaseDirectory, "models", file);
        if (File.Exists(shipped) && new FileInfo(shipped).Length == model.Size) return shipped;
        string path = Path.Combine(DataDir, "models", file);
        lock (ModelLock)
        {
            if (File.Exists(path) && new FileInfo(path).Length == model.Size) return path;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                Download($"https://huggingface.co/ggerganov/whisper.cpp/resolve/{Revision}/{file}", temp, model).GetAwaiter().GetResult();
                File.Move(temp, path, true);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                if (File.Exists(path) && new FileInfo(path).Length == model.Size) return path; // another session finished it
                throw new InvalidOperationException($"the speech model ({model.Size / 1_000_000} MB, one-time download) could not be downloaded: {ex.Message}", ex);
            }
            finally { try { File.Delete(temp); } catch { } }
            return path;
        }
    }

    private static async Task Download(string url, string path, Model model)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var stall = new CancellationTokenSource(TimeSpan.FromSeconds(60)); // gives up after a minute without data
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var source = await resp.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false))
        await using (var file = File.Create(path))
        {
            var buffer = new byte[1 << 17];
            int n;
            while ((n = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
            {
                stall.CancelAfter(TimeSpan.FromSeconds(60));
                hash.AppendData(buffer, 0, n);
                await file.WriteAsync(buffer.AsMemory(0, n)).ConfigureAwait(false);
            }
        }
        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(model.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException("the downloaded file is damaged (checksum mismatch)");
    }
}
