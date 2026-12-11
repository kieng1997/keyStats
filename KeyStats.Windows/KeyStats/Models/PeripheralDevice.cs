using System;
using System.Collections.Generic;
using System.Text.Json;

namespace KeyStats.Models;

public enum PeripheralDeviceKind
{
    Unknown = 0,
    Mouse,
    Keyboard,
    Headset,
    Earbuds,
    Gamepad,
    Stylus,
    Speaker,
    Other
}

public enum PeripheralConnectionKind
{
    Unknown = 0,
    Dongle24G,
    Bluetooth,
    Wired,
    NearLink
}

public enum PeripheralPowerState
{
    Unknown = 0,
    Discharging,
    Charging,
    Full,
    Sleeping,
    Offline
}

public sealed class PeripheralDevice
{
    public PeripheralDevice(
        string id,
        string name,
        string brand,
        string vid,
        string pid,
        PeripheralDeviceKind kind,
        PeripheralConnectionKind connection,
        PeripheralPowerState powerState,
        int batteryPercent,
        int voltageMv,
        int signalPercent,
        bool isLowBattery,
        bool isEstimated,
        int batteryLeft,
        int batteryRight,
        int batteryCase,
        bool hasBatteryParts,
        ulong updatedMs)
    {
        Id = id;
        Name = name;
        Brand = brand;
        Vid = vid;
        Pid = pid;
        Kind = kind;
        Connection = connection;
        PowerState = powerState;
        BatteryPercent = batteryPercent;
        VoltageMv = voltageMv;
        SignalPercent = signalPercent;
        IsLowBattery = isLowBattery;
        IsEstimated = isEstimated;
        BatteryLeft = batteryLeft;
        BatteryRight = batteryRight;
        BatteryCase = batteryCase;
        HasBatteryParts = hasBatteryParts;
        UpdatedMs = updatedMs;
    }

    public string Id { get; }
    public string Name { get; }
    public string Brand { get; }
    public string Vid { get; }
    public string Pid { get; }
    public PeripheralDeviceKind Kind { get; }
    public PeripheralConnectionKind Connection { get; }
    public PeripheralPowerState PowerState { get; }
    public int BatteryPercent { get; }
    public int VoltageMv { get; }
    public int SignalPercent { get; }
    public bool IsLowBattery { get; }
    public bool IsEstimated { get; }
    public int BatteryLeft { get; }
    public int BatteryRight { get; }
    public int BatteryCase { get; }
    public bool HasBatteryParts { get; }
    public ulong UpdatedMs { get; }

    public bool HasBatteryReading => BatteryPercent >= 0;
    public bool IsCharging => PowerState == PeripheralPowerState.Charging;
    public bool IsFull => PowerState == PeripheralPowerState.Full;
    public bool IsSleeping => PowerState == PeripheralPowerState.Sleeping;
    public bool IsOffline => PowerState == PeripheralPowerState.Offline;

    public string DisplayBatteryText => HasBatteryReading
        ? $"{(IsEstimated ? "~" : string.Empty)}{BatteryPercent}%"
        : "--";

    public string ConnectionBadge => Connection switch
    {
        PeripheralConnectionKind.Dongle24G => "2.4G",
        PeripheralConnectionKind.Bluetooth => "BT",
        PeripheralConnectionKind.Wired => "USB",
        PeripheralConnectionKind.NearLink => "星闪",
        _ => ""
    };

    /// <summary>
    /// Segoe MDL2 Assets glyph matching the peripheral form factor.
    /// </summary>
    public string KindGlyph => Kind switch
    {
        PeripheralDeviceKind.Mouse => "\uE962",
        PeripheralDeviceKind.Keyboard => "\uE765",
        PeripheralDeviceKind.Headset => "\uE7F6",
        PeripheralDeviceKind.Earbuds => "\uE7F6",
        PeripheralDeviceKind.Gamepad => "\uE7FC",
        PeripheralDeviceKind.Stylus => "\uEDFB",
        PeripheralDeviceKind.Speaker => "\uE7F5",
        _ => "\uE964"
    };

    public string PartsSummary
    {
        get
        {
            if (!HasBatteryParts) return string.Empty;
            var parts = new List<string>(3);
            if (BatteryLeft >= 0) parts.Add($"L {BatteryLeft}%");
            if (BatteryRight >= 0) parts.Add($"R {BatteryRight}%");
            if (BatteryCase >= 0) parts.Add($"C {BatteryCase}%");
            return string.Join(" · ", parts);
        }
    }

