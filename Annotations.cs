using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

sealed partial class MainWindow {
    const string MoveTool = "Select/Move";
    Bitmap editorSource;
    EditState editState;
    int selectedAnnotation = -1;
    Point moveAnchor, moveOffset;
    bool movingAnnotation;

    sealed class Annotation {
        public string Tool, Text;
        public Point Start, End;
        public List<Point> Points;
        public Color Color;
        public int Weight, Stage;
        public Size Canvas;

        public Annotation Offset(Point delta) {
            var copy = (Annotation)MemberwiseClone();
            copy.Start.Offset(delta);
            copy.End.Offset(delta);
            if (Points != null) copy.Points = Points.Select(p => Point.Add(p,new Size(delta))).ToList();
            return copy;
        }

        public GraphicsPath Footprint(bool forHit = false, float tolerance = 0) {
            var path = new GraphicsPath(FillMode.Winding);
            var box = CaptureSession.RegionBetween(Start,End,new Rectangle(Point.Empty,Canvas));
            float stroke = Weight + 2*tolerance;
            switch (Tool) {
                case "Arrow":
                    if (Start != End) {
                        path.AddLine(Start,End);
                        Widen(path,stroke);
                        double angle = Math.Atan2(End.Y-Start.Y,End.X-Start.X);
                        float along = 5*Weight, across = 2*Weight+tolerance;
                        var basePoint = new PointF(End.X-along*(float)Math.Cos(angle),End.Y-along*(float)Math.Sin(angle));
                        var normal = new SizeF(-across*(float)Math.Sin(angle),across*(float)Math.Cos(angle));
                        path.SetMarkers();
                        path.AddPolygon(new[] { (PointF)End,PointF.Add(basePoint,normal),PointF.Subtract(basePoint,normal) });
                    }
                    break;
                case "Freehand":
                    if (Points.Count > 1 && Points.Any(p => p != Start)) {
                        path.AddLines(Points.ToArray());
                        Widen(path,stroke);
                    }
                    break;
                case "Rectangle":
                case "Ellipse":
                    if (Tool == "Rectangle") path.AddRectangle(box); else path.AddEllipse(box);
                    Widen(path,stroke);
                    break;
                case "Text":
                    using (var family = new FontFamily("Bahnschrift"))
                        path.AddString(Text,family,(int)FontStyle.Bold,Math.Max(12,Weight*4),Start,StringFormat.GenericDefault);
                    break;
                case "Step":
                case "Callout":
                    using (var pixel = new Bitmap(1,1))
                    using (var g = Graphics.FromImage(pixel))
                    using (var font = new Font("Segoe UI",Tool == "Step" ? Math.Max(15,Weight*3) : Math.Max(14,Weight*4),
                        Tool == "Step" ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel)) {
                        if (Tool == "Step") {
                            float diameter = Math.Max(29,g.MeasureString(Text,font).Width+10);
                            path.AddEllipse(Start.X-diameter/2,Start.Y-diameter/2,diameter,diameter);
                        } else {
                            box = CalloutBounds(g,font,Text,Start,box);
                            using (var rounded = Rounded(box,7)) path.AddPath(rounded,false);
                            path.AddPolygon(CalloutTail(box));
                        }
                    }
                    break;
                default: path.AddRectangle(box); break;
            }
            if (!forHit && path.PointCount == 0) path.AddRectangle(new Rectangle(Start,new Size(1,1)));
            return path;
        }

        static void Widen(GraphicsPath path,float width) {
            using (var pen = new Pen(Color.Black,width) { LineJoin = LineJoin.Round }) path.Widen(pen);
        }
    }

    sealed class GeometryEdit {
        public Size Before, After;
        public Rectangle Crop;
        public RotateFlipType? Orientation;

