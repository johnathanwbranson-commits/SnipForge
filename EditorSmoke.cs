using System;
using System.Collections;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

static class EditorSmoke {
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [STAThread] static int Main() {
        string data = Path.Combine(Path.GetTempPath(),"SnipForge-editor-"+Guid.NewGuid().ToString("N"));
        try {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var activation = new EventWaitHandle(false,EventResetMode.AutoReset))
            using (var app = new MainWindow(activation,data)) {
                app.Show();
                var image = new Bitmap(480,300);
                using (var graphics = Graphics.FromImage(image)) {
                    graphics.Clear(Color.FromArgb(238,241,247));
                    graphics.FillRectangle(Brushes.MidnightBlue,0,0,480,48);
                    graphics.FillRectangle(Brushes.CornflowerBlue,35,90,160,140);
                    graphics.FillRectangle(Brushes.DarkOrange,230,182,118,46);
                    graphics.DrawString("ORDER LOOKUP",SystemFonts.CaptionFont,Brushes.White,18,15);
                    graphics.DrawString("Search by purchase order",SystemFonts.CaptionFont,Brushes.Black,230,105);
                }
                Call(app,"SetCurrent",image);
                Application.DoEvents();
                var preview = Read<PictureBox>(app,"preview");
                var props = Read<FlowLayoutPanel>(app,"properties");
                var tiles = Read<IDictionary>(app,"tiles");
                foreach (var dimensions in new[] {new Size(1230,800),new Size(900,660)}) {
                    app.ClientSize=dimensions;
                    Application.DoEvents();
                    Require(preview.Right <= props.Left && preview.Height >= 155,"Canvas and inspector layout at "+dimensions);
                }
                app.ClientSize=new Size(1230,800);
                Application.DoEvents();
                Require(tiles.Count == 16 && ((Button)tiles["Arrow"]).Visible,"Visible tools");
                using (var sample = new Bitmap(preview.Image))
                using (var callout = (Bitmap)typeof(MainWindow).GetMethod("RenderEdit",BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null,new object[] {sample,"Callout",new Point(260,80),new Point(405,130),null,Color.Orange,"Check PO",4})) {
                    Require(callout.GetPixel(270,115).ToArgb()==Color.Orange.ToArgb(),"Callout renders its filled note");
                }
                ((Button)tiles["Step"]).PerformClick();
                var spot = preview.PointToClient(preview.PointToScreen(new Point(preview.Width/2,preview.Height/2)));
                Drag(app,preview,spot,spot);
                Require(Read<int>(app,"stepNumber")==2,"Numbered annotation advances");
                ((Button)tiles["Crop"]).PerformClick();
                var frame=Read<Rectangle>(app,"editFrame");
                Drag(app,preview,frame.Location,new Point(frame.Left+frame.Width/4,frame.Top+frame.Height/4));
                Require(Read<bool>(app,"geometryPending"),"Crop frame changed");
                Call(app,"ApplyGeometry");
                Require(preview.Image.Width>=355 && preview.Image.Width<=365,"Crop commits source pixels");
                ((Button)tiles["Undo"]).PerformClick();
                Require(preview.Image.Size==new Size(480,300),"Undo restores image dimensions");
                ((Button)tiles["Resize"]).PerformClick();
                frame=Read<Rectangle>(app,"editFrame");
                Drag(app,preview,new Point(frame.Right,frame.Bottom),new Point(frame.Right+37,frame.Bottom+37));
                Require(Read<bool>(app,"geometryPending"),"Resize frame changed");
                Call(app,"ApplyGeometry");
                var result=preview.Image.Size;
                Require(result.Width>480 && Math.Abs(result.Height-result.Width*0.625)<2,"Resize preserves proportions");
                Find(props,"Left 90\u00B0").PerformClick();
                Require(preview.Image.Size==new Size(result.Height,result.Width),"Counterclockwise rotation");
                Find(props,"Right 90\u00B0").PerformClick();
                Require(preview.Image.Size==result,"Clockwise rotation");
                using (var upright = new Bitmap(preview.Image)) {
                    Find(props,"Flip H").PerformClick();
                    Require(((Bitmap)preview.Image).GetPixel(result.Width-35,20)==upright.GetPixel(34,20),"Horizontal flip pixels");
                    Find(props,"Flip V").PerformClick();
                    Require(((Bitmap)preview.Image).GetPixel(result.Width-35,result.Height-21)==upright.GetPixel(34,20),"Vertical flip pixels");
                }
                ((Button)tiles["Arrow"]).PerformClick();
                Drag(app,preview,new Point(122,105),new Point(225,165));
                ((Button)tiles["Resize"]).PerformClick();
                Application.DoEvents();
                using (var snap=new Bitmap(app.Width,app.Height)) {
                    app.DrawToBitmap(snap,new Rectangle(Point.Empty,snap.Size));
                    snap.Save(Path.Combine(data,"editor-test.png"));
                }
            }
            Console.WriteLine("Passed tool selection, numbered annotations, crop handles, proportional resize, undo, both rotations, both flips and layout.");
            return 0;
        } catch (Exception e) { Console.WriteLine(e); return 1; }
        finally { if (Directory.Exists(data)) Directory.Delete(data,true); }
    }
    static void Drag(MainWindow app,PictureBox preview,Point a,Point b) {
        Call(app,"EditorDown",preview,new MouseEventArgs(MouseButtons.Left,1,a.X,a.Y,0));
        Call(app,"EditorMove",preview,new MouseEventArgs(MouseButtons.Left,0,b.X,b.Y,0));
        Call(app,"EditorUp",preview,new MouseEventArgs(MouseButtons.Left,1,b.X,b.Y,0));
    }
    static Button Find(Control parent,string name) {
        foreach (Control control in parent.Controls) {
            if (control is Button && control.Text==name) return (Button)control;
            Button child=Find(control,name);
            if (child!=null) return child;
        }
        return null;
    }
    static T Read<T>(MainWindow app,string name) { return (T)typeof(MainWindow).GetField(name,Private).GetValue(app); }
    static void Call(MainWindow app,string name,params object[] args) { typeof(MainWindow).GetMethod(name,Private).Invoke(app,args); }
    static void Require(bool pass,string title) { if (!pass) throw new Exception(title); }
}
