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
                var bytes = BadgeRenderer.Render(path, "2026-11-28", format, 90, corner, size, false);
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
        var bytes = BadgeRenderer.Render(path, "11/28/26", SKEncodedImageFormat.Png, 90, corner, BadgeSize.Medium, false);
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
    public void EveryGlyphParses(string text)
    {
        var path = WriteImage(SKEncodedImageFormat.Png, 400, 600);
        Assert.NotNull(BadgeRenderer.Render(path, text, SKEncodedImageFormat.Png, 90, BadgeCorner.BottomLeft, BadgeSize.Large, false));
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
        var bytes = BadgeRenderer.Render(path, "11/28/26", SKEncodedImageFormat.Png, 90, corner, BadgeSize.Large, true);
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
    public void AnimatedPngIsLeftAlone()
    {
        var png = File.ReadAllBytes(WriteImage(SKEncodedImageFormat.Png, 40, 60));
        byte[] chunk = [0, 0, 0, 8, .. "acTL"u8, 0, 0, 0, 2, 0, 0, 0, 0, 0xF3, 0x8D, 0x93, 0x70];
        var path = Path.Combine(_dir, "a.png");
        File.WriteAllBytes(path, [.. png[..33], .. chunk, .. png[33..]]);
        Assert.Null(BadgeRenderer.Render(path, "11/28/26", SKEncodedImageFormat.Png, 90, BadgeCorner.BottomLeft, BadgeSize.Medium, true));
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
