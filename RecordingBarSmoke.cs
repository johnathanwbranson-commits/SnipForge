using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class RecordingBarSmoke {
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);

    [STAThread] static int Main() {
        var data = Path.Combine(Path.GetTempPath(),"SnipForge-recorder-"+Guid.NewGuid().ToString("N"));
        try {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Directory.CreateDirectory(data); new Preferences { Key = Keys.F10, RecordKey = Keys.F11, Modifiers = 7 }.Save(Path.Combine(data,"settings.xml"));
            using (var activation = new EventWaitHandle(false,EventResetMode.AutoReset))
            using (var fixture = new Form { FormBorderStyle = FormBorderStyle.None, TopMost = true,
                StartPosition = FormStartPosition.Manual, Location = new Point(70,160), ClientSize = new Size(320,240),
                BackColor = Color.DarkSlateBlue, ShowInTaskbar = false })
            using (var app = new MainWindow(activation,data,true)) {
                fixture.Controls.Add(new Label { Text = "SnipForge recording test", Dock = DockStyle.Fill,
                    ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter });
                fixture.Show();
                PumpUntil(() => fixture.Visible,2000);
                var bounds = new Rectangle(fixture.PointToScreen(Point.Empty),fixture.ClientSize);
                foreach (string extension in new[] {".mp4",".gif"}) {
                    var path = Path.Combine(data,"test"+extension);
                    string input = Environment.GetEnvironmentVariable("SNIPFORGE_TEST_DESKTOP") == "1"
                        ? string.Format("-f gdigrab -framerate 15 -offset_x {0} -offset_y {1} -video_size 320x240 -i desktop ",bounds.X,bounds.Y)
                        : "-re -f lavfi -i testsrc2=size=320x240:rate=15 ";
                    typeof(MainWindow).GetMethod("StartRecordingProcess",Private).Invoke(app,new object[] {path,bounds,input});
                    Require(PumpUntil(() => Field<Form>(app,"recordingBar") != null,5000),"Recording bar opened for "+extension);
                    Form bar = Field<Form>(app,"recordingBar");
                    Require(PumpUntil(() => bar.Visible,3000) && bar.TopMost && !bar.ShowInTaskbar,"Recording bar flags: visible=" + bar.Visible + ", topmost=" + bar.TopMost + ", taskbar=" + bar.ShowInTaskbar);
                    var clock = Field<Label>(bar,"clock");
                    Require(PumpUntil(() => clock.Text != "00:00",9500),"Elapsed timer advanced for "+extension+"; indicator=" + Field<Label>(bar,"state").Text + "; status=" + Field<Label>(app,"status").Text + "; region=" + bounds);
                    if (extension == ".mp4") { bar.Activate(); Field<Button>(bar,"stop").PerformClick(); }
                    else {
                        Require(Field<bool>(app,"recordRegistered"),"Recording hotkey is registered");
                        SendMessage(app.Handle,0x0312,new IntPtr(Field<int>(app,"recordId")),IntPtr.Zero);
                    }
                    Require(Field<Label>(bar,"state").Text == "Saving..." && !Field<Button>(bar,"stop").Enabled,"Saving state visible for "+extension+": "+Field<Label>(bar,"state").Text+" / "+Field<Label>(app,"status").Text);
                    Require(PumpUntil(() => !Field<bool>(app,"encoding"),15000),"Recording finished saving");
                    Require(Field<Form>(app,"recordingBar")==null && bar.IsDisposed,"Recording bar closed.");
                    Require(File.Exists(path) && new FileInfo(path).Length>0,"Recording saved.");
                    using (var probe = Process.Start(new ProcessStartInfo("ffprobe.exe",
                        "-v error -select_streams v:0 -show_entries stream=codec_name -of csv=p=0 \""+path+"\"") {
                        UseShellExecute=false, RedirectStandardOutput=true, CreateNoWindow=true })) {
                        string codec = probe.StandardOutput.ReadToEnd().Trim();
                        probe.WaitForExit();
                        Require(probe.ExitCode==0 && codec==(extension==".mp4" ? "h264" : "gif"),"Recording playable");
                    }
                    app.Hide();
                }
            }
            Console.WriteLine("Passed recording indicator, running timer, Stop button, hotkey stop, saving status, cleanup, and FFprobe validation of MP4 and GIF.");
            return 0;
        } catch (Exception ex) { Console.WriteLine(ex); return 1; }
        finally {
            try { if (Directory.Exists(data)) Directory.Delete(data,true); } catch(IOException) { }
        }
    }

    static T Field<T>(object target,string name) {
        return (T)target.GetType().GetField(name,Private).GetValue(target);
    }

    static bool PumpUntil(Func<bool> condition,int timeout) {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.ElapsedMilliseconds < timeout) {
            Application.DoEvents();
            if (condition()) return true;
            Thread.Sleep(15);
        }
        return false;
    }

    static void Require(bool condition,string message) { if (!condition) throw new InvalidOperationException(message); }
}
