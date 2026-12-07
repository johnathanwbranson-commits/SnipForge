using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

sealed partial class MainWindow {
    readonly Stack<EditState> undo = new Stack<EditState>(), redo = new Stack<EditState>();
    readonly List<Point> strokes = new List<Point>();
    readonly TextBox search = new TextBox();
    readonly CheckBox favorites = new FilterToggle { Text = "Favorites", AutoSize = true, Appearance = System.Windows.Forms.Appearance.Button, FlatStyle = FlatStyle.Flat, BackColor = PanelColor, ForeColor = Ink };
    readonly Dictionary<string, Bitmap> thumbnails = new Dictionary<string, Bitmap>();
    readonly FlowLayoutPanel editor = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
    readonly System.Threading.EventWaitHandle exitSignal;
    FlowLayoutPanel nav;
    Form toolbar;
    bool compactNavigation;

    string selectedTool = "Arrow";
    string activeHistory;
    Button deleteHistory, clearHistory;
    bool loadingHistory;
    Point anchor, tip;
    bool drawing;
    Color mark = Accent;

    bool recordRegistered;
    int recordId = 3;
    uint registeredRecordModifiers;
    Keys registeredRecordKey;
    void RestoreRegion(Preferences previous) {
        UnregisterHotKey(Handle,hotkeyId);
        registered = false;
        RegisterShortcut(previous);
    }
    bool RegisterRecordShortcut(Preferences next) {
        if (next.RecordKey == Keys.None) {
            if (recordRegistered) UnregisterHotKey(Handle,recordId);
            recordRegistered = false;
            return true;
        }
        if (recordRegistered && registeredRecordModifiers == next.Modifiers && registeredRecordKey == next.RecordKey) return true;
        int candidate = recordId == 3 ? 4 : 3;
        if (!RegisterHotKey(Handle,candidate,next.Modifiers | 0x4000,(uint)next.RecordKey)) return false;
        if (recordRegistered) UnregisterHotKey(Handle,recordId);
        recordId = candidate; recordRegistered = true;
        registeredRecordKey = next.RecordKey; registeredRecordModifiers = next.Modifiers;
        return true;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    void EnableDarkCaption() {
        int enabled = 1;
        DwmSetWindowAttribute(Handle,20,ref enabled,4);
    }

    void BuildStudio(TableLayoutPanel grid) {
        nav = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 200, Padding = new Padding(12,10,10,6),
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = PanelColor };
        Controls.Add(nav); Shown += delegate { EnableDarkCaption(); };
        nav.SendToBack();
        NavGroup("Capture",true);
        Nav("Region", delegate { BeginCapture(); });
        Nav("Window", delegate { CaptureOther("Window", 0); });
        Nav("Full screen", delegate { CaptureOther("Screen", 0); });
        Nav("Delayed capture", ChooseDelay);
        Nav("Scrolling capture", delegate { CaptureOther("Scroll", 0); });
        NavGroup("Screen tools");
        Nav("Record screen", ToggleRecording);
        Nav("Quick toolbar", ShowToolbar);
        NavGroup("Preferences");
        Nav("Settings", EditSettings);
        Nav("Appearance", Appearance);
        nav.FontChanged += delegate { LayoutNavigation(); };
        Shown += delegate { LayoutNavigation(); };
        editor.WrapContents = true;
        editor.Padding = new Padding(0,5,0,5);
        grid.RowCount = 5;

        grid.Controls.Add(editor, 0, 1);

    }

    void NavGroup(string title,bool first = false) {
        nav.Controls.Add(new Label { Text = title, AutoSize = true, ForeColor = Ink,
            Font = new Font("Segoe UI",9.5f,FontStyle.Bold), Margin = new Padding(4,first ? 1 : 10,0,5) });
    }

    void Nav(string label, Action action) {
        var button = (ForgeButton)ActionButton(label, delegate { ActionSafe(action); }, label == "Region");
        button.AutoSize = false;
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Font = new Font("Segoe UI Semibold",9.5f);
        button.Enter += delegate { nav.ScrollControlIntoView(button); };
        nav.Controls.Add(button);
    }

