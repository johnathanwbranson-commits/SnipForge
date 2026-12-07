using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("SnipForge")]
[assembly: AssemblyDescription("SnipForge desktop screenshot capture")]
[assembly: AssemblyProduct("SnipForge")]
[assembly: AssemblyVersion("2.3.1.0")]

public class Preferences {
    public uint Modifiers = 6;
    public Keys Key = Keys.F9;
    public Keys RecordKey = Keys.F8; public bool AutoCopy = true;
    public bool CloseToTray = true;

    public static Preferences Load(string path) {
        try {
            using (var file = File.OpenRead(path))
                return (Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(file);
        } catch (IOException) { return new Preferences(); }
          catch (InvalidOperationException) { return new Preferences(); }
    }

    public void Save(string path) {
        string temporary = path + ".tmp";
        using (var file = File.Create(temporary))
            new XmlSerializer(typeof(Preferences)).Serialize(file, this);
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
    }
}

static class Program {
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    [STAThread]
    static int Main(string[] args) {
        if (args.Contains("--exit")) { using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SnipForge2.Exit")) signal.Set(); return 0; } if (args.Contains("--studio-test")) return MainWindow.StudioTest(); if (args.Contains("--self-test")) return SelfTest.Run(args.Contains("--desktop"));
        SetCurrentProcessExplicitAppUserModelID("SnipForge.Desktop.V2");
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SnipForge2.Activate"))
        using (var only = new Mutex(true, @"Local\SnipForge2.Instance", out first)) {
            if (!first) { activate.Set(); return 0; }
            using (var app = new MainWindow(activate)) {
                if (args.Contains("--startup") && app.HotkeyAvailable) {
                    var context = new ApplicationContext();
                    app.FormClosed += delegate { context.ExitThread(); };
                    Application.Run(context);
                } else {
                    Application.Run(app);
                }
            }
            only.ReleaseMutex();
        }
        return 0;
    }
}

sealed partial class MainWindow : Form {
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("dwmapi.dll")]
    static extern int DwmFlush();

