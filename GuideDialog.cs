using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed partial class MainWindow {
    void OpenGuide() {
        using (var dialog = new GuideDialog(historyPath,HistoryFiles(),Icon,Background,PanelColor,Surface,Ink,Muted,Accent))
            dialog.ShowDialog(this);
    }
}

sealed class GuideDialog : Form {
    readonly ListBox captures = new ListBox { Name = "guideHistory", SelectionMode = SelectionMode.MultiExtended };
    readonly ListBox ordered = new ListBox { Name = "guideSteps" };
    readonly TextBox title = new TextBox { Name = "guideTitle", MaxLength = GuidePdf.MaxTitle };
    readonly TextBox caption = new TextBox { Name = "guideCaption", MaxLength = GuidePdf.MaxCaption,
        Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical };
    readonly PictureBox preview = new PictureBox { Name = "guidePreview", SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill };
    readonly Timer redraw = new Timer { Interval = 140 };
    readonly Label previewLabel, status;
    readonly Button add, inspect, remove, up, down, export;
    readonly List<GuideStep> steps = new List<GuideStep>();
    Bitmap source;
    bool updating, exporting, showingCapture;
    readonly string historyDirectory;
    readonly Color ink, muted;

    sealed class HistoryCapture {
        public readonly string Path;
        public HistoryCapture(string path) { Path = path; }
        public override string ToString() { return System.IO.Path.GetFileNameWithoutExtension(Path); }
    }

