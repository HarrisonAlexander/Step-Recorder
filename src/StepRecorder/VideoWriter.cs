using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace StepRecorder;

public sealed class VideoOptions
{
    public string Voice = "tts";       // tts (Windows speech) | narration (the recorded microphone) | none
    public int Width = 1920, Height = 1080, Fps = 30;
    public string? Output;             // default <recording>\Tutorial.mp4
    public string? TtsVoice;           // part of a SAPI voice name, e.g. "Zira"
}

// Renders a recording's storyboard as an MP4 tutorial: title card, one shot per step (the
// screenshot as published, a camera push-in on the control, a cursor and click ripple, a caption
// with the step and any keys pressed), note callouts and an end card, crossfaded, with a voiceover
// from Windows text-to-speech or the recorded narration. Frames are drawn with GDI+ and piped to ffmpeg.
public static class VideoWriter
{
    private const int Rate = 48000;            // audio sample rate of the mixed track
    private const double Lead = 0.3;           // seconds of picture before a shot's voice starts
    private const double Fade = 0.35;          // crossfade between shots

    private sealed class Plan
    {
        public StoryboardWriter.Shot Shot = null!;
        public Step? Step;
        public Bitmap? Image;                  // the frame as published (shared between shots)
        public float[]? Voice;                 // mono samples at Rate
        public double Start, Duration;
        public int StepNo, StepTotal;
    }

    public static (string mp4, double seconds, int shots) Write(RecordingResult r, string dir, VideoOptions o)
    {
        if (o.Width < 160 || o.Height < 90) throw new ArgumentException("video size must be at least 160x90");
        o.Width &= ~1; o.Height &= ~1;          // yuv420p needs even dimensions
        string ffmpeg = FindFfmpeg();
        string voice = o.Voice.ToLowerInvariant();
        if (voice is not ("tts" or "narration" or "none")) throw new ArgumentException("--voice must be tts, narration or none");
        if (voice == "narration" && (r.Audio == null || !File.Exists(Path.Combine(dir, r.Audio)) || r.AudioStarted == null || r.Narration is not { Count: > 0 }))
            throw new ArgumentException("this recording has no transcribed narration (record with --audio, or use --voice tts)");

        var board = StoryboardWriter.Build(r, dir);
        var steps = r.Steps.ToDictionary(s => s.Number);
        var byFrame = r.Steps.Where(s => s.Screenshot != null).GroupBy(s => "screenshots/" + s.Screenshot).ToDictionary(g => g.Key, g => g.First());
        var images = new Dictionary<string, Bitmap>();
        string output = Path.GetFullPath(o.Output ?? Path.Combine(dir, "Tutorial.mp4"));
        string tmp = Path.Combine(Path.GetTempPath(), "StepRecorder", "video-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            int total = board.Shots.Count(s => s.Type == "step");
            int no = 0;
            var plans = board.Shots.Select(s => new Plan
            {
                Shot = s,
                Step = s.Step is int n && steps.TryGetValue(n, out var st) ? st : null,
                Image = s.Frame == null ? null : LoadFrame(dir, s.Frame, byFrame, images, o),
                Duration = s.Duration,
                StepNo = s.Type == "step" ? ++no : no,
                StepTotal = total,
            }).ToList();

            if (voice == "tts") Speak(plans, o.TtsVoice, tmp);
            else if (voice == "narration") CutNarration(plans, r, dir);

            double t = 0;
            foreach (var p in plans)
            {
                if (p.Voice is { Length: > 0 } v) p.Duration = Math.Max(p.Duration, Lead + v.Length / (double)Rate + 0.4);
                p.Start = t;
                t += p.Duration;
            }
            double seconds = t;

            string? wav = null;
            if (voice != "none")
            {
                wav = Path.Combine(tmp, "voice.wav");
                Mix(plans, seconds, wav);
            }
            Encode(ffmpeg, plans, seconds, o, wav, output, r, board);
            return (output, Math.Round(seconds, 2), plans.Count);
        }
        finally
        {
            foreach (var b in images.Values) b.Dispose();
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // ---------------------------------------------------------------- inputs

    private static string FindFfmpeg()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("ffmpeg", "-hide_banner -version")
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(10000);
            return "ffmpeg";
        }
        catch (Win32Exception) { throw new InvalidOperationException("ffmpeg not found on PATH: install it (winget install Gyan.FFmpeg)"); }
    }