    void LayoutNavigation() {
        var buttons = nav.Controls.OfType<ForgeButton>().ToArray();
        if (buttons.Length == 0) return;
        using (var graphics = nav.CreateGraphics()) {
            float scale = graphics.DpiX/96f;
            int gutter = (int)Math.Ceiling(SystemInformation.VerticalScrollBarWidth*scale);
            int inset = (int)Math.Ceiling((compactNavigation ? 10 : 13)*scale);
            nav.SuspendLayout();
            nav.Padding = new Padding(inset,scale > 1 ? inset : 10,inset,6);
            foreach (var button in buttons) button.Padding = new Padding(inset,0,inset,0);
            int contentWidth = Math.Max((int)Math.Ceiling((compactNavigation ? 146 : 166)*scale),
                buttons.Max(button => TextRenderer.MeasureText(graphics,button.Text,button.Font,Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width)+2*inset+4);
            nav.Width = contentWidth+nav.Padding.Horizontal+gutter;
            foreach (var button in buttons) {
                int textHeight = TextRenderer.MeasureText(graphics,button.Text,button.Font,Size.Empty,TextFormatFlags.SingleLine).Height;
                button.Size = new Size(contentWidth,textHeight+(int)Math.Ceiling((compactNavigation ? 10 : 16)*scale));
                button.Margin = new Padding(0,0,0,compactNavigation ? 3 : 5);
            }
            nav.ResumeLayout(true);
            // FlowLayoutPanel can undercount the final row when vertical scrolling is active.
            var last = buttons[buttons.Length-1];
            nav.AutoScrollMinSize = new Size(0,last.Bottom-nav.AutoScrollPosition.Y+nav.Padding.Bottom);
        }
    }

    void DrawEmptyCanvas(object sender,PaintEventArgs e) {
        if (current != null) return;
        var area = preview.ClientRectangle;
        int x = area.Width/2, y = area.Height/2;
        var frame = new Rectangle(x-23,y-48,46,34);
        if (area.Height >= 115) {
            PaintPlate(e.Graphics,frame,7,PanelColor,Border);
            using (var pen = new Pen(Accent,2)) {
                e.Graphics.DrawLines(pen,new[] {new Point(x-13,y-22),new Point(x-5,y-31),new Point(x+1,y-25),new Point(x+7,y-34),new Point(x+14,y-25)});
            }
        }
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        using (var heading = new Font(Font,FontStyle.Bold))
            TextRenderer.DrawText(e.Graphics,"No capture open",heading,new Rectangle(0,y-9,area.Width,24),Ink,flags);
        TextRenderer.DrawText(e.Graphics,"Choose Region to start a capture.",Font,new Rectangle(0,y+16,area.Width,22),Muted,flags);
    }
    void ActionSafe(Action action) {
        try { action(); }
        catch (Exception ex) { SetStatus(ex.Message); if (!Visible) { capturing = false; ShowWindow(); } }
    }
    string Tool { get { return selectedTool; } }
    Rectangle PreviewBounds {
        get {
            double ratio = Math.Min((double)preview.Width/current.Width,(double)preview.Height/current.Height);
            int w = Math.Max(1,(int)(current.Width*ratio)), h = Math.Max(1,(int)(current.Height*ratio));
            return new Rectangle((preview.Width-w)/2,(preview.Height-h)/2,w,h);
        }
    }
    Point ImagePoint(Point p) {
        var r = PreviewBounds;
        return new Point(Math.Max(0,Math.Min(current.Width,(int)((p.X-r.X)*(double)current.Width/r.Width))),
            Math.Max(0,Math.Min(current.Height,(int)((p.Y-r.Y)*(double)current.Height/r.Height))));
    }
    Point PreviewPoint(Point p) {
        var r = PreviewBounds;
        return new Point(r.X+(int)(p.X*(double)r.Width/current.Width),r.Y+(int)(p.Y*(double)r.Height/current.Height));
    }
    static Bitmap RenderEdit(Bitmap source, string tool, Point start, Point end, List<Point> path, Color color, string text, int weight = 4) {
        var box = CaptureSession.RegionBetween(start,end,new Rectangle(Point.Empty,source.Size));
        if (tool == "Crop") return box.Width > 1 && box.Height > 1 ? source.Clone(box,PixelFormat.Format32bppArgb) : null;
        bool area = tool != "Arrow" && tool != "Freehand" && tool != "Text" && tool != "Step" && tool != "Callout";
        if (area && (box.Width < 1 || box.Height < 1)) return null;
        var image = new Bitmap(source);
        try {
            DrawAnnotation(image,tool,start,end,path,color,text,weight);
            return image;
        } catch { image.Dispose(); throw; }
    }

    static void DrawAnnotation(Bitmap image,string tool,Point start,Point end,List<Point> path,Color color,string text,int weight) {
        var box = CaptureSession.RegionBetween(start,end,new Rectangle(Point.Empty,image.Size));
        if (tool == "Blur" || tool == "Pixelate") {
            DrawSamplingEffect(image,box,tool == "Blur");
            return;
        }
        using (var g = Graphics.FromImage(image))
        using (var pen = new Pen(color, Math.Max(1, weight)))
        using (var solid = new SolidBrush(color)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            switch (tool) {
                case "Arrow":
                    using (var cap = new AdjustableArrowCap(4,5,true)) { pen.CustomEndCap = cap; g.DrawLine(pen,start,end); }
                    break;
                case "Rectangle": g.DrawRectangle(pen,box); break;
                case "Ellipse": g.DrawEllipse(pen,box); break;
                case "Freehand": if (path.Count > 1) { pen.LineJoin = LineJoin.Round; g.DrawLines(pen,path.ToArray()); } break;
                case "Highlight":
                    using (var tint = new SolidBrush(Color.FromArgb(95,color))) g.FillRectangle(tint,box);
                    break;
                case "Redact":
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.FillRectangle(Brushes.Black,box); break;
                case "Step":
                    using (var font = new Font("Segoe UI",Math.Max(15,weight*3),FontStyle.Bold,GraphicsUnit.Pixel))
                    using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                        float diameter = Math.Max(29,g.MeasureString(text,font).Width+10);
                        var badge = new RectangleF(start.X-diameter/2,start.Y-diameter/2,diameter,diameter);
                        g.FillEllipse(solid,badge);
                        g.DrawString(text,font,color.GetBrightness()>0.55f ? Brushes.Black : Brushes.White,badge,center);
                    }
                    break;
                case "Callout":
                    using (var font = new Font("Segoe UI",Math.Max(14,weight*4),GraphicsUnit.Pixel)) {
                        var rect = CalloutBounds(g,font,text,start,box);
                        if (rect.Width < 18 || rect.Height < 18) break;
                        using (var bubble = Rounded(rect,7)) g.FillPath(solid,bubble);
                        g.FillPolygon(solid,CalloutTail(rect));
                        g.DrawString(text,font,color.GetBrightness()>0.55f ? Brushes.Black : Brushes.White,Rectangle.Inflate(rect,-8,-5));
                    }
                    break;
                case "Text":
                    using (var font = new Font("Bahnschrift", Math.Max(12,weight*4),FontStyle.Bold,GraphicsUnit.Pixel))
                        g.DrawString(text,font,solid,start);
                    break;
            }
        }
    }

