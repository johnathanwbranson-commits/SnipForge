using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;

sealed class GuideStep {
    public readonly string Path;
    public string Caption = "";

    public GuideStep(string path) { Path = path; }
}

static class GuidePdf {
    public const int MaxSteps = 30;
    public const int MaxTitle = 120;
    public const int MaxCaption = 600;
    const int PageWidth = 612, PageHeight = 792, Margin = 42, BodyWidth = PageWidth - 2 * Margin;

    static uint ReadPngNumber(BinaryReader reader) {
        return ((uint)reader.ReadByte() << 24) | ((uint)reader.ReadByte() << 16) |
            ((uint)reader.ReadByte() << 8) | reader.ReadByte();
    }

    public static Bitmap LoadSnip(string path, int maxEdge) {
        try {
            using (var file = File.OpenRead(path))
            using (var reader = new BinaryReader(file)) {
                if (file.Length > 100L * 1024 * 1024 || reader.ReadUInt64() != 0x0A1A0A0D474E5089UL ||
                    ReadPngNumber(reader) != 13 || ReadPngNumber(reader) != 0x49484452)
                    throw new InvalidDataException();
                uint width = ReadPngNumber(reader), height = ReadPngNumber(reader);
                if (width == 0 || height == 0 || width > 16384 || height > 16384 || (ulong)width * height > 40000000)
                    throw new InvalidDataException();
                // GDI+ can open the first frame of an APNG as a still image. Check its chunks first.
                file.Position = 8;
                bool imageData = false;
                while (true) {
                    uint length = ReadPngNumber(reader), type = ReadPngNumber(reader);
                    if (length + 4L > file.Length - file.Position || type == 0x6163544C ||
                        type == 0x6663544C || type == 0x66644154)
                        throw new InvalidDataException();
                    file.Seek(length + 4L, SeekOrigin.Current);
                    if (type == 0x49444154) imageData = true;
                    if (type == 0x49454E44) {
                        if (length != 0 || !imageData || file.Position != file.Length) throw new InvalidDataException();
                        break;
                    }
                }
                file.Position = 0;
                using (var image = Image.FromStream(file,false,true)) {
                    if (image.RawFormat.Guid != ImageFormat.Png.Guid || image.Width != width || image.Height != height)
                        throw new InvalidDataException();
                    double scale = Math.Min(1, (double)maxEdge / Math.Max(width,height));
                    var bitmap = new Bitmap(Math.Max(1,(int)Math.Round(width * scale)),
                        Math.Max(1,(int)Math.Round(height * scale)),PixelFormat.Format24bppRgb);
                    try {
                        using (var g = Graphics.FromImage(bitmap)) {
                            g.Clear(Color.White);
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.DrawImage(image,new Rectangle(Point.Empty,bitmap.Size));
                        }
                        return bitmap;
                    } catch { bitmap.Dispose(); throw; }
                }
            }
        } catch (IOException ex) { throw SnipError(path,ex); }
          catch (InvalidDataException ex) { throw SnipError(path,ex); }
          catch (UnauthorizedAccessException ex) { throw SnipError(path,ex); }
          catch (ArgumentException ex) { throw SnipError(path,ex); }
          catch (OutOfMemoryException ex) { throw SnipError(path,ex); }
          catch (System.Runtime.InteropServices.ExternalException ex) { throw SnipError(path,ex); }
    }

    static IOException SnipError(string path, Exception cause) {
        return new IOException("Can't read " + Path.GetFileName(path) + " as a still PNG. It may be missing, damaged, animated, or too large.",cause);
    }

