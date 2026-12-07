using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

sealed partial class MainWindow {
    static Color Surface { get { return SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(37,45,43); } }
    static Color Border { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(62,73,69); } }
    static Color Hover { get { return SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(49,62,57); } }
    static Color Ember { get { return SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(255,174,111); } }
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

    Control brandLogo;

    void AddTitleBar() {
        var title = new Panel { Dock = DockStyle.Top, Height = 62, Padding = new Padding(16,0,10,0), BackColor = Surface };
        var wordmark = new Label { Dock = DockStyle.Left, Width = 250, Text = "SnipForge", ForeColor = Ink,
            Font = new Font("Segoe UI",20,FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        var controls = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 140, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, Padding = new Padding(0,14,0,0) };
        var minimize = Caption("\u2212","Minimize",delegate { WindowState = FormWindowState.Minimized; });
        var maximize = Caption("\u25A1","Maximize",ToggleMaximize);
        var close = Caption("\u00D7","Close",Close);
        controls.Controls.AddRange(new Control[] { minimize,maximize,close });
        brandLogo = new Panel { Dock = DockStyle.Left, Width = 51, AccessibleName = "SnipForge logo",
            AccessibleRole = AccessibleRole.Graphic };
        brandLogo.Paint += delegate(object sender, PaintEventArgs e) {
            int side = Math.Min(brandLogo.Width-10,brandLogo.Height-12);
            if (appIcon != null && side > 0)
                e.Graphics.DrawIcon(appIcon,new Rectangle(2,(brandLogo.Height-side)/2,side,side));
        };
        brandLogo.MouseDown += DragTitle;
        title.Controls.Add(wordmark);
        title.Controls.Add(brandLogo);
        title.Controls.Add(controls);
        title.Paint += delegate(object sender, PaintEventArgs e) {
            using (var pen = new Pen(Border)) e.Graphics.DrawLine(pen,0,title.Height-1,title.Width,title.Height-1);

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
        bool hover, pressed, keyPressed;
        public Color Swatch { get; set; }
        public bool Selected { get; set; }
        public Rectangle LabelBounds {
            get {
                int inset = TextAlign == ContentAlignment.MiddleLeft ? Padding.Left : 4;
                return Rectangle.Inflate(ClientRectangle,-inset,-2);
            }
        }
        public override Size GetPreferredSize(Size proposedSize) {
            var label = TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.SingleLine);
            return new Size(label.Width+Padding.Horizontal+4,Math.Max(MinimumSize.Height,label.Height+Padding.Vertical+6));
        }
        public ForgeButton(bool primary) {
            this.primary = primary;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint,true);
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { pressed = false; Invalidate(); base.OnMouseCaptureChanged(e); }
        protected override void OnKeyDown(KeyEventArgs e) {
            if (e.KeyCode == Keys.Space) { keyPressed = true; Invalidate(); }
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e) { keyPressed = false; Invalidate(); base.OnKeyUp(e); }
        protected override void OnLostFocus(EventArgs e) { keyPressed = false; Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e) {
            e.Graphics.Clear(Parent == null ? Background : Parent.BackColor);
            var bounds = new Rectangle(1,1,Width-3,Height-3);
            if (bounds.Width < 8 || bounds.Height < 8) return;
            bool active = pressed || keyPressed;
            bool highContrast = SystemInformation.HighContrast;
            Color fill = !Enabled ? PanelColor : primary ? (active ? Color.FromArgb(220,132,75) : hover ? Ember : Accent) :
                !Swatch.IsEmpty ? Swatch : active ? Background : hover || Selected ? Hover : Surface;
            Color text = !Enabled ? Muted : primary || !Swatch.IsEmpty ? Color.FromArgb(20,24,22) : Ink;
            Color edge = Selected ? Accent : primary && Enabled ? fill : Border;
            if (highContrast) {
                bool emphasis = Enabled && (primary || Selected || hover || active);
                fill = emphasis ? SystemColors.Highlight : SystemColors.Control;
                text = !Enabled ? SystemColors.GrayText : emphasis ? SystemColors.HighlightText : SystemColors.ControlText;
                edge = SystemColors.ControlText;
            }
            PaintPlate(e.Graphics,bounds,7,fill,edge);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                (ShowKeyboardCues ? (TextFormatFlags)0 : TextFormatFlags.HidePrefix) |
                (TextAlign == ContentAlignment.MiddleLeft ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(e.Graphics,Text,Font,LabelBounds,text,flags);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(bounds,-3,-3),text,fill);
        }
    }

    sealed class FilterToggle : CheckBox {
        bool hover, pressed;
        public FilterToggle() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint,true);
            Cursor = Cursors.Hand;
        }
        public override Size GetPreferredSize(Size proposedSize) {
            var label = TextRenderer.MeasureText(Text,Font);
            return new Size(label.Width+20,Math.Max(32,label.Height+10));
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { pressed = false; Invalidate(); base.OnMouseCaptureChanged(e); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnPaint(PaintEventArgs e) {
            e.Graphics.Clear(Parent == null ? PanelColor : Parent.BackColor);
            var bounds = new Rectangle(1,1,Width-3,Height-3);
            bool highContrast = SystemInformation.HighContrast;
            Color fill = highContrast && (Checked || hover || pressed) ? SystemColors.Highlight :
                pressed ? Background : Checked || hover ? Hover : Surface;
            Color text = !Enabled ? Muted : fill == SystemColors.Highlight ? SystemColors.HighlightText : Checked ? Ember : Ink;
            PaintPlate(e.Graphics,bounds,7,fill,Checked ? Accent : Border);
            TextRenderer.DrawText(e.Graphics,Text,Font,bounds,text,TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(bounds,-3,-3),text,fill);
        }
    }

    static void PaintPlate(Graphics graphics,Rectangle bounds,int radius,Color fill,Color edge) {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Rounded(bounds,Math.Min(radius,Math.Min(bounds.Width,bounds.Height)/2)))
        using (var brush = new SolidBrush(fill))
        using (var outline = new Pen(edge)) {
            graphics.FillPath(brush,path);
            graphics.DrawPath(outline,path);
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