using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StepRecorder;

// The Step Recorder app (`steprec app`): a tray icon, a small always-on-top toolbar while a
// recording runs (stop, pause, mic, comment), and a library window of past recordings with
// actions to open the guide, make a storyboard or make a skill. It drives the same background
// recorder as the CLI (session "default"), so it also shows and controls recordings that an
// agent or the command line started.
public static class App
{
    [DllImport("kernel32.dll")] private static extern uint GetConsoleProcessList(uint[] list, uint count);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();

    public static int Run(RecorderOptions prefill)
    {
        // The UI needs a single-threaded apartment (WebView2 refuses to start otherwise); Main is MTA.
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            int code = 0;
            var ui = new Thread(() => code = Run(prefill)) { Name = "steprec-ui" };
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            ui.Join();
            return code;
        }
        // Started from a shortcut, the console window belongs to us alone: let it go.
        try { if (GetConsoleProcessList(new uint[4], 4) <= 1) FreeConsole(); } catch { }

        // One app per session, so a test copy with its own settings ("session") can run beside the usual one.
        string id = prefill.Session == "default" ? "" : "." + prefill.Session;
        using var mutex = new Mutex(true, $@"Local\StepRecorder.App{id}", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\StepRecorder.App{id}.Show");
        if (!first) { show.Set(); return 0; }   // already running: bring its library window up

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var ctx = new TrayContext(prefill, show);
        Application.Run(ctx);
        return 0;
    }

