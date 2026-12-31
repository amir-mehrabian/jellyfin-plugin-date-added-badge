using System.Buffers.Binary;
using Jellyfin.Plugin.DateAddedBadge.Configuration;
using SkiaSharp;

namespace Jellyfin.Plugin.DateAddedBadge;

/// <summary>
/// Draws the badge. Glyphs are vector strokes so the result does not depend on fonts installed on the server.
/// </summary>
public static class BadgeRenderer
{
    /// <summary>Part of every cache key. Increase it when the drawing changes.</summary>
    public const int Version = 3;

    private const float GlyphHeight = 10f;
    private const float GlyphSpacing = 2.6f;
    private const float LineSpacing = 4.4f;
    private const float SecondLineScale = 0.8f;
    private const float StrokeWidth = 1.5f;
    private const float OutlineWidth = 1.8f;
    private const long MaxPixels = 20_000_000;

    private static readonly Dictionary<char, (float Width, string Path)> _glyphs = new()
    {
        ['0'] = (6f, "M3 0 C4.9 0 6 1.9 6 5 C6 8.1 4.9 10 3 10 C1.1 10 0 8.1 0 5 C0 1.9 1.1 0 3 0 Z"),
        ['1'] = (6f, "M1 2 L3.4 0 L3.4 10"),
        ['2'] = (6f, "M0.3 2.7 C0.3 1 1.5 0 3 0 C4.6 0 5.7 1.1 5.7 2.7 C5.7 4.2 4.8 5.2 3.6 6.4 L0.2 10 L6 10"),
        ['3'] = (6f, "M0.4 0 L5.6 0 L2.6 3.9 C4.6 3.9 6 5.1 6 6.9 C6 8.8 4.6 10 2.9 10 C1.5 10 0.4 9.3 0 8"),
        ['4'] = (6f, "M4.4 10 L4.4 0 L0 7 L6 7"),
        ['5'] = (6f, "M5.4 0 L1 0 L0.6 4.5 C1.2 3.9 2 3.6 2.9 3.6 C4.7 3.6 6 4.9 6 6.8 C6 8.7 4.7 10 2.9 10 C1.5 10 0.5 9.3 0 8.2"),
        ['6'] = (6f, "M5.3 0.9 C4.7 0.3 4 0 3.2 0 C1.2 0 0 2 0 5.5 C0 8.4 1.2 10 3 10 C4.7 10 6 8.7 6 6.9 C6 5.1 4.8 3.9 3.1 3.9 C1.6 3.9 0.4 4.8 0 6.2"),
        ['7'] = (6f, "M0 0 L6 0 L2.2 10"),
        ['8'] = (6f, "M3 0 C4.5 0 5.5 0.9 5.5 2.3 C5.5 3.7 4.5 4.6 3 4.6 C1.5 4.6 0.5 3.7 0.5 2.3 C0.5 0.9 1.5 0 3 0 Z M3 4.6 C4.8 4.6 6 5.7 6 7.3 C6 8.9 4.8 10 3 10 C1.2 10 0 8.9 0 7.3 C0 5.7 1.2 4.6 3 4.6 Z"),
        ['9'] = (6f, "M0.7 9.1 C1.3 9.7 2 10 2.8 10 C4.8 10 6 8 6 4.5 C6 1.6 4.8 0 3 0 C1.3 0 0 1.3 0 3.1 C0 4.9 1.2 6.1 2.9 6.1 C4.4 6.1 5.6 5.2 6 3.8"),
        ['/'] = (4f, "M0 11 L4 -1"),
        ['-'] = (3.5f, "M0 5 L3.5 5"),
        ['h'] = (5f, "M0 0 L0 10 M0 6.4 C0.5 4.8 1.5 4 2.7 4 C4.2 4 5 5 5 6.6 L5 10"),
        ['m'] = (8f, "M0 4 L0 10 M0 6.2 C0.4 4.8 1.2 4 2.2 4 C3.4 4 4 4.8 4 6.2 L4 10 M4 6.2 C4.4 4.8 5.2 4 6.2 4 C7.4 4 8 4.8 8 6.2 L8 10"),
        ['.'] = (0.8f, "M0.4 9.8 L0.4 10"),
        ['i'] = (0.8f, "M0.4 4 L0.4 10 M0.4 0.8 L0.4 1"),
        ['B'] = (5.8f, "M0 0 L0 10 L3 10 C4.8 10 5.8 8.9 5.8 7.3 C5.8 5.7 4.8 4.7 3 4.7 L0 4.7 M0 0 L2.8 0 C4.4 0 5.3 0.9 5.3 2.3 C5.3 3.8 4.4 4.7 2.8 4.7"),
        ['G'] = (6.6f, "M6.2 2.2 C5.6 0.8 4.6 0 3.4 0 C1.3 0 0 2 0 5 C0 8 1.3 10 3.4 10 C5.3 10 6.6 8.6 6.6 6.4 L6.6 5.4 L3.8 5.4"),
        ['M'] = (7f, "M0 10 L0 0 L3.5 6 L7 0 L7 10"),
        ['T'] = (6f, "M0 0 L6 0 M3 0 L3 10"),
        [' '] = (1f, string.Empty)
    };