        public Matrix Mapping() {
            if (!Crop.IsEmpty) return new Matrix(1,0,0,1,-Crop.X,-Crop.Y);
            if (Orientation.HasValue) {
                switch (Orientation.Value) {
                    case RotateFlipType.Rotate90FlipNone: return new Matrix(0,1,-1,0,Before.Height,0);
                    case RotateFlipType.Rotate270FlipNone: return new Matrix(0,-1,1,0,0,Before.Width);
                    case RotateFlipType.RotateNoneFlipX: return new Matrix(-1,0,0,1,Before.Width,0);
                    case RotateFlipType.RotateNoneFlipY: return new Matrix(1,0,0,-1,0,Before.Height);
                }
            }
            return new Matrix((float)After.Width/Before.Width,0,0,(float)After.Height/Before.Height,0,0);
        }
    }

    sealed class EditState {
        public Annotation[] Annotations = new Annotation[0];
        public GeometryEdit[] Geometry = new GeometryEdit[0];

        public Matrix Mapping(int stage) {
            var result = new Matrix();
            foreach (var edit in Geometry.Skip(stage))
                using (var step = edit.Mapping()) result.Multiply(step,MatrixOrder.Append);
            return result;
        }
    }

    Bitmap RenderState(EditState state) {
        Bitmap image = editorSource.Clone(new Rectangle(Point.Empty,editorSource.Size),PixelFormat.Format32bppArgb);
        try {
            int nextAnnotation = 0;
            for (int stage = 0; stage <= state.Geometry.Length; stage++) {
                while (nextAnnotation < state.Annotations.Length && state.Annotations[nextAnnotation].Stage == stage) {
                    var annotation = state.Annotations[nextAnnotation++];
                    DrawAnnotation(image,annotation.Tool,annotation.Start,annotation.End,annotation.Points,annotation.Color,annotation.Text,annotation.Weight);
                }
                if (stage == state.Geometry.Length) break;
                var edit = state.Geometry[stage];
                if (edit.Orientation.HasValue) { image.RotateFlip(edit.Orientation.Value); continue; }
                Bitmap next = edit.Crop.IsEmpty ? ResampleImage(image,edit.After) : image.Clone(edit.Crop,PixelFormat.Format32bppArgb);
                image.Dispose();
                image = next;
            }
            return image;
        } catch { image.Dispose(); throw; }
    }

    void CommitGeometry(Rectangle crop,Size size,RotateFlipType? orientation = null) {
        var edit = new GeometryEdit { Before = current.Size, After = size, Crop = crop, Orientation = orientation };
        Commit(new EditState { Annotations = editState.Annotations, Geometry = editState.Geometry.Concat(new[] {edit}).ToArray() });
    }

    static PointF MapPoint(Matrix matrix,PointF point) {
        var points = new[] { point };
        matrix.TransformPoints(points);
        return points[0];
    }

    Point SourcePoint(Point canvasPoint) {
        using (var inverse = editState.Mapping(editState.Annotations[selectedAnnotation].Stage)) {
            inverse.Invert();
            return Point.Round(MapPoint(inverse,ImagePoint(canvasPoint)));
        }
    }

    int AnnotationAt(Point canvasPoint) {
        if (!PreviewBounds.Contains(canvasPoint)) return -1;
        var location = ImagePoint(canvasPoint);
        float pixels = Math.Min((float)PreviewBounds.Width/current.Width,(float)PreviewBounds.Height/current.Height);
        // Prefer actual ink before applying the screen-space tolerance for thin annotations.
        int exact = AnnotationAt(location,0);
        return exact >= 0 ? exact : AnnotationAt(location,4/pixels);
    }

    int AnnotationAt(PointF location,float tolerance) {
        for (int i = editState.Annotations.Length-1; i >= 0; i--) {
            var annotation = editState.Annotations[i];
            using (var mapping = editState.Mapping(annotation.Stage)) {
                var scale = mapping.Elements;
                float minScale = Math.Min(Math.Abs(scale[0])+Math.Abs(scale[1]),Math.Abs(scale[2])+Math.Abs(scale[3]));
                using (var path = annotation.Footprint(true,tolerance/minScale)) {
                    if (path.PointCount == 0) continue;
                    path.Transform(mapping);
                    if (path.IsVisible(location)) return i;
                    if (annotation.Tool == "Text" && tolerance > 0)
                        using (var pen = new Pen(Color.Black,2*tolerance))
                            if (path.IsOutlineVisible(location,pen)) return i;
                }
            }
        }
        return -1;
    }