    static Color Background { get { return SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(18,23,22); } }
    static Color PanelColor { get { return SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(26,33,31); } }
    static Color Ink { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(237,242,238); } }
    static Color Muted { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(173,187,180); } }
    static Color Accent { get { return SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(245,158,98); } }


    readonly string historyPath;
    readonly string settingsPath;
    readonly Icon appIcon;
    readonly NotifyIcon tray;
    readonly System.Windows.Forms.Timer activateTimer;
    readonly PictureBox preview = new PictureBox();
    readonly ListBox history = new HistoryStrip();
    readonly Label shortcut = new Label();
    readonly Label status = new Label();
    readonly Button copy;
    readonly Button save;
    readonly Action<DataObject> publishClipboard;
    Preferences settings;
    Bitmap current;
    CaptureSession session;
    int hotkeyId = 1;
    bool registered;
    bool exiting;
    bool capturing;

    public bool HotkeyAvailable { get { return registered; } }

    public MainWindow(EventWaitHandle activation, string dataDirectory = null, bool fixtureHotkeys = false, Action<DataObject> clipboardWriter = null) {
        publishClipboard = clipboardWriter ?? (data => Clipboard.SetDataObject(data,true,5,65));
        string root = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnipForge 2");
        exitSignal = dataDirectory == null
            ? new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\SnipForge2.Exit")
            : new EventWaitHandle(false,EventResetMode.AutoReset);
        historyPath = Path.Combine(root, "History");
        settingsPath = Path.Combine(root, "settings.xml");
        Directory.CreateDirectory(historyPath);
        settings = Preferences.Load(settingsPath);
        appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon = appIcon;
        Text = "SnipForge 2.3.1";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96,96);
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(1230, 800);
        MinimumSize = new Size(900, 660);
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Background;
        ForeColor = Ink;

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16,12,16,10), ColumnCount = 1, RowCount = 5 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,137));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(grid);
        BuildStudio(grid);
        AddTitleBar();
        ConfigureHints();

        shortcut.AutoSize = true;
        shortcut.ForeColor = Muted;
        shortcut.Padding = new Padding(8,8,0,0);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0,0,0,8) };
        copy = ActionButton("Copy image", delegate { CopyCurrent(); });
        save = ActionButton("Save image", delegate { SaveCurrent(); },true);
        actions.Controls.AddRange(new Control[] {copy,save,shortcut});
        grid.Controls.Add(actions,0,0);

        var canvas = new Panel { Dock = DockStyle.Fill, BackColor = Background, Padding = new Padding(1), Margin = new Padding(0,0,0,10) };
        preview.Dock = DockStyle.Fill;
        preview.SizeMode = PictureBoxSizeMode.Zoom;
        preview.AccessibleName = "Capture canvas";
        preview.Paint += DrawEmptyCanvas;
        canvas.Controls.Add(preview);
        BuildEditor(canvas); grid.Controls.Add(canvas, 0, 2);

        var sidebar = new Panel { Dock = DockStyle.Fill, BackColor = PanelColor, Padding = new Padding(10), Margin = new Padding(0) };

        history.Dock = DockStyle.Fill;
        history.IntegralHeight = false;
        history.BorderStyle = BorderStyle.None;
        history.BackColor = PanelColor;
        history.ForeColor = Ink;
        history.AccessibleName = "Capture history";
        history.SelectedIndexChanged += delegate {
            var item = history.SelectedItem as HistoryItem;
            if (deleteHistory != null) deleteHistory.Enabled = item != null;
            if (loadingHistory || item == null) return;
            try {
                using (var image = Image.FromFile(item.Path)) SetCurrent(new Bitmap(image)); activeHistory = item.Path;
                SetStatus("Opened capture from history.");
            } catch (Exception ex) { SetStatus("Could not open capture. " + ex.Message); }
        };
        sidebar.Controls.Add(history);
        BuildHistory(sidebar);
        grid.Controls.Add(sidebar, 0, 3);

        status.AutoSize = true;
        status.ForeColor = Muted;
        status.Margin = new Padding(0,10,0,0);
        grid.Controls.Add(status, 0, 4);
        ApplyHints(this);

        var menu = new ContextMenuStrip();
        menu.Items.Add("New snip", null, delegate { BeginCapture(); });
        menu.Items.Add("Start / stop recording", null, delegate { ToggleRecording(); }); menu.Items.Add("Quick capture toolbar", null, delegate { ShowToolbar(); }); menu.Items.Add("Open SnipForge", null, delegate { ShowWindow(); });
        menu.Items.Add("Settings", null, delegate { ShowWindow(); EditSettings(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit SnipForge", null, delegate { exiting = true; Close(); });
        tray = new NotifyIcon { Icon = appIcon, Text = "SnipForge", ContextMenuStrip = menu, Visible = dataDirectory == null };
        tray.DoubleClick += delegate { ShowWindow(); };
        activateTimer = new System.Windows.Forms.Timer { Interval = 250 };
        activateTimer.Tick += delegate { if (exitSignal.WaitOne(0)) { exiting = true; Close(); } else if (activation.WaitOne(0)) ShowWindow(); };
        activateTimer.Start();
        if (dataDirectory == null || fixtureHotkeys) { RegisterShortcut(settings); RegisterRecordShortcut(settings); }
        RefreshShortcut();
        SetCurrent(null); LoadAppearance();
        ReloadHistory();
    }

    internal static Button ActionButton(string label, Action action, bool primary = false) {
        var button = new ForgeButton(primary) {
            Text = label, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.Flat, MinimumSize = new Size(0,32),
            Padding = new Padding(9,2,9,2), Margin = new Padding(0,0,6,3),
            BackColor = primary ? Accent : PanelColor, ForeColor = primary ? Background : Ink,
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.Click += delegate { action(); };
        return button;
    }

    bool RegisterShortcut(Preferences next) {
        if (registered && next.Modifiers == settings.Modifiers && next.Key == settings.Key) return true;
        int nextId = hotkeyId == 1 ? 2 : 1;
        if (!RegisterHotKey(Handle, nextId, next.Modifiers | 0x4000, (uint)next.Key)) return false;
        if (registered) UnregisterHotKey(Handle, hotkeyId);
        hotkeyId = nextId;
        registered = true;
        return true;
    }

    void RefreshShortcut() {
        shortcut.Text = registered ? "Region  " + ShortcutText(settings) : "Shortcut unavailable";
        SetStatus(registered ? "Ready to capture." : "Windows could not register the shortcut. Choose another in Settings.");
    }

    internal static string ShortcutText(Preferences value) {
        return ((value.Modifiers & 2) != 0 ? "Ctrl+" : "") +
               ((value.Modifiers & 4) != 0 ? "Shift+" : "") +
               ((value.Modifiers & 1) != 0 ? "Alt+" : "") + (value.Key >= Keys.D0 && value.Key <= Keys.D9 ? ((int)value.Key - (int)Keys.D0).ToString() : value.Key.ToString());
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x0312 && registered && m.WParam.ToInt32() == hotkeyId) { BeginCapture(); return; }
        if (m.Msg == 0x0312 && recordRegistered && m.WParam.ToInt32() == recordId) { ToggleRecording(); return; } base.WndProc(ref m); if (m.Msg == 0x84) HitTestResize(ref m);
    }

    void ShowWindow() {
        if (capturing) return;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    void SetStatus(string value) { status.Text = value; }

    void BeginCapture() {
        if (capturing || !Enabled) return; HideToolbar();
        capturing = true;
        bool wasVisible = Visible && WindowState != FormWindowState.Minimized;
        if (Visible) Hide();
        var delay = new System.Windows.Forms.Timer { Interval = 140 };
        delay.Tick += delegate {
            delay.Dispose();
            try {
                DwmFlush();
                session = new CaptureSession(FinishCapture, wasVisible);
                session.Open();
            } catch (Exception ex) {
                if (session != null) session.Dispose();
                session = null;
                capturing = false;
                ShowWindow();
                SetStatus("Capture failed. " + ex.Message);
            }
        };
        delay.Start();
    }

    void FinishCapture(Bitmap image, bool restore) {
        var finished = session;
        session = null;
        if (finished != null) finished.Dispose();
        capturing = false;
        if (image == null) {
            if (restore) ShowWindow();
            return;
        }
        SetCurrent(image);
        ShowWindow();
        string message = string.Format("{0} × {1} px", image.Width, image.Height);
        try {
            string name = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss.fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png";
            activeHistory = Path.Combine(historyPath, name); image.Save(activeHistory, ImageFormat.Png);
            ReloadHistory();
        } catch (Exception ex) { message += " · History save failed. " + ex.Message; }
        if (settings.AutoCopy) message += TryCopy() ? " · Copied to clipboard" : " · Clipboard busy. Use Copy image to retry.";
        SetStatus(message);
    }

    void SetCurrent(Bitmap image) {
        var old = current;
        if (editorSource != null) editorSource.Dispose();
        editorSource = image == null ? null : image.Clone(new Rectangle(Point.Empty,image.Size),PixelFormat.Format32bppArgb);
        current = image;
        UpdatePreviewImage();
        preview.AccessibleDescription = image == null ? "No capture open. Choose Region to start a capture." : null;
        preview.Invalidate();
        copy.Enabled = save.Enabled = image != null;
        if (old != null) old.Dispose(); ResetEditor();
    }

    sealed class HistoryItem {
        public string Path;
        public string Label;
        public override string ToString() { return Label; }
    }

    void ReloadHistory(bool restoreSelection = true) {
        history.BeginUpdate();
        loadingHistory = true;
        try {
            VisibleHistoryClear();
            var paths = HistoryFiles();
            clearHistory.Enabled = paths.Length != 0;
            foreach (var path in paths.OrderByDescending(p => p,StringComparer.Ordinal)) AddHistory(path);
            if (restoreSelection && activeHistory != null)
                foreach (HistoryItem item in history.Items)
                    if (item.Path == activeHistory) { history.SelectedItem = item; break; }
        } finally {
            loadingHistory = false;
            deleteHistory.Enabled = history.SelectedIndex >= 0;
            history.EndUpdate();
        }
    }

    bool TryCopy() {
        if (current == null) return false;
        try {
            using (var clipboardImage = new Bitmap(current)) using (var png = new MemoryStream()) {
                clipboardImage.Save(png, ImageFormat.Png);
                png.Position = 0;
                var data = new DataObject();
                data.SetData(DataFormats.Bitmap, true, clipboardImage);
                data.SetData("PNG", false, png);
                publishClipboard(data);
            }
            return true;
        } catch (ExternalException) { return false; }
    }

    void CopyCurrent() { SetStatus(TryCopy() ? "Copied to clipboard." : "Clipboard busy. Try again."); }

    void SaveCurrent() {
        if (current == null) return;
        using (var dialog = new SaveFileDialog {
            Title = "Save screenshot", FileName = "SnipForge-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
            Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg;*.jpeg)|*.jpg;*.jpeg",
            DefaultExt = "png", AddExtension = true, RestoreDirectory = true
        }) {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try {
                ImageFiles.Save(current, dialog.FileName, dialog.FilterIndex == 2);
                SetStatus("Saved " + Path.GetFileName(dialog.FileName));
            } catch (Exception ex) { SetStatus("Could not save image. " + ex.Message); }
        }
    }

    void EditSettings() {
        if (capturing) return;
        using (var dialog = new SettingsWindow(settings, WindowsIntegration.StartsAtLogin(), ApplySettings))
            dialog.ShowDialog(this);
    }

    string ApplySettings(Preferences next, bool startup) {
        var previous = settings;
        bool wasRegistered = registered;
        if (!RegisterShortcut(next)) return "That shortcut is unavailable. Choose another combination.";
        if (!RegisterRecordShortcut(next)) { if (wasRegistered) RestoreRegion(previous); else { UnregisterHotKey(Handle, hotkeyId); registered = false; } return "That recording shortcut is unavailable. Choose another key."; } settings = next;
        bool wasStartup = WindowsIntegration.StartsAtLogin();
        try {
            if (wasStartup != startup) WindowsIntegration.SetStartup(startup);
            settings.Save(settingsPath);
        } catch (Exception ex) {
            if (wasStartup != startup) {
                try { WindowsIntegration.SetStartup(wasStartup); }
                catch (Exception rollbackError) { SetStatus("Could not restore startup setting. " + rollbackError.Message); }
            }
            if (wasRegistered) RegisterShortcut(previous); else { UnregisterHotKey(Handle, hotkeyId); registered = false; } RegisterRecordShortcut(previous);

            settings = previous;
            RefreshShortcut();
            return "Could not save settings. " + ex.Message;
        }
        RefreshShortcut();
        return null;
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (encoding && e.CloseReason == CloseReason.UserClosing && exiting) { exiting = false; e.Cancel = true; StopRecording(); return; } if (e.CloseReason == CloseReason.UserClosing && !exiting && settings.CloseToTray) {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            if (registered && IsHandleCreated) UnregisterHotKey(Handle, hotkeyId); if (recordRegistered && IsHandleCreated) UnregisterHotKey(Handle, recordId);
            DisposeStudio(); if (activateTimer != null) activateTimer.Dispose();
            if (session != null) session.Dispose();
            if (tray != null) { tray.Visible = false; tray.ContextMenuStrip.Dispose(); tray.Dispose(); }
            hints.Dispose(); if (preview.Image != null) { var display = preview.Image; preview.Image = null; display.Dispose(); } if (current != null) current.Dispose();
            if (appIcon != null) appIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}

static class ImageFiles {
    public static void Save(Image image, string path, bool jpeg) {
        string extension = Path.GetExtension(path);
        if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase)) jpeg = false;
        if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)) jpeg = true;
        if (!jpeg) { image.Save(path, ImageFormat.Png); return; }
        var codec = ImageCodecInfo.GetImageEncoders().First(encoder => encoder.FormatID == ImageFormat.Jpeg.Guid);
        using (var options = new EncoderParameters(1)) {
            options.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 94L);
            image.Save(path, codec, options);
        }
    }
}