    static Rectangle CalloutBounds(Graphics g,Font font,string text,Point start,Rectangle box) {
        if (box.Width >= 34 && box.Height >= 26) return box;
        var measured = g.MeasureString(text,font,240);
        return new Rectangle(start.X,start.Y,(int)measured.Width+24,(int)measured.Height+18);
    }

    static Point[] CalloutTail(Rectangle rect) {
        return new[] { new Point(rect.Left+10,rect.Bottom-2), new Point(rect.Left+24,rect.Bottom-2),
            new Point(rect.Left+8,rect.Bottom+10) };
    }

    static void DrawSamplingEffect(Bitmap image,Rectangle box,bool blur) {
        int block = blur ? 12 : 20;
        using (var small = new Bitmap(Math.Max(1,box.Width/block),Math.Max(1,box.Height/block)))
        using (var attributes = new ImageAttributes()) {
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            using (var scale = Graphics.FromImage(small)) {
                scale.CompositingMode = CompositingMode.SourceCopy;
                scale.InterpolationMode = InterpolationMode.HighQualityBicubic;
                scale.DrawImage(image,new Rectangle(Point.Empty,small.Size),box.X,box.Y,box.Width,box.Height,GraphicsUnit.Pixel,attributes);
            }
            using (var g = Graphics.FromImage(image)) {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = blur ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.SetClip(box);
                g.DrawImage(small,box,0,0,small.Width,small.Height,GraphicsUnit.Pixel,attributes);
            }
        }
    }

