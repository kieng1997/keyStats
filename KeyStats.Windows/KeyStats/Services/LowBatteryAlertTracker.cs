using System;
using System.Collections.Generic;
using KeyStats.Models;

namespace KeyStats.Services;

/// <summary>
/// Tracks per-device low-battery alert state so notifications fire once per discharge cycle
/// and reset cleanly when the peripheral charges or recovers past a small hysteresis margin.
/// </summary>
public sealed class LowBatteryAlertTracker
{
    private const int RecoveryHysteresisPercent = 5;
    private readonly HashSet<string> _notifiedDeviceIds = new(StringComparer.Ordinal);

    public IReadOnlyList<PeripheralDevice> Evaluate(
        IReadOnlyList<PeripheralDevice> devices,
        bool enabled,
        int threshold)
    {
        if (!enabled || devices.Count == 0)
        {
            if (!enabled)
            {
                _notifiedDeviceIds.Clear();
            }

            return Array.Empty<PeripheralDevice>();
        }

        var clampedThreshold = Math.Max(
            AppSettings.MinimumLowBatteryThreshold,
            Math.Min(AppSettings.MaximumLowBatteryThreshold, threshold));

        var alerts = new List<PeripheralDevice>();
        foreach (var device in devices)
        {
            if (string.IsNullOrWhiteSpace(device.Id)) continue;

            if (device.IsCharging || device.IsFull)
            {
                _notifiedDeviceIds.Remove(device.Id);
                continue;
            }

            if (device.IsOffline || !device.HasBatteryReading)
            {
                continue;
            }

            if (device.BatteryPercent >= clampedThreshold + RecoveryHysteresisPercent)
            {
                _notifiedDeviceIds.Remove(device.Id);
                continue;
            }

            if (device.BatteryPercent <= clampedThreshold && _notifiedDeviceIds.Add(device.Id))
            {
                alerts.Add(device);
            }
        }

        return alerts;
    }

    public void Reset()
    {
        _notifiedDeviceIds.Clear();
    }
}