    public string BuildTooltipText()
    {
        var label = string.IsNullOrWhiteSpace(Name) ? Id : Name;
        var conn = string.IsNullOrEmpty(ConnectionBadge) ? string.Empty : $" [{ConnectionBadge}]";
        var state = PowerState switch
        {
            PeripheralPowerState.Charging => " ⚡",
            PeripheralPowerState.Full => " ✓",
            PeripheralPowerState.Sleeping => " (休眠)",
            PeripheralPowerState.Offline => " (离线)",
            _ => string.Empty
        };

        var main = $"{label}{conn}\n{DisplayBatteryText}{state}";
        if (HasBatteryParts && !string.IsNullOrEmpty(PartsSummary))
        {
            main += $"\n{PartsSummary}";
        }
        else if (VoltageMv > 0)
        {
            main += $" ({VoltageMv} mV)";
        }

        return main;
    }
}

public static class PeripheralDeviceJsonParser
{
    public static IReadOnlyList<PeripheralDevice> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<PeripheralDevice>();
        }

        try
        {
            using var doc = JsonDocument.Parse(json!);
            if (!doc.RootElement.TryGetProperty("devices", out var devicesElem) ||
                devicesElem.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<PeripheralDevice>();
            }

            var list = new List<PeripheralDevice>(devicesElem.GetArrayLength());
            foreach (var item in devicesElem.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;

                var id = GetString(item, "id");
                if (string.IsNullOrWhiteSpace(id)) continue;

                var name = GetString(item, "name");
                if (string.IsNullOrWhiteSpace(name)) name = id;

                list.Add(new PeripheralDevice(
                    id: id,
                    name: name,
                    brand: GetString(item, "brand"),
                    vid: GetString(item, "vid"),
                    pid: GetString(item, "pid"),
                    kind: ParseKind(GetString(item, "kind")),
                    connection: ParseConnection(GetString(item, "conn")),
                    powerState: ParsePowerState(GetString(item, "power_state")),
                    batteryPercent: GetInt(item, "battery_percent", -1),
                    voltageMv: GetInt(item, "voltage_mv", 0),
                    signalPercent: GetInt(item, "signal_percent", -1),
                    isLowBattery: GetBool(item, "is_low_battery"),
                    isEstimated: GetBool(item, "is_estimated"),
                    batteryLeft: GetInt(item, "battery_left", -1),
                    batteryRight: GetInt(item, "battery_right", -1),
                    batteryCase: GetInt(item, "battery_case", -1),
                    hasBatteryParts: GetBool(item, "battery_parts"),
                    updatedMs: GetUInt64(item, "updated_ms")));
            }

            return list;
        }
        catch (JsonException)
        {
            return Array.Empty<PeripheralDevice>();
        }
    }

    private static string GetString(JsonElement obj, string prop)
    {
        return obj.TryGetProperty(prop, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static int GetInt(JsonElement obj, string prop, int fallback)
    {
        return obj.TryGetProperty(prop, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var num)
            ? num
            : fallback;
    }

    private static ulong GetUInt64(JsonElement obj, string prop)
    {
        return obj.TryGetProperty(prop, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetUInt64(out var num)
            ? num
            : 0UL;
    }

    private static bool GetBool(JsonElement obj, string prop)
    {
        return obj.TryGetProperty(prop, out var value) && value.ValueKind == JsonValueKind.True;
    }

    private static PeripheralDeviceKind ParseKind(string value) => value switch
    {
        "mouse" => PeripheralDeviceKind.Mouse,
        "keyboard" => PeripheralDeviceKind.Keyboard,
        "headset" => PeripheralDeviceKind.Headset,
        "earbuds" => PeripheralDeviceKind.Earbuds,
        "gamepad" => PeripheralDeviceKind.Gamepad,
        "stylus" => PeripheralDeviceKind.Stylus,
        "speaker" => PeripheralDeviceKind.Speaker,
        "other" => PeripheralDeviceKind.Other,
        _ => PeripheralDeviceKind.Unknown
    };

    private static PeripheralConnectionKind ParseConnection(string value) => value switch
    {
        "2.4g" => PeripheralConnectionKind.Dongle24G,
        "bluetooth" => PeripheralConnectionKind.Bluetooth,
        "wired" => PeripheralConnectionKind.Wired,
        "nearlink" => PeripheralConnectionKind.NearLink,
        _ => PeripheralConnectionKind.Unknown
    };

    private static PeripheralPowerState ParsePowerState(string value) => value switch
    {
        "discharging" => PeripheralPowerState.Discharging,
        "charging" => PeripheralPowerState.Charging,
        "full" => PeripheralPowerState.Full,
        "sleeping" => PeripheralPowerState.Sleeping,
        "offline" => PeripheralPowerState.Offline,
        _ => PeripheralPowerState.Unknown
    };
}