    internal static Icon Dot(Color c)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var ring = new SolidBrush(Color.FromArgb(235, 235, 235));
            g.FillEllipse(ring, 2, 2, 28, 28);
            using var b = new SolidBrush(c);
            g.FillEllipse(b, 7, 7, 18, 18);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    internal static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Step Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    // Opens the settings file in Notepad, creating the commented template first if needed.
    internal static void EditSettings()
    {
        try
        {
            var path = Settings.CreateIfMissing(Settings.ActivePath());
            Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Step Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    internal static string? Ask(IWin32Window? owner, string title, string prompt, string value = "")
    {
        using var f = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen,
            MinimizeBox = false, MaximizeBox = false, TopMost = true, AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(460, 130), Font = new Font("Segoe UI", 9.5f),
        };
        var label = new Label { Text = prompt, Left = 12, Top = 12, Width = 436, AutoSize = false, Height = 22 };
        var box = new TextBox { Left = 12, Top = 40, Width = 436, Text = value };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 282, Top = 86, Width = 80 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 368, Top = 86, Width = 80 };
        f.Controls.AddRange(new Control[] { label, box, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
    }
}

// The window that lists recordings: the Studio (WebView2) when the runtime is installed, else the
// classic WinForms library. TrayContext talks to either through this.
internal interface ILibraryView : IDisposable
{
    bool IsDisposed { get; }
    bool OpenGuideWhenDone { get; }
    FormWindowState WindowState { get; set; }
    void Show();
    void Hide();
    void Activate();
    void RefreshList();
    void SetBusy(bool busy, string text);
    void SetRecording(bool recording);
    void ShowSettings() => App.EditSettings();   // the Studio has a panel
}

internal sealed class TrayContext : ApplicationContext
{
    private readonly string Session;
    private readonly NotifyIcon _tray;
    private readonly Control _ui = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Icon _idle = App.Dot(Color.FromArgb(120, 128, 140));
    private readonly Icon _rec = App.Dot(Color.FromArgb(220, 38, 38));
    private readonly Icon _paused = App.Dot(Color.FromArgb(234, 160, 20));
    private readonly RegisteredWaitHandle _showWait;
    private ILibraryView? _library;
    private ToolbarForm? _toolbar;
    private JsonElement? _status;          // last status of the running session, null when idle
    private bool _polling, _stopping;
    private int _ignoredFor;               // recorder pid we already told to ignore this app
    private readonly ToolStripMenuItem _miStart, _miStop, _miPause, _miMic, _miComment;
    internal readonly RecorderOptions Prefill;

    public TrayContext(RecorderOptions prefill, EventWaitHandle show)
    {
        Prefill = prefill;
        Session = prefill.Session;
        _ui.CreateControl();
        var menu = new ContextMenuStrip();
        _miStart = new ToolStripMenuItem("Start recording…", null, (_, _) => ShowLibrary());
        _miStop = new ToolStripMenuItem("Stop recording", null, (_, _) => Stop());
        _miPause = new ToolStripMenuItem("Pause", null, (_, _) => TogglePause());
        _miMic = new ToolStripMenuItem("Narration (microphone)", null, (_, _) => ToggleMic());
        _miComment = new ToolStripMenuItem("Add comment…", null, (_, _) => Comment());
        menu.Items.AddRange(new ToolStripItem[]
        {
            _miStart, _miStop, _miPause, _miMic, _miComment, new ToolStripSeparator(),
            new ToolStripMenuItem("Open library", null, (_, _) => ShowLibrary()),
            new ToolStripMenuItem("Open recordings folder", null, (_, _) => { Directory.CreateDirectory(Library.DefaultFolder); App.Open(Library.DefaultFolder); }),
            new ToolStripMenuItem("Settings…", null, (_, _) => { ShowLibrary(); _library!.ShowSettings(); }),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => Quit()),
        });
        _tray = new NotifyIcon { Icon = _idle, Text = Session == "default" ? "Step Recorder" : $"Step Recorder ({Session})", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => ShowLibrary();
        _tray.BalloonTipClicked += (_, _) => { if (_tray.Tag is string p) App.Open(p); };
        _showWait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => _ui.BeginInvoke(ShowLibrary), null, -1, false);
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
        UpdateUi();
        ShowLibrary();
        Poll();
    }

    public bool Recording => _status != null;
    public bool Paused => _status?.GetProperty("state").GetString() == "paused";
    public bool MicOn => _status?.TryGetProperty("mic", out var m) == true && m.ValueKind == JsonValueKind.True;

    public void ShowLibrary()
    {
        if (_library == null || _library.IsDisposed)
            _library = Settings.Current.UseStudio && Studio.Available() ? new StudioForm(this) : new LibraryForm(this);
        _library.Show();
        if (_library.WindowState == FormWindowState.Minimized) _library.WindowState = FormWindowState.Normal;
        _library.Activate();
        _library.RefreshList();
    }

    // ---------------------------------------------------------------- session control

    public void Start(RecorderOptions opt)
    {
        opt.Session = Session;
        opt.IgnorePids.Add((uint)Environment.ProcessId);
        _library?.SetBusy(true, "Starting…");
        Task.Run(() => Program.StartSession(opt)).ContinueWith(t => _ui.BeginInvoke(() =>
        {
            _library?.SetBusy(false, "");
            var (ok, json) = t.IsFaulted ? (false, JsonSerializer.Serialize(new { error = t.Exception!.GetBaseException().Message })) : t.Result;
            if (!ok) { MessageBox.Show("Could not start recording:\n" + Error(json), "Step Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            _library?.Hide();
            _tray.ShowBalloonTip(2500, "Recording", "Do the task. Use the toolbar to pause, narrate, comment or stop.", ToolTipIcon.Info);
            Poll();
        }));
    }

    public void Stop()
    {
        if (!Recording || _stopping) return;
        _stopping = true;
        _toolbar?.SetSaving(MicOn ? "Saving and transcribing…" : "Saving…");
        Task.Run(() => Program.Send(Session, "stop", 3600)).ContinueWith(t => _ui.BeginInvoke(() =>
        {
            _stopping = false;
            string json = t.IsFaulted ? "{}" : t.Result;
            Poll();
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("ok", out var ok) && ok.GetBoolean() && root.TryGetProperty("output", out var outp))
                {
                    string output = outp.GetString()!;
                    string guide = Path.Combine(output, "Guide.html");
                    int steps = root.TryGetProperty("stepCount", out var sc) ? sc.GetInt32() : 0;
                    bool openGuide = _library?.OpenGuideWhenDone ?? true;
                    if (File.Exists(guide))
                    {
                        _tray.Tag = guide;
                        _tray.ShowBalloonTip(4000, "Guide ready", $"{steps} steps recorded. Click to open the guide.", ToolTipIcon.Info);
                        if (openGuide) App.Open(guide);
                    }
                    if (root.TryGetProperty("warnings", out var w) && w.ValueKind == JsonValueKind.Array && w.GetArrayLength() > 0)
                        MessageBox.Show(string.Join("\n", w.EnumerateArray().Select(x => x.GetString())), "Step Recorder", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else MessageBox.Show("Stopping failed:\n" + Error(json), "Step Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex) { MessageBox.Show("Stopping failed: " + ex.Message, "Step Recorder"); }
            ShowLibrary();
        }));
    }

    public void TogglePause() => Command(Paused ? "resume" : "pause");

    public void ToggleMic() => Command(MicOn ? "mic off" : "mic on");

    public void Comment()
    {
        if (!Recording) return;
        var text = App.Ask(null, "Add comment", "Comment (shown as a note in the guide):");
        if (!string.IsNullOrWhiteSpace(text)) Command("comment " + text.Replace('\n', ' '));
    }

    // Why / Decision / Watch out: knowledge about the step just done, asked for while it is fresh.
    public void Knowledge(string field)
    {
        if (!Recording) return;
        string? name = _status?.TryGetProperty("last", out var last) == true && last.ValueKind == JsonValueKind.Object
            && last.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        string about = name != null ? $" (last step: {name})" : "";
        var (title, prompt) = field switch
        {
            "why" => ("Why this step?", "Why do you do this? What would go wrong otherwise?" + about),
            "decision" => ("Decision point", "What do you consider when choosing here? When would you choose differently?" + about),
            _ => ("Watch out", "What mistake is easy to make at this step?" + about),
        };
        var text = App.Ask(null, title, prompt);
        if (!string.IsNullOrWhiteSpace(text)) Command($"{field} {text.ReplaceLineEndings(" ")}");
    }

    // Choices (drop-downs, options, check boxes, list items) are where experts carry the most
    // unwritten knowledge: the toolbar asks for the reason until one is given.
    private static readonly int[] ChoiceTypes = { 50003, 50013, 50002, 50007, 50029, 50024 };
    public bool LastStepNeedsWhy =>
        _status?.TryGetProperty("last", out var last) == true && last.ValueKind == JsonValueKind.Object
        && last.TryGetProperty("hasWhy", out var hw) && !hw.GetBoolean()
        && last.TryGetProperty("controlType", out var ct) && ct.ValueKind == JsonValueKind.Number && ChoiceTypes.Contains(ct.GetInt32());

    private void Command(string cmd)
    {
        if (!Recording) return;
        Task.Run(() => Program.Send(Session, cmd, 10)).ContinueWith(t => _ui.BeginInvoke(() =>
        {
            if (!t.IsFaulted && t.Result.Contains("\"ok\": false"))
                MessageBox.Show(Error(t.Result), "Step Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Poll();
        }));
    }

    private static string Error(string json)
    {
        try { using var d = JsonDocument.Parse(json); return d.RootElement.TryGetProperty("error", out var e) ? e.GetString() ?? json : json; }
        catch { return json; }
    }

    // ---------------------------------------------------------------- status polling

    private void Poll()
    {
        if (_polling) return;
        _polling = true;
        Task.Run(() => Program.TrySend(Session, "status", 0.3)).ContinueWith(t => _ui.BeginInvoke(() =>
        {
            _polling = false;
            JsonElement? st = null;
            if (!t.IsFaulted && t.Result is string s)
            {
                try { using var d = JsonDocument.Parse(s); if (d.RootElement.GetProperty("ok").GetBoolean()) st = d.RootElement.Clone(); }
                catch { }
            }
            bool was = Recording;
            _status = st;
            if (st is JsonElement j && j.TryGetProperty("pid", out var pidEl) && pidEl.GetInt32() != _ignoredFor)
            {
                // A recording started elsewhere (agent or CLI): make sure our own windows are not recorded.
                _ignoredFor = pidEl.GetInt32();
                Task.Run(() => Program.TrySend(Session, "ignore " + Environment.ProcessId, 2));
            }
            if (was && !Recording && !_stopping) _library?.RefreshList();
            UpdateUi();
        }));
    }

    private void UpdateUi()
    {
        _tray.Icon = !Recording ? _idle : Paused ? _paused : _rec;
        int steps = _status?.GetProperty("stepCount").GetInt32() ?? 0;
        _tray.Text = !Recording ? "Step Recorder" : $"Step Recorder: {(Paused ? "paused" : "recording")}, {steps} steps";
        _miStart.Visible = !Recording;
        _miStop.Visible = _miPause.Visible = _miMic.Visible = _miComment.Visible = Recording;
        _miPause.Text = Paused ? "Resume" : "Pause";
        _miMic.Checked = MicOn;

        if (Recording)
        {
            if (!Settings.Current.ShowToolbar) { _toolbar?.Hide(); }
            else
            {
                if (_toolbar == null || _toolbar.IsDisposed) _toolbar = new ToolbarForm(this);
                var started = _status!.Value.GetProperty("started").GetDateTime();
                string title = _status.Value.TryGetProperty("title", out var tt) && tt.ValueKind == JsonValueKind.String ? tt.GetString()! : "";
                _toolbar.UpdateState(Paused, MicOn, steps, DateTime.Now - started, title, _stopping, LastStepNeedsWhy);
                if (!_toolbar.Visible) _toolbar.Show();
            }
        }
        else if (_toolbar != null && !_toolbar.IsDisposed && _toolbar.Visible && !_stopping) _toolbar.Hide();
        _library?.SetRecording(Recording);
    }

    private void Quit()
    {
        if (Recording && MessageBox.Show("A recording is running. Stop it and save before exiting?", "Step Recorder",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
        {
            _toolbar?.SetSaving("Saving…");
            Program.Send(Session, "stop", 3600);
        }
        _tray.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _showWait.Unregister(null);
            _timer.Dispose();
            _tray.Dispose();
            _toolbar?.Dispose();
            _library?.Dispose();
        }
        base.Dispose(disposing);
    }
}

// Small always-on-top bar while recording, like psr's.
internal sealed class ToolbarForm : Form
{
    private readonly TrayContext _app;
    private readonly Label _state = new() { AutoSize = false, Width = 230, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
    private readonly Button _pause = new() { Width = 78 }, _mic = new() { Width = 92 }, _comment = new() { Text = "Comment", Width = 82 }, _stop = new() { Text = "Stop", Width = 64 };
    private readonly Button _why = new() { Text = "Why…", Width = 70 }, _decision = new() { Text = "Decision…", Width = 86 };
    private readonly ToolTip _tips = new();

    public ToolbarForm(TrayContext app)
    {
        _app = app;
        Text = "Step Recorder";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        TopMost = true; ShowInTaskbar = false; MaximizeBox = false; MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f);
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(6), WrapContents = false, AutoSize = true };
        foreach (var b in new[] { _pause, _mic, _comment, _why, _decision, _stop }) { b.Height = 30; b.FlatStyle = FlatStyle.System; }
        _state.Height = 30;
        flow.Controls.AddRange(new Control[] { _state, _pause, _mic, _comment, _why, _decision, _stop });
        _tips.SetToolTip(_why, "Explain why the last step is done (goes into the guide, training and skill)");
        _tips.SetToolTip(_decision, "Mark the last step as a decision point and say what to consider");
        _why.Click += (_, _) => _app.Knowledge("why");
        _decision.Click += (_, _) => _app.Knowledge("decision");
        Controls.Add(flow);
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _pause.Click += (_, _) => _app.TogglePause();
        _mic.Click += (_, _) => _app.ToggleMic();
        _comment.Click += (_, _) => _app.Comment();
        _stop.Click += (_, _) => _app.Stop();
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };
        StartPosition = FormStartPosition.Manual;
        Load += (_, _) =>
        {
            var wa = Screen.PrimaryScreen!.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + 8);
        };
    }

    public void UpdateState(bool paused, bool mic, int steps, TimeSpan elapsed, string title, bool saving, bool askWhy = false)
    {
        if (saving) return;
        _why.FlatStyle = askWhy ? FlatStyle.Flat : FlatStyle.System;
        _why.BackColor = askWhy ? Color.FromArgb(255, 214, 153) : SystemColors.Control;
        _why.Text = askWhy ? "Why this?" : "Why…";
        _state.ForeColor = paused ? Color.DarkGoldenrod : Color.Firebrick;
        _state.Text = $"{(paused ? "❚❚ Paused" : "● Recording")}  {(int)elapsed.TotalMinutes}:{elapsed.Seconds:00} · {steps} step{(steps == 1 ? "" : "s")}";
        Text = title.Length > 0 ? $"Step Recorder: {title}" : "Step Recorder";
        _pause.Text = paused ? "Resume" : "Pause";
        _mic.Text = mic ? "Mic: On" : "Mic: Off";
        foreach (var b in new[] { _pause, _mic, _comment, _why, _decision, _stop }) b.Enabled = true;
    }

    public void SetSaving(string text)
    {
        _state.ForeColor = Color.DimGray;
        _state.Text = text;
        foreach (var b in new[] { _pause, _mic, _comment, _why, _decision, _stop }) b.Enabled = false;
    }
}

// Library of past recordings, plus the "new recording" panel.
internal sealed class LibraryForm : Form, ILibraryView
{
    private readonly TrayContext _app;
    private readonly TextBox _title = new() { Width = 420, PlaceholderText = "What is this recording? e.g. How to submit an expense report" };
    private readonly CheckBox _narrate = new() { Text = "Narrate with microphone", AutoSize = true };
    private readonly CheckBox _typed = new() { Text = "Record typed text", AutoSize = true };
    private readonly CheckBox _openGuide = new() { Text = "Open the guide when done", AutoSize = true, Checked = true };
    private readonly ComboBox _capture = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly Button _record = new() { Text = "●  Record", Width = 110, Height = 34, BackColor = Color.FromArgb(220, 38, 38), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
    private readonly ListView _list = new() { View = View.Details, FullRowSelect = true, MultiSelect = false, Dock = DockStyle.Fill, HideSelection = false };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(0, 8, 0, 0) };
    private readonly Button _guide = new() { Text = "Open guide" }, _story = new() { Text = "Make storyboard" }, _skill = new() { Text = "Make skill…" },
        _folder = new() { Text = "Open folder" }, _rename = new() { Text = "Rename…" }, _delete = new() { Text = "Delete…" }, _refresh = new() { Text = "Refresh" },
        _settings = new() { Text = "Settings…" };

    public bool OpenGuideWhenDone => _openGuide.Checked;

    public LibraryForm(TrayContext app)
    {
        _app = app;
        Text = "Step Recorder";
        Icon = App.Dot(Color.FromArgb(220, 38, 38));
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(1040, 640);
        MinimumSize = new Size(820, 480);
        StartPosition = FormStartPosition.CenterScreen;

        // New recording
        var newBox = new GroupBox { Text = "New recording", Dock = DockStyle.Top, Height = 118, Padding = new Padding(10) };
        var row1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, WrapContents = false };
        row1.Controls.Add(new Label { Text = "Title", AutoSize = true, Padding = new Padding(0, 8, 6, 0) });
        row1.Controls.Add(_title);
        row1.Controls.Add(_record);
        var row2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false };
        _capture.Items.AddRange(new object[] { "Screenshots: app window", "Screenshots: whole screen", "Screenshots: both" });
        _capture.SelectedIndex = 0;
        row2.Controls.AddRange(new Control[] { _narrate, _typed, _capture, _openGuide });
        foreach (Control c in row2.Controls) c.Margin = new Padding(0, 4, 18, 0);
        newBox.Controls.Add(row2);
        newBox.Controls.Add(row1);
        _record.FlatAppearance.BorderSize = 0;
        _record.Click += (_, _) => StartRecording();

        // Library
        _list.Columns.Add("Title", 330); _list.Columns.Add("Recorded", 140); _list.Columns.Add("App", 120);
        _list.Columns.Add("Steps", 60, HorizontalAlignment.Right); _list.Columns.Add("Length", 70, HorizontalAlignment.Right);
        _list.Columns.Add("Narration", 80); _list.Columns.Add("Storyboard", 85); _list.Columns.Add("Skill", 55);
        _list.DoubleClick += (_, _) => OpenGuide();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        var listBox = new GroupBox { Text = "Recordings", Dock = DockStyle.Fill, Padding = new Padding(10) };
        listBox.Controls.Add(_list);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(8, 6, 8, 6) };
        foreach (var b in new[] { _guide, _story, _skill, _folder, _rename, _delete, _refresh, _settings }) { b.AutoSize = true; b.Height = 30; buttons.Controls.Add(b); }
        buttons.Controls.Add(_status);
        _guide.Click += (_, _) => OpenGuide();
        _story.Click += (_, _) => MakeStoryboard();
        _skill.Click += (_, _) => MakeSkill();
        _folder.Click += (_, _) => { if (Selected is { } e) App.Open(Directory.Exists(e.Path) ? e.Path : Path.GetDirectoryName(e.Path)!); };
        _rename.Click += (_, _) => Rename();
        _delete.Click += (_, _) => Delete();
        _refresh.Click += (_, _) => RefreshList();
        _settings.Click += (_, _) => App.EditSettings();
        Activated += (_, _) => ApplySettings();

        Controls.Add(listBox);
        Controls.Add(buttons);
        Controls.Add(newBox);
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };

        var p = app.Prefill;
        if (p.Title != null) _title.Text = p.Title;
        _narrate.Checked = p.Audio;
        _typed.Checked = p.RecordText;
        _capture.SelectedIndex = p.Capture switch { "screen" => 1, "both" => 2, _ => 0 };
        _openGuide.Checked = Settings.Current.OpenGuideWhenDone;
        _settingsStamp = Settings.Current;
    }

