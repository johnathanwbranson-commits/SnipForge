using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class MainWindow {
    RecordingBar recordingBar;

    void ShowRecordingBar(Rectangle captureBounds) {
        var workingArea = Screen.FromRectangle(captureBounds).WorkingArea;
        recordingBar = new RecordingBar(StopRecording, workingArea) { Icon = appIcon };
        recordingBar.Show();
    }

    void CloseRecordingBar() {
        if (recordingBar == null) return;
        recordingBar.Dispose();
        recordingBar = null;
    }

    sealed class RecordingBar : Form {
        static readonly Color LiveRed = Color.FromArgb(255,103,107);
        readonly Stopwatch elapsed = new Stopwatch();

        readonly Label state;
        readonly Label clock;
        readonly Button stop;
        readonly Action requestStop;
        readonly Rectangle workingArea;

        [DllImport("user32.dll")]
        static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);

        public RecordingBar(Action requestStop,Rectangle workingArea) {
            this.requestStop = requestStop;
            this.workingArea = workingArea;
            Text = "SnipForge recording controls";
            AccessibleName = Text;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = PanelColor;
            ForeColor = Ink;
            Font = new Font("Segoe UI",10);
            ClientSize = new Size(336,60);
            Location = new Point(workingArea.Right-ClientSize.Width-18,workingArea.Top+18);

            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                Padding = new Padding(13,0,11,0), BackColor = PanelColor };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,85));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,81));
            state = new Label { Text = "Starting...", Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = LiveRed, AutoEllipsis = true };
            clock = new Label { Text = "00:00", Dock = DockStyle.Fill, AccessibleName = "Elapsed recording time",
                TextAlign = ContentAlignment.MiddleCenter };
            stop = ActionButton("Stop",requestStop,true);
            stop.AccessibleDescription = "Stop recording and save the file.";
            stop.AutoSize = false;
            stop.Width = 78;
            stop.Enabled = false;
            stop.Anchor = AnchorStyles.None;
            stop.Margin = Padding.Empty;
            row.Controls.Add(state,0,0);
            row.Controls.Add(clock,1,0);
            row.Controls.Add(stop,2,0);
            Controls.Add(row);


        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            // Windows 10 2004+ excludes the panel from compatible screen capture APIs.
            SetWindowDisplayAffinity(Handle,0x11);
        }

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            Location = new Point(workingArea.Right-Width-18,workingArea.Top+18);
        }

        public void StartTimer() {
            state.Text = "\u25CF  Recording";
            stop.Enabled = true;
            elapsed.Start();

        }

        public void UpdateClock() {
            var time = elapsed.Elapsed;
            clock.Text = time.TotalHours >= 1
                ? time.ToString(@"h\:mm\:ss")
                : time.ToString(@"mm\:ss");
        }

        public void ShowSaving() {
            elapsed.Stop();

            UpdateClock();
            state.Text = "Saving...";
            state.ForeColor = Muted;
            stop.Enabled = false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            if (e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                requestStop();
            }
            base.OnFormClosing(e);
        }

    }
}
