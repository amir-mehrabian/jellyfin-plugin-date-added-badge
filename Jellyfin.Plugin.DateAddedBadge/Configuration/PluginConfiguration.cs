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

public enum BadgeStyle
{
    /// <summary>White text with a thin black outline.</summary>
    Outline,

    /// <summary>White text on a dark box.</summary>
    Box
}

public enum BadgePlacement
{
    /// <summary>Near the chosen corner, moved away from text on the poster.</summary>
    Smart,

    /// <summary>Always in the chosen corner.</summary>
    Fixed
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
    /// <summary>Gets or sets a value indicating whether any badge is drawn at all.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the duration is drawn under the date.</summary>
    public bool ShowDuration { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the size of the file is drawn under the duration.</summary>
    public bool ShowFileSize { get; set; } = true;

    public bool ShowOnMovies { get; set; } = true;

    public bool ShowOnSeries { get; set; } = true;

    public bool ShowOnSeasons { get; set; } = true;

    public bool ShowOnEpisodes { get; set; }

    public bool ShowOnOtherVideos { get; set; }

    public BadgeDateFormat DateFormat { get; set; } = BadgeDateFormat.MonthDayYear;

    public BadgeCorner Corner { get; set; } = BadgeCorner.BottomLeft;

    public BadgePlacement Placement { get; set; } = BadgePlacement.Smart;

    public BadgeStyle Style { get; set; } = BadgeStyle.Outline;

    public BadgeSize Size { get; set; } = BadgeSize.Medium;
}
