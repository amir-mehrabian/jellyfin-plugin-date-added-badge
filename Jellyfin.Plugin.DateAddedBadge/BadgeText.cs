using System.Globalization;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.DateAddedBadge.Configuration;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.DateAddedBadge;

public static class BadgeText
{
    /// <summary>
    /// Gets the text to draw for an item, or null when the item should not have a badge.
    /// </summary>
    public static string? For(BaseItem? item, PluginConfiguration? config)
    {
        if (item is null || config is not { Enabled: true } || !IsEnabled(item.GetBaseItemKind(), config))
        {
            return null;
        }

        return Format(item.DateCreated, config.DateFormat, TimeZoneInfo.Local);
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
