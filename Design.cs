using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

sealed partial class MainWindow {
    static readonly Color Surface = Color.FromArgb(32,35,42);
    static readonly Color Border = Color.FromArgb(55,60,70);
    static readonly Color Hover = Color.FromArgb(45,50,59);
    static readonly Color Ember = Color.FromArgb(255,174,111);
    readonly ToolTip hints = new ToolTip { InitialDelay = 360, ReshowDelay = 90, AutoPopDelay = 7000, ShowAlways = true,
        OwnerDraw = true, UseAnimation = false, UseFading = false };
    readonly Dictionary<string,string> descriptions = new Dictionary<string,string> {
        {"Region","Drag a rectangle around the area you want to capture."},
        {"Window","Choose an open window to capture."},
        {"Full screen","Capture the entire desktop."},
        {"Delayed capture","Set a countdown before selecting a region."},
        {"Scrolling capture","Capture and stitch a vertical scrolling area."},
        {"Record screen","Start or stop recording your screen as MP4 or GIF."},
        {"Record","Start or stop a screen recording."},
        {"Quick toolbar","Open a floating bar for common capture actions."},
        {"Settings","Change shortcuts and startup behavior."},
        {"Appearance","Adjust navigation density and canvas shade."},
        {"Copy image","Copy the edited image to the clipboard."},
        {"Save image","Export the edited image to a file."},
        {"Color","Choose the color of your annotations."},
        {"Resize","Change the image width and height."},
        {"Rotate","Rotate the image 90 degrees clockwise."},
        {"Undo","Reverse the last image edit."},
        {"Redo","Restore the edit you just reversed."},
        {"Extract text","Read text in the image and copy it as plain text."},
        {"Star capture","Add or remove the current capture from favorites."},
        {"Favorites","Show only starred captures."},
        {"Minimize","Minimize SnipForge."},
        {"Maximize","Maximize or restore the window."},
        {"Close","Close the window using your tray preference."}
    };

    void ConfigureHints() {
        hints.Popup += delegate(object sender, PopupEventArgs e) {
            Size size = TextRenderer.MeasureText(hints.GetToolTip(e.AssociatedControl),Font);
            e.ToolTipSize = new Size(size.Width + 22,size.Height + 14);
        };
        hints.Draw += delegate(object sender, DrawToolTipEventArgs e) {
            using (var fill = new SolidBrush(Surface)) e.Graphics.FillRectangle(fill,e.Bounds);
            using (var pen = new Pen(Border)) e.Graphics.DrawRectangle(pen,0,0,e.Bounds.Width-1,e.Bounds.Height-1);
            TextRenderer.DrawText(e.Graphics,e.ToolTipText,Font,Rectangle.Inflate(e.Bounds,-10,-6),Ink,TextFormatFlags.VerticalCenter);
        };
    }

    void Hint(Control control,string text) {
        hints.SetToolTip(control,text);
        control.AccessibleDescription = text;
    }

    void ApplyHints(Control parent) {
        foreach (Control child in parent.Controls) {
            string description;
            if (descriptions.TryGetValue(child.AccessibleName ?? child.Text,out description)) Hint(child,description);
            ApplyHints(child);
        }
    }

