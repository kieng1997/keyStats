using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using KeyStats.Helpers;
using KeyStats.Models;
using KeyStats.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyStats.Tests;

[TestClass]
public sealed class PeripheralBatteryTests
{
    [TestMethod]
    public void ParseDevicesJson_ParsesStandardAndAirPodsParts()
    {
        const string json = @"{
          ""api_version"": 2,
          ""count"": 2,
          ""devices"": [
            {
              ""id"": ""logi:046D:C547:1"",
              ""name"": ""G PRO X SUPERLIGHT 2"",
              ""brand"": ""Logitech"",
              ""vid"": ""0x046D"",
              ""pid"": ""0xC547"",
              ""kind"": ""mouse"",
              ""conn"": ""2.4g"",
              ""power_state"": ""discharging"",
              ""battery_percent"": 76,
              ""voltage_mv"": 3950,
              ""signal_percent"": -1,
              ""is_low_battery"": false,
              ""is_estimated"": false,
              ""battery_left"": -1,
              ""battery_right"": -1,
              ""battery_case"": -1,
              ""battery_parts"": false,
              ""updated_ms"": 123456
            },
            {
              ""id"": ""apple:airpods4"",
              ""name"": ""AirPods 4"",
              ""brand"": ""Apple"",
              ""vid"": ""0x004C"",
              ""pid"": ""0x2019"",
              ""kind"": ""earbuds"",
              ""conn"": ""bluetooth"",
              ""power_state"": ""charging"",
              ""battery_percent"": 80,
              ""voltage_mv"": 0,
              ""signal_percent"": -1,
              ""is_low_battery"": false,
              ""is_estimated"": true,
              ""battery_left"": 80,
              ""battery_right"": 85,
              ""battery_case"": 62,
              ""battery_parts"": true,
              ""updated_ms"": 123999
            }
          ]
        }";

        var devices = PeripheralDeviceJsonParser.Parse(json);

        Assert.AreEqual(2, devices.Count);

        var mouse = devices[0];
        Assert.AreEqual("logi:046D:C547:1", mouse.Id);
        Assert.AreEqual("G PRO X SUPERLIGHT 2", mouse.Name);
        Assert.AreEqual("Logitech", mouse.Brand);
        Assert.AreEqual(PeripheralDeviceKind.Mouse, mouse.Kind);
        Assert.AreEqual(PeripheralConnectionKind.Dongle24G, mouse.Connection);
        Assert.AreEqual(PeripheralPowerState.Discharging, mouse.PowerState);
        Assert.AreEqual(76, mouse.BatteryPercent);
        Assert.AreEqual(3950, mouse.VoltageMv);
        Assert.IsTrue(mouse.HasBatteryReading);
        Assert.IsFalse(mouse.IsCharging);
        Assert.IsFalse(mouse.HasBatteryParts);
        Assert.AreEqual("76%", mouse.DisplayBatteryText);

