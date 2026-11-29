using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.DateAddedBadge.Configuration;

public enum BadgeCorner
{
    BottomLeft,
    BottomRight,
    TopLeft,
    TopRight
}

public enum BadgeSize
{
    Small,
    Medium,
    Large
}

public enum BadgeDateFormat
{
    /// <summary>11/28/26.</summary>
    MonthDayYear,

    /// <summary>28/11/26.</summary>
    DayMonthYear,

    /// <summary>2026-11-28.</summary>
    Iso
}

public class PluginConfiguration : BasePluginConfiguration
{
    public bool ShowOnMovies { get; set; } = true;

    public bool ShowOnSeries { get; set; } = true;

    public bool ShowOnSeasons { get; set; } = true;

    public bool ShowOnEpisodes { get; set; }

    public bool ShowOnOtherVideos { get; set; }

    public BadgeDateFormat DateFormat { get; set; } = BadgeDateFormat.MonthDayYear;

    public BadgeCorner Corner { get; set; } = BadgeCorner.BottomLeft;

    public BadgeSize Size { get; set; } = BadgeSize.Medium;
}
