using SkiaSharp;

namespace Jellyfin.Plugin.DateAddedBadge;

/// <summary>
/// Finds a spot for the badge that does not cover text. It looks for text-like detail: thin marks that contrast with
/// what is on both sides of them. It does not read text or recognise faces.
/// </summary>
public static class BadgePlacer
{
    private const int AnalysisHeight = 300;
    private const int MaxAnalysisWidth = 600;

    // Below this the preferred spot is fine as it is.
    private const double ClearEnough = 0.1;

    // Moving has to be worth it, so that texture alone does not scatter the badges.
    private const double MinimumGain = 0.06;

    // Half the width of the strokes to look for, on the analysis copy, and the contrast at which they start to count.
    // Wide marks are mostly clothes and faces, so only stark ones are taken for a title.
    private static readonly (int Distance, float Threshold)[] _strokes = [(2, 25f), (4, 25f), (6, 25f), (10, 70f), (14, 70f)];

    /// <summary>
    /// Returns the top left corner for the badge, in pixels of the bitmap.
    /// </summary>
    /// <param name="bitmap">The poster.</param>
    /// <param name="region">The part of the bitmap that clients show.</param>
    /// <param name="preferred">Where the badge goes when nothing is in the way.</param>
    public static SKPoint Find(SKBitmap bitmap, SKRect region, SKRect preferred)
    {
        var height = AnalysisHeight;
        var width = Math.Clamp((int)MathF.Round(height * region.Width / region.Height), 1, MaxAnalysisWidth);
        var detail = Analyse(bitmap, region, width, height);

        // Work in fractions of the region from here on.
        var boxWidth = preferred.Width / region.Width;
        var boxHeight = preferred.Height / region.Height;
        var startX = (preferred.Left - region.Left) / region.Width;
        var startY = (preferred.Top - region.Top) / region.Height;

        // The worst quarter counts as much as the whole, or a title under one end of the badge would be averaged away.
        double Busy(float x, float y)
        {
            var halfWidth = boxWidth / 2;
            var halfHeight = boxHeight / 2;
            var worst = Math.Max(
                Math.Max(Mean(x, y, halfWidth, halfHeight), Mean(x + halfWidth, y, halfWidth, halfHeight)),
                Math.Max(Mean(x, y + halfHeight, halfWidth, halfHeight), Mean(x + halfWidth, y + halfHeight, halfWidth, halfHeight)));
            return (Mean(x, y, boxWidth, boxHeight) + worst) / 2;
        }

        double Mean(float x, float y, float w, float h)
        {
            // A little air around the badge.
            var x0 = Math.Clamp((int)((x - 0.015f) * width), 0, width - 1);
            var y0 = Math.Clamp((int)((y - 0.01f) * height), 0, height - 1);
            var x1 = Math.Clamp((int)((x + w + 0.015f) * width), x0 + 1, width);
            var y1 = Math.Clamp((int)((y + h + 0.01f) * height), y0 + 1, height);
            var stride = width + 1;
            var sum = detail[(y1 * stride) + x1] - detail[(y0 * stride) + x1] - detail[(y1 * stride) + x0] + detail[(y0 * stride) + x0];
            return sum / ((x1 - x0) * (y1 - y0));
        }

        var current = Busy(startX, startY);
        if (current < ClearEnough)
        {
            return preferred.Location;
        }

        var bestX = startX;
        var bestY = startY;
        var bestCost = current - MinimumGain;

        void Consider(float x, float y, double penalty)
        {
            var cost = Busy(x, y) + penalty;
            if (cost < bestCost)
            {
                (bestX, bestY, bestCost) = (x, y, cost);
            }
        }

        // Same side first, then centre, then the other side, moving away from the preferred edge but never past the middle.
        var mirroredX = 1 - startX - boxWidth;
        var centreX = (1 - boxWidth) / 2;
        var atBottom = startY + (boxHeight / 2) > 0.5f;

        // From a top corner, do not cross to the other one: clients put different icons in each.
        float[] columns = atBottom ? [startX, centreX, mirroredX] : [startX, centreX];
        for (var column = 0; column < columns.Length; column++)
        {
            for (var offset = 0f; offset < 0.4f; offset += 0.0125f)
            {
                var y = atBottom ? startY - offset : startY + offset;
                if (atBottom ? y < 0.55f : y + boxHeight > 0.45f)
                {
                    break;
                }

                Consider(columns[column], y, (column * 0.012) + (offset * 0.2));
            }
        }

        // The top corners hold watched and favourite icons in most clients. A badge that is not too wide fits between them.
        if (atBottom && boxWidth <= 0.55f)
        {
            Consider(centreX, 0.03f, 0.1);
        }

        return new SKPoint(region.Left + (bestX * region.Width), region.Top + (bestY * region.Height));
    }

    /// <summary>
    /// Builds a summed-area table of text-like detail.
    /// </summary>
    private static double[] Analyse(SKBitmap bitmap, SKRect region, int width, int height)
    {
        using var small = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(small))
        using (var image = SKImage.FromPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes))
        {
            canvas.Clear(SKColors.Black);
            canvas.DrawImage(image, region, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        var pixels = small.GetPixelSpan();
        var sums = new double[(width + 1) * (height + 1)];
        for (var y = 0; y < height; y++)
        {
            var row = 0d;
            for (var x = 0; x < width; x++)
            {
                var at = (y * width) + x;
                var strength = 0f;
                foreach (var (distance, threshold) in _strokes)
                {
                    if (x >= distance && x < width - distance)
                    {
                        strength = Math.Max(strength, Contrast(pixels, at - distance, at, at + distance) - threshold);
                    }

                    if (y >= distance && y < height - distance)
                    {
                        strength = Math.Max(strength, Contrast(pixels, at - (distance * width), at, at + (distance * width)) - threshold);
                    }
                }

                row += Math.Clamp(strength / 60f, 0f, 1f);
                sums[((y + 1) * (width + 1)) + x + 1] = sums[(y * (width + 1)) + x + 1] + row;
            }
        }

        return sums;
    }

    /// <summary>
    /// How much a pixel stands out from both neighbours in the same direction; 0 on a plain edge. Each colour is
    /// compared on its own, because coloured titles can be as dark as what is behind them.
    /// </summary>
    private static float Contrast(ReadOnlySpan<byte> pixels, int before, int at, int after)
    {
        var most = 0;
        for (var channel = 0; channel < 3; channel++)
        {
            var pixel = pixels[(at * 4) + channel];
            var a = pixel - pixels[(before * 4) + channel];
            var b = pixel - pixels[(after * 4) + channel];
            if (a * b > 0)
            {
                most = Math.Max(most, Math.Min(Math.Abs(a), Math.Abs(b)));
            }
        }

        return most;
    }
}
