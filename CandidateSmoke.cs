using System;
using System.Collections;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class CandidateSmoke {
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string className,string title);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr dialog,int id);

    [STAThread] static int Main(string[] args) {
        if (args.Length == 2 && args[0] == "--verify-empty") {
            using (var activation = new EventWaitHandle(false,EventResetMode.AutoReset))
            using (var app = new MainWindow(activation,args[1])) {
                return Field<ListBox>(app,"history").Items.Count==0 && !Field<Button>(app,"clearHistory").Enabled ? 0 : 1;
            }
        }
        string data = Path.Combine(Path.GetTempPath(),"SnipForge-candidate-"+Guid.NewGuid().ToString("N"));
        try {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var activation = new EventWaitHandle(false,EventResetMode.AutoReset))
            using (var original = Fixture()) {
                string history = Path.Combine(data,"History");
                Directory.CreateDirectory(history);
                string[] captures = { "alpha.png", "beta.png", "gamma.png" };
                foreach (string name in captures) original.Save(Path.Combine(history,name),System.Drawing.Imaging.ImageFormat.Png);
                string first = Path.Combine(history,captures[0]);
                File.WriteAllText(first+".star","");
                File.WriteAllText(first+".txt","Synthetic OCR result");
                File.WriteAllText(Path.Combine(history,"gamma.png.txt"),"Hidden OCR result");
                string export = Path.Combine(data,"export.png");
                string imported = Path.Combine(data,"original.png");
                original.Save(imported,System.Drawing.Imaging.ImageFormat.Png);
                byte[] copiedPng = null;
                using (var app = new MainWindow(activation,data,false,clipboard => {
                    Require(clipboard.GetDataPresent(DataFormats.Bitmap),"Clipboard offers the bitmap format");
                    copiedPng = ((MemoryStream)clipboard.GetData("PNG")).ToArray();
                })) {
                    app.Show();
                    Application.DoEvents();
                    var strip = Field<ListBox>(app,"history");
                    var search = Field<TextBox>(app,"search");
                    var delete = Field<Button>(app,"deleteHistory");
                    var clear = Field<Button>(app,"clearHistory");
                    app.ClientSize = new Size(900,660);
                    Application.DoEvents();
                    Require(clear.Right <= clear.Parent.ClientSize.Width && delete.Visible,"History buttons fit at minimum size ("+clear.Bounds+" in "+clear.Parent.ClientSize+")");
                    strip.SelectedIndex = IndexOf(strip,first);
                    var preview = Field<PictureBox>(app,"preview");
                    var move = Tile(app,"Select/Move");
                    Point from = new Point(20,22), to = new Point(64,66), grab = new Point(37,41), target = new Point(179,101);
                    foreach (string tool in new[] {"Blur","Pixelate","Redact"}) {
                        Tile(app,tool).PerformClick();
                        Drag(app,preview,from,to);
                        using (var before = new Bitmap(Current(app))) {
                            Require(before.GetPixel(37,41).ToArgb() != original.GetPixel(37,41).ToArgb(),tool+" initially affects pixels");
                            move.PerformClick();
                            Drag(app,preview,grab,target);
                            Require(Field<int>(app,"selectedAnnotation")==0,tool+" selected by canvas");
                            AssertRegion(original,Current(app),new Rectangle(20,22,43,43),tool+" restored old pixels");
                            var expected = Render(original,tool, new Point(162,82),new Point(206,126));
                            using (expected) {
                                AssertRegion(expected,Current(app),new Rectangle(169,88,25,25),tool+" renders destination pixels");
                                Color sample = Current(app).GetPixel(180,101);
                                Require(tool == "Redact" ? sample.ToArgb()==Color.Black.ToArgb() :
                                    sample.B > 175 && sample.R < 30,tool+" sampled the blue destination");
                            }
                            using (var moved = new Bitmap(Current(app))) {
                                Tile(app,"Undo").PerformClick();
                                AssertRegion(before,Current(app),new Rectangle(Point.Empty,original.Size),tool+" undo move");
                                Tile(app,"Redo").PerformClick();
                                AssertRegion(moved,Current(app),new Rectangle(Point.Empty,original.Size),tool+" redo move");
                            }
                        }
                        Tile(app,"Undo").PerformClick();
                        Tile(app,"Undo").PerformClick();
                    }

                    Tile(app,"Redact").PerformClick();
                    Drag(app,preview,new Point(25,28),new Point(75,72));
                    Tile(app,"Rectangle").PerformClick();
                    Drag(app,preview,new Point(20,21),new Point(85,82));
                    move.PerformClick();
                    Drag(app,preview,new Point(45,44),new Point(145,50));
                    Require(Field<int>(app,"selectedAnnotation")==0 &&
                        Current(app).GetPixel(145,50).ToArgb()==Color.Black.ToArgb(),"Hollow rectangle passes selection through to redact");
                    Drag(app,preview,new Point(20,45),new Point(34,45));
                    Require(Field<int>(app,"selectedAnnotation")==1,"Rectangle edge is selectable");
                    Tile(app,"Undo").PerformClick();
                    Tile(app,"Undo").PerformClick();
                    Tile(app,"Undo").PerformClick();
                    Tile(app,"Undo").PerformClick();

                    foreach (string tool in new[] {"Ellipse","Arrow","Freehand","Highlight","Text","Callout","Step"}) {
                        Tile(app,tool).PerformClick();
                        Point start = new Point(26,30), end = new Point(87,80);
                        if (tool == "Text" || tool == "Callout") {
                            WithTimer(delegate {
                                var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "Add "+tool.ToLowerInvariant());
                                if (dialog == null) return false;
                                Descendants(dialog).OfType<TextBox>().Single().Text = "MOVE";
                                ((Button)dialog.AcceptButton).PerformClick();
                                return true;
                            },delegate { Drag(app,preview,start,tool=="Text" ? start : end); });
                        } else Drag(app,preview,start,tool=="Step" ? start : end);
                        move.PerformClick();
                        Point hit = tool == "Text" ? new Point(33,39) :
                            tool == "Callout" || tool == "Highlight" ? new Point(44,46) :
                            tool == "Ellipse" ? new Point(26,55) : new Point(26,30);
                        // Arrow and freehand use the stroke, so select well inside its ends.
                        if (tool == "Arrow" || tool == "Freehand") hit = new Point(51,50);
                        Drag(app,preview,hit,new Point(hit.X+100,hit.Y+20));
                        Require(Field<int>(app,"selectedAnnotation")==0,tool+" hit test");
                        AssertRegion(original,Current(app),new Rectangle(10,12,90,80),tool+" restored original area");
                        Require(Changed(original,Current(app),new Rectangle(110,30,110,86)),tool+" moved to destination");
                        Tile(app,"Undo").PerformClick();
                        Tile(app,"Undo").PerformClick();
                    }

                    Tile(app,"Redact").PerformClick();
                    Drag(app,preview,new Point(30,40),new Point(62,69));
                    ButtonByText(Field<FlowLayoutPanel>(app,"properties"),"Right 90\u00B0").PerformClick();
                    Require(Current(app).Size==new Size(160,240),"Rotate current dimensions");
                    move.PerformClick();
                    Drag(app,preview,new Point(107,44),new Point(72,100));
                    Require(Current(app).GetPixel(72,100).ToArgb()==Color.Black.ToArgb() &&
                        Current(app).GetPixel(107,44).ToArgb()!=Color.Black.ToArgb(),"Move across rotated coordinates");
                    Tile(app,"Crop").PerformClick();
                    var frame = Field<Rectangle>(app,"editFrame");
                    DragPixels(preview,frame.Location,new Point(frame.Left+frame.Width/8,frame.Top+frame.Height/8));
                    ButtonByText(Field<FlowLayoutPanel>(app,"properties"),"Apply").PerformClick();
                    Require(Current(app).Width < 160 && Current(app).Height < 240,"Crop after movement");
                    Tile(app,"Undo").PerformClick();
                    Require(Current(app).Size == new Size(160,240),"Undo crop retains moved annotation");
                    move.PerformClick();
                    Drag(app,preview,new Point(72,100),new Point(-80,-60));
                    Require(Field<int>(app,"selectedAnnotation")==0 && Current(app).GetPixel(3,3).ToArgb()==Color.Black.ToArgb() &&
                        Current(app).GetPixel(72,100).ToArgb()!=Color.Black.ToArgb(),"Movement clamps at image edges");
                    Field<Button>(app,"copy").PerformClick();
                    Require(copiedPng != null,"Copy button publishes rendered PNG");
                    using (var stream = new MemoryStream(copiedPng))
                    using (var copied = new Bitmap(stream))
                        AssertRegion(Current(app),copied,new Rectangle(Point.Empty,copied.Size),"Clipboard PNG without selection paint");
                    ImageFiles.Save(Current(app),export,false);
                    using (var saved = new Bitmap(export))
                        AssertRegion(Current(app),saved,new Rectangle(Point.Empty,saved.Size),"Rendered PNG without selection paint");

                    delete.PerformClick();
                    Require(!File.Exists(first) && !File.Exists(first+".star") && !File.Exists(first+".txt") &&
                        strip.SelectedIndex == -1 && !delete.Enabled && Current(app) != null,"Delete selected entry, sidecars and selection");
                    Require(File.Exists(imported) && File.Exists(export),"Delete preserves external files");

                    search.Text = "beta";
                    Require(strip.Items.Count==1,"Filter hides gamma");
                    Confirm(app,clear,7);
                    Require(File.Exists(Path.Combine(history,"beta.png")) && File.Exists(Path.Combine(history,"gamma.png")),"Clear confirmation No");
                    Confirm(app,clear,6);
                    Require(Directory.GetFiles(history).Length==0 && strip.SelectedIndex==-1 && !clear.Enabled &&
                        File.Exists(imported) && File.Exists(export),"Clear removes hidden history and preserves files outside history");
                }
                using (var restarted = Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                    "--verify-empty \""+data+"\"") { UseShellExecute = false, CreateNoWindow = true })) {
                    Require(restarted.WaitForExit(10000) && restarted.ExitCode==0,
                        "Deletion persists in a fresh process using the same data directory");
                }
            }
            Console.WriteLine("Passed annotation movement, sampling, overlap, rotation, crop, bounds, PNG export, clipboard payload, and confirmed history deletion across restart.");
            return 0;
        } catch (Exception error) {
            Console.WriteLine(error);
            return 1;
        } finally {
            if (Directory.Exists(data)) Directory.Delete(data,true);
        }
    }

    static Bitmap Fixture() {
        var image = new Bitmap(240,160);
        for (int y=0;y<image.Height;y++) for (int x=0;x<image.Width;x++) {
            int shade = (x+y)%2==0 ? 192 : 254;
            image.SetPixel(x,y,x<115 ? Color.FromArgb(shade,50,15) : Color.FromArgb(10,60,shade));
        }
        return image;
    }

    static Bitmap Render(Bitmap image,string tool,Point a,Point b) {
        return (Bitmap)typeof(MainWindow).GetMethod("RenderEdit",BindingFlags.Static|BindingFlags.NonPublic)
            .Invoke(null,new object[] {image,tool,a,b,null,Color.Orange,"",4});
    }

    static void Confirm(MainWindow app,Button action,int answer) {
        WithTimer(delegate {
            IntPtr dialog = FindWindow("#32770","Clear capture history");
            if (dialog == IntPtr.Zero || GetWindow(dialog,4) != app.Handle) return false;
            SendMessage(GetDlgItem(dialog,answer),0xF5,IntPtr.Zero,IntPtr.Zero);
            return true;
        },action.PerformClick);
    }

    static void WithTimer(Func<bool> findAndRespond,Action action) {
        bool answered = false;
        using (var timer = new System.Windows.Forms.Timer { Interval = 30 }) {
            timer.Tick += delegate { if (findAndRespond()) { answered = true; timer.Stop(); } };
            timer.Start();
            action();
        }
        Require(answered,"Expected dialog appeared and accepted input");
    }

    static Bitmap Current(MainWindow app) { return Field<Bitmap>(app,"current"); }

    static T Field<T>(MainWindow app,string name) {
        return (T)typeof(MainWindow).GetField(name,Private).GetValue(app);
    }

    static Button Tile(MainWindow app,string name) { return (Button)Field<IDictionary>(app,"tiles")[name]; }
    static Button ButtonByText(Control parent,string caption) { return Descendants(parent).OfType<Button>().Single(b => b.Text == caption); }

    static System.Collections.Generic.IEnumerable<Control> Descendants(Control parent) {
        foreach (Control child in parent.Controls) {
            yield return child;
            foreach (Control nested in Descendants(child)) yield return nested;
        }
    }

    static int IndexOf(ListBox strip,string path) {
        for (int i=0;i<strip.Items.Count;i++)
            if ((string)strip.Items[i].GetType().GetField("Path").GetValue(strip.Items[i])==path) return i;
        return -1;
    }

    static void Drag(MainWindow app,PictureBox preview,Point from,Point to) {
        var fit = MainWindow.FitImage(Current(app).Size,preview.ClientRectangle);
        Func<Point,Point> display = p => new Point(fit.X+(int)Math.Ceiling(p.X*(double)fit.Width/Current(app).Width),
            fit.Y+(int)Math.Ceiling(p.Y*(double)fit.Height/Current(app).Height));
        DragPixels(preview,display(from),display(to));
    }

    static void DragPixels(PictureBox preview,Point from,Point to) {
        Mouse(preview,0x201,from,1);
        Mouse(preview,0x200,to,1);
        Mouse(preview,0x202,to,0);
        Application.DoEvents();
    }

    static void Mouse(Control control,int message,Point point,int buttons) {
        SendMessage(control.Handle,message,new IntPtr(buttons),new IntPtr((point.Y<<16)|(point.X&0xffff)));
    }

    static bool Changed(Bitmap a,Bitmap b,Rectangle region) {
        for (int y=region.Top;y<region.Bottom;y++) for (int x=region.Left;x<region.Right;x++)
            if (a.GetPixel(x,y).ToArgb()!=b.GetPixel(x,y).ToArgb()) return true;
        return false;
    }

    static void AssertRegion(Bitmap expected,Bitmap actual,Rectangle region,string title) {
        Require(!Changed(expected,actual,region),title);
    }

    static void Require(bool value,string title) {
        if (!value) throw new InvalidOperationException(title);
    }
}
