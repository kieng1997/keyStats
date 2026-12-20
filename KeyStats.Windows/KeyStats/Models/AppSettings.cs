using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace KeyStats.Models;

public class AppSettings
{
    public const double DefaultMouseMetersPerPixel = 0.00005;
    public const int DefaultMouseScrollStepsPerRevolution = 24;
    public const string FloatingStatsSingleRowLayoutMode = "singleRow";
    public const string FloatingStatsDoubleRowLayoutMode = "doubleRow";
    public const int FloatingStatsLayoutBaseFontSize = 11;
    public const int DefaultFloatingStatsFontSize = 12;
    public const int MinimumFloatingStatsFontSize = 9;
    public const int MaximumFloatingStatsFontSize = 22;
    public const int DefaultBackupIntervalDays = 1;
    public const int DefaultBackupRetentionDays = 7;
    public const int DefaultPopupMouseTotalsRangeIndex = 3;
    public const int DefaultPopupHistoryRangeIndex = 1;
    public const int DefaultPopupHistoryMetricIndex = 0;
    public const int DefaultPopupHistoryChartStyleIndex = 0;
    public const string HeatmapColorSchemeDefault = "default";
    public const string HeatmapColorSchemeWarm = "warm";
    public const string HeatmapColorSchemeSpectrum = "spectrum";
    public const string HeatmapColorSchemeGreen = "green";
    public const string HeatmapColorSchemeTeal = "teal";
    public const string HeatmapColorSchemePurple = "purple";
    public const string HeatmapColorSchemeRose = "rose";
    public const string HeatmapColorSchemeCustom = "custom";
    public const string ThemeSystem = "system";
    public const string ThemeLight = "light";
    public const string ThemeDark = "dark";
    public const int DefaultLowBatteryThreshold = 15;
    public const int MinimumLowBatteryThreshold = 5;
    public const int MaximumLowBatteryThreshold = 50;
    private int _floatingStatsFontSize = DefaultFloatingStatsFontSize;
    private string _themePreference = ThemeSystem;
    private int _backupIntervalDays = DefaultBackupIntervalDays;
    private int _backupRetentionDays = DefaultBackupRetentionDays;
    private int _popupMouseTotalsRangeIndex = DefaultPopupMouseTotalsRangeIndex;
    private int _popupHistoryRangeIndex = DefaultPopupHistoryRangeIndex;
    private int _popupHistoryMetricIndex = DefaultPopupHistoryMetricIndex;
    private int _popupHistoryChartStyleIndex = DefaultPopupHistoryChartStyleIndex;
    private int _lowBatteryThreshold = DefaultLowBatteryThreshold;
    private List<string> _pinnedBatteryDeviceIds = new();

    [JsonPropertyName("notificationsEnabled")]
    public bool NotificationsEnabled { get; set; }

    [JsonPropertyName("keyPressNotifyThreshold")]
    public int KeyPressNotifyThreshold { get; set; } = 1000;

    [JsonPropertyName("clickNotifyThreshold")]
    public int ClickNotifyThreshold { get; set; } = 1000;

    [JsonPropertyName("ignoreBlockedKeyboardEvents")]
    public bool IgnoreBlockedKeyboardEvents { get; set; }

    [JsonPropertyName("backupIntervalDays")]
    public int BackupIntervalDays
    {
        get => _backupIntervalDays;
        set => _backupIntervalDays = value > 0 ? value : DefaultBackupIntervalDays;
    }

    [JsonPropertyName("backupRetentionDays")]
    public int BackupRetentionDays
    {
        get => _backupRetentionDays;
        set => _backupRetentionDays = value > 0 ? value : DefaultBackupRetentionDays;
    }

    [JsonPropertyName("launchAtStartup")]
    public bool LaunchAtStartup { get; set; }

    [JsonPropertyName("mouseMetersPerPixel")]
    public double MouseMetersPerPixel { get; set; } = DefaultMouseMetersPerPixel;

