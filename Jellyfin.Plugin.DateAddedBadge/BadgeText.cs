using System.Globalization;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.DateAddedBadge.Configuration;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.DateAddedBadge;

public static class BadgeText
{
    /// <summary>
    /// Gets the text to draw for an item, one line each for the date, the duration and the file size, or null when the item should not have a badge.
    /// </summary>
    public static string? For(BaseItem? item, PluginConfiguration? config)
    {
        if (item is null || config is not { Enabled: true } || !IsEnabled(item.GetBaseItemKind(), config))
        {
            return null;
        }

        var date = Format(item.DateCreated, config.DateFormat, TimeZoneInfo.Local);

        // On shows and seasons the run time is at best a typical episode, not the length of a file, and there is no one file to size.
        var duration = config.ShowDuration && item is Video ? FormatDuration(item.RunTimeTicks) : null;

        // The size Jellyfin stored at its last scan. Asking the disk here would touch it for every poster in every list.
        var size = config.ShowFileSize && item is Video ? FormatSize(item.Size) : null;
        var lines = string.Join('\n', new[] { date, duration, size }.Where(line => line is not null));
        return lines.Length == 0 ? null : lines;
    }

    public static string? FormatSize(long? bytes)
    {
        const double Mebibyte = 1024 * 1024;

        // Anything smaller is a link to a stream or a placeholder, not a video.
        if (bytes is not >= (long)Mebibyte)
        {
            return null;
        }

        // Move up a unit where rounding would otherwise give 1024 of the smaller one.
        var mebibytes = bytes.Value / Mebibyte;
        return mebibytes < 1023.5
            ? string.Create(CultureInfo.InvariantCulture, $"{mebibytes:0} MiB")
            : mebibytes < 1023.95 * 1024
                ? string.Create(CultureInfo.InvariantCulture, $"{mebibytes / 1024:0.0} GiB")
                : string.Create(CultureInfo.InvariantCulture, $"{mebibytes / 1024 / 1024:0.0} TiB");
    }

    public static string? FormatDuration(long? ticks)
    {
        // Nothing real is 100 hours long, and it would not fit.
        if (ticks is not > 0 || ticks >= 100 * TimeSpan.TicksPerHour)
        {
            return null;
        }

        var minutes = Math.Max(1, (long)Math.Round(ticks.Value / (double)TimeSpan.TicksPerMinute, MidpointRounding.AwayFromZero));
        return minutes < 60
            ? string.Create(CultureInfo.InvariantCulture, $"{minutes}m")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes / 60}h {minutes % 60}m");
    }

    public static string? Format(DateTime dateCreated, BadgeDateFormat format, TimeZoneInfo zone)
    {
        // Unset and placeholder dates (0001, 1901, 1904, the Unix epoch) are not real library dates.
        if (dateCreated < new DateTime(1971, 1, 2))
        {
            return null;
        }

        // Jellyfin stores UTC; values that lost their kind on the way are UTC too.
        var utc = dateCreated.Kind == DateTimeKind.Local
            ? dateCreated.ToUniversalTime()
            : DateTime.SpecifyKind(dateCreated, DateTimeKind.Utc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        var pattern = format switch
        {
            BadgeDateFormat.DayMonthYear => "dd/MM/yy",
            BadgeDateFormat.Iso => "yyyy-MM-dd",
            _ => "MM/dd/yy"
        };

        return local.ToString(pattern, CultureInfo.InvariantCulture);
    }

    private static bool IsEnabled(BaseItemKind kind, PluginConfiguration config) => kind switch
    {
        BaseItemKind.Movie => config.ShowOnMovies,
        BaseItemKind.Series => config.ShowOnSeries,
        BaseItemKind.Season => config.ShowOnSeasons,
        BaseItemKind.Episode => config.ShowOnEpisodes,
        BaseItemKind.Video or BaseItemKind.MusicVideo => config.ShowOnOtherVideos,
        _ => false
    };
}
