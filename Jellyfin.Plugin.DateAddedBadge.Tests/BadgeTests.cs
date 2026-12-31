using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.DateAddedBadge.Configuration;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Xunit;

namespace Jellyfin.Plugin.DateAddedBadge.Tests;

public sealed class BadgeTests : IDisposable
{
    private static readonly DateTime _added = new(2026, 11, 28, 20, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Directory.CreateTempSubdirectory("badge-tests").FullName;
    private readonly PluginConfiguration _config = new();
    private readonly FakeImageProcessor _inner = new();

    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData(BadgeDateFormat.MonthDayYear, "11/28/26")]
    [InlineData(BadgeDateFormat.DayMonthYear, "28/11/26")]
    [InlineData(BadgeDateFormat.Iso, "2026-11-28")]
    public void Formats(BadgeDateFormat format, string expected)
        => Assert.Equal(expected, BadgeText.Format(_added, format, TimeZoneInfo.Utc));

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Unspecified)]
    public void ConvertsUtcToLocalDay(DateTimeKind kind)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(-8), "t", "t");
        Assert.Equal("11/27/26", BadgeText.Format(new DateTime(2026, 11, 28, 5, 0, 0, kind), BadgeDateFormat.MonthDayYear, zone));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1901)]
    [InlineData(1904)]
    [InlineData(1970)]
    public void PlaceholderDatesHaveNoBadge(int year)
        => Assert.Null(BadgeText.Format(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc), BadgeDateFormat.MonthDayYear, TimeZoneInfo.Utc));

    [Fact]
    public void FormatIgnoresServerCulture()
    {
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("11/28/26", BadgeText.Format(_added, BadgeDateFormat.MonthDayYear, TimeZoneInfo.Utc));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }

    [Fact]
    public void ItemKindsFollowConfiguration()
    {
        Assert.NotNull(BadgeText.For(new Movie { DateCreated = _added }, _config));
        Assert.NotNull(BadgeText.For(new Series { DateCreated = _added }, _config));
        Assert.NotNull(BadgeText.For(new Season { DateCreated = _added }, _config));
        Assert.Null(BadgeText.For(new Episode { DateCreated = _added }, _config));
        Assert.Null(BadgeText.For(new BoxSet { DateCreated = _added }, _config));
        Assert.Null(BadgeText.For(new Movie { DateCreated = _added }, null));
        Assert.Null(BadgeText.For(null, _config));
        _config.ShowOnMovies = false;
        Assert.Null(BadgeText.For(new Movie { DateCreated = _added }, _config));
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, 400, 600)]
    [InlineData(SKEncodedImageFormat.Png, 400, 600)]
    [InlineData(SKEncodedImageFormat.Webp, 400, 600)]
    [InlineData(SKEncodedImageFormat.Jpeg, 640, 360)]
    [InlineData(SKEncodedImageFormat.Jpeg, 20, 30)]
    [InlineData(SKEncodedImageFormat.Jpeg, 1000, 40)]
    public void RenderKeepsSizeAndFormat(SKEncodedImageFormat format, int width, int height)
    {
        var path = WriteImage(format, width, height);
        foreach (var corner in Enum.GetValues<BadgeCorner>())
        {
            foreach (var size in Enum.GetValues<BadgeSize>())
            {
                var bytes = BadgeRenderer.Render(path, "2026-11-28", format, 90, new() { Corner = corner, Size = size }, false);
                using var codec = SKCodec.Create(new MemoryStream(bytes!));
                Assert.Equal(format, codec.EncodedFormat);
                Assert.Equal((width, height), (codec.Info.Width, codec.Info.Height));
            }
        }
    }

    [Theory]
    [InlineData(BadgeCorner.BottomLeft, true, true)]
    [InlineData(BadgeCorner.BottomRight, false, true)]
    [InlineData(BadgeCorner.TopLeft, true, false)]
    [InlineData(BadgeCorner.TopRight, false, false)]
    public void BadgeStaysInItsCorner(BadgeCorner corner, bool left, bool bottom)
    {
        var path = WriteImage(SKEncodedImageFormat.Png, 400, 600);
        var bytes = BadgeRenderer.Render(path, "11/28/26", SKEncodedImageFormat.Png, 90, new() { Placement = BadgePlacement.Fixed, Style = BadgeStyle.Box, Corner = corner, Size = BadgeSize.Medium }, false);
        using var before = SKBitmap.Decode(path);
        using var after = SKBitmap.Decode(bytes);
        int minX = 400, maxX = -1, minY = 600, maxY = -1;
        for (var y = 0; y < 600; y++)
        {
            for (var x = 0; x < 400; x++)
            {
                if (before.GetPixel(x, y) != after.GetPixel(x, y))
                {
                    (minX, maxX, minY, maxY) = (Math.Min(minX, x), Math.Max(maxX, x), Math.Min(minY, y), Math.Max(maxY, y));
                }
            }
        }

        Assert.InRange(maxX - minX, 190, 225);
        Assert.Equal(left, minX < 30);
        Assert.Equal(!left, maxX > 370);
        Assert.Equal(bottom, minY > 400);
        Assert.Equal(!bottom, maxY < 200);
    }

    [Theory]
    [InlineData("0123456789")]
    [InlineData("/-")]
    [InlineData("hm 1")]
    [InlineData("11/28/26\n2h 5m")]
    [InlineData("1.2 MiB\n3.4 GiB\n5.6 TiB")]
    public void EveryGlyphParses(string text)
    {
        var path = WriteImage(SKEncodedImageFormat.Png, 400, 600);
        Assert.NotNull(BadgeRenderer.Render(path, text, SKEncodedImageFormat.Png, 90, new(), false));
    }

    [Fact]
    public async Task ServesBadgedCopyAndLeavesSourceAlone()
    {
        var path = WriteImage(SKEncodedImageFormat.Jpeg, 400, 600);
        var original = File.ReadAllBytes(path);
        using var processor = Create();
        var result = await processor.ProcessImage(Options(path));
        Assert.NotEqual(path, result.Path);
        Assert.Equal("image/jpeg", result.MimeType);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.NotEqual(original, File.ReadAllBytes(result.Path));
        Assert.Equal(result.Path, (await processor.ProcessImage(Options(path))).Path);
        _config.Corner = BadgeCorner.TopLeft;
        Assert.NotEqual(result.Path, (await processor.ProcessImage(Options(path))).Path);
    }

    [Fact]
    public async Task LeavesOtherRequestsAlone()
    {
        var path = WriteImage(SKEncodedImageFormat.Jpeg, 400, 600);
        using var processor = Create();

        var backdrop = Options(path);
        backdrop.Image.Type = ImageType.Backdrop;
        Assert.Equal(path, (await processor.ProcessImage(backdrop)).Path);

        var blurred = Options(path);
        blurred.Blur = 20;
        Assert.Equal(path, (await processor.ProcessImage(blurred)).Path);

        var noItem = Options(path);
        noItem.Item = null!;
        Assert.Equal(path, (await processor.ProcessImage(noItem)).Path);

        _inner.MimeType = "image/gif";
        Assert.Equal(path, (await processor.ProcessImage(Options(path))).Path);
    }

    [Fact]
    public async Task BrokenOrMissingImagesFallBack()
    {
        var broken = Path.Combine(_dir, "broken.jpg");
        File.WriteAllText(broken, "not an image");
        using var processor = Create();
        Assert.Equal(broken, (await processor.ProcessImage(Options(broken))).Path);
        var missing = Path.Combine(_dir, "missing.jpg");
        Assert.Equal(missing, (await processor.ProcessImage(Options(missing))).Path);
    }

    [Fact]
    public async Task UnwritableCacheFallsBack()
    {
        var path = WriteImage(SKEncodedImageFormat.Jpeg, 400, 600);
        var blocker = Path.Combine(_dir, "file");
        File.WriteAllText(blocker, string.Empty);
        using var processor = new BadgeImageProcessor(_inner, () => _config, Path.Combine(blocker, "x"), NullLogger.Instance);
        Assert.Equal(path, (await processor.ProcessImage(Options(path))).Path);
    }

    [Fact]
    public async Task ConcurrentRequestsAgree()
    {
        var path = WriteImage(SKEncodedImageFormat.Jpeg, 400, 600);
        using var processor = Create();
        var results = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => Task.Run(() => processor.ProcessImage(Options(path)))));
        Assert.Single(results.Select(r => r.Path).Distinct());
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp", SearchOption.AllDirectories));
        using var bitmap = SKBitmap.Decode(results[0].Path);
        Assert.Equal(400, bitmap.Width);
    }

    [Fact]
    public void TagFollowsDateAndConfiguration()
    {
        using var processor = Create();
        var image = new ItemImageInfo { Type = ImageType.Primary, Path = "p" };
        var movie = new Movie { DateCreated = _added };
        var tag = processor.GetImageCacheTag(movie, image);
        Assert.Equal(tag, processor.GetImageCacheTag(movie, image));
        Assert.NotEqual("inner-tag", tag);
        Assert.NotEqual(tag, processor.GetImageCacheTag(new Movie { DateCreated = _added.AddDays(-3) }, image));
        Assert.Equal("inner-tag", processor.GetImageCacheTag(movie, new ItemImageInfo { Type = ImageType.Backdrop, Path = "p" }));
        Assert.Equal("inner-tag", processor.GetImageCacheTag(new Episode { DateCreated = _added }, image));
        _config.Style = BadgeStyle.Box;
        Assert.NotEqual(tag, processor.GetImageCacheTag(movie, image));
        _config.Style = BadgeStyle.Outline;
        _config.Placement = BadgePlacement.Fixed;
        Assert.NotEqual(tag, processor.GetImageCacheTag(movie, image));
        _config.Placement = BadgePlacement.Smart;
        Assert.Equal(tag, processor.GetImageCacheTag(movie, image));
        _config.Size = BadgeSize.Large;
        Assert.NotEqual(tag, processor.GetImageCacheTag(movie, image));
        _config.ShowOnMovies = false;
        Assert.Equal("inner-tag", processor.GetImageCacheTag(movie, image));
    }

    [Fact]
    public async Task BrokenConfigurationNeverThrows()
    {
        var path = WriteImage(SKEncodedImageFormat.Jpeg, 400, 600);
        using var processor = new BadgeImageProcessor(_inner, () => throw new IOException(), Path.Combine(_dir, "cache"), NullLogger.Instance);
        var movie = new Movie { DateCreated = _added };
        Assert.Equal("inner-tag", processor.GetImageCacheTag(movie, new ItemImageInfo { Type = ImageType.Primary, Path = "p" }));
        Assert.Equal("inner-tag", processor.GetImageCacheTag(movie, new ItemImageInfo { Type = ImageType.Backdrop, Path = "p" }));
        Assert.Equal(path, (await processor.ProcessImage(Options(path))).Path);
    }

    [Theory]
    [InlineData(BadgeCorner.BottomLeft)]
    [InlineData(BadgeCorner.BottomRight)]
    [InlineData(BadgeCorner.TopLeft)]
    [InlineData(BadgeCorner.TopRight)]
    public void WideImagesKeepTheBadgeInsideAPosterCrop(BadgeCorner corner)
    {
        var path = WriteImage(SKEncodedImageFormat.Png, 1600, 900);
        var bytes = BadgeRenderer.Render(path, "11/28/26", SKEncodedImageFormat.Png, 90, new() { Corner = corner, Size = BadgeSize.Large }, true);
        using var before = SKBitmap.Decode(path);
        using var after = SKBitmap.Decode(bytes);
        var changed = 0;
        for (var y = 0; y < 900; y += 3)
        {
            for (var x = 0; x < 1600; x++)
            {
                if (before.GetPixel(x, y) != after.GetPixel(x, y))
                {
                    changed++;
                    Assert.InRange(x, 500, 1100);
                }
            }
        }

        Assert.True(changed > 1000);
    }

    [Fact]
    public void SmartPlacementAvoidsStripesButStaysPutOnPlainPosters()
    {
        var preferred = SKRect.Create(16, 490, 208, 56);
        var region = new SKRect(0, 0, 400, 600);
        using var bitmap = new SKBitmap(400, 600);
        bitmap.Erase(new SKColor(120, 60, 60));
        Assert.Equal(preferred.Location, BadgePlacer.Find(bitmap, region, preferred));

        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.White })
        {
            for (var x = 0; x < 400; x += 16)
            {
                canvas.DrawRect(x, 480, 6, 100, paint);
            }
        }

        var spot = BadgePlacer.Find(bitmap, region, preferred);
        Assert.True(spot.Y + 56 <= 480, $"still on the stripes at {spot.Y}");
        Assert.InRange(spot.Y, 330, 480);
        Assert.Equal(preferred.Left, spot.X, 1f);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 900)]
    [InlineData(3000, 2)]
    [InlineData(5, 7)]
    public void ExtremeImagesDoNotThrow(int width, int height)
    {
        var path = WriteImage(SKEncodedImageFormat.Png, width, height);
        foreach (var corner in Enum.GetValues<BadgeCorner>())
        {
            Assert.NotNull(BadgeRenderer.Render(path, "11/28/26", SKEncodedImageFormat.Png, 90, new() { Corner = corner }, true));
        }
    }

    [Theory]
    [InlineData(6)]
    [InlineData(20)]
    [InlineData(40)]
    public void SmartPlacementSeesThickStrokes(int stroke)
    {
        using var bitmap = new SKBitmap(400, 600);
        bitmap.Erase(new SKColor(20, 20, 30));
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.White })
        {
            for (var x = 0; x < 400; x += stroke * 2)
            {
                canvas.DrawRect(x, 480, stroke, 100, paint);
            }
        }

        Assert.True(BadgePlacer.Find(bitmap, new SKRect(0, 0, 400, 600), SKRect.Create(16, 490, 208, 56)).Y + 56 <= 490);
    }

    [Theory]
    [InlineData(BadgeCorner.TopLeft)]
    [InlineData(BadgeCorner.TopRight)]
    public void SmartPlacementDoesNotCrossToTheOtherTopCorner(BadgeCorner corner)
    {
        var left = corner == BadgeCorner.TopLeft;
        using var bitmap = new SKBitmap(400, 600);
        bitmap.Erase(new SKColor(20, 20, 30));
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.White })
        {
            for (var x = left ? 0 : 170; x < (left ? 230 : 400); x += 16)
            {
                canvas.DrawRect(x, 0, 6, 600, paint);
            }
        }

        var spot = BadgePlacer.Find(bitmap, new SKRect(0, 0, 400, 600), SKRect.Create(left ? 16 : 176, 18, 208, 56));
        Assert.True(left ? spot.X < 170 : spot.X > 90, $"crossed to {spot.X}");
    }

    [Fact]
    public void PlacementIsTheSameAtEverySizeAndFormat()
    {
        // Busy and borderline on purpose: judged on their own, the copies would disagree.
        var original = Path.Combine(_dir, "original.png");
        using var big = new SKBitmap(680, 1000);
        var random = new Random(5);
        using (var canvas = new SKCanvas(big))
        using (var paint = new SKPaint())
        {
            canvas.Clear(new SKColor(70, 60, 60));
            for (var i = 0; i < 900; i++)
            {
                paint.Color = new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                canvas.DrawCircle(random.Next(680), random.Next(1000), random.Next(2, 14), paint);
            }
        }

        File.WriteAllBytes(original, SKImage.FromBitmap(big).Encode(SKEncodedImageFormat.Png, 100).ToArray());
        var spots = new List<(float X, float Y)>();
        foreach (var width in new[] { 100, 200, 267, 300, 400, 680 })
        {
            foreach (var format in new[] { SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Webp })
            {
                var height = (int)MathF.Round(width * 1000f / 680);
                using var small = big.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                var path = Path.Combine(_dir, $"{width}.{format}");
                File.WriteAllBytes(path, SKImage.FromBitmap(small).Encode(format, 90).ToArray());
                var box = new PluginConfiguration { Style = BadgeStyle.Box, Size = BadgeSize.Large };
                using var after = SKBitmap.Decode(BadgeRenderer.Render(path, "11/28/26", SKEncodedImageFormat.Png, 90, box, true, original));
                using var before = SKBitmap.Decode(path);
                float minX = width, minY = height;
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        if (Math.Abs(before.GetPixel(x, y).Green - after.GetPixel(x, y).Green) > 25)
                        {
                            (minX, minY) = (Math.Min(minX, x), Math.Min(minY, y));
                        }
                    }
                }

                spots.Add((minX / width, minY / height));
            }
        }

        Assert.All(spots, s =>
        {
            Assert.Equal(spots[^1].X, s.X, 0.04f);
            Assert.Equal(spots[^1].Y, s.Y, 0.03f);
        });
    }

    [Fact]
    public void PlacementOfAVectorPatternIsTheSameAtTwoSizes()
    {
        SKPoint At(int width)
        {
            var scale = width / 400f;
            using var bitmap = new SKBitmap(width, width * 3 / 2);
            bitmap.Erase(new SKColor(40, 40, 60));
            using var canvas = new SKCanvas(bitmap);
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.Scale(scale);
            for (var x = 0; x < 400; x += 24)
            {
                canvas.DrawRect(x, 470, 9, 110, paint);
            }

            var spot = BadgePlacer.Find(bitmap, new SKRect(0, 0, width, width * 1.5f), SKRect.Create(16 * scale, 490 * scale, 208 * scale, 56 * scale));
            return new SKPoint(spot.X / scale, spot.Y / scale);
        }

        Assert.True(Math.Abs(At(200).Y - At(1000).Y) <= 16);
        Assert.Equal(At(200).X, At(1000).X, 1f);
    }

    [Fact]
    public void OldSettingsFileGetsTheNewDefaults()
    {
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(PluginConfiguration));
        var config = (PluginConfiguration)serializer.Deserialize(new StringReader("<PluginConfiguration><Corner>TopLeft</Corner></PluginConfiguration>"))!;
        Assert.True(config.Enabled);
        Assert.True(config.ShowFileSize);
        Assert.Equal((BadgeCorner.TopLeft, BadgeStyle.Outline, BadgePlacement.Smart), (config.Corner, config.Style, config.Placement));
    }

    [Fact]
    public void AnimatedPngIsLeftAlone()
    {
        var png = File.ReadAllBytes(WriteImage(SKEncodedImageFormat.Png, 40, 60));
        byte[] chunk = [0, 0, 0, 8, .. "acTL"u8, 0, 0, 0, 2, 0, 0, 0, 0, 0xF3, 0x8D, 0x93, 0x70];
        var path = Path.Combine(_dir, "a.png");
        File.WriteAllBytes(path, [.. png[..33], .. chunk, .. png[33..]]);
        Assert.Null(BadgeRenderer.Render(path, "11/28/26", SKEncodedImageFormat.Png, 90, new(), true));
    }

    [Fact]
    public async Task SwitchedOffMeansTheServersOwnImageAndTag()
    {
        var path = WriteImage(SKEncodedImageFormat.Jpeg, 400, 600);
        using var processor = Create();
        _config.Enabled = false;
        var image = new ItemImageInfo { Type = ImageType.Primary, Path = "p" };
        Assert.Equal("inner-tag", processor.GetImageCacheTag(new Movie { DateCreated = _added }, image));
        Assert.Equal(path, (await processor.ProcessImage(Options(path))).Path);
        _config.Enabled = true;
        Assert.NotEqual(path, (await processor.ProcessImage(Options(path))).Path);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0L, null)]
    [InlineData(-5L, null)]
    [InlineData(10L, "1m")]
    [InlineData(59L * 60, "59m")]
    [InlineData((59L * 60) + 40, "1h 0m")]
    [InlineData(125L * 60, "2h 5m")]
    [InlineData(700L * 60, "11h 40m")]
    [InlineData(150L, "3m")]
    [InlineData(100L * 3600, null)]
    public void DurationFormat(long? seconds, string? expected)
        => Assert.Equal(expected, BadgeText.FormatDuration(seconds * TimeSpan.TicksPerSecond));

    [Fact]
    public void DurationOnlyOnFilesAndOnlyWhenOn()
    {
        var ticks = TimeSpan.FromMinutes(125).Ticks;
        var movie = new Movie { DateCreated = _added, RunTimeTicks = ticks };
        Assert.EndsWith("\n2h 5m", BadgeText.For(movie, _config));
        Assert.DoesNotContain("\n", BadgeText.For(new Series { DateCreated = _added, RunTimeTicks = ticks }, _config));
        Assert.DoesNotContain("\n", BadgeText.For(new Season { DateCreated = _added, RunTimeTicks = ticks }, _config));
        Assert.Equal("2h 5m", BadgeText.For(new Movie { RunTimeTicks = ticks }, _config));
        _config.ShowOnEpisodes = true;
        Assert.EndsWith("\n2h 5m", BadgeText.For(new Episode { DateCreated = _added, RunTimeTicks = ticks }, _config));

        using var processor = Create();
        var image = new ItemImageInfo { Type = ImageType.Primary, Path = "p" };
        var tag = processor.GetImageCacheTag(movie, image);
        movie.RunTimeTicks += TimeSpan.TicksPerHour;
        Assert.NotEqual(tag, processor.GetImageCacheTag(movie, image));
        _config.ShowDuration = false;
        Assert.DoesNotContain("\n", BadgeText.For(movie, _config));
        Assert.Null(BadgeText.For(new Movie { RunTimeTicks = ticks }, _config));
    }

    [Theory]
    [InlineData("11/28/26\n2h 5m")]
    [InlineData("11/28/26\n11h 40m")]
    [InlineData("2026-11-28\n100h 59m")]
    [InlineData("9m")]
    [InlineData("11/28/26\n2h 5m\n20.4 GiB")]
    [InlineData("2026-11-28\n11h 40m\n1000.4 GiB")]
    public void LinesStayInsideTheImage(string text)
    {
        foreach (var (width, height) in new[] { (400, 600), (640, 360), (60, 90), (1000, 100), (30, 600) })
        {
            var path = WriteImage(SKEncodedImageFormat.Png, width, height);
            foreach (var corner in Enum.GetValues<BadgeCorner>())
            {
                foreach (var size in Enum.GetValues<BadgeSize>())
                {
                    var bytes = BadgeRenderer.Render(path, text, SKEncodedImageFormat.Png, 90, new() { Corner = corner, Size = size }, false);
                    using var bitmap = SKBitmap.Decode(bytes);
                    var plain = new SKColor(120, 60, 60);
                    for (var x = 0; x < width; x++)
                    {
                        Assert.True(Math.Abs(plain.Red - bitmap.GetPixel(x, 0).Red) <= 8, $"top {width}x{height} {corner} {size} x={x} {bitmap.GetPixel(x, 0)}");
                        Assert.True(Math.Abs(plain.Red - bitmap.GetPixel(x, height - 1).Red) <= 8, $"bottom {width}x{height} {corner} {size} x={x} {bitmap.GetPixel(x, height - 1)}");
                    }

                    for (var y = 0; y < height; y++)
                    {
                        Assert.True(Math.Abs(plain.Red - bitmap.GetPixel(0, y).Red) <= 8, $"left {width}x{height} {corner} {size} y={y} {bitmap.GetPixel(0, y)}");
                        Assert.True(Math.Abs(plain.Red - bitmap.GetPixel(width - 1, y).Red) <= 8, $"right {width}x{height} {corner} {size} y={y} {bitmap.GetPixel(width - 1, y)}");
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0L, null)]
    [InlineData(-1L, null)]
    [InlineData((1L << 20) - 1, null)]
    [InlineData(1L << 20, "1 MiB")]
    [InlineData(651_700_000L, "622 MiB")]
    [InlineData((1L << 30) - 1, "1.0 GiB")]
    [InlineData(1L << 30, "1.0 GiB")]
    [InlineData(21_888_045_702L, "20.4 GiB")]
    [InlineData((1L << 40) - 1, "1.0 TiB")]
    [InlineData(1L << 40, "1.0 TiB")]
    public void SizeFormat(long? bytes, string? expected) => Assert.Equal(expected, BadgeText.FormatSize(bytes));

    [Fact]
    public void SizeOnlyOnFilesAndOnlyWhenOn()
    {
        const long Bytes = 21_888_045_702;
        var ticks = TimeSpan.FromMinutes(125).Ticks;
        var movie = new Movie { DateCreated = _added, RunTimeTicks = ticks, Size = Bytes };
        Assert.EndsWith("\n2h 5m\n20.4 GiB", BadgeText.For(movie, _config));
        Assert.DoesNotContain("\n", BadgeText.For(new Series { DateCreated = _added, Size = Bytes }, _config));
        Assert.DoesNotContain("\n", BadgeText.For(new Season { DateCreated = _added, Size = Bytes }, _config));
        Assert.Equal("20.4 GiB", BadgeText.For(new Movie { Size = Bytes }, _config));
        _config.ShowOnEpisodes = true;
        Assert.EndsWith("\n20.4 GiB", BadgeText.For(new Episode { DateCreated = _added, Size = Bytes }, _config));

        using var processor = Create();
        var image = new ItemImageInfo { Type = ImageType.Primary, Path = "p" };
        var tag = processor.GetImageCacheTag(movie, image);
        movie.Size *= 2;
        Assert.NotEqual(tag, processor.GetImageCacheTag(movie, image));
        _config.ShowFileSize = false;
        Assert.EndsWith("\n2h 5m", BadgeText.For(movie, _config));
        Assert.Null(BadgeText.For(new Movie { Size = Bytes }, _config));
    }

    // Slashes reach past the line, so use a date without them.
    [Theory]
    [InlineData("2026-11-28")]
    [InlineData("2026-11-28\n2h 5m")]
    [InlineData("2026-11-28\n2h 5m\n20.4 GiB")]
    public void TextIsCentredVerticallyInTheBox(string text)
    {
        var path = WriteImage(SKEncodedImageFormat.Png, 1000, 1500);
        var bytes = BadgeRenderer.Render(path, text, SKEncodedImageFormat.Png, 90, new() { Placement = BadgePlacement.Fixed, Style = BadgeStyle.Box }, false);
        using var bitmap = SKBitmap.Decode(bytes);
        int boxTop = 1500, boxBottom = -1, textTop = 1500, textBottom = -1;
        for (var y = 0; y < 1500; y++)
        {
            for (var x = 0; x < 1000; x++)
            {
                var red = bitmap.GetPixel(x, y).Red;
                if (red is < 60 or > 200)
                {
                    (boxTop, boxBottom) = (Math.Min(boxTop, y), Math.Max(boxBottom, y));
                }

                if (red > 200)
                {
                    (textTop, textBottom) = (Math.Min(textTop, y), Math.Max(textBottom, y));
                }
            }
        }

        Assert.InRange(textTop - boxTop - (boxBottom - textBottom), -4, 4);
    }

    [Fact]
    public void RegistratorWithoutImageProcessorDoesNothing()
    {
        var services = new ServiceCollection();
        new PluginServiceRegistrator().RegisterServices(services, null!);
        Assert.Empty(services);
    }

    private BadgeImageProcessor Create() => new(_inner, () => _config, Path.Combine(_dir, "cache"), NullLogger.Instance);

    private static ImageProcessingOptions Options(string path) => new()
    {
        Item = new Movie { DateCreated = _added },
        Image = new ItemImageInfo { Path = path, Type = ImageType.Primary },
        Quality = 90
    };

    private string WriteImage(SKEncodedImageFormat format, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(new SKColor(120, 60, 60));
        using var data = SKImage.FromBitmap(bitmap).Encode(format, 90);
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private sealed class FakeImageProcessor : IImageProcessor
    {
        public string MimeType { get; set; } = "image/jpeg";

        public IReadOnlyCollection<string> SupportedInputFormats => [];

        public bool SupportsImageCollageCreation => false;

        public Task<(string Path, string? MimeType, DateTime DateModified)> ProcessImage(ImageProcessingOptions options)
            => Task.FromResult<(string, string?, DateTime)>((options.Image.Path, MimeType, DateTime.UnixEpoch));

        public string GetImageCacheTag(BaseItem item, ItemImageInfo image) => "inner-tag";

        public string? GetImageCacheTag(string baseItemPath, DateTime imageDateModified) => "inner-tag";

        public string GetImageCacheTag(BaseItemDto item, ItemImageInfo image) => "inner-tag";

        public string? GetImageCacheTag(BaseItemDto item, ChapterInfo chapter) => null;

        public string? GetImageCacheTag(BaseItem item, ChapterInfo chapter) => null;

        public string? GetImageCacheTag(User user) => null;

        public IReadOnlyCollection<ImageFormat> GetSupportedImageOutputFormats() => [];

        public ImageDimensions GetImageDimensions(string path) => default;

        public ImageDimensions GetImageDimensions(BaseItem item, ItemImageInfo info) => default;

        public string GetImageBlurHash(string path) => string.Empty;

        public string GetImageBlurHash(string path, ImageDimensions imageDimensions) => string.Empty;

        public void CreateImageCollage(ImageCollageOptions options, string? libraryName)
        {
        }
    }
}
