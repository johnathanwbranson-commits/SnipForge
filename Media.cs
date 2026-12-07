using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed partial class MainWindow {
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr lParam);
    delegate bool WindowCallback(IntPtr window, IntPtr lParam);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowText(IntPtr window, StringBuilder title, int length);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out NativeRect bounds,int size);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags); [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow(); [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out NativeRect bounds);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point); [DllImport("user32.dll",SetLastError=true)] static extern bool PostMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left, Top, Right, Bottom; }
    sealed class WindowChoice {
        public IntPtr Handle;
        public string Title;
        public override string ToString() { return Title; }
    }
    Process recording;

    string recordingFile;
    bool encoding;
    bool ocrBusy;

    void ChooseDelay() {
        var value = Ask("Delayed capture","Seconds before selecting a region (1–30)","5");
        if (value == null) return;
        int seconds;
        if (!int.TryParse(value,out seconds) || seconds < 1 || seconds > 30)
            throw new ArgumentException("Enter a delay from 1 to 30 seconds.");
        CaptureOther("Region",seconds);
    }
    WindowChoice ChooseWindow() {
        var windows = new List<WindowChoice>();
        EnumWindows(delegate(IntPtr window, IntPtr unused) {
            if (window == Handle || window == (toolbar == null ? IntPtr.Zero : toolbar.Handle) ||
                !IsWindowVisible(window) || IsIconic(window)) return true;
            var title = new StringBuilder(512);
            if (GetWindowText(window,title,title.Capacity) > 0)
                windows.Add(new WindowChoice { Handle = window, Title = title.ToString() });
            return true;
        },IntPtr.Zero);
        if (windows.Count == 0) throw new InvalidOperationException("Open the window you want to capture first.");
        using (var dialog = new Form { Text = "Choose a window", BackColor = PanelColor, ForeColor = Ink, Font = Font,
            StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(510,300), ShowInTaskbar = false }) {
            var choices = new ListBox { Dock = DockStyle.Fill, BackColor = Background, ForeColor = Ink, BorderStyle = BorderStyle.None };
            choices.Items.AddRange(windows.ToArray());
            choices.SelectedIndex = 0;
            var ok = ActionButton("Capture window",delegate { dialog.DialogResult = DialogResult.OK; },true);
            ok.Dock = DockStyle.Bottom;
            choices.DoubleClick += delegate { if (choices.SelectedItem != null) dialog.DialogResult = DialogResult.OK; };
            dialog.Controls.Add(choices); dialog.Controls.Add(ok); dialog.AcceptButton = ok;
            return dialog.ShowDialog(this) == DialogResult.OK ? choices.SelectedItem as WindowChoice : null;
        }
    }
    async void CaptureOther(string mode,int delay) {
        if (capturing || !Enabled) return;
        bool restore = Visible && WindowState != FormWindowState.Minimized;
        try {
            var choice = mode == "Window" ? ChooseWindow() : null;
            if (mode == "Window" && choice == null) return;
            capturing = true; HideToolbar(); Hide();
            if (choice != null && !IsWindowVisible(choice.Handle))
                throw new InvalidOperationException("That window is no longer visible.");
            await Task.Delay(delay > 0 ? delay*1000 : 250);
            DwmFlush();
            if (mode == "Region" || mode == "Scroll") {
                session = new CaptureSession(mode == "Region" ? (Action<Bitmap,bool>)FinishCapture : BeginScroll,restore);
                session.Open(); return;
            }
            if (choice != null) {
                                var render = Task.Run(delegate { return RenderWindow(choice.Handle); });
                Bitmap rendered = null;
                if (await Task.WhenAny(render,Task.Delay(1250)) == render) rendered = await render;
                else {
                    var cleanup = render.ContinueWith(task => {
                        if (task.Status == TaskStatus.RanToCompletion && task.Result != null) task.Result.Dispose();
                        if (task.IsFaulted) GC.KeepAlive(task.Exception);
                    },TaskScheduler.Default);
                    GC.KeepAlive(cleanup);
                }
                if (rendered != null) { FinishCapture(rendered,restore); return; }
                if (GetForegroundWindow() != choice.Handle && !SetForegroundWindow(choice.Handle))
                    throw new InvalidOperationException("This window does not support direct capture. Use region capture while it is visible.");
                await Task.Delay(200);
                DwmFlush();
            }
            var screens = Screen.AllScreens;
            var bounds = screens.Select(s => s.Bounds).Aggregate(Rectangle.Union);
            using (var desktop = CaptureSession.ReadDesktop(bounds,screens)) {
                if (choice == null) { FinishCapture(new Bitmap(desktop),restore); return; }
                NativeRect frame;
                if (DwmGetWindowAttribute(choice.Handle,9,out frame,Marshal.SizeOf(typeof(NativeRect))) != 0 &&
                    !GetWindowRect(choice.Handle,out frame)) throw new InvalidOperationException("That window is no longer available.");
                var crop = Rectangle.Intersect(bounds,Rectangle.FromLTRB(frame.Left,frame.Top,frame.Right,frame.Bottom));
                if (crop.Width < 2 || crop.Height < 2) throw new InvalidOperationException("That window is outside the visible desktop.");
                crop.Offset(-bounds.Left,-bounds.Top);
                FinishCapture(desktop.Clone(crop,PixelFormat.Format32bppRgb),restore);
            }
        } catch (Exception ex) {
            FinishCapture(null,true); SetStatus(ex.Message);
        }
    }
    static Bitmap RenderWindow(IntPtr handle) {
        NativeRect full;
        if (!IsWindowVisible(handle) || !GetWindowRect(handle,out full)) return null;
        int width = full.Right-full.Left, height = full.Bottom-full.Top;
        if (width < 2 || height < 2 || (long)width*height > 64000000) return null;
        using (var image = new Bitmap(width,height,PixelFormat.Format32bppRgb)) {
            using (var g = Graphics.FromImage(image)) {
                IntPtr hdc = g.GetHdc();
                try { if (!PrintWindow(handle,hdc,2)) return null; }
                finally { g.ReleaseHdc(hdc); }
            }
            NativeRect frame;
            if (DwmGetWindowAttribute(handle,9,out frame,Marshal.SizeOf(typeof(NativeRect))) != 0) return new Bitmap(image);
            var crop = Rectangle.Intersect(new Rectangle(0,0,width,height),
                Rectangle.FromLTRB(frame.Left-full.Left,frame.Top-full.Top,frame.Right-full.Left,frame.Bottom-full.Top));
            return crop.Width > 1 && crop.Height > 1 ? image.Clone(crop,PixelFormat.Format32bppRgb) : new Bitmap(image);
        }
    }
    async void BeginScroll(Bitmap first,bool restore) {
        var selection = session.SelectedBounds;
        session.Dispose(); session = null;
        if (first == null) { FinishCapture(null,restore); return; }
        var frames = new List<Bitmap> { first };
        var offsets = new List<int> { first.Height };

        try {
            if (selection.Width < 80 || selection.Height < 100)
                throw new InvalidOperationException("Select at least an 80 × 100 px area inside the scrollable content.");
                        await Task.Delay(150);
            DwmFlush();
            var center = new Point(selection.Left+selection.Width/2,selection.Top+selection.Height/2);
            IntPtr target = WindowFromPoint(center);
            if (target == IntPtr.Zero) throw new InvalidOperationException("No window was found inside the scrolling selection.");
            var position = new IntPtr((center.X & 0xffff) | (center.Y << 16));
            var delta = new IntPtr(-120 << 16);
            int height = first.Height;
            bool truncated = false;
            for (int i = 0; i < 45; i++) {
                if (GetAsyncKeyState(27) < 0) { FinishCapture(null,restore); return; } if (!PostMessage(target,0x020A,delta,position)) throw new InvalidOperationException("Windows blocked scrolling for the selected window.");
                await Task.Delay(340);
                var next = new Bitmap(selection.Width,selection.Height,PixelFormat.Format32bppRgb);
                try {
                    using (var graphics = Graphics.FromImage(next)) graphics.CopyFromScreen(selection.Location,Point.Empty,selection.Size);
                    int shift = FindShift(frames.Last(),next);
                    if (shift == 0) break;
                    if (shift < 0) { truncated = true; break; }
                    if ((long)(height+shift)*selection.Width > 18000000 || height+shift > 16000) { truncated = true; break; }
                    frames.Add(next); offsets.Add(shift); height += shift; next = null;
                    if (i == 44) truncated = true;
                } finally { if (next != null) next.Dispose(); }
            }
            var combined = new Bitmap(selection.Width,height,PixelFormat.Format32bppRgb);
            using (var graphics = Graphics.FromImage(combined)) {
                int y = 0;
                for (int i = 0; i < frames.Count; i++) {
                    int rows = offsets[i];
                    graphics.DrawImage(frames[i],new Rectangle(0,y,selection.Width,rows),
                        new Rectangle(0,selection.Height-rows,selection.Width,rows),GraphicsUnit.Pixel);
                    y += rows;
                }
            }
            FinishCapture(combined,restore);
            if (truncated) SetStatus("Scrolling capture stopped when the overlap could not be matched or the image limit was reached.");
            else if (frames.Count == 1) SetStatus("No scroll movement detected. Select the moving content inside the window.");
        } catch (Exception ex) { FinishCapture(null,true); SetStatus(ex.Message); }
        finally { foreach (var frame in frames) frame.Dispose(); }
    }
    static int FindShift(Bitmap previous,Bitmap next) {
        int w = previous.Width,h = previous.Height;
        int columns = 20;
        var a = new int[h,columns]; var b = new int[h,columns];
        for (int y=0; y<h; y++)
            for (int x=0; x<columns; x++) {
                int px = (x+1)*w/(columns+1);
                a[y,x] = previous.GetPixel(px,y).ToArgb(); b[y,x] = next.GetPixel(px,y).ToArgb();
            }
        double best = 1;
        int shift = -1;
        for (int dy=0; dy<=h*3/4; dy++) {
            int mismatch = 0,total = 0;
            for (int y=0; y<h-dy; y+=3)
                for (int x=0; x<columns; x++) { if (a[y+dy,x] != b[y,x]) mismatch++; total++; }
            double score = (double)mismatch/total;
            if (score < best) { best = score; shift = dy; }
            if (score == 0) break;
        }
        return best <= 0.12 ? shift : -1;
    }
    static string Quote(string value) { return "\"" + value + "\""; }
    static string Ffmpeg() {
        var embedded = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ffmpeg.exe");
        return File.Exists(embedded) ? embedded : "ffmpeg.exe";
    }
    static Process StartHelper(string executable,string arguments,bool input) {
        var settings = new ProcessStartInfo(executable,arguments) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            RedirectStandardOutput = !input, StandardOutputEncoding = input ? null : Encoding.UTF8, RedirectStandardInput = input
        };
        return Process.Start(settings);
    }
    async void ExtractText() {
        if (current == null || ocrBusy) return;
        ocrBusy = true;
        string temp = Path.Combine(Path.GetTempPath(),"SnipForge-"+Guid.NewGuid().ToString("N")+".png");
        string path = undo.Count == 0 ? activeHistory : null;
        try {
            double scale = Math.Min(1.0, 4000.0/Math.Max(current.Width,current.Height)); using (var input = new Bitmap(current,Math.Max(1,(int)(current.Width*scale)),Math.Max(1,(int)(current.Height*scale)))) input.Save(temp,ImageFormat.Png);
            SetStatus("Extracting text…");
            string script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ReadText.ps1");
            string output;
            using (var process = StartHelper(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "+Quote(script)+" "+Quote(temp),false)) {
                var result = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                await Task.Run(delegate { process.WaitForExit(); });
                output = (await result).Trim().TrimStart('\uFEFF');
                if (process.ExitCode != 0) throw new InvalidOperationException((await errors).Trim());
            }
            if (string.IsNullOrWhiteSpace(output)) { SetStatus("No text was found."); return; }
            // The capture may have been deleted while the OCR process was running.
            if (path != null && File.Exists(path)) File.WriteAllText(path+".txt",output);
            using (var dialog = new Form { Text = "Extracted text", BackColor = PanelColor, ForeColor = Ink, Font = Font,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(600,365) }) {
                var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, Text = output, ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical, BackColor = Background, ForeColor = Ink };
                var button = ActionButton("Copy text",delegate { ActionSafe(delegate { Clipboard.SetText(output); SetStatus("Text copied."); }); },true);
                button.Dock = DockStyle.Bottom; dialog.Controls.Add(box); dialog.Controls.Add(button); dialog.ShowDialog(this);
            }
            ReloadHistory();
        } catch (Exception ex) { SetStatus("Text extraction failed. "+ex.Message); }
        finally { ocrBusy = false; if (File.Exists(temp)) File.Delete(temp); }
    }
    void ToggleRecording() {
        if (recording != null) { StopRecording(); return; }
        if (capturing || encoding) return;
        using (var dialog = new SaveFileDialog { Title = "Save screen recording", Filter = "MP4 video|*.mp4|Animated GIF|*.gif",
            FileName = "SnipForge-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"), RestoreDirectory = true }) {
            if (dialog.ShowDialog(this) == DialogResult.OK) StartRecording(dialog.FileName);
        }
    }
    void StartRecording(string destination) {
        var bounds = Screen.FromPoint(Cursor.Position).Bounds;
        bool gif = Path.GetExtension(destination).Equals(".gif",StringComparison.OrdinalIgnoreCase);
        string input = string.Format("-f gdigrab -framerate {0} -offset_x {1} -offset_y {2} -video_size {3}x{4} -i desktop ",
            gif ? 12 : 30,bounds.X,bounds.Y,bounds.Width,bounds.Height);
        StartRecordingProcess(destination,bounds,input);
    }
    async void StartRecordingProcess(string destination,Rectangle bounds,string input) {
        recordingFile = destination;
        string temporary = null;
        try {
            HideToolbar(); Hide(); encoding = true;
            ShowRecordingBar(bounds);
            await Task.Delay(300);
            bool gif = Path.GetExtension(recordingFile).Equals(".gif",StringComparison.OrdinalIgnoreCase);
            temporary = Path.Combine(Path.GetDirectoryName(recordingFile),".snipforge-"+Guid.NewGuid().ToString("N")+Path.GetExtension(recordingFile));
            string codec = gif
                ? "-filter_complex \"fps=12,scale='min(960,iw)':-1:flags=lanczos,split[a][b];[a]palettegen=stats_mode=single[p];[b][p]paletteuse=new=1\" -loop 0 "
                : "-vf \"pad=ceil(iw/2)*2:ceil(ih/2)*2\" -c:v libx264 -preset ultrafast -pix_fmt yuv420p -movflags +faststart ";
            var process = StartHelper(Ffmpeg(),"-hide_banner -loglevel error -y "+input+codec+Quote(temporary),true);
            recording = process; stopRequested = false;
            var errors = new StringBuilder();
            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                if (e.Data == null) return;
                lock (errors) if (errors.Length < 4096) errors.AppendLine(e.Data);
            };
            process.BeginErrorReadLine();
            tray.Text = "SnipForge - Recording";
            recordingBar.StartTimer();
            while (!process.HasExited) { recordingBar.UpdateClock(); await Task.Delay(100); }
            string error;
            lock (errors) error = errors.ToString();
            if (process.ExitCode != 0 || !File.Exists(temporary) || new FileInfo(temporary).Length == 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "FFmpeg exited with code "+process.ExitCode+"." : error.Trim());
            if (File.Exists(recordingFile)) File.Replace(temporary,recordingFile,null);
            else File.Move(temporary,recordingFile);
            ShowWindow(); SetStatus("Saved "+Path.GetFileName(recordingFile));
        } catch (Exception ex) { ShowWindow(); SetStatus("Recording failed. "+ex.Message); }
        finally {
            CloseRecordingBar();
            tray.Text = "SnipForge";
            if (recording != null) { recording.Dispose(); recording = null; }
            encoding = false; if (temporary != null && File.Exists(temporary)) { try { File.Delete(temporary); } catch (IOException) { } }
        }
    }
    bool stopRequested;
    void StopRecording() {
        var process = recording;
        if (process == null || stopRequested) return;
        stopRequested = true;
        tray.Text = "SnipForge - Saving recording";
        if (recordingBar != null) recordingBar.ShowSaving();
        Task.Run(delegate {
            try {
                if (process.HasExited) return;
                var input = process.StandardInput;
                input.WriteLine("q");
                input.Close();
            } catch (IOException) { }
              catch (InvalidOperationException) { }
        });
    }
    void DisposeMedia() { StopRecording(); CloseRecordingBar(); }

    internal static int StudioTest() {
        try {
            using (var source = new Bitmap(160,130)) {
                using (var g = Graphics.FromImage(source)) g.Clear(Color.White);
                using (var redacted = RenderEdit(source,"Redact",new Point(5,5),new Point(50,50),null,Color.Orange,"")) {
                    if (redacted.GetPixel(10,10).ToArgb() != Color.Black.ToArgb() ||
                        source.GetPixel(10,10).ToArgb() != Color.White.ToArgb()) throw new Exception("Redaction");
                }
                using (var crop = RenderEdit(source,"Crop",new Point(5,5),new Point(50,60),null,Color.Orange,""))
                    if (crop.Size != new Size(45,55)) throw new Exception("Crop");
                var points = new List<Point> { new Point(5,5),new Point(50,60) };
                foreach (string tool in new[] { "Arrow","Rectangle","Ellipse","Highlight","Blur","Pixelate","Freehand","Text" })
                    using (var image = RenderEdit(source,tool,points[0],points[1],points,Color.Orange,"SnipForge"))
                        if (image.Size != source.Size) throw new Exception(tool);
                for (int y=0; y<130; y++) for (int x=0; x<160; x++) source.SetPixel(x,y,Color.FromArgb(y, x, (x*y)%256));
                using (var scrolled = new Bitmap(160,130)) {
                    using (var g = Graphics.FromImage(scrolled)) g.DrawImage(source,new Rectangle(0,0,160,100),new Rectangle(0,30,160,100),GraphicsUnit.Pixel);
                    if (FindShift(source,scrolled) != 30) throw new Exception("Scroll stitching alignment");
                }
            }
            File.WriteAllText("studio-test.txt","Passed annotation paths, opaque redaction, crop and scrolling image alignment.");
            return 0;
        } catch (Exception ex) { File.WriteAllText("studio-test.txt",ex.ToString()); return 1; }
    }
}