    [JsonPropertyName("mouseDistanceUnit")]
    public string MouseDistanceUnit { get; set; } = "auto"; // auto | px

    [JsonPropertyName("mouseScrollPpi")]
    public int MouseScrollPpi { get; set; } = 92;

    [JsonPropertyName("mouseScrollStepsPerRevolution")]
    public int MouseScrollStepsPerRevolution { get; set; } = DefaultMouseScrollStepsPerRevolution;

    [JsonPropertyName("keyHistorySelectedRangeIndex")]
    public int KeyHistorySelectedRangeIndex { get; set; } = 1;

    [JsonPropertyName("popupMouseTotalsRangeIndex")]
    public int PopupMouseTotalsRangeIndex
    {
        get => _popupMouseTotalsRangeIndex;
        set => _popupMouseTotalsRangeIndex = value is >= 0 and <= 3 ? value : DefaultPopupMouseTotalsRangeIndex;
    }

    [JsonPropertyName("popupHistoryRangeIndex")]
    public int PopupHistoryRangeIndex
    {
        get => _popupHistoryRangeIndex;
        set => _popupHistoryRangeIndex = value is >= 0 and <= 3 ? value : DefaultPopupHistoryRangeIndex;
    }

    [JsonPropertyName("popupHistoryMetricIndex")]
    public int PopupHistoryMetricIndex
    {
        get => _popupHistoryMetricIndex;
        set => _popupHistoryMetricIndex = value is >= 0 and <= 3 ? value : DefaultPopupHistoryMetricIndex;
    }

    [JsonPropertyName("popupHistoryChartStyleIndex")]
    public int PopupHistoryChartStyleIndex
    {
        get => _popupHistoryChartStyleIndex;
        set => _popupHistoryChartStyleIndex = value is 0 or 1 ? value : DefaultPopupHistoryChartStyleIndex;
    }

    [JsonPropertyName("mainWindowLeft")]
    public double? MainWindowLeft { get; set; }

    [JsonPropertyName("mainWindowTop")]
    public double? MainWindowTop { get; set; }

    [JsonPropertyName("mainWindowWidth")]
    public double? MainWindowWidth { get; set; }

    [JsonPropertyName("mainWindowHeight")]
    public double? MainWindowHeight { get; set; }

    [JsonPropertyName("keyboardHeatmapWindowWidth")]
    public double? KeyboardHeatmapWindowWidth { get; set; }

    [JsonPropertyName("keyboardHeatmapWindowHeight")]
    public double? KeyboardHeatmapWindowHeight { get; set; }

    [JsonPropertyName("keyHistoryWindowWidth")]
    public double? KeyHistoryWindowWidth { get; set; }

    [JsonPropertyName("keyHistoryWindowHeight")]
    public double? KeyHistoryWindowHeight { get; set; }

    [JsonPropertyName("appStatsWindowWidth")]
    public double? AppStatsWindowWidth { get; set; }

    [JsonPropertyName("appStatsWindowHeight")]
    public double? AppStatsWindowHeight { get; set; }

    [JsonPropertyName("floatingStatsEnabled")]
    public bool FloatingStatsEnabled { get; set; }

    [JsonPropertyName("floatingStatsPrimaryMetric")]
    public string FloatingStatsPrimaryMetric { get; set; } = "keyPresses";

    [JsonPropertyName("floatingStatsSecondaryMetric")]
    public string FloatingStatsSecondaryMetric { get; set; } = "totalClicks";

    [JsonPropertyName("floatingStatsLayoutMode")]
    public string FloatingStatsLayoutMode { get; set; } = FloatingStatsDoubleRowLayoutMode;

    [JsonPropertyName("floatingStatsFontSize")]
    public int FloatingStatsFontSize
    {
        get => _floatingStatsFontSize;
        set => _floatingStatsFontSize = Math.Max(
            MinimumFloatingStatsFontSize,
            Math.Min(MaximumFloatingStatsFontSize, value));
    }

