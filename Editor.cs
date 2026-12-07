using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

sealed partial class MainWindow {
    readonly Dictionary<string, ToolTile> tiles = new Dictionary<string, ToolTile>();
    readonly FlowLayoutPanel properties = new FlowLayoutPanel();
    readonly Label toolTitle = new Label();
    readonly Label toolHelp = new Label();
    readonly Label liveSize = new Label();
    readonly FlowLayoutPanel toolOptions = new FlowLayoutPanel();
    readonly CheckBox lockRatio = new CheckBox { Text = "Keep proportions", Checked = true, AutoSize = true };
    Rectangle editFrame;
    Rectangle dragFrame;
    Point dragOrigin;
    int dragHandle = -1;
    int lineWeight = 4;
    int stepNumber = 1;
    bool geometryPending;
    bool IsTransform { get { return Tool == "Crop" || Tool == "Resize"; } }

    void BuildEditor(Panel canvas) {
        editor.BackColor = PanelColor;
        editor.Padding = new Padding(7,5,3,5);
        editor.Margin = new Padding(0,0,0,8);
        foreach (var pair in new[] {
            MoveTool+"|\u2725", "Arrow|\u2197", "Text|T", "Callout|\u25B1", "Step|1", "Rectangle|\u25A1", "Ellipse|\u25CB",
            "Freehand|\u223F", "Highlight|\u2584", "Redact|\u25A0", "Blur|\u2592", "Pixelate|\u259A",
            "Crop|\u2317", "Resize|\u2922"
        }) {
            var parts = pair.Split('|');
            AddTile(parts[0], parts[1], delegate { SelectEditorTool(parts[0]); });
        }
        AddTile("Undo", "\u21B6", delegate { EndGeometry(); Travel(undo,redo); });
        AddTile("Redo", "\u21B7", delegate { EndGeometry(); Travel(redo,undo); });

        properties.Dock = DockStyle.Right;
        properties.Width = 198;
        properties.BackColor = PanelColor;
        properties.Padding = new Padding(10,8,6,6);
        properties.FlowDirection = FlowDirection.TopDown;
        properties.WrapContents = false;
        properties.AutoScroll = true;
        toolTitle.Width = 162;
        toolTitle.Height = 24;
        toolTitle.Font = new Font("Segoe UI Variable Display",13,FontStyle.Bold);
        toolHelp.Width = 162;
        toolHelp.Height = 55;
        toolHelp.ForeColor = Muted;
        liveSize.Width = 162;
        liveSize.Height = 21;
        liveSize.ForeColor = Ember;
        toolOptions.AutoSize = true;
        toolOptions.FlowDirection = FlowDirection.TopDown;
        toolOptions.WrapContents = false;
        toolOptions.Margin = Padding.Empty;
        properties.Controls.AddRange(new Control[] {toolTitle,toolHelp,liveSize,toolOptions});
        canvas.Controls.Add(properties);
        properties.SendToBack();
        preview.Paint += PaintEditor;
        preview.MouseDown += EditorDown;
        preview.MouseMove += EditorMove;
        preview.MouseUp += EditorUp;
        preview.MouseCaptureChanged += delegate {
            if (preview.Capture) return;
            if (dragHandle >= 0) { editFrame = dragFrame; dragHandle = -1; geometryPending = editFrame != InsetImageBounds(); UpdateLiveSize(); }
            drawing = false;
            movingAnnotation = false;
            moveOffset = Point.Empty;
            preview.Invalidate();
        };
        preview.Resize += delegate { if (IsTransform && current != null && dragHandle < 0) ResetGeometryFrame(); };
        RefreshInspector();
    }

    void AddTile(string name,string glyph,Action action) {
        var tile = new ToolTile(name,glyph);
        tiles.Add(name,tile);
        tile.Font = Font;
        tile.Width = Math.Max(44,TextRenderer.MeasureText(name,Font,Size.Empty,TextFormatFlags.SingleLine).Width+11);
        editor.Controls.Add(tile);
        tile.Click += delegate { if (current != null) ActionSafe(action); };
        Hint(tile,ToolInstruction(name));
    }

