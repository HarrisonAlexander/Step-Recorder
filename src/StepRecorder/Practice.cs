using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace StepRecorder;

// `steprec practice <recording> [--assess]`: guided practice in the real application. A
// click-through overlay outlines the control for the next step wherever it is now on screen, and a
// coach panel shows the instruction and why it matters. A recorder runs underneath; when the
// learner does the expected step the coach moves on, when they do something else it says so. With
// --assess the attempt is saved as a recording and scored against the reference (Assessment.html).
public static class Practice
{
    public sealed record Outcome(bool Finished, int Done, int Total, string? Attempt, string? Assessment, int? Score);

    public static Outcome Run(string recording, bool assess)
    {
        var (r, dir) = RecordingStore.Load(recording);
        var steps = Matcher.Actions(r);
        if (steps.Count == 0) throw new InvalidOperationException("the recording has no steps to practise");
        string title = r.Title ?? $"the task in {Instructions.AppName(steps[0])}";

        var opt = Settings.Current.ToOptions();
        opt.Session = "practice";
        opt.Title = "Practice: " + title;
        opt.Audio = false;
        opt.Screenshots = assess;
        opt.RecordText = r.Steps.Any(s => (s.KeyTokens ?? new()).Any(t => t.StartsWith('"')));
        opt.Output = assess ? Library.NewFolder("practice " + title) : Path.Combine(Path.GetTempPath(), "StepRecorder", "practice-" + Guid.NewGuid().ToString("N"));
        opt.Output = Path.GetFullPath(opt.Output);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var coach = new CoachForm(r, dir, steps, title, assess);
        var recorder = new Recorder(opt);
        recorder.StepCommitted += s => { try { coach.BeginInvoke(() => coach.OnStep(s)); } catch { } };
        // Record only once the coach has a window, so the first step can reach it.
        Exception? startError = null;
        coach.Shown += (_, _) =>
        {
            try { recorder.Start(); }
            catch (Exception ex) { startError = ex; coach.Close(); }
        };
        coach.Recorder = recorder;
        Application.Run(coach);
        if (startError != null) throw new InvalidOperationException("could not start recording: " + startError.Message);

        var result = recorder.Stop();
        string? html = null; int? score = null;
        if (assess)
        {
            Library.Register(opt.Output);
            var (att, attDir) = RecordingStore.Load(opt.Output);
            var res = Assessment.Compare(r, dir, att, attDir);
            html = Assessment.Write(res, att, attDir).html;
            score = res.Score;
            App.Open(html);
        }
        else try { Directory.Delete(opt.Output, true); } catch { }
        return new Outcome(coach.Index >= steps.Count, Math.Min(coach.Index, steps.Count), steps.Count, assess ? opt.Output : null, html, score);
    }
}

// The outline around the next control: a full-desktop, click-through, transparent layer.
internal sealed class HighlightForm : Form
{
    private Rectangle? _target;
    private bool _approx;
    private float _phase;
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 40 };
    private readonly Rectangle _desk = SystemInformation.VirtualScreen;

    public HighlightForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = _desk;
        BackColor = Color.Magenta;
        TransparencyKey = Color.Magenta;
        DoubleBuffered = true;
        _anim.Tick += (_, _) => { _phase = (_phase + 0.08f) % (2 * MathF.PI); if (_target != null) Invalidate(); };
        _anim.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8000000;   // layered, transparent (click-through), tool window, no activate
            return cp;
        }
    }

    public void SetTarget(Rectangle? screen, bool approx)
    {
        if (_target == screen && _approx == approx) return;
        _target = screen; _approx = approx;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_target is not Rectangle t) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float grow = 6 + 4 * MathF.Sin(_phase);
        var r = new RectangleF(t.X - _desk.X - grow, t.Y - _desk.Y - grow, t.Width + 2 * grow, t.Height + 2 * grow);
        using var path = ImageRender.Rounded(r, 8);
        using var pen = new Pen(Color.FromArgb(255, 122, 0), 4f);
        if (_approx) pen.DashStyle = DashStyle.Dash;
        g.DrawPath(pen, path);
    }
}

internal sealed class CoachForm : Form
{
    private readonly RecordingResult _r;
    private readonly List<Step> _steps;
    private readonly bool _assess;
    private readonly HighlightForm _hl = new();
    private readonly Label _head = new(), _instr = new(), _why = new(), _feedback = new();
    private readonly Button _back = new(), _skip = new(), _stop = new();
    private readonly System.Windows.Forms.Timer _find = new() { Interval = 500 };
    private readonly Locator _locator = new();
    private volatile bool _finding;
    public int Index { get; private set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Recorder? Recorder { get; set; }

    private static readonly Color Bg = Color.FromArgb(24, 27, 34), Ink = Color.FromArgb(236, 239, 244), Muted = Color.FromArgb(152, 161, 178);

    public CoachForm(RecordingResult r, string dir, List<Step> steps, string title, bool assess)
    {
        _r = r; _steps = steps; _assess = assess;
        Text = "Practice: " + title;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = true;
        TopMost = true;
        BackColor = Bg;
        ForeColor = Ink;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10f);
        ClientSize = new Size(420, 236);
        StartPosition = FormStartPosition.Manual;
        var wa = Screen.PrimaryScreen!.WorkingArea;
        Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);
        Padding = new Padding(18, 14, 18, 14);