    public static SKEncodedImageFormat? FormatForMimeType(string? mimeType) => mimeType?.ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => SKEncodedImageFormat.Jpeg,
        "image/png" => SKEncodedImageFormat.Png,
        "image/webp" => SKEncodedImageFormat.Webp,
        _ => null
    };

    /// <summary>
    /// Draws a badge on a copy of the image. Returns null when the image is of a kind that should be left alone.
    /// </summary>
    public static byte[]? Render(string imagePath, string text, SKEncodedImageFormat format, int quality, PluginConfiguration config, bool posterCrop, string? originalPath = null)
    {
        using var codec = SKCodec.Create(imagePath);
        if (codec is null
            || codec.FrameCount > 1
            || codec.EncodedOrigin != SKEncodedOrigin.TopLeft
            || (long)codec.Info.Width * codec.Info.Height > MaxPixels
            || (codec.EncodedFormat == SKEncodedImageFormat.Png && IsAnimatedPng(imagePath)))
        {
            return null;
        }

        // Decode to sRGB: the encoded copy must not depend on a colour profile in the source.
        var alpha = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        using var srgb = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, alpha, srgb);
        using var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            return null;
        }

        using (var canvas = new SKCanvas(bitmap))
        {
            Draw(canvas, bitmap, text, config, posterCrop, originalPath);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, Math.Clamp(quality, 1, 95));
        return data?.ToArray();
    }

    /// <summary>Skia decodes only the first frame of an animated PNG and reports it as a still image.</summary>
    private static bool IsAnimatedPng(string path)
    {
        using var stream = File.OpenRead(path);
        stream.Position = 8;
        Span<byte> header = stackalloc byte[8];
        while (stream.ReadAtLeast(header, 8, throwOnEndOfStream: false) == 8)
        {
            var type = header[4..];
            if (type.SequenceEqual("acTL"u8))
            {
                return true;
            }

            if (type.SequenceEqual("IDAT"u8))
            {
                return false;
            }

            stream.Position += BinaryPrimitives.ReadUInt32BigEndian(header) + 4L;
        }

        return false;
    }

    /// <summary>Loads the untouched poster, or null when it cannot stand in for the served copy.</summary>
    private static SKBitmap? LoadOriginal(string? path, int width, int height)
    {
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        using var codec = SKCodec.Create(path);
        if (codec is null
            || codec.EncodedOrigin != SKEncodedOrigin.TopLeft
            || (long)codec.Info.Width * codec.Info.Height > MaxPixels
            || Math.Abs(((float)codec.Info.Width / codec.Info.Height) - ((float)width / height)) > 0.02f * width / height)
        {
            return null;
        }

        var bitmap = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success)
        {
            return bitmap;
        }

        bitmap.Dispose();
        return null;
    }

    private static void Draw(SKCanvas canvas, SKBitmap bitmap, string text, PluginConfiguration config, bool posterCrop, string? originalPath)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var corner = config.Corner;
        var lines = text.Split('\n');

        // The lines after the first are secondary: smaller, so the badge covers less of the poster.
        float LineScale(int line) => line == 0 ? 1f : SecondLineScale;
        float LineTop(int line) => line == 0 ? 0f : GlyphHeight + LineSpacing + ((line - 1) * ((GlyphHeight * SecondLineScale) + LineSpacing));
        var textWidth = lines.Select((line, i) => LineWidth(line) * LineScale(i)).Max();

        const float PadX = 4f;
        const float PadY = 3.6f;
        var boxWidth = textWidth + (2 * PadX);
        var boxHeight = LineTop(lines.Length - 1) + (GlyphHeight * LineScale(lines.Length - 1)) + (2 * PadY);

        // A duration or size on its own is drawn at the size of a date, not stretched to the width of one.
        var sizingWidth = Math.Max(boxWidth, LineWidth("00/00/00") + (2 * PadX));

        // Measure against a 2:3 poster so landscape images get a badge of similar height.
        var reference = Math.Min(width, height * 2f / 3f);

        // Stay inside the part of a wide image that is left after a centred 2:3 crop.
        var inset = posterCrop && width > reference ? (width - reference) / 2f : 0f;

        var fraction = config.Size switch
        {
            BadgeSize.Small => 0.38f,
            BadgeSize.Large => 0.66f,
            _ => 0.52f
        };
        var scale = Math.Min(reference * fraction / sizingWidth, Math.Min((width - (2 * inset)) * 0.92f / sizingWidth, height * 0.5f / boxHeight));

        // The bottom margin is larger to clear the progress bar that clients draw over the poster.
        var marginX = inset + ((width - (2 * inset)) * 0.04f);
        var left = corner is BadgeCorner.BottomLeft or BadgeCorner.TopLeft
            ? marginX
            : width - marginX - (boxWidth * scale);
        var top = corner is BadgeCorner.TopLeft or BadgeCorner.TopRight
            ? height * 0.03f
            : height - (height * 0.09f) - (boxHeight * scale);

        if (config.Placement == BadgePlacement.Smart)
        {
            var region = new SKRect(inset, 0, width - inset, height);
            var preferred = SKRect.Create(left, top, boxWidth * scale, boxHeight * scale);

            // Every size and format of a poster is judged by the same picture, so the badge is in the same place in every client.
            using var original = LoadOriginal(originalPath, width, height);
            var judged = original ?? bitmap;
            var toJudged = SKMatrix.CreateScale((float)judged.Width / width, (float)judged.Height / height);
            var spot = BadgePlacer.Find(judged, toJudged.MapRect(region), toJudged.MapRect(preferred));
            (left, top) = (spot.X * width / judged.Width, spot.Y * height / judged.Height);
        }

        // Lines of different width line up with the side of the poster that the badge is on.
        var offCentre = left + (boxWidth * scale / 2f) - (width / 2f);
        var align = Math.Abs(offCentre) < (width - (2 * inset)) * 0.02f ? 0.5f : offCentre < 0 ? 0f : 1f;

        canvas.Translate(left, top);
        canvas.Scale(scale);

        if (config.Style == BadgeStyle.Box)
        {
            using var background = new SKPaint { Color = new SKColor(0, 0, 0, 190), IsAntialias = true };
            canvas.DrawRoundRect(new SKRect(0, 0, boxWidth, boxHeight), 4f, 4f, background);
        }

        using var stroke = new SKPaint
        {
            Color = SKColors.White,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = StrokeWidth,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round
        };
        using var outline = stroke.Clone();
        outline.Color = new SKColor(0, 0, 0, 230);
        outline.StrokeWidth = StrokeWidth + OutlineWidth;

        canvas.Translate(PadX, PadY);
        for (var i = 0; i < lines.Length; i++)
        {
            canvas.Save();
            canvas.Translate((textWidth - (LineWidth(lines[i]) * LineScale(i))) * align, LineTop(i));
            canvas.Scale(LineScale(i));
            foreach (var c in lines[i])
            {
                var (glyphWidth, svg) = _glyphs[c];
                using var path = SKPath.ParseSvgPathData(svg);
                if (config.Style == BadgeStyle.Outline)
                {
                    canvas.DrawPath(path, outline);
                }

                canvas.DrawPath(path, stroke);
                canvas.Translate(glyphWidth + GlyphSpacing, 0);
            }

            canvas.Restore();
        }
    }

    private static float LineWidth(string line) => line.Sum(c => _glyphs[c].Width + GlyphSpacing) - GlyphSpacing;
}