    static string ToolInstruction(string tool) {
        switch (tool) {
            case MoveTool: return "Click an annotation to select it, then drag it to move it.";
            case "Arrow": return "Drag from the tail to the arrow tip.";
            case "Text": return "Click where you want to add a text label.";
            case "Callout": return "Drag a box and add a note.";
            case "Step": return "Click to place the next numbered marker.";
            case "Freehand": return "Drag to draw a freehand line.";
            case "Crop": return "Drag the handles to frame the area you want to keep.";
            case "Resize": return "Drag a handle to change the image size.";
            case "Undo": return "Undo the last committed image edit.";
            case "Redo": return "Restore the last undone edit.";
            default: return "Drag on the image to apply " + tool.ToLowerInvariant() + ".";
        }
    }

    void SelectEditorTool(string name) {
        EndGeometry();
        selectedAnnotation = -1;
        selectedTool = name;
        preview.Cursor = name == MoveTool ? Cursors.Default : Cursors.Cross;
        ResetGeometryFrame();
        RefreshInspector();
        preview.Invalidate();
    }

    void InspectorButton(string label,Action run,bool primary = false) {
        var button = ActionButton(label,delegate { if (current != null) ActionSafe(run); },primary);
        button.AutoSize = false;
        button.Size = new Size(96,28);
        button.Margin = new Padding(0,0,4,4);
        toolOptions.Controls.Add(button);
        Hint(button,label);
    }

    void RefreshInspector() {
        foreach (var pair in tiles) { pair.Value.Selected = pair.Key == Tool; pair.Value.Invalidate(); }
        while (toolOptions.Controls.Count > 0) {
            Control control = toolOptions.Controls[0];
            toolOptions.Controls.Remove(control);
            if (control != lockRatio) control.Dispose();
        }
        toolTitle.Text = Tool;
        toolHelp.Text = ToolInstruction(Tool);
        UpdateLiveSize();
        properties.Visible = current != null;
        properties.Enabled = current != null;
        if (IsTransform) {
            if (Tool == "Resize") toolOptions.Controls.Add(lockRatio);
            InspectorButton("Apply",ApplyGeometry,true);
            InspectorButton("Reset",ResetGeometryFrame);
            if (Tool == "Resize") InspectorButton("Exact size",delegate { ResizeImage(); ResetGeometryFrame(); });
        } else if (new[] {"Arrow","Rectangle","Ellipse","Freehand","Text","Callout","Step","Highlight"}.Contains(Tool)) {
            var colors = new FlowLayoutPanel { Width = 165, Height = 32, WrapContents = false, Margin = Padding.Empty };
            foreach (Color color in new[] {Accent,Color.FromArgb(89,183,255),Color.FromArgb(98,221,166),Color.White}) {
                var swatch = (ForgeButton)ActionButton(color == mark ? "\u2713" : "",delegate { mark = color; RefreshInspector(); });
                swatch.AutoSize = false;
                swatch.MinimumSize = Size.Empty;
                swatch.Size = new Size(30,25);
                swatch.Swatch = color;
                swatch.Selected = color == mark;
                swatch.AccessibleName = color == Accent ? "Orange" : color == Color.White ? "White" : color.B > color.G ? "Blue" : "Green";
                colors.Controls.Add(swatch);
                Hint(swatch,"Set annotation color");
            }
            toolOptions.Controls.Add(colors);
            InspectorButton("Custom",delegate {
                using (var dialog = new ColorDialog { Color = mark }) {
                    if (dialog.ShowDialog(this) == DialogResult.OK) { mark = dialog.Color; RefreshInspector(); }
                }
            });
            if (Tool == "Step") InspectorButton("Restart #",delegate { stepNumber = 1; UpdateLiveSize(); });
            else if (Tool != "Highlight") {
                var width = new TrackBar { Minimum = 1, Maximum = 20, Value = lineWeight, Width = 160, Height = 30,
                    AutoSize = false, TickStyle = TickStyle.None, AccessibleName = "Stroke width or text size" };
                width.ValueChanged += delegate { lineWeight = width.Value; UpdateLiveSize(); };
                toolOptions.Controls.Add(width);
                Hint(width,"Adjust stroke width, or text size for Text and Callout.");
            }
        }
        var direction = new FlowLayoutPanel { Width = 169, Height = 72, Margin = new Padding(0,7,0,0) };
        AddOrientation(direction,"Left 90\u00B0",RotateFlipType.Rotate270FlipNone);
        AddOrientation(direction,"Right 90\u00B0",RotateFlipType.Rotate90FlipNone);
        AddOrientation(direction,"Flip H",RotateFlipType.RotateNoneFlipX);
        AddOrientation(direction,"Flip V",RotateFlipType.RotateNoneFlipY);
        toolOptions.Controls.Add(direction);
        InspectorButton("Read text",ExtractText);
    }