    void AddTitleBar() {
        var title = new Panel { Dock = DockStyle.Top, Height = 67, Padding = new Padding(20,0,8,0), BackColor = PanelColor };
        var wordmark = new Label { Dock = DockStyle.Left, Width = 250, Text = "SnipForge", ForeColor = Ink,
            Font = new Font("Segoe UI Variable Display",23,FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        var controls = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 140, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, Padding = new Padding(0,14,0,0) };
        var minimize = Caption("\u2212","Minimize",delegate { WindowState = FormWindowState.Minimized; });
        var maximize = Caption("\u25A1","Maximize",ToggleMaximize);
        var close = Caption("\u00D7","Close",Close);
        controls.Controls.AddRange(new Control[] { minimize,maximize,close });
        title.Controls.Add(wordmark);
        title.Controls.Add(controls);
        title.Paint += delegate(object sender, PaintEventArgs e) {
            using (var pen = new Pen(Border)) e.Graphics.DrawLine(pen,0,title.Height-1,title.Width,title.Height-1);
            using (var pen = new Pen(Accent,3)) e.Graphics.DrawLine(pen,0,0,0,title.Height-1);
        };
        title.MouseDown += DragTitle;
        wordmark.MouseDown += DragTitle;
        Controls.Add(title);
        title.SendToBack();
    }

    Button Caption(string glyph,string name,Action action) {
        var button = ActionButton(glyph,action);
        button.AccessibleName = name;
        button.AutoSize = false;
        button.Size = new Size(40,36);
        button.Margin = new Padding(0,0,4,0);
        button.Font = new Font("Segoe UI",13);
        return button;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int msg,IntPtr wp,IntPtr lp);

    void DragTitle(object sender,MouseEventArgs e) {
        if (e.Button != MouseButtons.Left) return;
        if (e.Clicks == 2) { ToggleMaximize(); return; }
        ReleaseCapture();
        SendMessage(Handle,0xA1,new IntPtr(2),IntPtr.Zero);
    }

    void ToggleMaximize() {
        MaximizedBounds = Screen.FromControl(this).WorkingArea;
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    protected override CreateParams CreateParams {
        get {
            var parameters = base.CreateParams;
            parameters.Style |= 0x00020000 | 0x00010000 | 0x00080000;
            return parameters;
        }
    }

    void HitTestResize(ref Message m) {
        if (m.Result.ToInt32() != 1 || WindowState == FormWindowState.Maximized) return;
        long pos = m.LParam.ToInt64();
        var point = PointToClient(new Point((short)pos,(short)(pos >> 16)));
        bool left = point.X < 7, right = point.X >= ClientSize.Width-7;
        bool top = point.Y < 7, bottom = point.Y >= ClientSize.Height-7;
        int hit = top ? (left ? 13 : right ? 14 : 12) : bottom ? (left ? 16 : right ? 17 : 15) : left ? 10 : right ? 11 : 1;
        m.Result = new IntPtr(hit);
    }

    sealed class ForgeButton : Button {
        readonly bool primary;
        bool hover, pressed;
        public ForgeButton(bool primary) {
            this.primary = primary;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint,true);
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e) {
            e.Graphics.Clear(Parent == null ? Background : Parent.BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(1,1,Width-3,Height-3);
            if (bounds.Width < 12 || bounds.Height < 12) return;
            Color fill = !Enabled ? PanelColor : primary ? (pressed ? Accent : hover ? Ember : Accent) : pressed ? PanelColor : hover ? Hover : Surface;
            Color text = !Enabled ? Muted : primary ? Background : Ink;
            using (var path = Rounded(bounds,8))
            using (var brush = new SolidBrush(fill))
            using (var outline = new Pen(Focused ? Ember : primary && Enabled ? fill : Border)) {
                e.Graphics.FillPath(brush,path);
                e.Graphics.DrawPath(outline,path);
            }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                (TextAlign == ContentAlignment.MiddleLeft ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter);
            var label = TextAlign == ContentAlignment.MiddleLeft ? Rectangle.Inflate(bounds,-10,0) : bounds;
            TextRenderer.DrawText(e.Graphics,Text,Font,label,text,flags);
        }
    }

    static GraphicsPath Rounded(Rectangle rectangle,int radius) {
        var path = new GraphicsPath();
        int diameter = radius*2;
        path.AddArc(rectangle.Left,rectangle.Top,diameter,diameter,180,90);
        path.AddArc(rectangle.Right-diameter,rectangle.Top,diameter,diameter,270,90);
        path.AddArc(rectangle.Right-diameter,rectangle.Bottom-diameter,diameter,diameter,0,90);
        path.AddArc(rectangle.Left,rectangle.Bottom-diameter,diameter,diameter,90,90);
        path.CloseFigure();
        return path;
    }

    sealed class ForgeMenuColors : ProfessionalColorTable {
        public override Color ToolStripDropDownBackground { get { return Surface; } }
        public override Color MenuBorder { get { return Border; } }
        public override Color MenuItemBorder { get { return Border; } }
        public override Color MenuItemSelected { get { return Hover; } }
    }

    sealed class HistoryStrip : ListBox {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowScrollBar(IntPtr window,int bar,bool show);

        public void ScrollBy(int delta) {
            if (Items.Count == 0) return;
            int slots = Math.Max(1,ClientSize.Width / Math.Max(1,ColumnWidth));
            TopIndex = Math.Max(0,Math.Min(Math.Max(0,Items.Count-slots),TopIndex + delta));
        }

        protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(-Math.Sign(e.Delta)*3); }

        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            if (m.Msg == 0x0F || m.Msg == 0x05) ShowScrollBar(Handle,0,false);
        }
    }
}