        _head.SetBounds(18, 12, 384, 20); _head.ForeColor = Muted; _head.Font = new Font("Segoe UI Semibold", 9f);
        _instr.SetBounds(18, 36, 384, 70); _instr.Font = new Font("Segoe UI Semibold", 12.5f);
        _why.SetBounds(18, 108, 384, 40); _why.ForeColor = Muted; _why.Font = new Font("Segoe UI", 9.5f);
        _feedback.SetBounds(18, 150, 384, 36); _feedback.Font = new Font("Segoe UI", 9.5f);
        int x = 18;
        foreach (var (b, t) in new[] { (_back, "Back"), (_skip, "Skip"), (_stop, assess ? "Finish and score" : "Stop") })
        {
            b.Text = t; b.FlatStyle = FlatStyle.Flat; b.ForeColor = Ink; b.BackColor = Color.FromArgb(40, 45, 56);
            b.FlatAppearance.BorderColor = Color.FromArgb(60, 66, 80); b.Height = 32; b.Width = b == _stop ? 140 : 80;
            b.Location = new Point(x, 192); x += b.Width + 8;
            Controls.Add(b);
        }
        _stop.BackColor = Color.FromArgb(37, 99, 235); _stop.FlatAppearance.BorderColor = Color.FromArgb(37, 99, 235);
        Controls.AddRange(new Control[] { _head, _instr, _why, _feedback });
        _back.Click += (_, _) => { if (Index > 0) { Index--; Show(""); } };
        _skip.Click += (_, _) => Advance("Skipped.", Color.FromArgb(243, 166, 74));
        _stop.Click += (_, _) => Close();
        // The panel can be dragged by its background.
        MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { NativeDrag(); } };
        _find.Tick += (_, _) => FindTarget();
        Load += (_, _) => { _hl.Show(); Show(""); _find.Start(); };
        FormClosed += (_, _) => { _find.Stop(); _hl.Close(); };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, int w, int l);
    private void NativeDrag() { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(60, 66, 80));
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        using var bar = new SolidBrush(Color.FromArgb(37, 99, 235));
        int w = (int)(Width * Math.Min(1.0, (double)Index / _steps.Count));
        e.Graphics.FillRectangle(bar, 0, Height - 4, w, 4);
    }

    private static string Plain(string s) => Regex.Replace(Regex.Replace(s, @"\[\[(.+?)\]\]", "$1"), @"\*\*|`", "\"").Replace("\"\"", "\"");

    private void Show(string feedback, Color? color = null)
    {
        Invalidate();
        if (Index >= _steps.Count)
        {
            _head.Text = "PRACTICE COMPLETE";
            _instr.Text = $"Well done: you completed all {_steps.Count} steps.";
            _why.Text = _assess ? "Press Finish and score to see your assessment." : "Press Stop to close the coach.";
            _feedback.Text = feedback; _feedback.ForeColor = color ?? Color.FromArgb(76, 194, 122);
            _hl.SetTarget(null, false);
            _skip.Enabled = false;
            return;
        }
        var s = _steps[Index];
        _head.Text = $"STEP {Index + 1} OF {_steps.Count}{(s.Variant != null ? " · ONLY WHEN " + s.Variant.ToUpperInvariant() : "")}";
        _instr.Text = Plain(Instructions.WithPlaceholders(Instructions.Text(s), _r.Parameters));
        _why.Text = s.Why != null ? "Why: " + Plain(s.Why) : s.Expected != null ? "Then: " + Plain(s.Expected) : "";
        _feedback.Text = feedback;
        _feedback.ForeColor = color ?? Muted;
        _skip.Enabled = true;
        _hl.SetTarget(null, false);
        FindTarget();
    }

    private void Advance(string feedback, Color color)
    {
        Index++;
        Show(feedback, color);
    }

    // Called on the UI thread for every step the recorder captures.
    public void OnStep(Step done)
    {
        if (Index >= _steps.Count) return;
        if (Matcher.Similarity(_steps[Index], done) >= Matcher.Threshold) { Advance("✓ Correct.", Color.FromArgb(76, 194, 122)); return; }
        for (int k = Index + 1; k < Math.Min(_steps.Count, Index + 4); k++)
            if (Matcher.Similarity(_steps[k], done) >= Matcher.Threshold)
            {
                int skipped = k - Index;
                Index = k;
                Advance($"✓ Done, but you skipped {skipped} step{(skipped == 1 ? "" : "s")} before it.", Color.FromArgb(243, 166, 74));
                return;
            }
        // A click into a field before typing in it is part of typing, not a mistake.
        if (_steps[Index].Action == "Keyboard Input" && done.Action == "Mouse Left Click" && done.Element?.Name == _steps[Index].Element?.Name) return;
        _feedback.Text = "That was: " + Plain(done.GeneratedInstruction ?? Instructions.For(done)) + " Try the step above.";
        _feedback.ForeColor = Color.FromArgb(255, 122, 102);
    }

    // Looks up where the current step's control is right now (off the UI thread).
    private void FindTarget()
    {
        if (_finding || Index >= _steps.Count) return;
        _finding = true;
        var s = _steps[Index];
        int at = Index;
        var t = new Thread(() =>
        {
            Rectangle? rect = null; bool approx = false;
            try
            {
                var f = s.Element != null ? _locator.Find(s, 800) : null;
                if (f != null) rect = f.Bounds;
                else if (Locator.Expected(s, Locator.MainWindow(s)) is Rectangle guess) { rect = guess; approx = true; }
            }
            catch { }
            try { BeginInvoke(() => { _finding = false; if (at == Index) _hl.SetTarget(rect, approx); }); } catch { _finding = false; }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
    }
}