    void AddOrientation(FlowLayoutPanel row,string caption,RotateFlipType kind) {
        var button = ActionButton(caption,delegate {
            if (current == null) return;
            ActionSafe(delegate {
                EndGeometry();
                CommitGeometry(Rectangle.Empty,current.Size,kind);
                ResetGeometryFrame();
            });
        });
        button.AutoSize = false;
        button.Size = new Size(80,29);
        button.Margin = new Padding(0,0,4,4);
        row.Controls.Add(button);
        Hint(button,caption == "Flip H" ? "Flip horizontally" : caption == "Flip V" ? "Flip vertically" : caption.StartsWith("Left") ? "Rotate counterclockwise by 90 degrees" : "Rotate clockwise by 90 degrees");
    }

    Rectangle InsetImageBounds() {
        if (current == null) return Rectangle.Empty;
        int marginX = Tool == "Resize" ? Math.Max(22,preview.Width/6) : 22; int marginY = Tool == "Resize" ? Math.Max(22,preview.Height/6) : 22; return FitImage(current.Size,new Rectangle(marginX,marginY,Math.Max(1,preview.Width-2*marginX),Math.Max(1,preview.Height-2*marginY)));
    }

    internal static Rectangle FitImage(Size source,Rectangle area) {
        double ratio = Math.Min((double)area.Width/source.Width,(double)area.Height/source.Height);
        int w = Math.Max(1,(int)(source.Width*ratio)), h = Math.Max(1,(int)(source.Height*ratio));
        return new Rectangle(area.Left+(area.Width-w)/2,area.Top+(area.Height-h)/2,w,h);
    }

    void ResetGeometryFrame() {
        geometryPending = false;
        editFrame = IsTransform ? InsetImageBounds() : Rectangle.Empty;
        UpdateLiveSize();
        preview.Invalidate();
    }

    void EndGeometry() {
        dragHandle = -1;
        drawing = false;
        movingAnnotation = false;
        moveOffset = Point.Empty;
        if (preview.Capture) preview.Capture = false;
        ResetGeometryFrame();
    }

    Rectangle SourceCrop() {
        var fit = InsetImageBounds();
        int x = (int)Math.Round((editFrame.Left-fit.Left)*(double)current.Width/fit.Width);
        int y = (int)Math.Round((editFrame.Top-fit.Top)*(double)current.Height/fit.Height);
        int r = (int)Math.Round((editFrame.Right-fit.Left)*(double)current.Width/fit.Width);
        int b = (int)Math.Round((editFrame.Bottom-fit.Top)*(double)current.Height/fit.Height);
        return Rectangle.Intersect(Rectangle.FromLTRB(x,y,r,b),new Rectangle(Point.Empty,current.Size));
    }

    Size ResizeDimensions() {
        var fit = InsetImageBounds();
        int w = Math.Max(1,(int)Math.Round(editFrame.Width*(double)current.Width/fit.Width));
        int h = lockRatio.Checked ? Math.Max(1,(int)Math.Round(w*(double)current.Height/current.Width)) :
            Math.Max(1,(int)Math.Round(editFrame.Height*(double)current.Height/fit.Height));
        return new Size(w,h);
    }

    void UpdateLiveSize() {
        if (current == null) { liveSize.Text = ""; return; }
        var size = current.Size;
        if (geometryPending) size = Tool == "Crop" ? SourceCrop().Size : ResizeDimensions();
        liveSize.Text = Tool == "Step" ? "Next marker: " + stepNumber : size.Width + " \u00D7 " + size.Height + " px";
        if (!IsTransform && Tool != "Step" && Tool != "Redact" && Tool != "Blur" && Tool != "Pixelate" && Tool != MoveTool)
            liveSize.Text += "   \u00B7   " + lineWeight + " pt";
    }