    // When the settings file changed since the form last looked (e.g. edited from Settings…),
    // take its defaults into the New recording panel.
    private Settings _settingsStamp;
    private void ApplySettings()
    {
        var s = Settings.Current;
        if (ReferenceEquals(s, _settingsStamp)) return;
        _settingsStamp = s;
        if (s.Error != null) { _status.Text = "Settings file has an error: " + s.Error; return; }
        _narrate.Checked = s.Narrate;
        _typed.Checked = s.RecordText;
        _capture.SelectedIndex = s.Capture switch { "screen" => 1, "both" => 2, _ => 0 };
        _openGuide.Checked = s.OpenGuideWhenDone;
        RefreshList();
    }

    private Library.Entry? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as Library.Entry : null;

    public void SetRecording(bool recording)
    {
        _record.Enabled = !recording;
        _record.Text = recording ? "Recording…" : "●  Record";
    }

    public void SetBusy(bool busy, string text)
    {
        UseWaitCursor = busy;
        _status.Text = text;
    }

    public void RefreshList()
    {
        string? keep = Selected?.Path;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var e in Library.List())
        {
            var it = new ListViewItem(new[]
            {
                e.Title, e.Started.ToString("yyyy-MM-dd HH:mm"), e.App ?? "", e.Steps.ToString(),
                $"{(int)e.Seconds / 60}:{(int)e.Seconds % 60:00}", e.Narration ? "yes" : "", e.HasStoryboard ? "yes" : "", e.HasSkill ? "yes" : "",
            }) { Tag = e, ToolTipText = e.Path };
            _list.Items.Add(it);
            if (e.Path == keep) it.Selected = true;
        }
        _list.EndUpdate();
        _status.Text = $"{_list.Items.Count} recording{(_list.Items.Count == 1 ? "" : "s")}";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool sel = Selected != null;
        foreach (var b in new[] { _guide, _story, _skill, _folder, _rename, _delete }) b.Enabled = sel;
    }

    private void StartRecording()
    {
        // Everything else (transcriber, image format, pre-click screenshots, …) comes from the settings file.
        var opt = Settings.Current.ToOptions();
        opt.Title = string.IsNullOrWhiteSpace(_title.Text) ? null : _title.Text.Trim();
        opt.Audio = _narrate.Checked;
        opt.RecordText = _typed.Checked;
        opt.Capture = _capture.SelectedIndex switch { 1 => "screen", 2 => "both", _ => "window" };
        opt.Output = !string.IsNullOrWhiteSpace(_app.Prefill.Output) ? _app.Prefill.Output : Library.NewFolder(opt.Title);
        _app.Prefill.Output = "";   // a prefilled folder is used once
        _app.Start(opt);
    }

    private void OpenGuide()
    {
        if (Selected is not { } e) return;
        if (e.Guide != null && File.Exists(e.Guide)) App.Open(e.Guide);
        else App.Open(e.Path);
    }

    private void Run(string busy, Func<string> work, Action<string> done)
    {
        SetBusy(true, busy);
        Task.Run(work).ContinueWith(t => BeginInvoke(() =>
        {
            SetBusy(false, "");
            if (t.IsFaulted) MessageBox.Show(this, t.Exception!.GetBaseException().Message, "Step Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else done(t.Result);
            RefreshList();
        }));
    }

    private void MakeStoryboard()
    {
        if (Selected is not { } e) return;
        Run("Making storyboard…", () =>
        {
            var (r, dir) = Program.LoadRecording(e.Path);
            return StoryboardWriter.Write(r, dir).html;
        }, App.Open);
    }

    private void MakeSkill()
    {
        if (Selected is not { } e) return;
        var name = App.Ask(this, "Make skill", "Skill name (lowercase, hyphens):", SkillWriter.Slug(e.Title));
        if (string.IsNullOrWhiteSpace(name)) return;
        bool install = MessageBox.Show(this, "Also install it into Claude Code (~/.claude/skills) so agents can use it now?\n\n" +
            "Choose No to only create the draft next to the recording for review.", "Make skill",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        Run("Making skill…", () =>
        {
            var (r, dir) = Program.LoadRecording(e.Path);
            var skillDir = SkillWriter.Write(r, dir, Path.Combine(dir, "skill"), name);
            return install ? Program.InstallSkill(skillDir) : skillDir;
        }, App.Open);
    }

    private void Rename()
    {
        if (Selected is not { } e) return;
        if (e.Path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(this, "Zip recordings can't be renamed here.", "Step Recorder"); return; }
        var title = App.Ask(this, "Rename", "Title:", e.Title);
        if (string.IsNullOrWhiteSpace(title)) return;
        Run("Saving…", () =>
        {
            var (r, dir) = Program.LoadRecording(e.Path);
            r.Title = title;
            RecordingStore.SaveAndRebuildGuide(r, dir);
            return dir;
        }, _ => { });
    }

    private void Delete()
    {
        if (Selected is not { } e) return;
        if (MessageBox.Show(this, $"Delete this recording and all its files?\n\n{e.Title}\n{e.Path}", "Delete recording",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try
        {
            if (Directory.Exists(e.Path)) Directory.Delete(e.Path, true);
            else if (File.Exists(e.Path)) File.Delete(e.Path);
            Library.Forget(e.Path);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Step Recorder"); }
        RefreshList();
    }
}
