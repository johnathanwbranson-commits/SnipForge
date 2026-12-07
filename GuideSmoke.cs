using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

static class GuideSmoke {
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindow(string className,string title);
    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")]
    static extern IntPtr GetDlgItem(IntPtr window,int id);
    [DllImport("user32.dll")]
    static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetClassName(IntPtr window,StringBuilder name,int capacity);
    delegate bool EnumChildCallback(IntPtr window,IntPtr parameter);
    [DllImport("user32.dll")]
    static extern bool EnumChildWindows(IntPtr window,EnumChildCallback callback,IntPtr parameter);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);

    [STAThread]
    static int Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string root = Path.GetFullPath("guide-fixture-" + Guid.NewGuid().ToString("N"));
        try {
            string history = Directory.CreateDirectory(Path.Combine(root,"History")).FullName;
            string alpha = Path.Combine(history,"01 - Open workspace.png");
            string beta = Path.Combine(history,"02 - Review results.png");
            string bad = Path.Combine(history,"03 - Invalid image.png");
            string disguised = Path.Combine(history,"04 - Renamed GIF.png");
            string animated = Path.Combine(history,"05 - Animated PNG.png");
            string settings = Path.Combine(root,"settings.xml");
            Fixture(alpha,800,400,Color.FromArgb(45,130,105),"Open workspace",ImageFormat.Png);
            Fixture(beta,300,600,Color.FromArgb(167,77,49),"Review results",ImageFormat.Png);
            File.WriteAllText(bad,"not a PNG");
            Fixture(disguised,100,100,Color.Gold,"GIF",ImageFormat.Gif);
            byte[] png = File.ReadAllBytes(alpha);
            byte[] animationChunk = { 0,0,0,8,97,99,84,76,0,0,0,2,0,0,0,0,0xF3,0x8D,0x93,0x70 };
            File.WriteAllBytes(animated,png.Take(33).Concat(animationChunk).Concat(png.Skip(33)).ToArray());
            new Preferences().Save(settings);
            File.WriteAllText(alpha + ".txt","Synthetic OCR metadata");
            File.WriteAllText(alpha + ".star","");
            var before = Directory.GetFiles(history).Concat(new[] {settings})
                .ToDictionary(path => path,File.ReadAllBytes);
            string pdf = Path.Combine(root,"guide.pdf");
            using (var signal = new EventWaitHandle(false,EventResetMode.AutoReset))
            using (var app = new MainWindow(signal,root,false,delegate { })) {
                app.ShowInTaskbar = false;
                app.Show();
                var mainHistory = GetControl<ListBox>(app,"Capture history",true);
                mainHistory.SelectedIndex = 3;
                var search = GetControl<TextBox>(app,"Search capture history",true);
                search.Text = "Review";
                Require(mainHistory.Items.Count == 1,"Main history filter active");
                int mainSelection = mainHistory.SelectedIndex;
                OpenFromHistory(app,async delegate(GuideDialog dialog) {
                    var captures = GetControl<ListBox>(dialog,"guideHistory");
                    var steps = GetControl<ListBox>(dialog,"guideSteps");
                    var title = GetControl<TextBox>(dialog,"guideTitle");
                    var caption = GetControl<TextBox>(dialog,"guideCaption");
                    var status = GetControl<Label>(dialog,"guideStatus");
                    var preview = GetControl<PictureBox>(dialog,"guidePreview");
                    var export = Button(dialog,"&Export PDF...");
                    Require(captures.Items.Count == 5 && !export.Enabled && !caption.Enabled && preview.Image == null,
                        "Unfiltered candidate history and disabled empty editor");
                    captures.SetSelected(3,true);
                    Button(dialog,"Pre&view snip").PerformClick();
                    Require(preview.Image != null,"Selected history snip preview");
                    captures.SetSelected(4,true);
                    captures.SetSelected(2,true);
                    captures.SetSelected(1,true);
                    captures.SetSelected(0,true);
                    Button(dialog,"&Add selected").PerformClick();
                    Require(steps.Items.Count == 2 && status.Text.StartsWith("3 skipped.") && preview.Image != null,
                        "Valid PNGs added, corrupt, disguised and animated files skipped");
                    title.Text = "Workspace quick start";
                    caption.Text = "Review café results.";
                    steps.SelectedIndex = 1;
                    caption.Text = "Open the workspace.\r\n次の手順 — Résumé";
                    Button(dialog,"Move &up").PerformClick();
                    Require(steps.SelectedIndex == 0 && caption.Text.Contains("Résumé") &&
                        steps.Items[0].ToString().Contains("Open workspace"),"Move Up retains caption and updates order");
                    Button(dialog,"Move &down").PerformClick();
                    Require(steps.SelectedIndex == 1 && caption.Text.Contains("次の手順"),"Move Down retains caption");
                    Button(dialog,"Move &up").PerformClick();
                    Require(caption.Focus(),"Caption can receive keyboard focus");
                    Require(dialog.SelectNextControl(caption,true,true,true,false),"Tab can leave multiline caption");
                    await Task.Delay(225);
                    if (args.Length > 0) {
                        using (var capture = new Bitmap(dialog.Width,dialog.Height)) {
                            dialog.DrawToBitmap(capture,new Rectangle(Point.Empty,capture.Size));
                            capture.Save(args[0],ImageFormat.Png);
                        }
                    }
                    await dialog.ExportTo(Path.Combine(history,"blocked.pdf"));
                    Require(status.Text.Contains("outside capture history"),"History destination rejected");
                    SaveThroughPicker(dialog,export,pdf);
                    for (int attempt = 0; attempt < 100 && !export.Enabled; attempt++) await Task.Delay(40);
                    Require(status.Text == "Exported guide.pdf." && File.Exists(pdf),"Dialog exports using its current fields: " + status.Text);
                    Button(dialog,"&Remove").PerformClick();
                    Require(steps.Items.Count == 1 && caption.Text == "Review café results.","Remove refreshes the current step");
                });
                Require(mainHistory.Items.Count == 1 && mainHistory.SelectedIndex == mainSelection && search.Text == "Review",
                    "Main history selection and filters unchanged");
            }
            foreach (var item in before) Require(item.Value.SequenceEqual(File.ReadAllBytes(item.Key)),"History and preferences unchanged");
            Require(Directory.GetFiles(history).Length == before.Count - 1,"No history files added");
            byte[] result = File.ReadAllBytes(pdf);
            VerifyPdf(result);
            var invalid = new[] {bad,disguised,animated,Path.Combine(history,"missing.png")};
            foreach (string path in invalid) {
                ExpectFailure(() => GuidePdf.Save(pdf,"Retry",new[] {new GuideStep(alpha),new GuideStep(path)}),
                    Path.GetFileName(path));
                Require(result.SequenceEqual(File.ReadAllBytes(pdf)) && !Directory.GetFiles(root,".snipforge-*.tmp").Any(),
                    "A failed late page preserves the destination and cleans temporary output");
            }
            string newPath = Path.Combine(root,"incomplete.pdf");
            ExpectFailure(() => GuidePdf.Save(newPath,"Retry",new[] {new GuideStep(bad)}),"Invalid image");
            Require(!File.Exists(newPath) && !Directory.GetFiles(root,".snipforge-*.tmp").Any(),"No partial new PDF");
            ExpectFailure(() => GuidePdf.Save(pdf,"Limit",Enumerable.Repeat(new GuideStep(alpha),31).ToArray()),"30");
            ExpectFailure(() => GuidePdf.Save(pdf,"Layout",new[] {new GuideStep(alpha) { Caption = new string('\n',200) + "Overflow" } }),"too much text");
            GuidePdf.Save(pdf,"Replacement",new[] {new GuideStep(alpha)});
            Require(Encoding.ASCII.GetString(File.ReadAllBytes(pdf)).Contains("/Count 1 /Kids"),"Successful atomic replacement");
            using (var signal = new EventWaitHandle(false,EventResetMode.AutoReset))
            using (var app = new MainWindow(signal,Path.Combine(root,"Empty"),false,delegate { })) {
                app.ShowInTaskbar = false;
                app.Show();
                OpenFromHistory(app,delegate(GuideDialog dialog) {
                    Require(GetControl<Label>(dialog,"guideStatus").Text.Contains("history is empty") &&
                        !Button(dialog,"&Export PDF...").Enabled,"Empty history state");
                    return Task.FromResult(0);
                });
            }
            if (args.Length > 1) File.WriteAllBytes(args[1],result);
            Console.WriteLine("PASS: history Guide button, dialog selection/preview/order/captions/removal, state isolation, PDF pages/xref/layout/Unicode, invalid images and atomic export.");
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        } finally {
            if (Directory.Exists(root)) Directory.Delete(root,true);
        }
    }

    static void Fixture(string path,int w,int h,Color color,string text,ImageFormat format) {
        using (var image = new Bitmap(w,h))
        using (var g = Graphics.FromImage(image))
        using (var font = new Font("Segoe UI",20,FontStyle.Bold))
        using (var fill = new SolidBrush(Color.FromArgb(225,249,238))) {
            g.Clear(color);
            g.DrawString(text,font,Brushes.White,12,12);
            g.FillRectangle(fill,12,70,w - 24,10);
            g.FillRectangle(fill,12,94,w / 2,10);
            image.Save(path,format);
        }
    }

    static void OpenFromHistory(MainWindow app,Func<GuideDialog,Task> action) {
        bool opened = false;
        Exception failure = null;
        var entry = GetControl<Button>(app,"historyGuide");
        using (var timer = new System.Windows.Forms.Timer { Interval = 40 }) {
            timer.Tick += async delegate {
                var dialog = Application.OpenForms.OfType<GuideDialog>().SingleOrDefault();
                if (dialog == null) return;
                timer.Stop();
                opened = true;
                try { Require(dialog.Owner == app,"Guide is modal to the main window"); await action(dialog); }
                catch (Exception ex) { failure = ex; }
                finally { dialog.Close(); }
            };
            timer.Start();
            Require(entry.Focus(),"History Guide button is focusable");
            SendMessage(entry.Handle,0x100,new IntPtr((int)Keys.Space),IntPtr.Zero);
            SendMessage(entry.Handle,0x101,new IntPtr((int)Keys.Space),new IntPtr(unchecked((int)0xC0000000)));
        }
        if (failure != null) throw new InvalidOperationException("Guide dialog check failed",failure);
        Require(opened,"Space activates the real history Guide button");
    }

    static void SaveThroughPicker(GuideDialog owner,Button export,string destination) {
        bool submitted = false;
        int ticks = 0;
        using (var timer = new System.Windows.Forms.Timer { Interval = 50 }) {
            timer.Tick += delegate {
                IntPtr picker = FindWindow("#32770","Export guide as PDF");
                if (picker == IntPtr.Zero || GetWindow(picker,4) != owner.Handle) return;
                if (++ticks > 50) { PostMessage(picker,0x10,IntPtr.Zero,IntPtr.Zero); return; }
                if (submitted || ticks > 1) return;
                IntPtr name = IntPtr.Zero;
                EnumChildWindows(picker,delegate(IntPtr window,IntPtr ignored) {
                    var className = new StringBuilder(128);
                    GetClassName(window,className,className.Capacity);
                    if (className.ToString() != "Edit" || GetDlgCtrlID(window) != 1001) return true;
                    name = window;
                    return false;
                },IntPtr.Zero);
                IntPtr save = GetDlgItem(picker,1);
                if (name == IntPtr.Zero || save == IntPtr.Zero) return;
                SendMessage(name,0xB1,IntPtr.Zero,new IntPtr(-1));
                foreach (char character in destination)
                    SendMessage(name,0x102,new IntPtr(character),IntPtr.Zero);
                submitted = PostMessage(save,0xF5,IntPtr.Zero,IntPtr.Zero);
            };
            timer.Start();
            export.PerformClick();
        }
        Require(submitted,"Native Save dialog opened and accepted the fixture destination");
    }

    static T GetControl<T>(Control parent,string name,bool accessible = false) where T : Control {
        return Descendants(parent).OfType<T>().Single(control => (accessible ? control.AccessibleName : control.Name) == name);
    }

    static Button Button(Control parent,string text) {
        return Descendants(parent).OfType<Button>().Single(control => control.Text == text);
    }

    static System.Collections.Generic.IEnumerable<Control> Descendants(Control parent) {
        foreach (Control control in parent.Controls) {
            yield return control;
            foreach (var child in Descendants(control)) yield return child;
        }
    }

    static void VerifyPdf(byte[] bytes) {
        string pdf = Encoding.ASCII.GetString(bytes);
        Require(pdf.StartsWith("%PDF-1.4") && pdf.Contains("/Count 2 /Kids [3 0 R 6 0 R ]") &&
            Regex.Matches(pdf,@"/MediaBox \[0 0 612 792\]").Count == 2,"Two ordered US Letter pages");
        var xrefStart = Regex.Match(pdf,@"startxref\n(\d+)\n%%EOF");
        string xref = pdf.Substring(int.Parse(xrefStart.Groups[1].Value));
        Require(xref.StartsWith("xref\n0 9\n"),"Valid xref table location and object count");
        var offsets = Regex.Matches(xref,@"(\d{10}) 00000 n ");
        Require(offsets.Count == 8,"One xref entry for each object");
        for (int i = 0; i < offsets.Count; i++)
            Require(pdf.IndexOf((i+1) + " 0 obj\n",int.Parse(offsets[i].Groups[1].Value),8,StringComparison.Ordinal)
                == int.Parse(offsets[i].Groups[1].Value),"Xref object offset " + i);
        var images = Regex.Matches(pdf,@"/DCTDecode /Length (\d+) >>\nstream\n");
        Require(images.Count == 2,"Two image streams");
        for (int i = 0; i < images.Count; i++) {
            var marker = images[i];
            using (var stream = new MemoryStream(bytes,marker.Index + marker.Length,int.Parse(marker.Groups[1].Value)))
            using (var page = new Bitmap(stream)) {
                Require(page.Size == new Size(1224,1584),"144 DPI raster page");
                var sample = page.GetPixel(612,360);
                Require(i == 0 ? sample.G > sample.R + 45 : sample.R > sample.G + 60,"Page image order");
                Rectangle box = ColorBounds(page,i);
                Require(Math.Abs((double)box.Width / box.Height - (i == 0 ? 2 : 0.5)) < 0.03,
                    "Landscape and portrait keep original proportions");
                Require(Math.Abs(box.Left + box.Right - 1224) < 6 && box.Top > 200 &&
                    box.Left >= 80 && box.Right <= 1144 && box.Bottom < 1500,"Contained centered image");
                Require(HasInk(page,84,90,520,132),"Title rendered in top margin");
                Require(HasInk(page,84,box.Bottom + 38,520,box.Bottom + 68),"Caption rendered below image");
                if (i == 0) Require(HasInk(page,84,box.Bottom + 70,520,box.Bottom + 103),"Unicode second line rendered");
                Require(!HasInk(page,84,1510,1140,1583),"Printable bottom margin");
            }
        }
    }

    static Rectangle ColorBounds(Bitmap page,int step) {
        int left = page.Width, top = page.Height, right = 0, bottom = 0;
        for (int y = 180; y < 1510; y += 2)
            for (int x = 78; x < 1146; x += 2) {
                var pixel = page.GetPixel(x,y);
                if (step == 0 ? pixel.G - pixel.R < 60 : pixel.R - pixel.G < 65) continue;
                left = Math.Min(left,x); right = Math.Max(right,x);
                top = Math.Min(top,y); bottom = Math.Max(bottom,y);
            }
        return Rectangle.FromLTRB(left,top,right + 1,bottom + 1);
    }

    static bool HasInk(Bitmap page,int left,int top,int right,int bottom) {
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
                if (page.GetPixel(x,y).GetBrightness() < .42f) return true;
        return false;
    }

    static void ExpectFailure(Action action,string message) {
        try { action(); }
        catch (IOException ex) { Require(ex.Message.Contains(message),"Expected '" + message + "', got " + ex.Message); return; }
        throw new InvalidOperationException("Expected an error containing " + message);
    }

    static void Require(bool condition,string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