    void ApplyGeometry() {
        if (!geometryPending || current == null || !IsTransform) return;
        if (Tool == "Crop") {
            var crop = SourceCrop();
            if (crop.Width < 1 || crop.Height < 1) return;
            CommitGeometry(crop,crop.Size);
        } else {
            Size size = ResizeDimensions();
            CommitGeometry(Rectangle.Empty,size);
        }
        ResetGeometryFrame();
    }

    internal static Bitmap ResampleImage(Bitmap source,Size size) {
        if (size.Width < 1 || size.Height < 1 || (long)size.Width*size.Height > 64000000)
            throw new ArgumentException("Enter a size up to 64 megapixels.");
        var image = new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb);
        try {
            using (var g = Graphics.FromImage(image))
            using (var attributes = new ImageAttributes()) {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(source,new Rectangle(Point.Empty,size),0,0,source.Width,source.Height,GraphicsUnit.Pixel,attributes);
            }
            return image;
        } catch { image.Dispose(); throw; }
    }

    static Point[] Handles(Rectangle r) {
        int cx = r.Left+r.Width/2, cy = r.Top+r.Height/2;
        return new[] { new Point(r.Left,r.Top),new Point(cx,r.Top),new Point(r.Right,r.Top),
            new Point(r.Right,cy),new Point(r.Right,r.Bottom),new Point(cx,r.Bottom),
            new Point(r.Left,r.Bottom),new Point(r.Left,cy) };
    }

    int HandleAt(Point point) {
        var handles = Handles(editFrame);
        for (int i=0;i<handles.Length;i++)
            if (Math.Abs(handles[i].X-point.X)<=9 && Math.Abs(handles[i].Y-point.Y)<=9) return i;
        return -1;
    }

    static bool HasLeft(int handle) { return handle == 0 || handle >= 6; }
    static bool HasRight(int handle) { return handle >= 2 && handle <= 4; }
    static bool HasTop(int handle) { return handle <= 2; }
    static bool HasBottom(int handle) { return handle >= 4 && handle <= 6; }

    static Rectangle DragBounds(Rectangle r,int handle,int dx,int dy,Rectangle limit,bool proportional) {
        int l=r.Left,t=r.Top,b=r.Bottom,rr=r.Right;
        if (HasLeft(handle)) l=Math.Max(limit.Left,Math.Min(rr-3,l+dx));
        if (HasRight(handle)) rr=Math.Min(limit.Right,Math.Max(l+3,rr+dx));
        if (HasTop(handle)) t=Math.Max(limit.Top,Math.Min(b-3,t+dy));
        if (HasBottom(handle)) b=Math.Min(limit.Bottom,Math.Max(t+3,b+dy));
        if (!proportional) return Rectangle.FromLTRB(l,t,rr,b);
        bool x = HasLeft(handle) || HasRight(handle), y = HasTop(handle) || HasBottom(handle);
        double scaleX=(double)(rr-l)/r.Width, scaleY=(double)(b-t)/r.Height;
        double scale=!x ? scaleY : !y ? scaleX : Math.Abs(scaleX-1)>Math.Abs(scaleY-1) ? scaleX : scaleY;
        double maxWidth = HasLeft(handle) ? r.Right-limit.Left : HasRight(handle) ? limit.Right-r.Left :
            2*Math.Min(r.Left+r.Width/2-limit.Left,limit.Right-r.Left-r.Width/2);
        double maxHeight = HasTop(handle) ? r.Bottom-limit.Top : HasBottom(handle) ? limit.Bottom-r.Top :
            2*Math.Min(r.Top+r.Height/2-limit.Top,limit.Bottom-r.Top-r.Height/2);
        scale=Math.Min(scale,Math.Min(maxWidth/r.Width,maxHeight/r.Height));
        int w=Math.Max(1,(int)Math.Round(r.Width*scale)),h=Math.Max(1,(int)Math.Round(r.Height*scale));
        return new Rectangle(HasLeft(handle) ? r.Right-w : HasRight(handle) ? r.Left : r.Left+(r.Width-w)/2,
            HasTop(handle) ? r.Bottom-h : HasBottom(handle) ? r.Top : r.Top+(r.Height-h)/2,w,h);
    }

    void PaintEditor(object sender,PaintEventArgs e) {
        if (current == null) return;
        if (IsTransform) {
            var fit = InsetImageBounds();
            e.Graphics.Clear(preview.BackColor);
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(preview.Image,Tool == "Resize" ? editFrame : fit);
            if (Tool == "Crop") {
                using (var dim = new Region(fit))
                using (var shade = new SolidBrush(Color.FromArgb(160,Background))) {
                    dim.Exclude(editFrame);
                    e.Graphics.FillRegion(shade,dim);
                }
            }
            using (var edge = new Pen(Accent,1)) e.Graphics.DrawRectangle(edge,editFrame);
            using (var border = new Pen(Accent)) foreach (Point pt in Handles(editFrame)) {
                e.Graphics.FillRectangle(Brushes.White,pt.X-4,pt.Y-4,8,8);
                e.Graphics.DrawRectangle(border,pt.X-4,pt.Y-4,8,8);
            }
            return;
        }
        if (Tool == MoveTool) { PaintAnnotationSelection(e.Graphics); return; }
        if (!drawing) return;
        var a = PreviewPoint(anchor);
        var b = PreviewPoint(tip);
        using (var pen = new Pen(mark,Math.Max(2,lineWeight))) {
            var box = CaptureSession.RegionBetween(a,b,preview.ClientRectangle);
            if (Tool == "Arrow") {
                using (var cap = new AdjustableArrowCap(3,4,true)) { pen.CustomEndCap=cap; e.Graphics.DrawLine(pen,a,b); }
            } else if (Tool == "Freehand" && strokes.Count > 1) e.Graphics.DrawLines(pen,strokes.Select(PreviewPoint).ToArray());
            else if (Tool == "Ellipse") e.Graphics.DrawEllipse(pen,box);
            else if (Tool != "Text" && Tool != "Step") { pen.DashStyle = DashStyle.Dash; e.Graphics.DrawRectangle(pen,box); }
        }
    }

    void EditorDown(object sender,MouseEventArgs e) {
        if (current == null || e.Button != MouseButtons.Left) return;
        if (Tool == MoveTool) { BeginAnnotationMove(e.Location); return; }
        if (IsTransform) {
            dragHandle = HandleAt(e.Location);
            if (dragHandle < 0) return;
            dragFrame = editFrame;
            dragOrigin = e.Location;
        } else {
            if (!PreviewBounds.Contains(e.Location)) return;
            drawing = true;
            anchor = tip = ImagePoint(e.Location);
            strokes.Clear();
            strokes.Add(anchor);
        }
        preview.Capture = true;
    }

    void EditorMove(object sender,MouseEventArgs e) {
        if (current == null) return;
        if (Tool == MoveTool) {
            if (movingAnnotation) UpdateAnnotationMove(e.Location);
            preview.Cursor = movingAnnotation || AnnotationAt(e.Location) >= 0 ? Cursors.SizeAll : Cursors.Default;
            return;
        }
        if (IsTransform) {
            int handle = dragHandle < 0 ? HandleAt(e.Location) : dragHandle;
            var cursors = new[] { Cursors.SizeNWSE,Cursors.SizeNS,Cursors.SizeNESW,Cursors.SizeWE,
                Cursors.SizeNWSE,Cursors.SizeNS,Cursors.SizeNESW,Cursors.SizeWE };
            preview.Cursor = handle < 0 ? Cursors.Default : cursors[handle];
            if (dragHandle < 0) return;
            var limit = Tool == "Crop" ? InsetImageBounds() :
                new Rectangle(9,9,Math.Max(1,preview.Width-18),Math.Max(1,preview.Height-18));
            editFrame = DragBounds(dragFrame,handle,e.X-dragOrigin.X,e.Y-dragOrigin.Y,limit,Tool == "Resize" && lockRatio.Checked);
            geometryPending = editFrame != InsetImageBounds();
            UpdateLiveSize();
        } else {
            preview.Cursor = Cursors.Cross;
            if (!drawing) return;
            tip = ImagePoint(e.Location);
            strokes.Add(tip);
        }
        preview.Invalidate();
    }

    void EditorUp(object sender,MouseEventArgs e) {
        if (e.Button != MouseButtons.Left) return;
        if (movingAnnotation) { FinishAnnotationMove(e.Location); return; }
        if (dragHandle >= 0) {
            EditorMove(sender,e);
            dragHandle = -1;
            preview.Capture = false;
            return;
        }
        if (!drawing) return;
        drawing = false;
        preview.Capture = false;
        tip = ImagePoint(e.Location);
        strokes.Add(tip);
        ActionSafe(delegate {
            string value = "";
            if (Tool == "Text" || Tool == "Callout") {
                value = Ask("Add " + Tool.ToLowerInvariant(),"Text","");
                if (string.IsNullOrWhiteSpace(value)) return;
            } else if (Tool == "Step") value = stepNumber.ToString();
            if (Tool == "Arrow" && anchor == tip) return;
            if (Tool == "Freehand" && !strokes.Any(point => point != anchor)) return;
            if (Tool != "Arrow" && Tool != "Freehand" && Tool != "Text" && Tool != "Step" && Tool != "Callout" &&
                (anchor.X == tip.X || anchor.Y == tip.Y)) return;
            var annotation = new Annotation { Tool = Tool, Text = value, Start = anchor, End = tip, Color = mark,
                Weight = lineWeight, Stage = editState.Geometry.Length, Canvas = current.Size,
                Points = Tool == "Freehand" ? new List<Point>(strokes) : null };
            Commit(new EditState { Annotations = editState.Annotations.Concat(new[] {annotation}).ToArray(), Geometry = editState.Geometry });
            if (Tool == "Step") { stepNumber++; UpdateLiveSize(); }
        });
        preview.Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys) {
        if (Tool == MoveTool && keys == Keys.Escape) {
            selectedAnnotation = -1; EndGeometry(); return true;
        }
        if (current != null && IsTransform && keys == Keys.Escape) { EndGeometry(); return true; }
        if (current != null && IsTransform && keys == Keys.Enter) { ActionSafe(ApplyGeometry); return true; }
        return base.ProcessCmdKey(ref message,keys);
    }

    sealed class ToolTile : Button {
        readonly string glyph;
        bool hovered, pressed;
        public bool Selected;
        static readonly Font GlyphFont = new Font("Segoe UI Symbol",16);
        public ToolTile(string name,string icon) {
            Text=name;
            glyph=icon;
            FlatStyle=FlatStyle.Flat;
            AccessibleName=name;
            Height = 45;
            Margin=new Padding(1,1,1,1);
            Cursor=Cursors.Hand;
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
        }
        protected override void OnMouseEnter(EventArgs e) { hovered=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { pressed = false; Invalidate(); base.OnMouseCaptureChanged(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { pressed = true; Invalidate(); } base.OnKeyDown(e); }
        protected override void OnKeyUp(KeyEventArgs e) { pressed = false; Invalidate(); base.OnKeyUp(e); }
        protected override void OnLostFocus(EventArgs e) { pressed = false; Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e) {
            e.Graphics.Clear(PanelColor);
            var bounds = new Rectangle(1,1,Width-3,Height-3);
            bool emphasis = Enabled && (Selected || hovered || pressed);
            Color fill = !Enabled ? PanelColor : pressed ? Background : Selected ? Color.FromArgb(72,52,40) : hovered ? Hover : Surface;
            Color tone = !Enabled ? Muted : Selected ? Ember : Ink;
            Color edge = Enabled && Selected ? Accent : Border;
            if (SystemInformation.HighContrast) {
                fill = emphasis ? SystemColors.Highlight : SystemColors.Control;
                tone = !Enabled ? SystemColors.GrayText : emphasis ? SystemColors.HighlightText : SystemColors.ControlText;
                edge = SystemColors.ControlText;
            }
            PaintPlate(e.Graphics,bounds,7,fill,edge);
            int glyphHeight = Height*53/100;
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(e.Graphics,glyph,GlyphFont,new Rectangle(0,1,Width,glyphHeight),tone,flags);
            TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(1,glyphHeight,Width-2,Height-glyphHeight-3),tone,flags);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(bounds,-3,-3),tone,fill);
        }
    }
}