        var pods = devices[1];
        Assert.AreEqual(PeripheralDeviceKind.Earbuds, pods.Kind);
        Assert.AreEqual(PeripheralConnectionKind.Bluetooth, pods.Connection);
        Assert.AreEqual(PeripheralPowerState.Charging, pods.PowerState);
        Assert.IsTrue(pods.IsCharging);
        Assert.IsTrue(pods.IsEstimated);
        Assert.AreEqual("~80%", pods.DisplayBatteryText);
        Assert.IsTrue(pods.HasBatteryParts);
        Assert.AreEqual(80, pods.BatteryLeft);
        Assert.AreEqual(85, pods.BatteryRight);
        Assert.AreEqual(62, pods.BatteryCase);
    }

    [TestMethod]
    public void ParseDevicesJson_InvalidOrEmpty_ReturnsEmptyList()
    {
        Assert.AreEqual(0, PeripheralDeviceJsonParser.Parse(null).Count);
        Assert.AreEqual(0, PeripheralDeviceJsonParser.Parse("").Count);
        Assert.AreEqual(0, PeripheralDeviceJsonParser.Parse("{not-json").Count);
    }

    [TestMethod]
    public void LowBatteryAlertTracker_TriggersOnce_ResetsAfterRechargeOrHysteresis()
    {
        var tracker = new LowBatteryAlertTracker();

        PeripheralDevice MakeMouse(int percent, PeripheralPowerState state = PeripheralPowerState.Discharging) =>
            new PeripheralDevice(
                id: "mouse-1",
                name: "Viper V3 Pro",
                brand: "Razer",
                vid: "0x1532",
                pid: "0x00C1",
                kind: PeripheralDeviceKind.Mouse,
                connection: PeripheralConnectionKind.Dongle24G,
                powerState: state,
                batteryPercent: percent,
                voltageMv: 0,
                signalPercent: -1,
                isLowBattery: percent <= 10,
                isEstimated: false,
                batteryLeft: -1,
                batteryRight: -1,
                batteryCase: -1,
                hasBatteryParts: false,
                updatedMs: 1);

        // Above threshold -> no alert
        Assert.AreEqual(0, tracker.Evaluate(new[] { MakeMouse(30) }, enabled: true, threshold: 15).Count);

        // Drops to threshold -> triggers once
        var first = tracker.Evaluate(new[] { MakeMouse(15) }, enabled: true, threshold: 15);
        Assert.AreEqual(1, first.Count);
        Assert.AreEqual("mouse-1", first[0].Id);

        // Still low -> does not repeat
        Assert.AreEqual(0, tracker.Evaluate(new[] { MakeMouse(12) }, enabled: true, threshold: 15).Count);

        // Small jitter within hysteresis (< threshold + 5) -> still armed/not reset
        Assert.AreEqual(0, tracker.Evaluate(new[] { MakeMouse(18) }, enabled: true, threshold: 15).Count);
        Assert.AreEqual(0, tracker.Evaluate(new[] { MakeMouse(14) }, enabled: true, threshold: 15).Count);

        // Recharging resets state -> no alert while charging, alerts again once unplugged & low
        Assert.AreEqual(0, tracker.Evaluate(new[] { MakeMouse(14, PeripheralPowerState.Charging) }, enabled: true, threshold: 15).Count);
        var second = tracker.Evaluate(new[] { MakeMouse(14, PeripheralPowerState.Discharging) }, enabled: true, threshold: 15);
        Assert.AreEqual(1, second.Count);

        // Recovery past hysteresis (>= threshold + 5) resets state
        Assert.AreEqual(0, tracker.Evaluate(new[] { MakeMouse(25) }, enabled: true, threshold: 15).Count);
        var third = tracker.Evaluate(new[] { MakeMouse(10) }, enabled: true, threshold: 15);
        Assert.AreEqual(1, third.Count);

        // Disabled -> never triggers
        Assert.AreEqual(0, tracker.Evaluate(new[] { MakeMouse(5) }, enabled: false, threshold: 15).Count);
    }

    [TestMethod]
    public void TaskbarCapsuleLayout_FitsCapsulesAndHitTestsAccurately()
    {
        // Space length 428px, cell 72px, gap 4px => (428 - 4) / 76 = 5 slots
        Assert.AreEqual(3, TaskbarCapsuleLayout.FitCapsules(first: 100, end: 528, cell: 72, gap: 4, count: 3));
        Assert.AreEqual(5, TaskbarCapsuleLayout.FitCapsules(first: 100, end: 528, cell: 72, gap: 4, count: 8));
        Assert.AreEqual(0, TaskbarCapsuleLayout.FitCapsules(first: 100, end: 150, cell: 72, gap: 4, count: 2));

        // Horizontal hit test: 2 capsules, width 72, gap 4
        Assert.AreEqual(0, TaskbarCapsuleLayout.HitTest(x: 10, y: 10, visibleCount: 2, cellW: 72, cellH: 26, gap: 4, vertical: false));
        Assert.AreEqual(-1, TaskbarCapsuleLayout.HitTest(x: 73, y: 10, visibleCount: 2, cellW: 72, cellH: 26, gap: 4, vertical: false));
        Assert.AreEqual(1, TaskbarCapsuleLayout.HitTest(x: 80, y: 10, visibleCount: 2, cellW: 72, cellH: 26, gap: 4, vertical: false));
        Assert.AreEqual(-1, TaskbarCapsuleLayout.HitTest(x: 160, y: 10, visibleCount: 2, cellW: 72, cellH: 26, gap: 4, vertical: false));
    }

    [TestMethod]
    public void AppSettings_PeripheralBatterySettings_PersistAndSnapshotDetached()
    {
        // Default must be disabled so peripheral scanning is completely opt-in.
        var defaults = new AppSettings();
        Assert.IsFalse(defaults.PeripheralBatteryEnabled);

        var settings = new AppSettings
        {
            PeripheralBatteryEnabled = true,
            TaskbarBatteryCapsuleEnabled = false,
            TaskbarBatteryMonitorDeviceName = @"\\.\DISPLAY2",
            LowBatteryNotificationEnabled = true,
            LowBatteryThreshold = 20,
            PinnedBatteryDeviceIds = new List<string> { "dev-a", "dev-b" }
        };

        var snap = settings.Snapshot();
        settings.PinnedBatteryDeviceIds.Add("dev-c");

        Assert.AreEqual(2, snap.PinnedBatteryDeviceIds.Count);

        var json = JsonSerializer.Serialize(snap);
        var roundTrip = JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.IsTrue(roundTrip.PeripheralBatteryEnabled);
        Assert.IsFalse(roundTrip.TaskbarBatteryCapsuleEnabled);
        Assert.AreEqual(@"\\.\DISPLAY2", roundTrip.TaskbarBatteryMonitorDeviceName);
        Assert.IsTrue(roundTrip.LowBatteryNotificationEnabled);
        Assert.AreEqual(20, roundTrip.LowBatteryThreshold);
        CollectionAssert.AreEqual(new[] { "dev-a", "dev-b" }, roundTrip.PinnedBatteryDeviceIds);

        // Threshold clamping
        roundTrip.LowBatteryThreshold = 1;
        Assert.AreEqual(AppSettings.MinimumLowBatteryThreshold, roundTrip.LowBatteryThreshold);
        roundTrip.LowBatteryThreshold = 99;
        Assert.AreEqual(AppSettings.MaximumLowBatteryThreshold, roundTrip.LowBatteryThreshold);
    }

    [TestMethod]
    public void TaskbarSpaceProbe_SelectsPreferredMonitorAndFallsBackToPrimary()
    {
        var candidates = new[]
        {
            new TaskbarCandidate(new IntPtr(100), @"\\.\DISPLAY1", isPrimary: true),
            new TaskbarCandidate(new IntPtr(200), @"\\.\DISPLAY2", isPrimary: false)
        };

        var autoChoice = TaskbarSpaceProbe.SelectTaskbarCandidate(candidates, preferredMonitorDeviceName: null);
        Assert.IsTrue(autoChoice.HasValue);
        Assert.AreEqual(new IntPtr(100), autoChoice!.Value.Handle);

        var secondaryChoice = TaskbarSpaceProbe.SelectTaskbarCandidate(candidates, preferredMonitorDeviceName: @"\\.\DISPLAY2");
        Assert.IsTrue(secondaryChoice.HasValue);
        Assert.AreEqual(new IntPtr(200), secondaryChoice!.Value.Handle);

        // Missing monitor safely falls back to primary taskbar
        var fallbackChoice = TaskbarSpaceProbe.SelectTaskbarCandidate(candidates, preferredMonitorDeviceName: @"\\.\DISPLAY9");
        Assert.IsTrue(fallbackChoice.HasValue);
        Assert.AreEqual(new IntPtr(100), fallbackChoice!.Value.Handle);
    }

    [TestMethod]
    public void TaskbarSpaceProbe_ComputeLargestGap_ExcludesSecondaryClockArea()
    {
        // Secondary monitor bar: [-940 .. 0], Start [-940 .. -892], TrayButton [-892 .. -844], ClockButton [-73 .. 0]
        var occupied = new List<(int First, int End)>
        {
            (-940, -892),
            (-892, -844),
            (-73, 0)
        };

        var gap = TaskbarSpaceProbe.ComputeLargestGap(-940, 0, occupied);
        Assert.AreEqual(-844, gap.Start);
        Assert.AreEqual(-73, gap.End);
    }

    [TestMethod]
    public void BatteryColorHelper_ClassifiesGreenOrangeRedAndCharging()
    {
        PeripheralDevice MakeDev(int pct, PeripheralPowerState state = PeripheralPowerState.Discharging) =>
            new PeripheralDevice(
                "d1", "Mouse", "Brand", "0x0001", "0x0002",
                PeripheralDeviceKind.Mouse, PeripheralConnectionKind.Dongle24G, state,
                pct, 0, -1, pct >= 0 && pct <= 10, false, -1, -1, -1, false, 1);

        Assert.AreEqual(BatteryLevelZone.Green, BatteryColorHelper.Classify(MakeDev(96)));
        Assert.AreEqual(BatteryLevelZone.Green, BatteryColorHelper.Classify(MakeDev(50)));
        Assert.AreEqual(BatteryLevelZone.Orange, BatteryColorHelper.Classify(MakeDev(49)));
        Assert.AreEqual(BatteryLevelZone.Orange, BatteryColorHelper.Classify(MakeDev(21)));
        Assert.AreEqual(BatteryLevelZone.Red, BatteryColorHelper.Classify(MakeDev(20)));
        Assert.AreEqual(BatteryLevelZone.Red, BatteryColorHelper.Classify(MakeDev(8)));
        Assert.AreEqual(BatteryLevelZone.Green, BatteryColorHelper.Classify(MakeDev(10, PeripheralPowerState.Charging)));
        Assert.AreEqual(BatteryLevelZone.Sleeping, BatteryColorHelper.Classify(MakeDev(100, PeripheralPowerState.Sleeping)));
        Assert.AreEqual(BatteryLevelZone.Unknown, BatteryColorHelper.Classify(MakeDev(-1)));
        Assert.AreEqual(BatteryLevelZone.Unknown, BatteryColorHelper.Classify(MakeDev(80, PeripheralPowerState.Offline)));
    }

    [TestMethod]
    public void NativeOctansDll_LoadsAndReturnsValidJsonWhenPresent()
    {
        var dllPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "octans_core.dll");
        if (!File.Exists(dllPath))
        {
            Assert.Inconclusive("octans_core.dll not present in test output directory.");
        }

        Assert.IsTrue(Environment.Is64BitProcess, "Test host should run as 64-bit to match x64 octans_core.dll.");

        using var backend = NativeOctansBackend.TryCreate(pollIntervalMs: 15000, passiveListenMs: 150, debugLog: false);
        Assert.IsNotNull(backend, "Expected octans_core.dll to initialize cleanly.");
        Assert.IsFalse(string.IsNullOrWhiteSpace(backend!.Version));

        var json = backend.GetDevicesJson();
        Assert.IsNotNull(json);
        Assert.IsTrue(json!.Contains("\"devices\""), $"Unexpected JSON: {json}");
    }
}