    public static Bitmap RenderPage(string title, string caption, Bitmap snip, int step, int count, int scale) {
        if (title.Length > MaxTitle || caption.Length > MaxCaption) throw new IOException("The guide text is too long.");
        var page = new Bitmap(PageWidth * scale,PageHeight * scale,PixelFormat.Format24bppRgb);
        try {
            using (var g = Graphics.FromImage(page))
            using (var heading = new Font("Segoe UI",22,FontStyle.Bold,GraphicsUnit.Pixel))
            using (var body = new Font("Segoe UI",14,FontStyle.Regular,GraphicsUnit.Pixel))
            using (var label = new Font("Segoe UI",12,FontStyle.Bold,GraphicsUnit.Pixel))
            using (var rule = new Pen(Color.FromArgb(216,225,219)))
            using (var ink = new SolidBrush(Color.FromArgb(25,37,32)))
            using (var muted = new SolidBrush(Color.FromArgb(63,88,75)))
            using (var format = new StringFormat(StringFormat.GenericDefault)) {
                g.ScaleTransform(scale,scale);
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                string name = string.IsNullOrWhiteSpace(title) ? "Untitled guide" : title.Trim();
                float titleHeight = TextHeight(g,name,heading,format);
                float captionHeight = TextHeight(g,caption,body,format);
                float imageTop = Margin + titleHeight + 45;
                float imageBottom = PageHeight - Margin - 6 - (captionHeight > 0 ? captionHeight + 20 : 0);
                if (titleHeight > 110 || imageBottom - imageTop < 110)
                    throw new IOException("Step " + step + " has too much text for a page. Shorten the title or caption.");
                g.DrawString(name,heading,ink,new RectangleF(Margin,Margin,BodyWidth,titleHeight),format);
                g.DrawString("STEP " + step + " OF " + count,label,muted,Margin,Margin + titleHeight + 8);
                g.DrawLine(rule,Margin,imageTop - 10,PageWidth - Margin,imageTop - 10);
                float ratio = Math.Min((float)BodyWidth / snip.Width,(imageBottom - imageTop) / snip.Height);
                float w = snip.Width * ratio, h = snip.Height * ratio;
                g.DrawImage(snip,new RectangleF((PageWidth - w) / 2,imageTop,w,h));
                if (captionHeight > 0)
                    g.DrawString(caption,body,ink,new RectangleF(Margin,imageTop + h + 20,BodyWidth,captionHeight),format);
            }
            return page;
        } catch { page.Dispose(); throw; }
    }

    static float TextHeight(Graphics g, string text, Font font, StringFormat format) {
        if (text.Length == 0) return 0;
        return (float)Math.Ceiling(g.MeasureString(text,font,new SizeF(BodyWidth,PageHeight),format).Height) + 3;
    }

    public static void Save(string destination, string title, IList<GuideStep> steps) {
        if (steps.Count == 0 || steps.Count > MaxSteps) throw new IOException("Choose between 1 and " + MaxSteps + " steps.");
        destination = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(destination),".pdf",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a filename ending in .pdf.");
        string temporary = Path.Combine(Path.GetDirectoryName(destination),".snipforge-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try {
            using (var output = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                created = true;
                WriteDocument(output,title,steps);
                output.Flush(true);
            }
            if (File.Exists(destination)) File.Replace(temporary,destination,null);
            else File.Move(temporary,destination);
            created = false;
        } finally {
            if (created) {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    static void WriteDocument(Stream output, string title, IList<GuideStep> steps) {
        // Each page uses three objects: the page, its drawing instructions, and the JPEG.
        var offsets = new List<long> { 0 };
        Write(output,"%PDF-1.4\n");
        byte[] binaryMarker = { 37, 226, 227, 207, 211, 10 };
        output.Write(binaryMarker,0,binaryMarker.Length);
        Begin(output,offsets);
        Write(output,"<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Begin(output,offsets);
        Write(output,"<< /Type /Pages /Count " + steps.Count + " /Kids [");
        for (int i = 0; i < steps.Count; i++) Write(output,(3 + i * 3) + " 0 R ");
        Write(output,"] >>\nendobj\n");

        for (int i = 0; i < steps.Count; i++) {
            int pageId = offsets.Count;
            Begin(output,offsets);
            Write(output,"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /XObject << /Im0 " +
                (pageId + 2) + " 0 R >> >> /Contents " + (pageId + 1) + " 0 R >>\nendobj\n");
            Begin(output,offsets);
            const string paint = "q\n612 0 0 792 0 0 cm\n/Im0 Do\nQ\n";
            Write(output,"<< /Length " + paint.Length + " >>\nstream\n" + paint + "endstream\nendobj\n");
            using (var snip = LoadSnip(steps[i].Path,1400))
            using (var page = RenderPage(title,steps[i].Caption,snip,i+1,steps.Count,2))
            using (var data = new MemoryStream())
            using (var options = new EncoderParameters(1)) {
                options.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,94L);
                var jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(),codec => codec.FormatID == ImageFormat.Jpeg.Guid);
                page.Save(data,jpeg,options);
                Begin(output,offsets);
                Write(output,"<< /Type /XObject /Subtype /Image /Width " + page.Width + " /Height " + page.Height +
                    " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + data.Length + " >>\nstream\n");
                data.WriteTo(output);
                Write(output,"\nendstream\nendobj\n");
            }
        }
        long xref = output.Position;
        Write(output,"xref\n0 " + offsets.Count + "\n0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
            Write(output,offsets[i].ToString("D10",CultureInfo.InvariantCulture) + " 00000 n \n");
        Write(output,"trailer\n<< /Size " + offsets.Count + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
    }

    static void Begin(Stream output, List<long> offsets) {
        int id = offsets.Count;
        offsets.Add(output.Position);
        Write(output,id + " 0 obj\n");
    }

    static void Write(Stream output, string value) {
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        output.Write(bytes,0,bytes.Length);
    }
}