    public GuideDialog(string historyDirectory, IEnumerable<string> paths, Icon icon, Color background, Color panel, Color surface, Color ink, Color muted, Color accent) {
        this.historyDirectory = historyDirectory;
        this.ink = ink;
        this.muted = muted;
        Text = "Guide maker";
        Name = "guideMaker";
        Icon = icon;
        Font = new Font("Segoe UI",9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96,96);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(990,640);
        MinimumSize = new Size(830,580);
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = background;
        ForeColor = ink;

        var layout = Grid(1,3);
        layout.Padding = new Padding(16);
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,76));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,67));
        Controls.Add(layout);

        var header = Grid(1,2);
        header.RowStyles.Add(new RowStyle(SizeType.Absolute,33));
        header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var heading = LabelFor("Guide maker",ink);
        heading.Font = new Font(Font.FontFamily,17,FontStyle.Bold);
        header.Controls.Add(heading,0,0);
        var titleRow = Grid(2,1);
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,91));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        titleRow.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
        titleRow.Controls.Add(LabelFor("Guide &title",muted),0,0);
        StyleInput(title,"Guide title",surface);
        title.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        title.Text = "Untitled guide";
        titleRow.Controls.Add(title,1,0);
        header.Controls.Add(titleRow,0,1);
        layout.Controls.Add(header,0,0);

        var columns = Grid(3,1);
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,29));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,34));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,37));
        layout.Controls.Add(columns,0,1);

        var historyPanel = Card(panel,4,30,42);
        historyPanel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        historyPanel.RowStyles.Add(new RowStyle(SizeType.Absolute,78));
        historyPanel.Controls.Add(LabelFor("Capture &history",accent),0,0);
        historyPanel.Controls.Add(LabelFor("Select multiple snips with Ctrl or Shift.",muted),0,1);
        StyleInput(captures,"Capture history",surface);
        foreach (var path in paths.OrderByDescending(p => p,StringComparer.Ordinal))
            captures.Items.Add(new HistoryCapture(path));
        historyPanel.Controls.Add(captures,0,2);
        add = MainWindow.ActionButton("&Add selected",AddSelected);
        inspect = MainWindow.ActionButton("Pre&view snip",ShowCapture);
        historyPanel.Controls.Add(Buttons(add,inspect),0,3);
        columns.Controls.Add(historyPanel,0,0);

        var stepsPanel = Card(panel,6,30,42);
        stepsPanel.RowStyles[1] = new RowStyle(SizeType.Percent,100);
        stepsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute,74));
        stepsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute,28));
        stepsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute,100));
        stepsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute,4));
        stepsPanel.Controls.Add(LabelFor("Ordered &steps",accent),0,0);
        StyleInput(ordered,"Ordered guide steps",surface);
        stepsPanel.Controls.Add(ordered,0,1);
        up = MainWindow.ActionButton("Move &up",delegate { MoveStep(-1); });
        down = MainWindow.ActionButton("Move &down",delegate { MoveStep(1); });
        remove = MainWindow.ActionButton("&Remove",RemoveStep);
        stepsPanel.Controls.Add(Buttons(up,down,remove),0,2);
        stepsPanel.Controls.Add(LabelFor("Step &caption",muted),0,3);
        StyleInput(caption,"Step caption",surface);
        stepsPanel.Controls.Add(caption,0,4);
        columns.Controls.Add(stepsPanel,1,0);

        var previewPanel = Card(panel,2,30,40);
        previewPanel.RowStyles[1] = new RowStyle(SizeType.Percent,100);
        previewLabel = LabelFor("Letter page preview",accent);
        previewPanel.Controls.Add(previewLabel,0,0);
        preview.AccessibleName = "Preview of the selected guide page";
        previewPanel.Controls.Add(preview,0,1);
        columns.Controls.Add(previewPanel,2,0);

        var footer = Grid(1,2);
        footer.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
        status = LabelFor(captures.Items.Count == 0 ? "Capture history is empty. Save a snip to start a guide." :
            "Select snips from capture history and add them to your guide.",muted);
        status.Name = "guideStatus";
        status.AccessibleName = "Guide status";
        status.AutoEllipsis = true;
        footer.Controls.Add(status,0,0);
        export = MainWindow.ActionButton("&Export PDF...",Export,true);
        var close = MainWindow.ActionButton("Close",delegate { Close(); });
        CancelButton = close;
        var actions = Buttons(close,export);
        actions.FlowDirection = FlowDirection.RightToLeft;
        footer.Controls.Add(actions,0,1);
        layout.Controls.Add(footer,0,2);

        captures.SelectedIndexChanged += delegate {
            UpdateButtons();
            if (showingCapture) ShowCapture();
        };
        ordered.Enter += delegate { if (showingCapture) LoadStep(); };
        caption.Enter += delegate { if (showingCapture) LoadStep(); };
        captures.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Enter && add.Enabled) {
                add.PerformClick();
                e.SuppressKeyPress = true;
            }
        };
        ordered.SelectedIndexChanged += delegate { if (!updating) LoadStep(); };
        ordered.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Delete && remove.Enabled) {
                remove.PerformClick();
                e.SuppressKeyPress = true;
            }
        };
        title.TextChanged += delegate { SchedulePreview(); };
        caption.TextChanged += delegate {
            if (updating || ordered.SelectedIndex < 0) return;
            steps[ordered.SelectedIndex].Caption = caption.Text;
            SchedulePreview();
        };
        redraw.Tick += delegate { DrawPreview(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) { if (exporting) e.Cancel = true; };
        ActiveControl = captures;
        previewLabel.Text = "Page preview appears here";
        UpdateButtons();
    }

    static TableLayoutPanel Grid(int columns, int rows) {
        return new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, RowCount = rows, Margin = Padding.Empty };
    }

    static TableLayoutPanel Card(Color color, int rows, int first, int second) {
        var card = Grid(1,rows);
        card.Margin = new Padding(4,0,4,0);
        card.Padding = new Padding(10);
        card.BackColor = color;
        card.RowStyles.Add(new RowStyle(SizeType.Absolute,first));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute,second));
        return card;
    }

    static Label LabelFor(string text, Color color) {
        return new Label { Text = text, Dock = DockStyle.Fill, ForeColor = color, TextAlign = ContentAlignment.MiddleLeft };
    }

    static FlowLayoutPanel Buttons(params Button[] buttons) {
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        row.Controls.AddRange(buttons);
        return row;
    }

    void StyleInput(Control input, string name, Color surface) {
        input.Dock = DockStyle.Fill;
        input.BackColor = surface;
        input.ForeColor = ink;
        input.AccessibleName = name;
        var box = input as TextBox;
        if (box != null) box.BorderStyle = BorderStyle.FixedSingle;
        var list = input as ListBox;
        if (list != null) {
            list.BorderStyle = BorderStyle.FixedSingle;
            list.IntegralHeight = false;
            list.HorizontalScrollbar = true;
        }
    }

    void ShowStatus(string text, bool error = false) {
        status.Text = text;
        status.ForeColor = error ? ink : muted;
    }

    void UpdateButtons() {
        int index = ordered.SelectedIndex;
        add.Enabled = captures.SelectedItems.Count > 0 && steps.Count < GuidePdf.MaxSteps;
        inspect.Enabled = captures.SelectedItems.Count == 1;
        remove.Enabled = caption.Enabled = index >= 0;
        up.Enabled = index > 0;
        down.Enabled = index >= 0 && index < steps.Count - 1;
        export.Enabled = steps.Count > 0 && !exporting;
    }

    void AddSelected() {
        var selected = captures.SelectedItems.Cast<HistoryCapture>().Where(capture =>
            !steps.Any(step => string.Equals(step.Path,capture.Path,StringComparison.OrdinalIgnoreCase))).ToArray();
        if (steps.Count + selected.Length > GuidePdf.MaxSteps) {
            ShowStatus("A guide can contain up to " + GuidePdf.MaxSteps + " steps.",true);
            return;
        }

        int first = steps.Count, skipped = 0;
        string lastError = null;
        foreach (var capture in selected) {
            try {
                using (GuidePdf.LoadSnip(capture.Path,32)) { }
                steps.Add(new GuideStep(capture.Path));
            } catch (IOException ex) { skipped++; lastError = ex.Message; }
        }
        if (steps.Count > first) {
            RefreshSteps(first);
            ordered.Focus();
        }
        if (skipped > 0) ShowStatus(skipped + " skipped. " + lastError,true);
        else if (steps.Count == first) ShowStatus("The selected snips are already in the guide.");
    }

    void RefreshSteps(int selected) {
        updating = true;
        ordered.BeginUpdate();
        try {
            ordered.Items.Clear();
            for (int i = 0; i < steps.Count; i++)
                ordered.Items.Add((i + 1) + ". " + Path.GetFileNameWithoutExtension(steps[i].Path));
            ordered.SelectedIndex = selected;
        } finally { ordered.EndUpdate(); updating = false; }
        LoadStep();
    }

    void MoveStep(int delta) {
        int index = ordered.SelectedIndex;
        var step = steps[index];
        steps.RemoveAt(index);
        steps.Insert(index + delta,step);
        RefreshSteps(index + delta);
        if (!(delta < 0 ? up : down).Enabled) {
            var reverse = delta < 0 ? down : up;
            if (!reverse.Focus()) ordered.Focus();
        }
    }

    void RemoveStep() {
        int index = ordered.SelectedIndex;
        steps.RemoveAt(index);
        RefreshSteps(Math.Min(index,steps.Count - 1));
        if (steps.Count == 0) captures.Focus();
    }

    void ShowCapture() {
        if (captures.SelectedItems.Count != 1) { LoadStep(); return; }
        redraw.Stop();
        showingCapture = true;
        previewLabel.Text = "History snip preview";
        SetPreview(null);
        try { SetPreview(GuidePdf.LoadSnip(((HistoryCapture)captures.SelectedItem).Path,680)); }
        catch (IOException ex) { ShowStatus(ex.Message,true); }
    }

    void LoadStep() {
        showingCapture = false;
        if (source != null) { source.Dispose(); source = null; }
        int index = ordered.SelectedIndex;
        updating = true;
        caption.Text = index < 0 ? "" : steps[index].Caption;
        updating = false;
        UpdateButtons();
        ShowStatus(steps.Count == 0 ? "Add a snip to preview your first page." :
            steps.Count + (steps.Count == 1 ? " step" : " steps") + " | One US Letter page per step");
        if (index >= 0) {
            try { source = GuidePdf.LoadSnip(steps[index].Path,680); }
            catch (IOException ex) { ShowStatus(ex.Message,true); }
        }
        DrawPreview();
    }

    void SchedulePreview() {
        if (source == null || showingCapture) return;
        redraw.Stop();
        redraw.Start();
    }

    void SetPreview(Image image) {
        var old = preview.Image;
        preview.Image = image;
        if (old != null) old.Dispose();
    }

    void DrawPreview() {
        redraw.Stop();
        SetPreview(null);
        int index = ordered.SelectedIndex;
        previewLabel.Text = index < 0 ? "Page preview appears here" : "Page preview  " + (index + 1) + " / " + steps.Count;
        if (source == null) return;
        try {
            SetPreview(GuidePdf.RenderPage(title.Text,steps[index].Caption,source,index + 1,steps.Count,1));
            if (status.Text.StartsWith("Step ",StringComparison.Ordinal))
                ShowStatus(steps.Count + " | One US Letter page per step");
        } catch (IOException ex) { ShowStatus(ex.Message,true); }
    }

    async void Export() {
        using (var picker = new SaveFileDialog { Title = "Export guide as PDF", Filter = "PDF document (*.pdf)|*.pdf",
            DefaultExt = "pdf", AddExtension = true, FileName = "Guide.pdf", RestoreDirectory = true }) {
            if (picker.ShowDialog(this) == DialogResult.OK) await ExportTo(picker.FileName);
        }
    }

    internal async Task ExportTo(string destination) {
        string name = title.Text;
        var snapshot = steps.Select(step => new GuideStep(step.Path) { Caption = step.Caption }).ToArray();
        exporting = true;
        Controls[0].Enabled = false;
        UseWaitCursor = true;
        ShowStatus("Exporting " + snapshot.Length + " pages...");
        try {
            string historyPrefix = Path.GetFullPath(historyDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (Path.GetFullPath(destination).StartsWith(historyPrefix,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a location outside capture history.");
            await Task.Run(() => GuidePdf.Save(destination,name,snapshot));
            ShowStatus("Exported " + Path.GetFileName(destination) + ".");
        } catch (IOException ex) { ExportError(ex); }
          catch (UnauthorizedAccessException ex) { ExportError(ex); }
          catch (ArgumentException ex) { ExportError(ex); }
          catch (System.Runtime.InteropServices.ExternalException ex) { ExportError(ex); }
          catch (System.Security.SecurityException ex) { ExportError(ex); }
          catch (NotSupportedException ex) { ExportError(ex); }
        finally {
            exporting = false;
            Controls[0].Enabled = true;
            UseWaitCursor = false;
            UpdateButtons();
            export.Focus();
        }
    }
    void ExportError(Exception error) { ShowStatus("Export failed. " + error.Message,true); }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            redraw.Dispose();
            if (source != null) source.Dispose();
            if (preview.Image != null) preview.Image.Dispose();
        }
        base.Dispose(disposing);
    }
}
