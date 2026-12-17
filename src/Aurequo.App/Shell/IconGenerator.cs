using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Aurequo.App.Shell;

/// <summary>
/// Generates the unified, multi-resolution (16px–256px) Aurequo brand AppIcon.ico
/// using standard 32-bit BI_RGB DIB BMP frames for <=48px (full Windows/GDI+/Taskbar/Tray compatibility)
/// and PNG-compressed 32-bit ARGB frames for 64–256px.
/// </summary>
public static class IconGenerator
{
    internal const string IconVersionMarker = "aurequo-fluent-v8";
    internal static readonly int[] IconSizes = [16, 20, 24, 32, 48, 64, 128, 256];

    public static void EnsureIconFile(string filePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string markerPath = filePath + ".ver";
            if (File.Exists(filePath)
                && File.Exists(markerPath)
                && string.Equals(File.ReadAllText(markerPath).Trim(), IconVersionMarker, StringComparison.Ordinal))
            {
                return;
            }

            byte[] icoBytes = BuildMultiResolutionIconBytes();
            string tempPath = $"{filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tempPath, icoBytes);
            File.Move(tempPath, filePath, overwrite: true);
            File.WriteAllText(markerPath, IconVersionMarker);
        }
        catch
        {
            // Best effort
        }
    }

    /// <summary>
    /// Builds a standard Windows multi-resolution <c>.ico</c> binary containing:
    /// - 32-bit BI_RGB BGRA DIB BMP + AND mask frames at 16, 20, 24, 32, 48 px (universal Win32/GDI/Explorer/Tray sharpness),
    /// - 32-bit ARGB PNG frames at 64, 128, 256 px.
    /// </summary>
    internal static byte[] BuildMultiResolutionIconBytes()
    {
        var frames = new List<(int Size, byte[] Payload)>(IconSizes.Length);
        foreach (int size in IconSizes)
        {
            byte[] payload = size <= 48
                ? RenderDibFrameBytes(size)
                : RenderPngFrameBytes(size);
            frames.Add((size, payload));
        }

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // ICONDIR (6 bytes)
        writer.Write((ushort)0); // Reserved
        writer.Write((ushort)1); // Type: 1 = Icon
        writer.Write((ushort)frames.Count);

        int dataOffset = 6 + (frames.Count * 16);
        foreach (var (size, payload) in frames)
        {
            byte dim = size >= 256 ? (byte)0 : (byte)size;
            writer.Write(dim); // bWidth
            writer.Write(dim); // bHeight
            writer.Write((byte)0); // bColorCount (0 for >= 8bpp)
            writer.Write((byte)0); // bReserved
            writer.Write((ushort)1); // wPlanes
            writer.Write((ushort)32); // wBitCount
            writer.Write((uint)payload.Length); // dwBytesInRes
            writer.Write((uint)dataOffset); // dwImageOffset
            dataOffset += payload.Length;
        }

        foreach (var (_, payload) in frames)
        {
            writer.Write(payload);
        }

        writer.Flush();
        return ms.ToArray();
    }

    /// <summary>
    /// Renders an anti-aliased 32-bit ARGB PNG frame at <paramref name="size"/> pixels.
    /// Smaller icon sizes (&lt;= 48px) are supersampled at 2× and bicubic-downsampled for crisp edges.
    /// </summary>
    internal static byte[] RenderPngFrameBytes(int size)
    {
        using var bmp = RenderNormalizedBitmap(size);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static byte[] RenderDibFrameBytes(int size)
    {
        using var bmp = RenderNormalizedBitmap(size);
        int xorStride = size * 4;
        int andStride = ((size + 31) / 32) * 4;
        int xorSize = xorStride * size;
        int andSize = andStride * size;

        using var ms = new MemoryStream(40 + xorSize + andSize);
        using var writer = new BinaryWriter(ms);

        // BITMAPINFOHEADER (40 bytes)
        writer.Write((uint)40);              // biSize
        writer.Write(size);                  // biWidth
        writer.Write(size * 2);              // biHeight (XOR + AND)
        writer.Write((ushort)1);             // biPlanes
        writer.Write((ushort)32);            // biBitCount
        writer.Write((uint)0);               // biCompression = BI_RGB
        writer.Write((uint)xorSize);         // biSizeImage
        writer.Write(0);                     // biXPelsPerMeter
        writer.Write(0);                     // biYPelsPerMeter
        writer.Write((uint)0);               // biClrUsed
        writer.Write((uint)0);               // biClrImportant

        // Bottom-up BGRA XOR bitmap
        byte[] andMask = new byte[andSize];
        for (int y = size - 1; y >= 0; y--)
        {
            int maskRowOffset = (size - 1 - y) * andStride;
            for (int x = 0; x < size; x++)
            {
                Color c = bmp.GetPixel(x, y);
                writer.Write(c.B);
                writer.Write(c.G);
                writer.Write(c.R);
                writer.Write(c.A);
                if (c.A < 128)
                {
                    andMask[maskRowOffset + (x / 8)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }

        writer.Write(andMask);
        writer.Flush();
        return ms.ToArray();
    }

    private static Bitmap RenderNormalizedBitmap(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 8);

        if (size <= 48)
        {
            int superSize = size * 2;
            using var superBmp = RenderBrandBitmap(superSize);
            var targetBmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(targetBmp))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(superBmp, new Rectangle(0, 0, size, size), new Rectangle(0, 0, superSize, superSize), GraphicsUnit.Pixel);
            }

            return targetBmp;
        }

        return RenderBrandBitmap(size);
    }

    private static Bitmap RenderBrandBitmap(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.Clear(Color.Transparent);

        float s = size;
        float pad = s * 0.0625f;
        float box = s - (pad * 2f);
        float radius = box * 0.27f;
        var cardRect = new RectangleF(pad, pad, box, box);

        using var cardPath = CreateRoundedRectPath(cardRect, radius);

        using (var bgBrush = new LinearGradientBrush(
            cardRect,
            Color.FromArgb(255, 0x37, 0x30, 0xA3),
            Color.FromArgb(255, 0x08, 0x91, 0xB2),
            45f))
        {
            bgBrush.WrapMode = WrapMode.TileFlipXY;
            bgBrush.InterpolationColors = new ColorBlend(3)
            {
                Colors =
                [
                    Color.FromArgb(255, 0x43, 0x38, 0xCA),
                    Color.FromArgb(255, 0x25, 0x63, 0xEB),
                    Color.FromArgb(255, 0x06, 0xB6, 0xD4)
                ],
                Positions = [0.0f, 0.52f, 1.0f]
            };
            g.FillPath(bgBrush, cardPath);
        }

        using (var glowBrush = new PathGradientBrush(cardPath))
        {
            glowBrush.CenterPoint = new PointF(cardRect.Left + box * 0.26f, cardRect.Top + box * 0.20f);
            glowBrush.CenterColor = Color.FromArgb(46, 255, 255, 255);
            glowBrush.SurroundColors = [Color.FromArgb(0, 255, 255, 255)];
            g.FillPath(glowBrush, cardPath);
        }

        float outerStroke = Math.Max(0.75f, s * 0.008f);
        using (var outerPen = new Pen(Color.FromArgb(48, 0x0F, 0x17, 0x2A), outerStroke))
        {
            g.DrawPath(outerPen, cardPath);
        }

        float inset = Math.Max(0.75f, s * 0.014f);
        var innerRect = RectangleF.Inflate(cardRect, -inset, -inset);
        using (var innerPath = CreateRoundedRectPath(innerRect, Math.Max(2f, radius - inset)))
        using (var innerPen = new Pen(Color.FromArgb(72, 255, 255, 255), Math.Max(0.75f, s * 0.012f)))
        {
            g.DrawPath(innerPen, innerPath);
        }

        float ScaleX(float u) => pad + (u / 24f) * box;
        float ScaleY(float v) => pad + (v / 24f) * box;

        using var prismPath = new GraphicsPath();
        prismPath.AddPolygon(new[]
        {
            new PointF(ScaleX(12.0f), ScaleY(4.7f)),
            new PointF(ScaleX(5.3f), ScaleY(18.9f)),
            new PointF(ScaleX(8.5f), ScaleY(18.9f)),
            new PointF(ScaleX(12.0f), ScaleY(10.6f)),
            new PointF(ScaleX(15.5f), ScaleY(18.9f)),
            new PointF(ScaleX(18.7f), ScaleY(18.9f))
        });

        using (var shadowPath = (GraphicsPath)prismPath.Clone())
        using (var translate = new Matrix())
        using (var shadowBrush = new SolidBrush(Color.FromArgb(36, 0x0F, 0x17, 0x2A)))
        {
            translate.Translate(0f, Math.Max(0.5f, s * 0.012f));
            shadowPath.Transform(translate);
            g.FillPath(shadowBrush, shadowPath);
        }

        using (var whiteBrush = new SolidBrush(Color.White))
        {
            g.FillPath(whiteBrush, prismPath);
        }

        float barX = ScaleX(9.2f);
        float barY = ScaleY(14.7f);
        float barW = ScaleX(14.8f) - barX;
        float barH = ScaleY(16.7f) - barY;
        using (var barPath = CreateRoundedRectPath(new RectangleF(barX, barY, barW, barH), barH * 0.45f))
        using (var barBrush = new LinearGradientBrush(
            new PointF(barX, barY),
            new PointF(barX + barW, barY),
            Color.FromArgb(255, 0xA5, 0xF3, 0xFC),
            Color.FromArgb(255, 0x38, 0xBD, 0xF8)))
        {
            barBrush.WrapMode = WrapMode.TileFlipXY;
            g.FillPath(barBrush, barPath);
        }

        return bmp;
    }

    private static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
    {
        float diameter = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