    void BeginAnnotationMove(Point point) {
        selectedAnnotation = AnnotationAt(point);
        moveOffset = Point.Empty;
        movingAnnotation = selectedAnnotation >= 0;
        if (movingAnnotation) {
            moveAnchor = SourcePoint(point);
            preview.Capture = true;
        }
        preview.Invalidate();
    }

    void UpdateAnnotationMove(Point point) {
        var now = SourcePoint(point);
        var annotation = editState.Annotations[selectedAnnotation];
        using (var path = annotation.Footprint())
        using (var inverse = editState.Mapping(editState.Annotations[selectedAnnotation].Stage)) {
            inverse.Invert();
            var a = MapPoint(inverse,Point.Empty);
            var b = MapPoint(inverse,new Point(current.Width,current.Height));
            var visible = RectangleF.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
            var bounds = path.GetBounds();
            var source = new RectangleF(Point.Empty,annotation.Canvas);
            var movable = RectangleF.Intersect(bounds,visible);
            // Keep the initially visible footprint in the canvas and the full source footprint in the source image.
            moveOffset = new Point(
                ClampDelta(now.X-moveAnchor.X,bounds.Left,bounds.Right,movable.Left,movable.Right,visible.Left,visible.Right,source.Right),
                ClampDelta(now.Y-moveAnchor.Y,bounds.Top,bounds.Bottom,movable.Top,movable.Bottom,visible.Top,visible.Bottom,source.Bottom));
        }
        preview.Invalidate();
    }

    static int ClampDelta(int delta,float start,float end,float shownStart,float shownEnd,float viewStart,float viewEnd,float sourceEnd) {
        int min = Math.Min(0,(int)Math.Ceiling(Math.Max(-start,viewStart-shownStart)));
        int max = Math.Max(0,(int)Math.Floor(Math.Min(sourceEnd-end,viewEnd-shownEnd)));
        return Math.Max(min,Math.Min(max,delta));
    }

    void FinishAnnotationMove(Point point) {
        UpdateAnnotationMove(point);
        var offset = moveOffset;
        movingAnnotation = false;
        moveOffset = Point.Empty;
        preview.Capture = false;
        if (offset == Point.Empty) { preview.Invalidate(); return; }
        var annotations = (Annotation[])editState.Annotations.Clone();
        annotations[selectedAnnotation] = annotations[selectedAnnotation].Offset(offset);
        ActionSafe(delegate { Commit(new EditState { Annotations = annotations, Geometry = editState.Geometry }); });
    }

    void PaintAnnotationSelection(Graphics graphics) {
        if (selectedAnnotation < 0) return;
        using (var path = editState.Annotations[selectedAnnotation].Offset(moveOffset).Footprint())
        using (var mapping = editState.Mapping(editState.Annotations[selectedAnnotation].Stage)) {
            path.Transform(mapping);
            var bounds = path.GetBounds();
            var image = PreviewBounds;
            var outline = Rectangle.FromLTRB(
                image.X+(int)(bounds.Left*image.Width/current.Width),image.Y+(int)(bounds.Top*image.Height/current.Height),
                image.X+(int)Math.Ceiling(bounds.Right*image.Width/current.Width),image.Y+(int)Math.Ceiling(bounds.Bottom*image.Height/current.Height));
            outline.Inflate(3,3);
            var saved = graphics.Save();
            graphics.SetClip(image,CombineMode.Intersect);
            using (var shadow = new Pen(Color.Black,3)) graphics.DrawRectangle(shadow,outline);
            using (var edge = new Pen(Color.White) { DashStyle = DashStyle.Dash }) graphics.DrawRectangle(edge,outline);
            graphics.Restore(saved);
        }
    }
}
