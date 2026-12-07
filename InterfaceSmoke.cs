using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class InterfaceSmoke {
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static T Field<T>(MainWindow form, string name) { return (T)typeof(MainWindow).GetField(name,Private).GetValue(form); }
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window,int message,IntPtr key,IntPtr flags);

    static void Require(bool condition,string message) {
        if (!condition) throw new InvalidOperationException(message);
    }

    static object Call(MainWindow form,string name,params object[] args) {
        return typeof(MainWindow).GetMethod(name,Private).Invoke(form,args);
    }

    [STAThread] static int Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string root = Path.GetFullPath(Path.Combine(".test-data",Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(Path.Combine(root,"History"));
        try {
            using (var image = new Bitmap(720,420))
            using (var g = Graphics.FromImage(image))
            using (var gradient = new LinearGradientBrush(new Rectangle(0,0,720,420),Color.FromArgb(28,65,77),Color.FromArgb(14,29,41),36f))
            using (var pen = new Pen(Color.FromArgb(95,198,179),4))
            using (var gold = new SolidBrush(Color.FromArgb(239,170,103))) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillRectangle(gradient,0,0,720,420);
                for (int i = 0; i < 7; i++) g.DrawEllipse(pen,48+i*24,45+i*15,295-i*35,295-i*35);
                g.FillEllipse(gold,456,68,132,132);
                g.DrawLines(pen,new[] { new Point(0,365),new Point(184,247),new Point(274,319),new Point(420,221),new Point(590,348),new Point(720,281) });
                for (int i = 0; i < 4; i++) image.Save(Path.Combine(root,"History","Sample "+(i+1)+".png"),ImageFormat.Png);
            }
            bool baseline = args[0] == "before";
            using (var signal = new EventWaitHandle(false,EventResetMode.AutoReset))
            using (var app = new MainWindow(signal,root,false,delegate { })) {
                app.ShowInTaskbar = false;
                app.Show();
                Application.DoEvents();
                var history = Field<ListBox>(app,"history");
                var nav = Field<FlowLayoutPanel>(app,"nav");
                var buttons = nav.Controls.OfType<Button>().ToArray();
                if (!baseline) {
                    Require(Field<Control>(app,"brandLogo").Visible && app.Icon != null && app.Icon.Size.Width > 0,"Shipped logo in header");
                    Require(!Field<Button>(app,"save").Enabled,"Save disabled on empty canvas");
                    Render(app,"after-empty");
                    Call(app,"ApplyAppearance",true,true);
                    app.ClientSize = app.MinimumSize;
                    CheckLayout(app);
                    var preview = Field<PictureBox>(app,"preview");
                    var charcoal = preview.BackColor;
                    int compactWidth = nav.Width;
                    Call(app,"ApplyAppearance",false,false);
                    Require(nav.Width > compactWidth,"Compact and comfortable navigation widths");
                    Require(SystemInformation.HighContrast || charcoal != preview.BackColor,"Forest and charcoal canvas shades");
                    app.ClientSize = new Size(1230,800);
                    // Constrain the real scroll host, then move through its original tab order.
                    nav.Dock = DockStyle.None;
                    nav.Height = 190;
                    buttons[0].Focus();
                    foreach (var button in buttons.Skip(1)) {
                        Require(nav.SelectNextControl(app.ActiveControl,true,true,true,false) && button.Focused,"Tab order: "+button.Text);
                        Application.DoEvents();
                        Require(button.Bottom <= nav.ClientSize.Height,"Scrolled into view: "+button.Text+" "+button.Bounds+" viewport "+nav.ClientSize+" scroll "+nav.AutoScrollPosition+" display "+nav.DisplayRectangle);
                    }
                    Require(nav.VerticalScroll.Visible && nav.AutoScrollPosition.Y < 0,"Navigation scrolls");
                    buttons[0].Focus();
                    Require(buttons[0].Top >= 0,"Focus can return to Region");
                    nav.Dock = DockStyle.Left;
                }
                history.SelectedIndex = 0;
                buttons.Single(b => b.Text=="Scrolling capture").Focus();
                if (!baseline) CheckLayout(app);
                Render(app,args[0]+"-normal");
                app.ClientSize = app.MinimumSize;
                buttons.Single(b => b.Text=="Delayed capture").Focus();
                if (!baseline) {
                    CheckLayout(app);
                    var crop = Field<FlowLayoutPanel>(app,"editor").Controls.OfType<Button>().Single(b => b.Text=="Crop");
                    crop.Focus();
                    SendMessage(crop.Handle,0x100,new IntPtr((int)Keys.Space),IntPtr.Zero);
                    SendMessage(crop.Handle,0x101,new IntPtr((int)Keys.Space),new IntPtr(unchecked((int)0xC0000000)));
                    Require(Field<string>(app,"selectedTool")=="Crop" && (bool)crop.GetType().GetField("Selected").GetValue(crop),
                        "Space selects focused editor tool");
                    buttons.Single(b => b.Text=="Delayed capture").Focus();
                }
                Render(app,args[0]+"-minimum");
                if (!baseline) {
                    using (var source = new Bitmap(Path.Combine(root,"History","Sample 1.png"))) {
                        Call(app,"FinishCapture",new Bitmap(source),true);
                        Require(history.Items.Count == 5 && history.SelectedIndex >= 0,"Capture saved and selected in disposable history");
                        string path = Directory.GetFiles(Path.Combine(root,"History"),"*.png").Single(file => !Path.GetFileName(file).StartsWith("Sample"));
                        using (var saved = new Bitmap(path)) Require(saved.Size == source.Size &&
                            saved.GetPixel(520,120) == source.GetPixel(520,120),"Saved synthetic capture pixels");
                    }
                }
            }
            if (!baseline) {
                foreach (float ratio in new[] {1.25f,1.5f}) {
                    using (var signal = new EventWaitHandle(false,EventResetMode.AutoReset))
                    using (var app = new MainWindow(signal,root)) {
                        app.ShowInTaskbar = false;
                        app.Show();
                        Field<ListBox>(app,"history").SelectedIndex = 0;
                        app.Scale(new SizeF(ratio,ratio));
                        app.ClientSize = new Size((int)(900*ratio),(int)(660*ratio));
                        foreach (var button in Field<FlowLayoutPanel>(app,"nav").Controls.OfType<Button>())
                            button.Font = new Font(button.Font.FontFamily,button.Font.Size*ratio,button.Font.Style);
                        CheckLayout(app);
                        app.ClientSize = new Size((int)(1230*ratio),(int)(800*ratio));
                        CheckLayout(app);
                        Console.WriteLine("Simulated "+ratio.ToString("P0")+" normal/minimum layout and sidebar font metrics");
                    }
                }
            }
            return 0;
        } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(root,true); }
    }

    static void CheckLayout(MainWindow app) {
        Application.DoEvents();
        var nav = Field<FlowLayoutPanel>(app,"nav");
        foreach (var button in nav.Controls.OfType<Button>()) {
            var bounds = (Rectangle)button.GetType().GetProperty("LabelBounds").GetValue(button,null);
            using (var graphics = button.CreateGraphics()) {
                var text = TextRenderer.MeasureText(graphics,button.Text,button.Font,Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                Require(text.Width <= bounds.Width && text.Height <= bounds.Height,"Exact label fits: "+button.Text+" "+text+" in "+bounds);
            }
            Require(button.Left >= 0 && button.Right <= nav.ClientSize.Width,"Sidebar fits: "+button.Text);
        }
        var history = Field<ListBox>(app,"history");
        var clear = Field<Button>(app,"clearHistory");
        var preview = Field<PictureBox>(app,"preview");
        Require(clear.Right <= clear.Parent.ClientSize.Width,"Clear history fits");
        Require(history.ClientSize.Height >= history.ItemHeight && history.ClientSize.Width >= history.ColumnWidth*2,"History cards fit: "+history.ClientSize+" item "+history.ItemHeight+" filter "+clear.Parent.Size+" nav "+nav.Width);
        Require(preview.Width >= 310 && preview.Height >= 155,"Canvas usable at "+app.ClientSize+" with preview "+preview.Size);
    }

    static void Render(MainWindow form,string name) {
        Application.DoEvents();
        using (var bitmap = new Bitmap(form.ClientSize.Width,form.ClientSize.Height)) {
            form.DrawToBitmap(bitmap,form.ClientRectangle);
            bitmap.Save(Path.Combine("proof",name+".png"),ImageFormat.Png);
        }
        using (var graphics = form.CreateGraphics()) Console.WriteLine(name+" "+form.ClientSize+" at "+graphics.DpiX+" DPI");
    }
}



