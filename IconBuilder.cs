using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
class IconBuilder {
    static void Main(string[] args) {
        var sizes = new[] {16, 24, 32, 48, 64, 128, 256};
        var frames = sizes.Select(Render).ToArray();
        using (var writer = new BinaryWriter(File.Create(args[0]))) {
            writer.Write((short)0); writer.Write((short)1); writer.Write((short)sizes.Length);
            int offset = 6 + frames.Length * 16;
            for (int i = 0; i < frames.Length; i++) {
                writer.Write((byte)(sizes[i] % 256)); writer.Write((byte)(sizes[i] % 256));
                writer.Write((short)0); writer.Write((short)1); writer.Write((short)32);
                writer.Write(frames[i].Length); writer.Write(offset);
                offset += frames[i].Length;
            }
            foreach (var frame in frames) writer.Write(frame);
        }
    }
    static byte[] Render(int size) {
        using (var bitmap = new Bitmap(size, size))
        using (var g = Graphics.FromImage(bitmap))
        using (var path = new GraphicsPath())
        using (var bg = new LinearGradientBrush(new Rectangle(0,0,256,256), Color.FromArgb(47,52,63), Color.FromArgb(18,20,24), 62f))
        using (var corners = new Pen(Color.FromArgb(248,155,89), 13))
        using (var spark = new SolidBrush(Color.FromArgb(255,177,99)))
        using (var stream = new MemoryStream()) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size / 256f, size / 256f);
            path.AddArc(7,7,84,84,180,90); path.AddArc(165,7,84,84,270,90);
            path.AddArc(165,165,84,84,0,90); path.AddArc(7,165,84,84,90,90); path.CloseFigure();
            g.FillPath(bg,path);
            corners.LineJoin = LineJoin.Round;
            corners.StartCap = corners.EndCap = LineCap.Round;
            g.DrawLines(corners, new[] {new Point(58,96),new Point(58,58),new Point(96,58)});
            g.DrawLines(corners, new[] {new Point(160,58),new Point(198,58),new Point(198,96)});
            g.DrawLines(corners, new[] {new Point(58,160),new Point(58,198),new Point(96,198)});
            g.DrawLines(corners, new[] {new Point(160,198),new Point(198,198),new Point(198,160)});
            using (var scissors = new Pen(Color.FromArgb(236,242,250), 13)) {
                scissors.StartCap = scissors.EndCap = LineCap.Round;
                g.DrawLine(scissors, 101, 152, 160, 86);
                g.DrawLine(scissors, 155, 152, 96, 86);
                g.DrawEllipse(scissors, 75, 146, 32, 32);
                g.DrawEllipse(scissors, 150, 146, 32, 32);
            }
            g.FillEllipse(spark,122,115,12,12);
            bitmap.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }
    }
}