    void Commit(EditState state) {
        var image = RenderState(state);
        undo.Push(editState);
        if (undo.Count > 10) {
            var recent = undo.ToArray(); undo.Clear();
            for (int i = 9; i >= 0; i--) undo.Push(recent[i]);
        }
        redo.Clear(); editState = state; ReplaceEditingImage(image);
    }
    void Travel(Stack<EditState> from, Stack<EditState> to) {
        if (from.Count == 0) return;
        var image = RenderState(from.Peek());
        to.Push(editState);
        editState = from.Pop();
        selectedAnnotation = -1;
        ReplaceEditingImage(image);
    }
    void UpdatePreviewImage() {
        var display = current == null ? null : new Bitmap(current);
        var previous = preview.Image;
        preview.Image = display;
        if (previous != null) previous.Dispose();
    }
    void ReplaceEditingImage(Bitmap image) {
        var old = current;
        current = image;
        old.Dispose();
        UpdatePreviewImage(); ResetGeometryFrame();
        SetStatus(image.Width + " × " + image.Height + " px · Copy or save to export your edits.");
    }
    void ResetEditor() {
        activeHistory = null;
        stepNumber = 1;
        selectedAnnotation = -1;
        editState = new EditState();
        undo.Clear();
        redo.Clear();
        editor.Enabled = current != null;
        EndGeometry();
        RefreshInspector();
    }
    void ResizeImage() {
        string value = Ask("Resize image","Width × height in pixels",current.Width + " x " + current.Height);
        if (value == null) return;
        var parts = value.Split('x','X','×');
        int width,height;
        if (parts.Length != 2 || !int.TryParse(parts[0],out width) || !int.TryParse(parts[1],out height) ||
            width < 1 || height < 1 || (long)width*height > 64000000)
            throw new ArgumentException("Enter a valid width and height, up to 64 megapixels.");
        CommitGeometry(Rectangle.Empty,new Size(width,height));
    }
    string Ask(string title, string label, string value) {
        using (var form = new Form { Text = title, Font = Font, BackColor = PanelColor, ForeColor = Ink,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(420,155),
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false }) {
            var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(15), FlowDirection = FlowDirection.TopDown, WrapContents = false };
            var field = new TextBox { Text = value, Width = 380, BackColor = Background, ForeColor = Ink };
            var ok = ActionButton("Continue", delegate { form.DialogResult = DialogResult.OK; }, true);
            var cancel = ActionButton("Cancel", delegate { form.DialogResult = DialogResult.Cancel; });
            var row = new FlowLayoutPanel { Width = 380, Height = 40 };
            row.Controls.AddRange(new Control[] { ok,cancel });
            stack.Controls.AddRange(new Control[] { new Label { Text = label, AutoSize = true }, field,row });
            form.Controls.Add(stack); form.AcceptButton = ok; form.CancelButton = cancel; form.ActiveControl = field;
            field.SelectAll();
            return form.ShowDialog(this) == DialogResult.OK ? field.Text : null;
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint = "SendMessageW",CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr SendCueBanner(IntPtr window,int message,IntPtr parameter,string text);

    void BuildHistory(Panel panel) {
        var filter = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, BackColor = PanelColor };
        filter.Controls.Add(new Label { Text = "History", Width = 54, Height = 31, Font = new Font(Font,FontStyle.Bold), AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft, ForeColor = Ink });
        search.Width = 78;
        search.Margin = new Padding(2,6,6,0);
        search.BorderStyle = BorderStyle.FixedSingle;
        search.BackColor = Surface;
        search.ForeColor = Ink;
        search.AccessibleName = "Search capture history";
        search.HandleCreated += delegate { SendCueBanner(search.Handle,0x1501,IntPtr.Zero,"Search"); };
        filter.Controls.Add(search);
        var guide = ActionButton("&Guide",delegate { ActionSafe(OpenGuide); });
        guide.Name = "historyGuide";
        guide.Margin = new Padding(0,0,3,3);
        filter.Controls.Add(guide);
        Hint(guide,"Build a PDF guide from saved snips.");
        Hint(search,"Search by date, filename, or text extracted from a capture.");
        favorites.Margin = new Padding(0,0,6,0);
        filter.Controls.Add(favorites);
        var star = ActionButton("Star",delegate { ActionSafe(ToggleFavorite); });
        star.AccessibleName = "Star capture";
        Hint(star,"Toggle the star on the selected capture.");
        filter.Controls.Add(star);
        var previous = Caption("\u2039","Previous captures",delegate { ((HistoryStrip)history).ScrollBy(-3); });
        var next = Caption("\u203A","Next captures",delegate { ((HistoryStrip)history).ScrollBy(3); });
        previous.Size = next.Size = new Size(25,32);
        filter.Controls.Add(previous); filter.Controls.Add(next);
        deleteHistory = ActionButton("Delete",delegate { ActionSafe(DeleteSelectedHistory); });
        clearHistory = ActionButton("Clear history",delegate { ActionSafe(ConfirmClearHistory); });
        filter.Controls.Add(deleteHistory);
        filter.Controls.Add(clearHistory);
        Hint(deleteHistory,"Delete the selected capture from history.");
        Hint(previous,"Scroll left through capture history."); Hint(next,"Scroll right through capture history.");
        panel.Controls.Add(filter);
        history.BringToFront();
        history.DrawMode = DrawMode.OwnerDrawFixed;
        history.MultiColumn = true;
        history.ColumnWidth = 154;
        history.ItemHeight = 76;
        history.DrawItem += DrawHistory;
        search.TextChanged += delegate { ReloadHistory(); };
        favorites.CheckedChanged += delegate { ReloadHistory(); };
        Hint(history,"Select a capture to open it. Use the mouse wheel or arrow buttons to browse.");
    }
    string[] HistoryFiles() {
        return Directory.GetFiles(historyPath,"*.png").Where(path =>
            string.Equals(Path.GetExtension(path),".png",StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    void DeleteSelectedHistory() {
        var item = history.SelectedItem as HistoryItem;
        if (item != null) DeleteHistoryEntries(new[] {item.Path});
    }

    void ConfirmClearHistory() {
        var paths = HistoryFiles();
        if (paths.Length == 0) return;
        if (MessageBox.Show(this,"Delete all captures from SnipForge history, including captures hidden by filters?",
            "Clear capture history",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            DeleteHistoryEntries(paths);
    }

    void DeleteHistoryEntries(string[] paths) {
        var directory = new DirectoryInfo(historyPath);
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The history folder is redirected. History was not deleted.");
        int deleted = 0;
        string error = null;
        foreach (string path in paths) {
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),directory.FullName,StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetExtension(path),".png",StringComparison.OrdinalIgnoreCase))
                continue;
            try {
                File.Delete(path+".star");
                File.Delete(path+".txt");
                File.Delete(path);
                if (string.Equals(activeHistory,path,StringComparison.OrdinalIgnoreCase)) activeHistory = null;
                deleted++;
            } catch (IOException ex) { error = ex.Message; }
              catch (UnauthorizedAccessException ex) { error = ex.Message; }
        }
        history.ClearSelected();
        ReloadHistory(false);
        SetStatus(deleted + (deleted == 1 ? " capture deleted from history." : " captures deleted from history.") +
            (error == null ? "" : " Some captures could not be deleted. " + error));
    }

    void VisibleHistoryClear() {
        history.Items.Clear();
        foreach (var thumbnail in thumbnails.Values) thumbnail.Dispose();
        thumbnails.Clear();
    }
    void AddHistory(string path) {
        bool star = File.Exists(path+".star");
        if (favorites.Checked && !star) return;
        var date = File.GetLastWriteTime(path); string label = date.ToString("MMM d  h:mm tt");
        string query = search.Text.Trim();
        if (query.Length > 0 && label.IndexOf(query,StringComparison.OrdinalIgnoreCase) < 0 && date.ToString("yyyy-MM-dd").IndexOf(query,StringComparison.OrdinalIgnoreCase) < 0 &&
            Path.GetFileName(path).IndexOf(query,StringComparison.OrdinalIgnoreCase) < 0) {
            if (!File.Exists(path+".txt") || File.ReadAllText(path+".txt").IndexOf(query,StringComparison.OrdinalIgnoreCase) < 0) return;
        }
        history.Items.Add(new HistoryItem { Path = path, Label = (star ? "★ " : "") + label });
    }
    void DrawHistory(object sender, DrawItemEventArgs e) {
        if (e.Index < 0) {
            TextRenderer.DrawText(e.Graphics,"No captures to show",Font,history.ClientRectangle,Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        var item = (HistoryItem)history.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        bool highContrast = SystemInformation.HighContrast;
        Color fill = selected ? (highContrast ? SystemColors.Highlight : Hover) : Surface;
        Color text = highContrast ? (selected ? SystemColors.HighlightText : SystemColors.ControlText) : Ink;
        PaintPlate(e.Graphics,Rectangle.Inflate(e.Bounds,-5,-3),7,fill,selected ? Accent : Border);
        Bitmap thumbnail;
        if (!thumbnails.TryGetValue(item.Path,out thumbnail)) {
            try {
                using (var source = Image.FromFile(item.Path)) {
                    double scale = Math.Min(124.0/source.Width,51.0/source.Height);
                    thumbnail = new Bitmap(source,Math.Max(1,(int)(source.Width*scale)),Math.Max(1,(int)(source.Height*scale)));
                }
            } catch (Exception) { thumbnail = null; }
            if (thumbnail != null && thumbnails.Count >= 100) {
                string key = thumbnails.Keys.First();
                if (thumbnails[key] != null) thumbnails[key].Dispose();
                thumbnails.Remove(key);
            }
            if (thumbnail != null) thumbnails.Add(item.Path,thumbnail);
        }
        if (thumbnail != null) e.Graphics.DrawImageUnscaled(thumbnail,e.Bounds.X+(e.Bounds.Width-thumbnail.Width)/2,e.Bounds.Y+5);
        TextRenderer.DrawText(e.Graphics,item.Label,Font,new Rectangle(e.Bounds.X+7,e.Bounds.Y+54,Math.Max(1,e.Bounds.Width-14),20),
            text,TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if ((e.State & DrawItemState.Focus) != 0) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(e.Bounds,-8,-5),text,fill);
    }
    void ToggleFavorite() {
        if (activeHistory == null) return;
        var path = activeHistory+".star";
        if (File.Exists(path)) File.Delete(path); else File.WriteAllText(path,"");
        ReloadHistory();
    }
    void Appearance() {
        using (var form = new Form { Text = "Appearance", BackColor = PanelColor, ForeColor = Ink,
            Font = Font, ClientSize = new Size(384,194), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false }) {
            var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), FlowDirection = FlowDirection.TopDown, WrapContents = false };
            var compact = new CheckBox { Text = "Compact navigation", AutoSize = true, Checked = nav.Width < 170 };
            var charcoal = new CheckBox { Text = "Near-black canvas", AutoSize = true, Checked = preview.BackColor == Background };
            var saveAppearance = ActionButton("Save appearance",delegate {
                File.WriteAllLines(Path.Combine(Path.GetDirectoryName(settingsPath),"appearance.txt"),
                    new[] { compact.Checked ? "Yes" : "No", charcoal.Checked ? "Charcoal" : "Forest" });
                ApplyAppearance(compact.Checked,charcoal.Checked);
                form.DialogResult = DialogResult.OK;
            },true);
            var cancel = ActionButton("Cancel",delegate { form.DialogResult = DialogResult.Cancel; });
            var buttons = new FlowLayoutPanel { Width = 335, Height = 42, Margin = new Padding(0,14,0,0) };
            buttons.Controls.AddRange(new Control[] { saveAppearance,cancel });
            stack.Controls.AddRange(new Control[] { compact,charcoal,buttons });
            form.Controls.Add(stack);
            form.AcceptButton = saveAppearance; form.CancelButton = cancel;
            form.ShowDialog(this);
        }
    }
    void LoadAppearance() {
        var path = Path.Combine(Path.GetDirectoryName(settingsPath),"appearance.txt");
        if (!File.Exists(path)) return;
        var lines = File.ReadAllLines(path);
        ApplyAppearance(lines.Length > 0 && lines[0] == "Yes",lines.Length > 1 && lines[1] == "Charcoal");
    }
    void ApplyAppearance(bool compact,bool charcoal) {
        compactNavigation = compact;
        LayoutNavigation();
        preview.BackColor = charcoal ? Background :
            SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(22,33,29);
    }
    void ShowToolbar() {
        if (toolbar == null) {
            toolbar = new Form { Text = "SnipForge Quick Capture", Icon = appIcon, TopMost = true, ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedToolWindow, ClientSize = new Size(465,55), BackColor = PanelColor, ForeColor = Ink, Font = Font };
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8,8,0,0), WrapContents = false };
            row.Controls.Add(ActionButton("Region",BeginCapture,true));
            row.Controls.Add(ActionButton("Window",delegate { CaptureOther("Window",0); }));
            row.Controls.Add(ActionButton("Full screen",delegate { CaptureOther("Screen",0); }));
            row.Controls.Add(ActionButton("Record",ToggleRecording));
            toolbar.Controls.Add(row); ApplyHints(toolbar);
            toolbar.FormClosing += delegate(object sender, FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; toolbar.Hide(); } };
        }
        Hide(); toolbar.Show(); toolbar.Activate();
    }
    void HideToolbar() { if (toolbar != null) toolbar.Hide(); }
    void DisposeStudio() {
        undo.Clear(); redo.Clear(); VisibleHistoryClear();
        if (editorSource != null) editorSource.Dispose();
        if (toolbar != null) toolbar.Dispose();
        DisposeMedia(); if (exitSignal != null) exitSignal.Dispose();
    }
}