    [JsonPropertyName("floatingStatsLeft")]
    public double? FloatingStatsLeft { get; set; }

    [JsonPropertyName("floatingStatsTop")]
    public double? FloatingStatsTop { get; set; }

    [JsonPropertyName("floatingStatsMonitorDeviceName")]
    public string? FloatingStatsMonitorDeviceName { get; set; }

    [JsonPropertyName("floatingStatsTopmost")]
    public bool FloatingStatsTopmost { get; set; } = true;

    [JsonPropertyName("floatingStatsPositionLocked")]
    public bool FloatingStatsPositionLocked { get; set; }

    [JsonPropertyName("heatmapColorScheme")]
    public string HeatmapColorScheme { get; set; } = HeatmapColorSchemeDefault;  // "default" | "warm" | "spectrum" | "green" | "teal" | "purple" | "rose" | "custom"

    [JsonPropertyName("heatmapCustomLowColor")]
    public string HeatmapCustomLowColor { get; set; } = "#FFE082";

    [JsonPropertyName("heatmapCustomHighColor")]
    public string HeatmapCustomHighColor { get; set; } = "#C62828";

    [JsonPropertyName("languagePreference")]
    public string LanguagePreference { get; set; } = "system";  // "system" | "zh-Hans" | "zh-Hant" | "en"

    [JsonPropertyName("themePreference")]
    public string ThemePreference
    {
        get => _themePreference;
        set => _themePreference = value is ThemeLight or ThemeDark ? value : ThemeSystem;
    }

    internal bool? DarkThemeOverride => ThemePreference switch
    {
        ThemeDark => true,
        ThemeLight => false,
        _ => null
    };

    /// <summary>
    /// Absolute local path of the desktop pet model folder. Null means no model chosen yet.
    /// </summary>
    [JsonPropertyName("desktopPetModelPath")]
    public string? DesktopPetModelPath { get; set; }

    /// <summary>
    /// Id of the bundled desktop pet preset ("ds-standard", "nailin-keyboard"). Null means the
    /// legacy custom path (or nothing) applies; preset ids are only ever matched against fixed
    /// literals, never turned into paths from arbitrary settings strings.
    /// </summary>
    [JsonPropertyName("desktopPetPresetId")]
    public string? DesktopPetPresetId { get; set; }

    [JsonPropertyName("peripheralBatteryEnabled")]
    public bool PeripheralBatteryEnabled { get; set; } = false;

    [JsonPropertyName("taskbarBatteryCapsuleEnabled")]
    public bool TaskbarBatteryCapsuleEnabled { get; set; } = true;

    [JsonPropertyName("taskbarBatteryMonitorDeviceName")]
    public string? TaskbarBatteryMonitorDeviceName { get; set; }

    [JsonPropertyName("lowBatteryNotificationEnabled")]
    public bool LowBatteryNotificationEnabled { get; set; } = true;

    [JsonPropertyName("lowBatteryThreshold")]
    public int LowBatteryThreshold
    {
        get => _lowBatteryThreshold;
        set => _lowBatteryThreshold = Math.Max(
            MinimumLowBatteryThreshold,
            Math.Min(MaximumLowBatteryThreshold, value));
    }

    [JsonPropertyName("pinnedBatteryDeviceIds")]
    public List<string> PinnedBatteryDeviceIds
    {
        get => _pinnedBatteryDeviceIds;
        set => _pinnedBatteryDeviceIds = value != null
            ? new List<string>(value)
            : new List<string>();
    }

    /// <summary>
    /// Detached copy used when persisting settings so background serialization never races with UI edits.
    /// </summary>
    internal AppSettings Snapshot()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy._pinnedBatteryDeviceIds = new List<string>(_pinnedBatteryDeviceIds);
        return copy;
    }
}