static class WindowsIntegration {
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string StartupCommand { get { return "\"" + Application.ExecutablePath + "\" --startup"; } }

    public static bool StartsAtLogin() {
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            return key != null && string.Equals(key.GetValue("SnipForge2") as string, StartupCommand, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetStartup(bool enabled) {
        using (var key = Registry.CurrentUser.CreateSubKey(RunKey)) {
            if (enabled) key.SetValue("SnipForge2", StartupCommand);
            else key.DeleteValue("SnipForge2", false);
        }
    }

    public static void CreateStartShortcut() {
        string location = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        Directory.CreateDirectory(location);
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        object shortcut = null;
        try {
            shortcut = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                new object[] { Path.Combine(location, "SnipForge 2.3.1.lnk") });
            var type = shortcut.GetType();
            type.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { Application.ExecutablePath });
            type.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(Application.ExecutablePath) });
            type.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { Application.ExecutablePath + ",0" });
            type.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        } finally {
            if (shortcut != null) Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }
    }
}

sealed class SettingsWindow : Form {
    public SettingsWindow(Preferences old, bool startupEnabled, Func<Preferences, bool, string> apply) {
        Text = "SnipForge settings"; BackColor = Color.FromArgb(25,28,34); ForeColor = Color.White;
        Font = new Font("Segoe UI Variable Text", 10);
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var layout = new FlowLayoutPanel {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(16)
        };
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "Settings", Font = new Font("Segoe UI Variable Display",20,FontStyle.Bold), AutoSize = true, Margin = new Padding(3,0,3,14) });
        layout.Controls.Add(new Label { Text = "Global capture shortcut", AutoSize = true });
        var modifiers = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var ctrl = new CheckBox { Text = "Ctrl", AutoSize = true, Checked = (old.Modifiers & 2) != 0 };
        var shift = new CheckBox { Text = "Shift", AutoSize = true, Checked = (old.Modifiers & 4) != 0 };
        var alt = new CheckBox { Text = "Alt", AutoSize = true, Checked = (old.Modifiers & 1) != 0 };
        var keys = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(32,35,42), ForeColor = Color.White, Width = 110, AccessibleName = "Shortcut key" };
        for (Keys key = Keys.A; key <= Keys.Z; key++) keys.Items.Add(key);
        for (Keys key = Keys.D0; key <= Keys.D9; key++) keys.Items.Add(key);
        for (Keys key = Keys.F1; key <= Keys.F24; key++) if (key != Keys.F12) keys.Items.Add(key);
        keys.Format += delegate(object sender, ListControlConvertEventArgs e) {
            if (e.ListItem is Keys && (Keys)e.ListItem >= Keys.D0 && (Keys)e.ListItem <= Keys.D9)
                e.Value = ((int)(Keys)e.ListItem - (int)Keys.D0).ToString();
        };
        keys.FormattingEnabled = true;
        keys.SelectedItem = old.Key;
        if (keys.SelectedIndex < 0) keys.SelectedItem = Keys.F9;
        modifiers.Controls.AddRange(new Control[] { ctrl, shift, alt, keys });
        layout.Controls.Add(modifiers); var recordKeys = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(32,35,42), ForeColor = Color.White, Width = 110, AccessibleName = "Recording shortcut key" }; recordKeys.Items.Add(Keys.None); for (Keys key = Keys.F1; key <= Keys.F24; key++) if (key != Keys.F12) recordKeys.Items.Add(key); recordKeys.SelectedItem = old.RecordKey; if (recordKeys.SelectedIndex < 0) recordKeys.SelectedIndex = 0; layout.Controls.Add(new Label { Text = "Recording shortcut (same modifiers)", AutoSize = true }); layout.Controls.Add(recordKeys);

        var autoCopy = new CheckBox { Text = "Copy each new snip to the clipboard", AutoSize = true, Checked = old.AutoCopy };
        var closeToTray = new CheckBox { Text = "Keep running in the system tray when closed", AutoSize = true, Checked = old.CloseToTray };
        var startup = new CheckBox { Text = "Start SnipForge in the tray when I sign in", AutoSize = true, Checked = startupEnabled };
        var shortcut = MainWindow.ActionButton("Create Start menu shortcut",delegate {}); shortcut.Margin = new Padding(3,9,3,3);
        var feedback = new Label { AutoSize = true, MaximumSize = new Size(375, 0), ForeColor = Color.Salmon };
        shortcut.Click += delegate {
            try { WindowsIntegration.CreateStartShortcut(); feedback.ForeColor = Color.LightGreen; feedback.Text = "Start menu shortcut created."; }
            catch (Exception ex) { feedback.ForeColor = Color.Salmon; feedback.Text = "Could not create shortcut. " + ex.Message; }
        };
        layout.Controls.AddRange(new Control[] { autoCopy, closeToTray, startup, shortcut, feedback });

        var buttons = new FlowLayoutPanel { AutoSize = true };
        var save = MainWindow.ActionButton("Save settings",delegate {},true);
        var cancel = MainWindow.ActionButton("Cancel",delegate {}); cancel.DialogResult = DialogResult.Cancel;
        save.Click += delegate {
            uint flags = (ctrl.Checked ? 2u : 0u) | (shift.Checked ? 4u : 0u) | (alt.Checked ? 1u : 0u);
            if (flags == 0) {
                feedback.ForeColor = Color.Salmon;
                feedback.Text = "Select at least one modifier.";
                return;
            }
            var next = new Preferences { Modifiers = flags, Key = (Keys)keys.SelectedItem, RecordKey = (Keys)recordKeys.SelectedItem, AutoCopy = autoCopy.Checked, CloseToTray = closeToTray.Checked };
            string error = apply(next, startup.Checked);
            if (error == null) { DialogResult = DialogResult.OK; Close(); }
            else { feedback.ForeColor = Color.Salmon; feedback.Text = error; }
        };
        buttons.Controls.AddRange(new Control[] { save, cancel });
        layout.Controls.Add(buttons);
        AcceptButton = save;
        CancelButton = cancel;
    }
}

