using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.DateAddedBadge.Configuration;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Jellyfin.Plugin.DateAddedBadge;

/// <summary>
/// Passes everything to the server's image processor, then adds a badge to primary images as they are served.
/// Source images are never modified, and any failure falls back to the server's own result.
/// </summary>
public sealed class BadgeImageProcessor : IImageProcessor, IDisposable
{
    private readonly IImageProcessor _inner;
    private readonly Func<PluginConfiguration?> _config;
    private readonly string _cacheDirectory;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _renderLimit = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 3));

    public BadgeImageProcessor(IImageProcessor inner, Func<PluginConfiguration?> config, string cacheDirectory, ILogger logger)
    {
        _inner = inner;
        _config = config;
        _cacheDirectory = cacheDirectory;
        _logger = logger;
    }

    public IReadOnlyCollection<string> SupportedInputFormats => _inner.SupportedInputFormats;

    public bool SupportsImageCollageCreation => _inner.SupportsImageCollageCreation;

    public async Task<(string Path, string? MimeType, DateTime DateModified)> ProcessImage(ImageProcessingOptions options)
    {
        var result = await _inner.ProcessImage(options).ConfigureAwait(false);
        try
        {
            return await AddBadge(options, result).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not draw the date badge on {Path}; serving the image without it", result.Path);
            return result;
        }
    }

    /// <summary>
    /// Clients cache images by tag for a year, so the tag has to change whenever the badge does.
    /// </summary>
    public string GetImageCacheTag(BaseItem item, ItemImageInfo image)
    {
        var tag = _inner.GetImageCacheTag(item, image);
        if (image.Type != ImageType.Primary)
        {
            return tag;
        }

        try
        {
            var config = _config();
            return BadgeText.For(item, config) is { } text
                ? Hash(string.Join('|', tag, BadgeKey(text, config!)))
                : tag;
        }
        catch (Exception ex)
        {
            // Callers drop the image entirely when this throws.
            _logger.LogDebug(ex, "Could not add the date badge to the image tag");
            return tag;
        }
    }

    public string? GetImageCacheTag(string baseItemPath, DateTime imageDateModified) => _inner.GetImageCacheTag(baseItemPath, imageDateModified);

    public string GetImageCacheTag(BaseItemDto item, ItemImageInfo image) => _inner.GetImageCacheTag(item, image);

    public string? GetImageCacheTag(BaseItemDto item, ChapterInfo chapter) => _inner.GetImageCacheTag(item, chapter);

    public string? GetImageCacheTag(BaseItem item, ChapterInfo chapter) => _inner.GetImageCacheTag(item, chapter);

    public string? GetImageCacheTag(User user) => _inner.GetImageCacheTag(user);

    public IReadOnlyCollection<ImageFormat> GetSupportedImageOutputFormats() => _inner.GetSupportedImageOutputFormats();

    public ImageDimensions GetImageDimensions(string path) => _inner.GetImageDimensions(path);

    public ImageDimensions GetImageDimensions(BaseItem item, ItemImageInfo info) => _inner.GetImageDimensions(item, info);

    public string GetImageBlurHash(string path) => _inner.GetImageBlurHash(path);

    public string GetImageBlurHash(string path, ImageDimensions imageDimensions) => _inner.GetImageBlurHash(path, imageDimensions);

    public void CreateImageCollage(ImageCollageOptions options, string? libraryName) => _inner.CreateImageCollage(options, libraryName);

    public void Dispose()
    {
        (_inner as IDisposable)?.Dispose();
        _renderLimit.Dispose();
    }

    private static string BadgeKey(string text, PluginConfiguration config)
        => string.Create(CultureInfo.InvariantCulture, $"{BadgeRenderer.Version}|{text}|{config.Corner}|{config.Size}|{config.Placement}|{config.Style}");

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));

    private async Task<(string Path, string? MimeType, DateTime DateModified)> AddBadge(
        ImageProcessingOptions options,
        (string Path, string? MimeType, DateTime DateModified) source)
    {
        if (options.Image?.Type != ImageType.Primary || options.Blur > 0)
        {
            return source;
        }

        var config = _config();
        if (BadgeText.For(options.Item, config) is not { } text
            || BadgeRenderer.FormatForMimeType(source.MimeType) is not { } format)
        {
            return source;
        }

        var sourceFile = new FileInfo(source.Path);
        if (!sourceFile.Exists)
        {
            return source;
        }

        // Clients crop these to a 2:3 poster, even when the only image available is a wide one.
        var posterCrop = options.Item is Movie or Series or Season;
        var extension = format switch
        {
            SKEncodedImageFormat.Jpeg => ".jpg",
            SKEncodedImageFormat.Png => ".png",
            _ => ".webp"
        };
        var key = Hash(string.Create(
            CultureInfo.InvariantCulture,
            $"{source.Path}|{sourceFile.LastWriteTimeUtc.Ticks}|{sourceFile.Length}|{options.Quality}|{posterCrop}|{BadgeKey(text, config!)}"));
        var cachePath = Path.Combine(_cacheDirectory, key[..1], key + extension);

        if (!File.Exists(cachePath))
        {
            await _renderLimit.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!File.Exists(cachePath))
                {
                    var bytes = BadgeRenderer.Render(source.Path, text, format, options.Quality, config!, posterCrop, options.Image.Path);
                    if (bytes is null)
                    {
                        return source;
                    }

                    await WriteAtomically(cachePath, bytes).ConfigureAwait(false);
                }
            }
            finally
            {
                _renderLimit.Release();
            }
        }

        var badgeDate = File.GetLastWriteTimeUtc(cachePath);
        return (cachePath, source.MimeType, badgeDate > source.DateModified ? badgeDate : source.DateModified);
    }

    private static async Task WriteAtomically(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
