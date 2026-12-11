using System;
using System.Windows.Media;
using KeyStats.Models;

namespace KeyStats.Helpers;

public enum BatteryLevelZone
{
    Unknown = 0,
    Sleeping,
    Green,
    Orange,
    Red
}

/// <summary>
/// Unified Green / Orange / Red battery color classification shared by the taskbar capsule ring,
/// the dedicated capsule flyout cards, and the main stats bottom bar.
/// </summary>
public static class BatteryColorHelper
{
    public const int GreenThresholdPercent = 50;
    public const int RedDefaultThresholdPercent = 20;

    public static BatteryLevelZone Classify(PeripheralDevice device, int userLowThreshold = AppSettings.DefaultLowBatteryThreshold)
    {
        if (device == null || device.IsOffline || !device.HasBatteryReading)
        {
            return BatteryLevelZone.Unknown;
        }

        if (device.IsSleeping)
        {
            return BatteryLevelZone.Sleeping;
        }

        if (device.IsCharging || device.IsFull)
        {
            return BatteryLevelZone.Green;
        }

        int redCutoff = Math.Max(RedDefaultThresholdPercent, userLowThreshold);
        if (device.IsLowBattery || device.BatteryPercent <= redCutoff)
        {
            return BatteryLevelZone.Red;
        }

        if (device.BatteryPercent < GreenThresholdPercent)
        {
            return BatteryLevelZone.Orange;
        }

        return BatteryLevelZone.Green;
    }

    public static Color GetAccentColor(BatteryLevelZone zone, bool isDark)
    {
        return zone switch
        {
            BatteryLevelZone.Green => isDark ? Color.FromRgb(0x2E, 0xCC, 0x71) : Color.FromRgb(0x22, 0xC5, 0x5E),
            BatteryLevelZone.Orange => isDark ? Color.FromRgb(0xFB, 0x92, 0x3C) : Color.FromRgb(0xF5, 0x9E, 0x0B),
            BatteryLevelZone.Red => isDark ? Color.FromRgb(0xF8, 0x71, 0x71) : Color.FromRgb(0xEF, 0x44, 0x44),
            BatteryLevelZone.Sleeping => isDark ? Color.FromRgb(0x71, 0x71, 0x7A) : Color.FromRgb(0x9C, 0xA3, 0xAF),
            _ => isDark ? Color.FromRgb(0x63, 0x63, 0x6B) : Color.FromRgb(0xB0, 0xB7, 0xC3)
        };
    }

    public static SolidColorBrush CreateAccentBrush(BatteryLevelZone zone, bool isDark)
    {
        var brush = new SolidColorBrush(GetAccentColor(zone, isDark));
        brush.Freeze();
        return brush;
    }

    public static SolidColorBrush CreateSoftBorderBrush(BatteryLevelZone zone, bool isDark)
    {
        var c = GetAccentColor(zone, isDark);
        byte alpha = isDark ? (byte)0x88 : (byte)0x99;
        var brush = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }
}