sealed class CaptureSession : IDisposable {
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)]
    static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);

    readonly Action<Bitmap, bool> complete;
    readonly bool restore;
    readonly Screen[] screens;
    readonly Rectangle desktop;
    readonly Bitmap screenshot;
    CaptureOverlay[] overlays = new CaptureOverlay[0];
    Point anchor;
    Rectangle selection;
    bool dragging;
    bool done;

    public CaptureSession(Action<Bitmap, bool> complete, bool restore) {
        this.complete = complete;
        this.restore = restore;
        screens = Screen.AllScreens;
        if (screens.Length == 0) throw new InvalidOperationException("No display is available.");
        desktop = screens.Select(screen => screen.Bounds).Aggregate(Rectangle.Union);
        screenshot = ReadDesktop(desktop, screens);
    }

    internal static Bitmap ReadDesktop(Rectangle desktop, Screen[] screens) {
        var bitmap = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppRgb);
        try {
            using (var graphics = Graphics.FromImage(bitmap)) {
                graphics.Clear(Color.Black);
                IntPtr source = GetDC(IntPtr.Zero);
                if (source == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                try {
                    IntPtr destination = graphics.GetHdc();
                    try {
                        const uint sourceCopyWithLayeredWindows = 0x40CC0020;
                        foreach (var screen in screens) {
                            var bounds = screen.Bounds;
                            if (!BitBlt(destination, bounds.Left - desktop.Left, bounds.Top - desktop.Top,
                                bounds.Width, bounds.Height, source, bounds.Left, bounds.Top, sourceCopyWithLayeredWindows))
                                throw new Win32Exception(Marshal.GetLastWin32Error());
                        }
                    } finally { graphics.ReleaseHdc(destination); }
                } finally { ReleaseDC(IntPtr.Zero, source); }
            }
            return bitmap;
        } catch { bitmap.Dispose(); throw; }
    }

    internal Rectangle SelectedBounds { get { return selection; } } public void Open() {
        var windows = new System.Collections.Generic.List<CaptureOverlay>();
        try {
            foreach (var screen in screens) windows.Add(new CaptureOverlay(this, screen.Bounds));
        } finally { overlays = windows.ToArray(); }
        var active = overlays.FirstOrDefault(window => window.DisplayBounds.Contains(Cursor.Position)) ?? overlays[0];
        foreach (var overlay in overlays.Where(window => window != active)) overlay.Show();
        active.Show();
        active.Activate();
    }

    internal void Start(Point point) { anchor = point; dragging = true; }
    internal void Move(Point point) {
        if (!dragging || done) return;
        selection = RegionBetween(anchor, point, desktop);
        foreach (var overlay in overlays) overlay.Invalidate();
    }

    internal static Rectangle RegionBetween(Point a, Point b, Rectangle outer) {
        return Rectangle.Intersect(Rectangle.FromLTRB(Math.Min(a.X,b.X), Math.Min(a.Y,b.Y),
            Math.Max(a.X,b.X), Math.Max(a.Y,b.Y)), outer);
    }

    internal void End(Point point) {
        if (!dragging || done) return;
        Move(point);
        dragging = false;
        if (selection.Width < 2 || selection.Height < 2) {
            selection = Rectangle.Empty;
            foreach (var overlay in overlays) overlay.Invalidate();
            return;
        }
        Bitmap image;
        try { image = screenshot.Clone(ToImage(selection), PixelFormat.Format32bppRgb); }
        catch (Exception ex) {
            Cancel();
            MessageBox.Show("Could not create the snip. " + ex.Message, "SnipForge", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        done = true;
        complete(image, restore);
    }

    internal void Cancel() { if (!done) { done = true; complete(null, restore); } }

    Rectangle ToImage(Rectangle screen) {
        screen.Offset(-desktop.Left, -desktop.Top);
        return screen;
    }

    internal void Paint(Graphics graphics, Rectangle display, bool hint) {
        var local = new Rectangle(Point.Empty, display.Size);
        graphics.DrawImage(screenshot, local, ToImage(display), GraphicsUnit.Pixel);
        using (var shade = new SolidBrush(Color.FromArgb(120, 6, 12, 24))) graphics.FillRectangle(shade, local);
        if (selection.Width > 0 && selection.Height > 0) {
            var fragment = Rectangle.Intersect(selection, display);
            if (fragment.Width > 0 && fragment.Height > 0) {
                var dest = fragment;
                dest.Offset(-display.Left, -display.Top);
                graphics.DrawImage(screenshot, dest, ToImage(fragment), GraphicsUnit.Pixel);
            }
            var edge = selection;
            edge.Offset(-display.Left, -display.Top);
            using (var outer = new Pen(Color.FromArgb(22, 30, 43), 4)) graphics.DrawRectangle(outer, edge);
            using (var line = new Pen(Color.FromArgb(248, 155, 89), 2)) graphics.DrawRectangle(line, edge);
            if (display.Contains(Cursor.Position)) {
                var cursor = Cursor.Position;
                DrawLabel(graphics, local, selection.Width + " × " + selection.Height + " px",
                    new Point(cursor.X - display.Left + 18, cursor.Y - display.Top + 18));
            }
        } else if (hint) {
            DrawLabel(graphics, local, "Drag to select an area   ·   Esc to cancel", new Point(-1, 25));
        }
    }

    static void DrawLabel(Graphics graphics, Rectangle area, string text, Point position) {
        using (var font = new Font("Bahnschrift SemiBold", 11)) {
            Size label = TextRenderer.MeasureText(graphics, text, font);
            int left = position.X < 0 ? (area.Width - label.Width - 22) / 2 : position.X;
            left = Math.Max(0, Math.Min(left, area.Width - label.Width - 22));
            int top = Math.Max(0, Math.Min(position.Y, area.Height - label.Height - 14));
            var box = new Rectangle(left, top, label.Width + 22, label.Height + 14);
            using (var fill = new SolidBrush(Color.FromArgb(232, 20, 26, 40))) graphics.FillRectangle(fill, box);
            TextRenderer.DrawText(graphics, text, font, box, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    public void Dispose() {
        done = true;
        foreach (var overlay in overlays) overlay.Dispose();
        screenshot.Dispose();
    }
}

sealed class CaptureOverlay : Form {
    readonly CaptureSession session;
    public Rectangle DisplayBounds { get; private set; }

    public CaptureOverlay(CaptureSession session, Rectangle display) {
        this.session = session;
        DisplayBounds = display;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        DoubleBuffered = true;
        Bounds = display;
    }

    protected override void OnShown(EventArgs e) {
        base.OnShown(e);
        Bounds = DisplayBounds;
    }
    protected override void OnPaint(PaintEventArgs e) { session.Paint(e.Graphics, DisplayBounds, DisplayBounds.Contains(Cursor.Position)); }
    protected override void OnMouseDown(MouseEventArgs e) {
        if (e.Button == MouseButtons.Right) { session.Cancel(); return; }
        if (e.Button != MouseButtons.Left) return;
        Capture = true;
        session.Start(Cursor.Position);
    }
    protected override void OnMouseMove(MouseEventArgs e) { session.Move(Cursor.Position); }
    protected override void OnMouseUp(MouseEventArgs e) {
        if (e.Button != MouseButtons.Left) return;
        session.End(Cursor.Position);
        if (!IsDisposed) Capture = false;
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if (keyData == Keys.Escape) { session.Cancel(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

static class SelfTest {
    public static int Run(bool desktop) {
        try {
            var bounds = new Rectangle(-1920, -300, 4480, 1740);
            var region = CaptureSession.RegionBetween(new Point(300, 440), new Point(-500, -50), bounds);
            Require(region == new Rectangle(-500, -50, 800, 490), "Selection math across display origins");
            Require(CaptureSession.RegionBetween(new Point(-2100, -350), new Point(100, 100), bounds) ==
                new Rectangle(-1920, -300, 2020, 400), "Selection clipping");
            string dir = Path.Combine(Path.GetTempPath(), "SnipForge-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try {
                var settings = new Preferences { Modifiers = 3, Key = Keys.K, AutoCopy = false, CloseToTray = false };
                string xml = Path.Combine(dir, "settings.xml");
                new Preferences().Save(xml);
                settings.Save(xml);
                var loaded = Preferences.Load(xml);
                Require(loaded.Modifiers == 3 && loaded.Key == Keys.K && !loaded.AutoCopy && !loaded.CloseToTray,
                    "Settings saved and reopened");
                using (var bitmap = new Bitmap(32, 24)) {
                    bitmap.SetPixel(10, 10, Color.Red);
                    foreach (var extension in new[] { ".png", ".jpg", ".jpeg" }) {
                        string file = Path.Combine(dir, "format" + extension);
                        ImageFiles.Save(bitmap, file, extension == ".png");
                        using (var image = Image.FromFile(file)) {
                            Require(image.Size == bitmap.Size, "Image dimensions");
                            Require(image.RawFormat.Guid == (extension == ".png" ? ImageFormat.Png.Guid : ImageFormat.Jpeg.Guid), "Image encoding");
                        }
                    }
                }
                using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath)) Require(icon != null, "Embedded icon");
                if (desktop) {
                    var displays = Screen.AllScreens;
                    var all = displays.Select(screen => screen.Bounds).Aggregate(Rectangle.Union);
                    using (var image = CaptureSession.ReadDesktop(all, displays)) Require(image.Size == all.Size, "Desktop capture size");
                    File.WriteAllText(Path.Combine(Environment.CurrentDirectory, "desktop-test.txt"),
                        "Captured " + displays.Length + " display(s) at " + all + ".");
                }
            } finally { Directory.Delete(dir, true); }
            return 0;
        } catch (Exception ex) {
            File.WriteAllText(Path.Combine(Environment.CurrentDirectory, "test-error.txt"), ex.ToString());
            return 1;
        }
    }

    static void Require(bool condition, string test) { if (!condition) throw new InvalidOperationException(test); }
}
