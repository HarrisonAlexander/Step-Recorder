using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace StepRecorder;

// A step's screenshot as it should be shown: redacted areas pixelated and darkened, annotations
// (boxes, arrows, labels) drawn on top. Every output that shows a screenshot goes through here, so a
// redaction made in the Studio never leaks through a guide, skill, storyboard, training module or video.
public static class ImageRender
{
    public static bool NeedsRender(Step s) => s.Redactions is { Count: > 0 } || s.Annotations is { Count: > 0 };

    public static Bitmap Load(string dir, Step s)
    {
        using var src = Image.FromFile(RecordingStore.ShotPath(dir, s));
        var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.DrawImage(src, 0, 0, src.Width, src.Height);
        Apply(bmp, s);
        return bmp;
    }

    public static void Apply(Bitmap bmp, Step s)
    {
        foreach (var r in s.Redactions ?? new())
            Cover(bmp, Rectangle.Intersect(new Rectangle(r.X, r.Y, r.W, r.H), new Rectangle(0, 0, bmp.Width, bmp.Height)));
        if (s.Annotations is not { Count: > 0 } notes) return;
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        foreach (var a in notes) Draw(g, a);
    }

    // A solid block: pixelation can be reversed for short text (names, numbers) in a small field,
    // so nothing of the original survives. A thin diagonal pattern shows it was deliberate.
    private static void Cover(Bitmap bmp, Rectangle r)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var g = Graphics.FromImage(bmp);
        using var fill = new SolidBrush(Color.FromArgb(46, 50, 58));
        g.FillRectangle(fill, r);
        using var hatch = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(60, 66, 76), Color.FromArgb(46, 50, 58));
        g.FillRectangle(hatch, r);
    }

    // The recorder outlines the clicked control with a 3 px green box. GDI+ ignores the pen's
    // Outset alignment for rectangles, so the line is centred on the control's edge (x-1..x+1,
    // and x+w-1..x+w+1). Quiz questions ask the learner to find the control, so paint the box out:
    // the outer half from the pixels just outside it, the inner half from the pixels just inside.
    public static void RemoveHighlight(Bitmap bmp, Rectangle rect, int half = 2)
    {
        var all = new Rectangle(0, 0, bmp.Width, bmp.Height);
        Color Px(int x, int y) => bmp.GetPixel(Math.Clamp(x, 0, bmp.Width - 1), Math.Clamp(y, 0, bmp.Height - 1));
        void Set(int x, int y, Color c) { if (all.Contains(x, y)) bmp.SetPixel(x, y, c); }
        int top = rect.Top, bottom = rect.Bottom, left = rect.Left, right = rect.Right;   // bottom/right: the edge DrawRectangle draws on
        for (int o = -half; o <= half; o++)
        {
            int dist = half + 1;
            for (int x = left - half; x <= right + half; x++)
            {
                Set(x, top + o, Px(x, o <= 0 ? top - dist : top + dist));
                Set(x, bottom + o, Px(x, o >= 0 ? bottom + dist : bottom - dist));
            }
            for (int y = top - half; y <= bottom + half; y++)
            {
                Set(left + o, y, Px(o <= 0 ? left - dist : left + dist, y));
                Set(right + o, y, Px(o >= 0 ? right + dist : right - dist, y));
            }
        }
    }

    // The target control of a step in screenshot pixels, or null when the step has none on screen.
    public static Rectangle? TargetRect(Step s)
    {
        if (s.Element?.BoundingRectangle is not { } e || s.ScreenshotBounds is not { } b) return null;
        var r = new Rectangle(e[0] - b[0], e[1] - b[1], e[2], e[3]);
        return r.Width > 0 && r.Height > 0 && r.IntersectsWith(new Rectangle(0, 0, b[2], b[3])) ? r : null;
    }

    public static Color ParseColor(string? hex)
    {
        try { if (hex is { Length: 7 } && hex[0] == '#') return ColorTranslator.FromHtml(hex); } catch { }
        return Color.FromArgb(255, 122, 0);
    }

    private static void Draw(Graphics g, Annotation a)
    {
        var color = ParseColor(a.Color);
        float width = Math.Max(3f, g.VisibleClipBounds.Width / 400f);
        using var pen = new Pen(color, width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        switch (a.Type)
        {
            case "arrow":
                using (var cap = new AdjustableArrowCap(4, 4, true)) { pen.CustomEndCap = cap; g.DrawLine(pen, a.X, a.Y, a.X + a.W, a.Y + a.H); }
                if (!string.IsNullOrWhiteSpace(a.Text)) Label(g, a.Text!, a.X, a.Y, color);
                break;
            case "label":
                Label(g, a.Text ?? "", a.X, a.Y, color);
                break;
            default:
                g.DrawRectangle(pen, a.X, a.Y, Math.Max(1, a.W), Math.Max(1, a.H));
                if (!string.IsNullOrWhiteSpace(a.Text)) Label(g, a.Text!, a.X, a.Y + a.H + 4, color);
                break;
        }
    }

    private static void Label(Graphics g, string text, float x, float y, Color color)
    {
        float size = Math.Max(12f, g.VisibleClipBounds.Width / 90f);
        using var font = new Font("Segoe UI Semibold", size, GraphicsUnit.Pixel);
        var sz = g.MeasureString(text, font);
        var box = new RectangleF(x, y, sz.Width + 12, sz.Height + 6);
        using var path = Rounded(box, 6);
        using var bg = new SolidBrush(color);
        g.FillPath(bg, path);
        using var fg = new SolidBrush(color.GetBrightness() > 0.6 ? Color.Black : Color.White);
        g.DrawString(text, font, fg, x + 6, y + 3);
    }

    internal static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static byte[] Encode(Image img, bool png = false, long quality = 85)
    {
        using var ms = new MemoryStream();
        if (png) img.Save(ms, ImageFormat.Png);
        else
        {
            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var ep = new EncoderParameters(1);
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
            img.Save(ms, jpeg, ep);
        }
        return ms.ToArray();
    }

    // The screenshot as it should be published (rendered when it has redactions or annotations).
    public static byte[] Bytes(string dir, Step s, out string mime)
    {
        var path = RecordingStore.ShotPath(dir, s);
        bool png = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        mime = png ? "image/png" : "image/jpeg";
        if (!NeedsRender(s)) return File.ReadAllBytes(path);
        using var bmp = Load(dir, s);
        return Encode(bmp, png);
    }

    public static string DataUri(string dir, Step s)
    {
        var bytes = Bytes(dir, s, out var mime);
        return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
    }

    // Scaled to fit `maxWidth`, as JPEG, for thumbnails and AI requests.
    public static byte[] Thumbnail(string dir, Step s, int maxWidth, long quality = 82)
    {
        using var full = Load(dir, s);
        double scale = Math.Min(1.0, (double)maxWidth / full.Width);
        using var bmp = new Bitmap(Math.Max(1, (int)(full.Width * scale)), Math.Max(1, (int)(full.Height * scale)));
        using (var g = Graphics.FromImage(bmp)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(full, 0, 0, bmp.Width, bmp.Height); }
        return Encode(bmp, false, quality);
    }

    // Writes redactions into the screenshot files themselves (and drops the full-screen copies,
    // which are not redacted), so the raw pixels are gone from the recording folder.
    public static int Burn(RecordingResult r, string dir)
    {
        int n = 0;
        foreach (var s in r.Steps.Where(s => s.Redactions is { Count: > 0 } && RecordingStore.HasShot(dir, s)))
        {
            var path = RecordingStore.ShotPath(dir, s);
            var keep = s.Annotations;
            s.Annotations = null;
            byte[] bytes;
            using (var bmp = Load(dir, s)) bytes = Encode(bmp, path.EndsWith(".png", StringComparison.OrdinalIgnoreCase), 90);
            s.Annotations = keep;
            File.WriteAllBytes(path, bytes);
            s.Redactions = null;
            if (s.FullScreenshot != null)
            {
                try { File.Delete(Path.Combine(dir, "screenshots", "full", s.FullScreenshot)); } catch { }
                s.FullScreenshot = null;
            }
            n++;
        }
        return n;
    }
}
