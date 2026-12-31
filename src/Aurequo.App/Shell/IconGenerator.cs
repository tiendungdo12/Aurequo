using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Aurequo.Core.Models;
using Microsoft.UI.Reactor;

namespace Aurequo.App.Shell;

/// <summary>
/// Generates the unified, multi-resolution (16px–256px) Aurequo brand AppIcon.ico
/// with distinct Dark (deep graphite card) and Light (warm cream paper card) variants
/// plus optional seasonal micro-charms (New Year 4-point sparkle, Vietnamese Tết Hoa Mai),
/// using standard 32-bit BI_RGB DIB BMP frames for <=48px (full Windows/GDI+/Taskbar/Tray compatibility)
/// and PNG-compressed 32-bit ARGB frames for 64–256px.
/// </summary>
public static class IconGenerator
{
    internal const string IconVersionMarker = "aurequo-plugin-skill-v11";
    internal static readonly int[] IconSizes = [16, 20, 24, 32, 48, 64, 128, 256];

    public static void EnsureIconFile(
        string filePath,
        SeasonalThemeKind seasonalKind = SeasonalThemeKind.None,
        bool isDark = true)
    {
        try
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string themeTag = isDark ? "dark" : "light";
            string expectedMarker = $"{IconVersionMarker}-{themeTag}-{seasonalKind}";
            string markerPath = filePath + ".ver";
            if (File.Exists(filePath)
                && File.Exists(markerPath)
                && string.Equals(File.ReadAllText(markerPath).Trim(), expectedMarker, StringComparison.Ordinal))
            {
                return;
            }

            byte[] icoBytes = BuildMultiResolutionIconBytes(seasonalKind, isDark);
            string tempPath = $"{filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tempPath, icoBytes);
            File.Move(tempPath, filePath, overwrite: true);
            File.WriteAllText(markerPath, expectedMarker);
        }
        catch
        {
            // Best effort
        }
    }

    /// <summary>
    /// Resolves (and generates if missing or outdated) a writable on-disk <c>.ico</c> path for
    /// (<paramref name="seasonalKind"/>, <paramref name="isDark"/>) so <c>AppWindow.SetIcon</c> and
    /// <c>WindowIcon.FromPath</c> work cleanly in both unpackaged runs and read-only MSIX Store installations.
    /// </summary>
    public static string ResolveSeasonalIconPath(
        SeasonalThemeKind seasonalKind,
        bool isDark = true,
        string? fallbackDefaultIconPath = null,
        string? cacheDirectoryOverride = null)
    {
        string cacheDir = !string.IsNullOrWhiteSpace(cacheDirectoryOverride)
            ? cacheDirectoryOverride
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Aurequo",
                "cache",
                "icons");

        string themeSuffix = isDark ? "dark" : "light";
        string fileName = seasonalKind switch
        {
            SeasonalThemeKind.NewYear => $"AppIcon-{themeSuffix}-newyear.ico",
            SeasonalThemeKind.LunarNewYear => $"AppIcon-{themeSuffix}-tet.ico",
            _ => $"AppIcon-{themeSuffix}.ico"
        };

        string targetPath = Path.Combine(cacheDir, fileName);
        EnsureIconFile(targetPath, seasonalKind, isDark);

        if (File.Exists(targetPath))
        {
            return targetPath;
        }

        return !string.IsNullOrWhiteSpace(fallbackDefaultIconPath)
            ? fallbackDefaultIconPath
            : targetPath;
    }

    /// <summary>
    /// Builds a Reactor <see cref="WindowIcon"/> matching (<paramref name="seasonalKind"/>, <paramref name="isDark"/>)
    /// for the System Tray.
    /// </summary>
    public static WindowIcon BuildSeasonalWindowIcon(
        SeasonalThemeKind seasonalKind,
        bool isDark = true,
        string? fallbackDefaultIconPath = null,
        string? cacheDirectoryOverride = null)
    {
        try
        {
            string path = ResolveSeasonalIconPath(seasonalKind, isDark, fallbackDefaultIconPath, cacheDirectoryOverride);
            if (File.Exists(path))
            {
                return WindowIcon.FromPath(path);
            }
        }
        catch
        {
            // Fall through to in-memory ICO bytes
        }

        return WindowIcon.FromBytes(BuildMultiResolutionIconBytes(seasonalKind, isDark));
    }

    /// <summary>
    /// Builds a standard Windows multi-resolution <c>.ico</c> binary containing:
    /// - 32-bit BI_RGB BGRA DIB BMP + AND mask frames at 16, 20, 24, 32, 48 px (universal Win32/GDI/Explorer/Tray sharpness),
    /// - 32-bit ARGB PNG frames at 64, 128, 256 px.
    /// </summary>
    internal static byte[] BuildMultiResolutionIconBytes(
        SeasonalThemeKind seasonalKind = SeasonalThemeKind.None,
        bool isDark = true)
    {
        var frames = new List<(int Size, byte[] Payload)>(IconSizes.Length);
        foreach (int size in IconSizes)
        {
            byte[] payload = size <= 48
                ? RenderDibFrameBytes(size, seasonalKind, isDark)
                : RenderPngFrameBytes(size, seasonalKind, isDark);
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
    internal static byte[] RenderPngFrameBytes(
        int size,
        SeasonalThemeKind seasonalKind = SeasonalThemeKind.None,
        bool isDark = true)
    {
        using var bmp = RenderNormalizedBitmap(size, seasonalKind, isDark);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static byte[] RenderDibFrameBytes(int size, SeasonalThemeKind seasonalKind, bool isDark)
    {
        using var bmp = RenderNormalizedBitmap(size, seasonalKind, isDark);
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

    private static Bitmap RenderNormalizedBitmap(int size, SeasonalThemeKind seasonalKind, bool isDark)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 8);

        if (size <= 48)
        {
            int superSize = size * 2;
            using var superBmp = RenderBrandBitmap(superSize, seasonalKind, isDark);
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

        return RenderBrandBitmap(size, seasonalKind, isDark);
    }

    private static Bitmap RenderBrandBitmap(int size, SeasonalThemeKind seasonalKind, bool isDark)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.Clear(Color.Transparent);

        float k = size / 256f;
        RectangleF R(float x, float y, float w, float h) => new(x * k, y * k, w * k, h * k);

        // 1. Subtle drop shadow + SKILL.md card (deep graphite slate in Dark Mode; warm cream paper in Light Mode)
        var pageRect = R(44, 18, 168, 162);
        var shadowRect = R(44, 24, 168, 162);
        using (var shadowPath = CreateRoundedRectPath(shadowRect, 30f * k))
        using (var shadowBrush = new SolidBrush(isDark
            ? Color.FromArgb(90, 0x02, 0x06, 0x17)
            : Color.FromArgb(46, 0x0F, 0x17, 0x2A)))
        {
            g.FillPath(shadowBrush, shadowPath);
        }

        using (var pagePath = CreateRoundedRectPath(pageRect, 30f * k))
        using (var pageBrush = new LinearGradientBrush(
            pageRect,
            isDark ? Color.FromArgb(255, 0x2C, 0x39, 0x4E) : Color.FromArgb(255, 0xFF, 0xFD, 0xF8),
            isDark ? Color.FromArgb(255, 0x12, 0x18, 0x24) : Color.FromArgb(255, 0xE2, 0xD9, 0xC8),
            45f))
        {
            pageBrush.WrapMode = WrapMode.TileFlipXY;
            g.FillPath(pageBrush, pagePath);
            using var rimPen = new Pen(
                isDark ? Color.FromArgb(190, 0x64, 0x74, 0x8B) : Color.FromArgb(115, 0x47, 0x55, 0x69),
                Math.Max(0.85f, 4.5f * k));
            g.DrawPath(rimPen, pagePath);
        }

        // 2. Warm coral-orange Skill spark badge + 4-point star
        var badgeRect = R(68, 42, 52, 52);
        using (var badgePath = CreateRoundedRectPath(badgeRect, 16f * k))
        using (var badgeBrush = new LinearGradientBrush(
            badgeRect,
            isDark ? Color.FromArgb(255, 0xFD, 0xBA, 0x74) : Color.FromArgb(255, 0xFB, 0x92, 0x3C),
            isDark ? Color.FromArgb(255, 0xEA, 0x58, 0x0C) : Color.FromArgb(255, 0xC2, 0x41, 0x0C),
            45f))
        {
            badgeBrush.WrapMode = WrapMode.TileFlipXY;
            g.FillPath(badgeBrush, badgePath);
        }

        using (var starPath = new GraphicsPath())
        using (var starBrush = new SolidBrush(Color.FromArgb(255, 0xFF, 0xFB, 0xEB)))
        {
            starPath.AddPolygon(new[]
            {
                new PointF(94f * k, 53f * k),
                new PointF(98.5f * k, 64.5f * k),
                new PointF(110f * k, 69f * k),
                new PointF(98.5f * k, 73.5f * k),
                new PointF(94f * k, 85f * k),
                new PointF(89.5f * k, 73.5f * k),
                new PointF(78f * k, 69f * k),
                new PointF(89.5f * k, 64.5f * k)
            });
            g.FillPath(starBrush, starPath);
        }

        // 3. Clean document lines on SKILL.md card
        void FillPill(float x, float y, float w, float h, Color color)
        {
            var rect = R(x, y, w, h);
            using var path = CreateRoundedRectPath(rect, (h * 0.5f) * k);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, path);
        }

        FillPill(134, 52, 54, 12, isDark ? Color.FromArgb(255, 0xE2, 0xE8, 0xF0) : Color.FromArgb(255, 0x1E, 0x29, 0x3B));
        FillPill(134, 74, 40, 10, isDark ? Color.FromArgb(255, 0x94, 0xA3, 0xB8) : Color.FromArgb(255, 0x64, 0x74, 0x8B));
        FillPill(68, 112, 120, 11, isDark ? Color.FromArgb(255, 0x64, 0x74, 0x8B) : Color.FromArgb(255, 0x94, 0xA3, 0xB8));
        FillPill(68, 134, 88, 11, isDark ? Color.FromArgb(255, 0x64, 0x74, 0x8B) : Color.FromArgb(255, 0x94, 0xA3, 0xB8));

        // 4. Metallic USB-C connector neck entering bottom edge
        var neckRect = R(104, 152, 48, 28);
        using (var neckPath = CreateRoundedRectPath(neckRect, 9f * k))
        using (var neckBrush = new LinearGradientBrush(
            neckRect,
            isDark ? Color.FromArgb(255, 0x64, 0x74, 0x8B) : Color.FromArgb(255, 0xE2, 0xE8, 0xF0),
            isDark ? Color.FromArgb(255, 0x33, 0x41, 0x55) : Color.FromArgb(255, 0x94, 0xA3, 0xB8),
            90f))
        {
            neckBrush.WrapMode = WrapMode.TileFlipXY;
            g.FillPath(neckBrush, neckPath);
            using var neckPen = new Pen(
                isDark ? Color.FromArgb(145, 0x94, 0xA3, 0xB8) : Color.FromArgb(115, 0x47, 0x55, 0x69),
                Math.Max(0.5f, 2.5f * k));
            g.DrawPath(neckPen, neckPath);
        }
        FillPill(116, 160, 24, 6, isDark ? Color.FromArgb(255, 0x0F, 0x17, 0x2A) : Color.FromArgb(255, 0x47, 0x55, 0x69));

        // 5. Cobalt-blue MCP Plug housing + glowing golden sync LED
        var plugRect = R(70, 176, 116, 60);
        using (var plugPath = CreateRoundedRectPath(plugRect, 24f * k))
        using (var plugBrush = new LinearGradientBrush(
            plugRect,
            isDark ? Color.FromArgb(255, 0x60, 0xA5, 0xFA) : Color.FromArgb(255, 0x3B, 0x82, 0xF6),
            isDark ? Color.FromArgb(255, 0x1E, 0x3A, 0x8A) : Color.FromArgb(255, 0x1E, 0x3A, 0x8A),
            45f))
        {
            plugBrush.WrapMode = WrapMode.TileFlipXY;
            g.FillPath(plugBrush, plugPath);
            using var plugPen = new Pen(
                isDark ? Color.FromArgb(140, 0x93, 0xC5, 0xFD) : Color.FromArgb(95, 0x0F, 0x17, 0x2A),
                Math.Max(0.75f, 3.2f * k));
            g.DrawPath(plugPen, plugPath);
        }

        var ledRect = R(108, 201, 40, 12);
        using (var ledPath = CreateRoundedRectPath(ledRect, 6f * k))
        using (var ledBrush = new LinearGradientBrush(
            ledRect,
            isDark ? Color.FromArgb(255, 0xFE, 0xF9, 0xC3) : Color.FromArgb(255, 0xFD, 0xE0, 0x47),
            isDark ? Color.FromArgb(255, 0xF5, 0x9E, 0x0B) : Color.FromArgb(255, 0xD9, 0x77, 0x06),
            0f))
        {
            ledBrush.WrapMode = WrapMode.TileFlipXY;
            g.FillPath(ledBrush, ledPath);
        }

        // 6. Optional seasonal micro-charm docked cleanly at top-right (visible at 16px-256px)
        if (seasonalKind != SeasonalThemeKind.None)
        {
            DrawSeasonalMicroCharm(g, k, seasonalKind);
        }

        return bmp;
    }

    private static void DrawSeasonalMicroCharm(Graphics g, float k, SeasonalThemeKind seasonalKind)
    {
        float cx = 204f * k;
        float cy = 50f * k;

        if (seasonalKind == SeasonalThemeKind.LunarNewYear)
        {
            // Soft warm halo for separation on both Dark and Light Windows taskbars
            float haloR = 46f * k;
            using (var haloPath = new GraphicsPath())
            {
                haloPath.AddEllipse(cx - haloR, cy - haloR, haloR * 2f, haloR * 2f);
                using var haloBrush = new PathGradientBrush(haloPath)
                {
                    CenterColor = Color.FromArgb(145, 0xDC, 0x26, 0x26),
                    SurroundColors = [Color.FromArgb(0, 0xDC, 0x26, 0x26)]
                };
                g.FillPath(haloBrush, haloPath);
            }

            // 5-petal golden Vietnamese Hoa Mai blossom
            float orbit = 21f * k;
            float petalW = 28f * k;
            float petalH = 32f * k;
            using var rimPen = new Pen(Color.FromArgb(215, 0x92, 0x40, 0x0E), Math.Max(1.0f, 3.2f * k));
            for (int p = 0; p < 5; p++)
            {
                double deg = -90.0 + (p * 72.0);
                double rad = deg * Math.PI / 180.0;
                float px = cx + (float)(Math.Cos(rad) * orbit);
                float py = cy + (float)(Math.Sin(rad) * orbit);

                GraphicsState saved = g.Save();
                g.TranslateTransform(px, py);
                g.RotateTransform((float)(deg + 90.0));
                var petalRect = new RectangleF(-petalW * 0.5f, -petalH * 0.5f, petalW, petalH);
                using var petalBrush = new LinearGradientBrush(
                    petalRect,
                    Color.FromArgb(255, 0xFE, 0xF0, 0x8A),
                    Color.FromArgb(255, 0xF5, 0x9E, 0x0B),
                    90f);
                petalBrush.WrapMode = WrapMode.TileFlipXY;
                g.FillEllipse(petalBrush, petalRect);
                g.DrawEllipse(rimPen, petalRect);
                g.Restore(saved);
            }

            // Crimson-red stamen ring + bright golden core
            float centerR = 13.5f * k;
            using (var crimsonBrush = new SolidBrush(Color.FromArgb(255, 0xDC, 0x26, 0x26)))
            {
                g.FillEllipse(crimsonBrush, cx - centerR, cy - centerR, centerR * 2f, centerR * 2f);
            }

            float dotR = 6.2f * k;
            using (var dotBrush = new SolidBrush(Color.FromArgb(255, 0xFE, 0xF9, 0xC3)))
            {
                g.FillEllipse(dotBrush, cx - dotR, cy - dotR, dotR * 2f, dotR * 2f);
            }

            return;
        }

        // New Year 2027: luminous 4-point champagne sparkle star + secondary twin glint
        float nyHaloR = 48f * k;
        using (var haloPath = new GraphicsPath())
        {
            haloPath.AddEllipse(cx - nyHaloR, cy - nyHaloR, nyHaloR * 2f, nyHaloR * 2f);
            using var haloBrush = new PathGradientBrush(haloPath)
            {
                CenterColor = Color.FromArgb(155, 0x3B, 0x82, 0xF6),
                SurroundColors = [Color.FromArgb(0, 0x3B, 0x82, 0xF6)]
            };
            g.FillPath(haloBrush, haloPath);
        }

        float outer = 40f * k;
        float inner = 12.5f * k;
        var starPts = new[]
        {
            new PointF(cx, cy - outer),
            new PointF(cx + inner, cy - inner),
            new PointF(cx + outer, cy),
            new PointF(cx + inner, cy + inner),
            new PointF(cx, cy + outer),
            new PointF(cx - inner, cy + inner),
            new PointF(cx - outer, cy),
            new PointF(cx - inner, cy - inner)
        };
        using (var starPath = new GraphicsPath())
        {
            starPath.AddPolygon(starPts);
            var starBounds = new RectangleF(cx - outer, cy - outer, outer * 2f, outer * 2f);
            using var starBrush = new LinearGradientBrush(
                starBounds,
                Color.FromArgb(255, 0xFF, 0xFB, 0xEB),
                Color.FromArgb(255, 0xF5, 0x9E, 0x0B),
                45f);
            starBrush.WrapMode = WrapMode.TileFlipXY;
            g.FillPath(starBrush, starPath);
            using var starRim = new Pen(Color.FromArgb(220, 0x78, 0x35, 0x0F), Math.Max(1.0f, 3.0f * k));
            g.DrawPath(starRim, starPath);
        }

        // Secondary twin mini-glint tucked at bottom-left of star
        float gx = cx - 26f * k;
        float gy = cy - 26f * k;
        float gOuter = 13f * k;
        float gInner = 4.2f * k;
        using var glintPath = new GraphicsPath();
        glintPath.AddPolygon(new[]
        {
            new PointF(gx, gy - gOuter),
            new PointF(gx + gInner, gy - gInner),
            new PointF(gx + gOuter, gy),
            new PointF(gx + gInner, gy + gInner),
            new PointF(gx, gy + gOuter),
            new PointF(gx - gInner, gy + gInner),
            new PointF(gx - gOuter, gy),
            new PointF(gx - gInner, gy - gInner)
        });
        using var glintBrush = new SolidBrush(Color.FromArgb(255, 0xE0, 0xF2, 0xFE));
        g.FillPath(glintBrush, glintPath);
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