    public static bool FfmpegAvailable()
    {
        try { FindFfmpeg(); return true; } catch { return false; }
    }

    private static Bitmap LoadFrame(string dir, string frame, Dictionary<string, Step> byFrame, Dictionary<string, Bitmap> cache, VideoOptions o)
    {
        if (cache.TryGetValue(frame, out var hit)) return hit;
        using Image src = byFrame.TryGetValue(frame, out var st) ? ImageRender.Load(dir, st) : Image.FromFile(Path.Combine(dir, frame));
        // Premultiplied ARGB draws fastest; keep up to 3x the screen box so push-ins stay sharp.
        double scale = Math.Min(1.0, o.Width * 3.0 / src.Width);
        var bmp = new Bitmap(Math.Max(1, (int)(src.Width * scale)), Math.Max(1, (int)(src.Height * scale)), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, 0, 0, bmp.Width, bmp.Height);
        }
        cache[frame] = bmp;
        return bmp;
    }

    // Windows SAPI through COM (late bound, so no extra assembly), on an STA thread.
    private static void Speak(List<Plan> plans, string? voiceName, string tmp)
    {
        Exception? error = null;
        var th = new Thread(() =>
        {
            try
            {
                dynamic sp = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice") ?? throw new InvalidOperationException("Windows speech (SAPI) is not available; use --voice none"))!;
                if (!string.IsNullOrWhiteSpace(voiceName))
                {
                    dynamic voices = sp.GetVoices();
                    bool found = false;
                    for (int i = 0; i < voices.Count && !found; i++)
                    {
                        dynamic v = voices.Item(i);
                        if (((string)v.GetDescription()).Contains(voiceName, StringComparison.OrdinalIgnoreCase)) { sp.Voice = v; found = true; }
                    }
                    if (!found) throw new ArgumentException($"no installed voice matches '{voiceName}'");
                }
                int k = 0;
                foreach (var p in plans)
                {
                    string text = p.Shot.Voiceover?.Trim() ?? "";
                    if (text.Length == 0) continue;
                    string path = Path.Combine(tmp, $"tts{k++:D3}.wav");
                    dynamic fmt = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpAudioFormat")!)!;
                    fmt.Type = 22;                                           // SAFT22kHz16BitMono
                    dynamic fs = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")!)!;
                    fs.Format = fmt;
                    fs.Open(path, 3, false);                                 // SSFMCreateForWrite
                    sp.AudioOutputStream = fs;
                    sp.Speak(text, 16);                                      // SVSFIsNotXML, synchronous
                    fs.Close();
                    p.Voice = ReadMono(path);
                }
            }
            catch (Exception ex) { error = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        if (error != null) throw error is COMException ? new InvalidOperationException("text-to-speech failed: " + error.Message) : error;
    }

    // For each step shot, the narration attached to that step, cut from the recorded WAV.
    private static void CutNarration(List<Plan> plans, RecordingResult r, string dir)
    {
        var all = ReadMono(Path.Combine(dir, r.Audio!));
        var origin = r.AudioStarted!.Value;
        foreach (var p in plans.Where(p => p.Step != null))
        {
            var segs = r.Narration!.Where(s => s.Step == p.Step!.Number && !string.IsNullOrWhiteSpace(s.Text)).OrderBy(s => s.Start).ToList();
            if (segs.Count == 0) continue;
            var parts = new List<float>();
            foreach (var s in segs)
            {
                int a = Math.Clamp((int)((s.Start - origin).TotalSeconds * Rate) - Rate / 10, 0, all.Length);
                int b = Math.Clamp((int)((s.End - origin).TotalSeconds * Rate) + Rate / 10, a, all.Length);
                if (parts.Count > 0) parts.AddRange(new float[Rate / 4]);   // short pause between segments
                parts.AddRange(new ArraySegment<float>(all, a, b - a));
            }
            p.Voice = parts.ToArray();
        }
    }

    private static float[] ReadMono(string path)
    {
        using var reader = new AudioFileReader(path);
        ISampleProvider sp = reader;
        if (sp.WaveFormat.Channels == 2) sp = new StereoToMonoSampleProvider(sp);
        else if (sp.WaveFormat.Channels > 2) throw new InvalidOperationException("narration audio must be mono or stereo");
        if (sp.WaveFormat.SampleRate != Rate) sp = new WdlResamplingSampleProvider(sp, Rate);
        var list = new List<float>();
        var buf = new float[Rate];
        int n;
        while ((n = sp.Read(buf.AsSpan())) > 0) list.AddRange(new ArraySegment<float>(buf, 0, n));
        return list.ToArray();
    }

    private static void Mix(List<Plan> plans, double seconds, string wav)
    {
        var track = new float[(int)Math.Ceiling(seconds * Rate) + Rate];
        foreach (var p in plans.Where(p => p.Voice != null))
        {
            int at = (int)((p.Start + Lead) * Rate);
            var v = p.Voice!;
            for (int i = 0; i < v.Length && at + i < track.Length; i++) track[at + i] += v[i];
        }
        float peak = track.Length == 0 ? 0 : track.Max(Math.Abs);
        float gain = peak > 0.98f ? 0.98f / peak : 1f;
        using var w = new WaveFileWriter(wav, new WaveFormat(Rate, 16, 1));
        var bytes = new byte[track.Length * 2];
        for (int i = 0; i < track.Length; i++)
        {
            short s = (short)Math.Clamp(track[i] * gain * 32767f, short.MinValue, short.MaxValue);
            bytes[2 * i] = (byte)s; bytes[2 * i + 1] = (byte)(s >> 8);
        }
        w.Write(bytes, 0, bytes.Length);
    }

    // ---------------------------------------------------------------- encoding

    private static void Encode(string ffmpeg, List<Plan> plans, double seconds, VideoOptions o, string? wav, string output, RecordingResult r, StoryboardWriter.Board board)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var args = new StringBuilder($"-hide_banner -loglevel error -y -f rawvideo -pix_fmt bgra -s {o.Width}x{o.Height} -r {o.Fps} -i - ");
        if (wav != null) args.Append($"-i \"{wav}\" ");
        args.Append("-c:v libx264 -pix_fmt yuv420p -preset medium -crf 20 ");
        if (wav != null) args.Append("-c:a aac -b:a 160k -shortest ");
        args.Append($"-movflags +faststart \"{output}\"");
        var psi = new ProcessStartInfo(ffmpeg, args.ToString())
        { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start ffmpeg");
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
        p.OutputDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();

        using var painter = new Painter(o.Width, o.Height, r, board);   // frees every shot's bitmap, also when ffmpeg fails
        int frames = (int)Math.Ceiling(seconds * o.Fps);
        var buf = new byte[o.Width * o.Height * 4];
        var stdin = p.StandardInput.BaseStream;
        try
        {
            using var a = new Bitmap(o.Width, o.Height, PixelFormat.Format32bppPArgb);
            using var b = new Bitmap(o.Width, o.Height, PixelFormat.Format32bppPArgb);
            for (int f = 0; f < frames; f++)
            {
                double t = (f + 0.5) / o.Fps;
                int i = plans.FindLastIndex(x => x.Start <= t);
                if (i < 0) i = 0;
                double local = t - plans[i].Start;
                painter.Draw(a, plans, i, local);
                if (i > 0 && local < Fade)
                {
                    painter.Draw(b, plans, i - 1, plans[i - 1].Duration);
                    painter.Blend(b, a, Ease(local / Fade));
                    Copy(b, buf);
                }
                else Copy(a, buf);
                stdin.Write(buf, 0, buf.Length);
            }
            stdin.Close();
        }
        catch (IOException)
        {
            // ffmpeg quit early; its error says why.
        }
        if (!p.WaitForExit(10 * 60 * 1000)) { try { p.Kill(true); } catch { } throw new TimeoutException("ffmpeg did not finish"); }
        p.WaitForExit();
        if (p.ExitCode != 0 || !File.Exists(output))
        {
            string e; lock (err) e = err.ToString().Trim();
            throw new InvalidOperationException("ffmpeg failed: " + (e.Length > 0 ? e.Split('\n').Last().Trim() : $"exit code {p.ExitCode}"));
        }
    }

    private static void Copy(Bitmap bmp, byte[] buf)
    {
        var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            int row = bmp.Width * 4;
            if (d.Stride == row) Marshal.Copy(d.Scan0, buf, 0, buf.Length);
            else for (int y = 0; y < bmp.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, buf, y * row, row);
        }
        finally { bmp.UnlockBits(d); }
    }

    public static double Ease(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x < 0.5 ? 4 * x * x * x : 1 - Math.Pow(-2 * x + 2, 3) / 2;
    }

    // ---------------------------------------------------------------- drawing

    private sealed class Painter : IDisposable
    {
        private readonly int W, H;
        private readonly float U;                       // 1 at 1080p
        private readonly Bitmap _bg;
        private readonly RecordingResult _r;
        private readonly StoryboardWriter.Board _board;
        private readonly Font _caption, _pill, _key, _title, _sub, _small, _done;
        private static readonly Color Accent = Color.FromArgb(79, 140, 255);
        private static readonly Color Amber = Color.FromArgb(245, 179, 66);
        private readonly Dictionary<(int, int), Bitmap> _shadows = new();

        public Painter(int w, int h, RecordingResult r, StoryboardWriter.Board board)
        {
            W = w; H = h; U = h / 1080f; _r = r; _board = board;
            _caption = new Font("Segoe UI Semibold", 34 * U, GraphicsUnit.Pixel);
            _pill = new Font("Segoe UI", 22 * U, FontStyle.Bold, GraphicsUnit.Pixel);
            _key = new Font("Segoe UI Semibold", 24 * U, GraphicsUnit.Pixel);
            _title = new Font("Segoe UI Semibold", 72 * U, GraphicsUnit.Pixel);
            _sub = new Font("Segoe UI", 30 * U, GraphicsUnit.Pixel);
            _small = new Font("Segoe UI", 22 * U, FontStyle.Bold, GraphicsUnit.Pixel);
            _done = new Font("Segoe UI Semibold", 96 * U, GraphicsUnit.Pixel);
            _bg = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(_bg);
            using (var lin = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(15, 17, 21), Color.FromArgb(26, 30, 39), 60f))
                g.FillRectangle(lin, 0, 0, w, h);
            using var glow = new GraphicsPath();
            glow.AddEllipse(-w * 0.2f, -h * 0.6f, w * 1.0f, h * 1.2f);
            using var pg = new PathGradientBrush(glow) { CenterColor = Color.FromArgb(28, 79, 140, 255), SurroundColors = new[] { Color.FromArgb(0, 79, 140, 255) } };
            g.FillPath(pg, glow);
        }

        public void Dispose()
        {
            _bg.Dispose();
            foreach (var f in new[] { _caption, _pill, _key, _title, _sub, _small, _done }) f.Dispose();
            foreach (var s in _shadows.Values) s.Dispose();
        }

        private static Graphics G(Bitmap b)
        {
            var g = Graphics.FromImage(b);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            return g;
        }

        public void Blend(Bitmap under, Bitmap over, double alpha)
        {
            using var g = Graphics.FromImage(under);
            g.CompositingQuality = CompositingQuality.HighSpeed;
            using var ia = new ImageAttributes();
            ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)alpha });
            g.DrawImage(over, new Rectangle(0, 0, W, H), 0, 0, W, H, GraphicsUnit.Pixel, ia);
        }

        public void Draw(Bitmap target, List<Plan> plans, int index, double local)
        {
            var p = plans[index];
            using var g = G(target);
            g.DrawImageUnscaled(_bg, 0, 0);
            switch (p.Shot.Type)
            {
                case "title": Title(g, p); break;
                case "end": End(g, p); break;
                case "note": Note(g, p, local); break;
                default: StepShot(g, p, local); break;
            }
        }

        // The area the screenshot sits in, fitted to the image, leaving room for the caption.
        private RectangleF Box(Bitmap? img, bool caption)
        {
            float mx = W * 0.06f, top = H * 0.06f, bottom = caption ? H * 0.24f : H * 0.06f;
            var area = new RectangleF(mx, top, W - 2 * mx, H - top - bottom);
            if (img == null) return area;
            float s = Math.Min(area.Width / img.Width, area.Height / img.Height);
            float w = img.Width * s, h = img.Height * s;
            return new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }

        private void Screen(Graphics g, Bitmap img, RectangleF box, RectangleF view, float dim = 0)
        {
            Shadow(g, box);
            using var path = ImageRender.Rounded(box, 14 * U);
            var clip = g.Clip;
            g.SetClip(path);
            g.DrawImage(img, box, view, GraphicsUnit.Pixel);
            if (dim > 0) { using var d = new SolidBrush(Color.FromArgb((int)(dim * 255), 10, 12, 16)); g.FillRectangle(d, box); }
            g.Clip = clip;
            using var edge = new Pen(Color.FromArgb(70, 255, 255, 255), 1.5f * U);
            g.DrawPath(edge, path);
        }

        private void Shadow(Graphics g, RectangleF box)
        {
            var key = ((int)box.Width, (int)box.Height);
            float pad = 40 * U;
            if (!_shadows.TryGetValue(key, out var sh))
            {
                sh = new Bitmap((int)(box.Width + 2 * pad), (int)(box.Height + 2 * pad), PixelFormat.Format32bppPArgb);
                using var sg = Graphics.FromImage(sh);
                sg.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 12; i >= 1; i--)
                {
                    float grow = i * pad / 12f;
                    using var path = ImageRender.Rounded(new RectangleF(pad - grow, pad - grow + 10 * U, box.Width + 2 * grow, box.Height + 2 * grow), 14 * U + grow);
                    using var br = new SolidBrush(Color.FromArgb(9, 0, 0, 0));
                    sg.FillPath(br, path);
                }
                _shadows[key] = sh;
            }
            g.DrawImageUnscaled(sh, (int)(box.X - pad), (int)(box.Y - pad));
        }

        private void StepShot(Graphics g, Plan p, double local)
        {
            var shot = p.Shot;
            if (p.Image == null)
            {
                Caption(g, p, local, H * 0.42f);
                return;
            }
            var img = p.Image;
            var box = Box(img, true);
            var full = new RectangleF(0, 0, img.Width, img.Height);
            var view = full;
            double zoomEnd = Math.Max(0.6, p.Duration * 0.6);
            double z = Ease((local - 0.25) / Math.Max(0.3, zoomEnd - 0.25));
            if (shot.ZoomTo is { } zt)
            {
                var target = Fit(new RectangleF((float)(zt.X * img.Width), (float)(zt.Y * img.Height), (float)(zt.W * img.Width), (float)(zt.H * img.Height)), box.Width / box.Height, img);
                view = Lerp(full, target, (float)z);
            }
            Screen(g, img, box, view);

            if (shot.Cursor is { Length: 2 } c)
            {
                float sx = (float)(c[0] * img.Width), sy = (float)(c[1] * img.Height);
                if (view.Contains(sx, sy))
                {
                    float x = box.X + (sx - view.X) / view.Width * box.Width, y = box.Y + (sy - view.Y) / view.Height * box.Height;
                    Cursor(g, x, y, local, p.Duration, p.Step?.Action.Contains("Click") == true);
                }
            }
            Caption(g, p, local, box.Bottom + 28 * U);
        }

        // ZoomTo widened to the box's aspect, kept inside the image.
        private static RectangleF Fit(RectangleF z, float aspect, Bitmap img)
        {
            float w = z.Width, h = z.Height;
            if (w / h < aspect) w = h * aspect; else h = w / aspect;
            if (w > img.Width) { w = img.Width; h = w / aspect; }
            if (h > img.Height) { h = img.Height; w = h * aspect; }
            float x = Math.Clamp(z.X + z.Width / 2 - w / 2, 0, img.Width - w);
            float y = Math.Clamp(z.Y + z.Height / 2 - h / 2, 0, img.Height - h);
            return new RectangleF(x, y, w, h);
        }

        private static RectangleF Lerp(RectangleF a, RectangleF b, float t) =>
            new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Width + (b.Width - a.Width) * t, a.Height + (b.Height - a.Height) * t);

        private void Cursor(Graphics g, float x, float y, double local, double dur, bool click)
        {
            double at = Math.Min(dur * 0.45, Math.Max(0.6, dur * 0.6));
            if (click && local > at && local < at + 0.7)
            {
                float k = (float)((local - at) / 0.7);
                float rad = (14 + 46 * k) * U;
                using var ring = new Pen(Color.FromArgb((int)(220 * (1 - k)), Accent), 4 * U * (1 - k) + 1);
                g.DrawEllipse(ring, x - rad, y - rad, 2 * rad, 2 * rad);
            }
            // A see-through ring, so the control being clicked stays readable underneath.
            bool pressed = click && local > at && local < at + 0.18;
            float r = (pressed ? 15 : 18) * U;
            using var fill = new SolidBrush(Color.FromArgb(pressed ? 110 : 55, Accent));
            g.FillEllipse(fill, x - r, y - r, 2 * r, 2 * r);
            using var shade = new Pen(Color.FromArgb(120, 0, 0, 0), 6 * U);
            g.DrawEllipse(shade, x - r, y - r, 2 * r, 2 * r);
            using var edge = new Pen(Color.FromArgb(240, Accent), 3.5f * U);
            g.DrawEllipse(edge, x - r, y - r, 2 * r, 2 * r);
        }

        private void Caption(Graphics g, Plan p, double local, float top)
        {
            float a = (float)Math.Clamp((local - 0.05) / 0.3, 0, 1);
            if (a <= 0) return;
            string text = Regex.Replace(p.Shot.Caption, @"^\d+\.\s*", "");
            var keys = p.Step?.Action == "Keyboard Input" ? Chips(p.Step) : new List<(string, bool)>();
            float panelW = Math.Min(W * 0.86f, 1500 * U), pad = 26 * U;
            string pill = $"STEP {p.StepNo} OF {p.StepTotal}";
            var pillSize = g.MeasureString(pill, _pill);
            float textX = pad + pillSize.Width + 32 * U + 18 * U;
            float textW = panelW - textX - pad;
            using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit };
            var ts = g.MeasureString(text, _caption, new SizeF(textW, _caption.Height * 2.2f), fmt);
            float keysH = keys.Count > 0 ? 54 * U : 0;
            float panelH = Math.Max(ts.Height, pillSize.Height + 14 * U) + keysH + 2 * pad;
            float x0 = (W - panelW) / 2, y0 = Math.Min(top, H - panelH - 24 * U);
            float slide = (1 - a) * 14 * U;
            var panel = new RectangleF(x0, y0 + slide, panelW, panelH);
            using (var path = ImageRender.Rounded(panel, 18 * U))
            {
                using var bg = new SolidBrush(Color.FromArgb((int)(232 * a), 24, 28, 36));
                g.FillPath(bg, path);
                using var edge = new Pen(Color.FromArgb((int)(50 * a), 255, 255, 255), 1.2f * U);
                g.DrawPath(edge, path);
            }
            var pr = new RectangleF(panel.X + pad, panel.Y + pad + 2 * U, pillSize.Width + 32 * U, pillSize.Height + 12 * U);
            using (var path = ImageRender.Rounded(pr, pr.Height / 2))
            using (var pb = new SolidBrush(Color.FromArgb((int)(255 * a), Accent)))
                g.FillPath(pb, path);
            using (var w = new SolidBrush(Color.FromArgb((int)(255 * a), 255, 255, 255)))
            {
                g.DrawString(pill, _pill, w, pr.X + 16 * U, pr.Y + 6 * U);
                g.DrawString(text, _caption, w, new RectangleF(panel.X + textX, panel.Y + pad - 4 * U, textW, _caption.Height * 2.2f), fmt);
            }
            if (keys.Count > 0)
            {
                float kx = panel.X + textX, ky = panel.Bottom - pad - 44 * U;
                foreach (var (label, cap) in keys)
                {
                    var sz = g.MeasureString(label, _key);
                    float kw = sz.Width + (cap ? 22 : 18) * U;
                    if (kx + kw > panel.Right - pad) break;
                    var kr = new RectangleF(kx, ky, kw, 42 * U);
                    using var path = ImageRender.Rounded(kr, 8 * U);
                    using var kb = new SolidBrush(Color.FromArgb((int)(255 * a), cap ? Color.FromArgb(236, 239, 244) : Color.FromArgb(44, 50, 62)));
                    g.FillPath(kb, path);
                    if (cap)
                    {
                        using var under = new Pen(Color.FromArgb((int)(255 * a), 160, 168, 182), 3 * U);
                        g.DrawLine(under, kr.X + 6 * U, kr.Bottom - 1.5f * U, kr.Right - 6 * U, kr.Bottom - 1.5f * U);
                    }
                    using var kt = new SolidBrush(Color.FromArgb((int)(255 * a), cap ? Color.FromArgb(28, 32, 40) : Color.FromArgb(220, 226, 236)));
                    g.DrawString(label, _key, kt, kr.X + kw / 2 - sz.Width / 2, kr.Y + 21 * U - sz.Height / 2);
                    kx += kw + 10 * U;
                }
            }
        }

        // Keys as keycaps (true) and typed text as dark chips (false), at most ten.
        private static List<(string, bool)> Chips(Step s)
        {
            var chips = new List<(string, bool)>();
            foreach (var tok in Instructions.Tokens(s))
            {
                if (chips.Count >= 10) { chips.Add(("…", false)); break; }
                if (tok.Length >= 2 && tok[0] == '"' && tok[^1] == '"')
                {
                    var t = tok[1..^1];
                    chips.Add((t.Length > 22 ? t[..21] + "…" : t, false));
                }
                else if (Regex.Match(tok, @"^\[(\d+) characters?\]$") is { Success: true } m)
                    chips.Add((new string('•', Math.Min(8, int.Parse(m.Groups[1].Value))), false));
                else if (tok.StartsWith('[') && tok.EndsWith(']'))
                    chips.Add((tok[1..^1].Replace("+", " + "), true));
            }
            return chips;
        }

        private void Backdrop(Graphics g, Plan p, float dim)
        {
            if (p.Image == null) return;
            var box = Box(p.Image, false);
            Screen(g, p.Image, box, new RectangleF(0, 0, p.Image.Width, p.Image.Height), dim);
        }

        private void Title(Graphics g, Plan p)
        {
            Backdrop(g, p, 0.84f);
            float cx = W / 2f;
            using var accent = new SolidBrush(Accent);
            using var white = new SolidBrush(Color.White);
            using var muted = new SolidBrush(Color.FromArgb(170, 178, 192));
            using var center = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord };
            string app = (_board.App ?? "").ToUpperInvariant();
            var tr = new RectangleF(W * 0.12f, 0, W * 0.76f, _title.Height * 3.2f);
            var ts = g.MeasureString(_board.Title, _title, new SizeF(tr.Width, tr.Height), center);
            float y = H / 2f - ts.Height / 2f - 30 * U;
            if (app.Length > 0) g.DrawString(app, _small, accent, new RectangleF(0, y - 54 * U, W, 40 * U), center);
            g.DrawString(_board.Title, _title, white, new RectangleF(tr.X, y, tr.Width, ts.Height + 10), center);
            int steps = RecordingStore.ActionCount(_r);
            int secs = (int)Math.Round(_board.TotalSeconds);
            g.DrawString($"{steps} step{(steps == 1 ? "" : "s")}  ·  about {Math.Max(1, (secs + 30) / 60)} min", _sub, muted, new RectangleF(0, y + ts.Height + 26 * U, W, 50 * U), center);
            using var bar = new SolidBrush(Accent);
            g.FillRectangle(bar, cx - 40 * U, y - 70 * U, 80 * U, 4 * U);
        }

        private void End(Graphics g, Plan p)
        {
            Backdrop(g, p, 0.86f);
            float cx = W / 2f, cy = H / 2f - 70 * U, r = 56 * U;
            using (var ok = new SolidBrush(Color.FromArgb(46, 175, 98))) g.FillEllipse(ok, cx - r, cy - r, 2 * r, 2 * r);
            using (var tick = new Pen(Color.White, 10 * U) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(tick, new[] { new PointF(cx - 24 * U, cy + 2 * U), new PointF(cx - 6 * U, cy + 20 * U), new PointF(cx + 26 * U, cy - 18 * U) });
            using var white = new SolidBrush(Color.White);
            using var muted = new SolidBrush(Color.FromArgb(170, 178, 192));
            using var center = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord };
            g.DrawString("Done", _done, white, new RectangleF(0, cy + r + 18 * U, W, _done.Height * 1.2f), center);
            g.DrawString(_board.Title, _sub, muted, new RectangleF(W * 0.15f, cy + r + 30 * U + _done.Height * 1.2f, W * 0.7f, _sub.Height * 2.4f), center);
        }

        private void Note(Graphics g, Plan p, double local)
        {
            Backdrop(g, p, 0.7f);
            float panelW = Math.Min(W * 0.66f, 1200 * U), pad = 36 * U;
            using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisWord };
            var ts = g.MeasureString(p.Shot.Caption, _caption, new SizeF(panelW - 2 * pad - 8 * U, H * 0.5f), fmt);
            float panelH = ts.Height + 2 * pad + 44 * U;
            var panel = new RectangleF((W - panelW) / 2, (H - panelH) / 2, panelW, panelH);
            using (var path = ImageRender.Rounded(panel, 20 * U))
            {
                using var bg = new SolidBrush(Color.FromArgb(245, 30, 34, 44));
                g.FillPath(bg, path);
            }
            using (var bar = new SolidBrush(Amber)) g.FillRectangle(bar, panel.X, panel.Y + 20 * U, 6 * U, panel.Height - 40 * U);
            using var amber = new SolidBrush(Amber);
            using var white = new SolidBrush(Color.White);
            g.DrawString("NOTE", _small, amber, panel.X + pad, panel.Y + pad - 6 * U);
            g.DrawString(p.Shot.Caption, _caption, white, new RectangleF(panel.X + pad, panel.Y + pad + 36 * U, panelW - 2 * pad, ts.Height + 10), fmt);
        }
    }
}
