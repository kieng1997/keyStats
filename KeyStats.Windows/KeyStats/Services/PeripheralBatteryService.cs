using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using KeyStats.Models;

namespace KeyStats.Services;

/// <summary>
/// Owns a single dedicated background worker thread that drives octans_core.dll
/// (15s periodic polling, Barracuda async transactions, hotplug/resume debounced rescans,
/// manual refresh, alias updates, and low-battery toast notifications).
/// </summary>
public sealed class PeripheralBatteryService : IDisposable
{
    private const uint DefaultPollIntervalMs = 15000;
    private const uint DefaultPassiveListenMs = 250;
    private const int StartupSettleMs = 800;
    private const int ColdRetryDelayMs = 1200;
    private const int HotplugDebounceMs = 600;
    private const int ResumeDebounceMs = 1500;

    private const int RescanBackground = 1;
    private const int RescanManual = 2;

    private static PeripheralBatteryService? _instance;
    public static PeripheralBatteryService Instance => _instance ??= new PeripheralBatteryService();

    private readonly object _lifecycleLock = new();
    private readonly LowBatteryAlertTracker _alertTracker = new();
    private readonly ConcurrentQueue<(string DeviceId, string Alias)> _pendingAliases = new();

    private Thread? _workerThread;
    private AutoResetEvent? _wakeEvent;
    private Timer? _debounceTimer;
    private volatile bool _stopRequested;
    private int _rescanFlags;
    private int _reloadRulesFlag;
    private bool _isRunning;

    private volatile bool _isAvailable;
    private volatile bool _isRefreshing;
    private string _engineVersion = string.Empty;
    private IReadOnlyList<PeripheralDevice> _devices = Array.Empty<PeripheralDevice>();

    public event Action<IReadOnlyList<PeripheralDevice>>? DevicesChanged;
    public event Action<bool>? RefreshStateChanged;

    public bool IsAvailable => _isAvailable;
    public bool IsRefreshing => _isRefreshing;
    public string EngineVersion => _engineVersion;
    public IReadOnlyList<PeripheralDevice> Devices => _devices;

    private PeripheralBatteryService() { }

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_isRunning) return;
            if (!StatsManager.Instance.Settings.PeripheralBatteryEnabled) return;

            _stopRequested = false;
            _rescanFlags = 0;
            _reloadRulesFlag = 0;
            _wakeEvent = new AutoResetEvent(false);
            _isRunning = true;
            _workerThread = new Thread(WorkerLoop)
            {
                Name = "KeyStats.OctansBatteryWorker",
                IsBackground = true
            };
            _workerThread.Start();
        }
    }

    public void Stop()
    {
        Thread? threadToJoin;
        AutoResetEvent? wakeToClose;
        Timer? debounceToDispose;

        lock (_lifecycleLock)
        {
            if (!_isRunning) return;
            _stopRequested = true;
            _isRunning = false;
            threadToJoin = _workerThread;
            _workerThread = null;
            wakeToClose = _wakeEvent;
            _wakeEvent = null;
            debounceToDispose = _debounceTimer;
            _debounceTimer = null;
        }

        debounceToDispose?.Dispose();
        try { wakeToClose?.Set(); } catch (ObjectDisposedException) { }

        if (threadToJoin != null && threadToJoin.IsAlive)
        {
            threadToJoin.Join(500);
        }

        wakeToClose?.Dispose();
        _alertTracker.Reset();
        SetRefreshing(false);
        UpdateSnapshot(Array.Empty<PeripheralDevice>(), notifyAlerts: false);
    }

    public void ApplySettings()
    {
        var enabled = StatsManager.Instance.Settings.PeripheralBatteryEnabled;
        if (enabled)
        {
            Start();
            // Re-evaluate alert state if threshold/toggle changed while already running
            EvaluateLowBatteryAlerts(_devices);
        }
        else
        {
            Stop();
        }
    }

    public void RequestManualRefresh()
    {
        if (!_isRunning) return;
        InterlockedOr(ref _rescanFlags, RescanManual);
        SignalWorker();
    }

    public void NotifyHotplugChanged()
    {
        ScheduleDebouncedBackgroundRescan(HotplugDebounceMs);
    }

    public void NotifySystemResume()
    {
        ScheduleDebouncedBackgroundRescan(ResumeDebounceMs);
    }

    public void ReloadRules()
    {
        if (!_isRunning) return;
        Interlocked.Exchange(ref _reloadRulesFlag, 1);
        SignalWorker();
    }

    public void SetDeviceAlias(string deviceId, string? alias)
    {
        if (!_isRunning || string.IsNullOrWhiteSpace(deviceId)) return;
        _pendingAliases.Enqueue((deviceId, alias ?? string.Empty));
        SignalWorker();
    }

    public bool IsDevicePinned(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        var pinned = StatsManager.Instance.Settings.PinnedBatteryDeviceIds;
        return pinned.Contains(deviceId, StringComparer.Ordinal);
    }

    public void TogglePinnedDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        var settings = StatsManager.Instance.Settings;
        var pinned = settings.PinnedBatteryDeviceIds;
        var existingIndex = pinned.FindIndex(id => string.Equals(id, deviceId, StringComparison.Ordinal));
        if (existingIndex >= 0)
        {
            pinned.RemoveAt(existingIndex);
        }
        else
        {
            pinned.Add(deviceId);
        }

        StatsManager.Instance.SaveSettings();
        DevicesChanged?.Invoke(_devices);
    }

    /// <summary>
    /// Returns the devices that should appear in the taskbar capsule strip.
    /// If the user has pinned specific devices, shows those (in pinned order when present);
    /// otherwise shows all currently connected wireless peripherals automatically.
    /// </summary>
    public IReadOnlyList<PeripheralDevice> GetTaskbarCapsuleDevices()
    {
        var all = _devices;
        if (all.Count == 0) return Array.Empty<PeripheralDevice>();

        var pinned = StatsManager.Instance.Settings.PinnedBatteryDeviceIds;
        if (pinned.Count == 0)
        {
            return all.Where(d => !d.IsOffline).ToList();
        }

        var byId = new Dictionary<string, PeripheralDevice>(StringComparer.Ordinal);
        foreach (var d in all)
        {
            byId[d.Id] = d;
        }

        var result = new List<PeripheralDevice>(pinned.Count);
        foreach (var id in pinned)
        {
            if (byId.TryGetValue(id, out var dev) && !dev.IsOffline)
            {
                result.Add(dev);
            }
        }

        return result;
    }

    private void ScheduleDebouncedBackgroundRescan(int delayMs)
    {
        lock (_lifecycleLock)
        {
            if (!_isRunning || _stopRequested) return;
            _debounceTimer ??= new Timer(_ =>
            {
                if (_stopRequested) return;
                InterlockedOr(ref _rescanFlags, RescanBackground);
                SignalWorker();
            }, null, Timeout.Infinite, Timeout.Infinite);
            _debounceTimer.Change(delayMs, Timeout.Infinite);
        }
    }

    private static void InterlockedOr(ref int location, int bit)
    {
        int current;
        do
        {
            current = Volatile.Read(ref location);
        }
        while (Interlocked.CompareExchange(ref location, current | bit, current) != current);
    }

    private void SignalWorker()
    {
        try
        {
            _wakeEvent?.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void WorkerLoop()
    {
        using var backend = NativeOctansBackend.TryCreate(
            pollIntervalMs: DefaultPollIntervalMs,
            passiveListenMs: DefaultPassiveListenMs,
            debugLog: false);

        if (backend == null)
        {
            _isAvailable = false;
            Console.WriteLine("PeripheralBatteryService: octans_core.dll unavailable; battery monitoring disabled.");
            return;
        }

        _engineVersion = backend.Version;
        _isAvailable = true;
        Console.WriteLine($"PeripheralBatteryService: initialized Octans core v{_engineVersion}.");

        if (!WaitInterruptible(StartupSettleMs)) return;

        // Initial discovery + telemetry scan
        RunPoll(backend, forceRescan: true, isBackground: true);

        // If cold scan found nothing, retry once after a short delay (USB HID stack settle)
        if (_devices.Count == 0 && WaitInterruptible(ColdRetryDelayMs))
        {
            RunPoll(backend, forceRescan: true, isBackground: true);
        }

        var clock = Stopwatch.StartNew();
        long nextPollMs = clock.ElapsedMilliseconds + DefaultPollIntervalMs;

        while (!_stopRequested)
        {
            long nowMs = clock.ElapsedMilliseconds;
            uint normalWaitMs = nowMs < nextPollMs ? (uint)(nextPollMs - nowMs) : 0u;
            uint waitMs = backend.GetBarracudaWaitMs(normalWaitMs);

            bool signaled = false;
            try
            {
                var ev = _wakeEvent;
                if (ev != null)
                {
                    signaled = ev.WaitOne((int)Math.Min(waitMs, int.MaxValue));
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (_stopRequested) break;

            bool aliasUpdated = FlushPendingAliases(backend);
            bool reload = Interlocked.Exchange(ref _reloadRulesFlag, 0) != 0;
            if (reload)
            {
                backend.ReloadRules();
            }

            int requests = Interlocked.Exchange(ref _rescanFlags, 0);
            if (clock.ElapsedMilliseconds >= nextPollMs || requests != 0 || reload)
            {
                bool isManual = (requests & RescanManual) != 0;
                RunPoll(backend, forceRescan: isManual || requests != 0 || reload, isBackground: !isManual);
                nextPollMs = clock.ElapsedMilliseconds + DefaultPollIntervalMs;
            }
            else if (aliasUpdated)
            {
                PublishCurrentSnapshot(backend, notifyAlerts: false);
            }
            else if (!signaled)
            {
                backend.ServiceBarracuda();
                PublishCurrentSnapshot(backend, notifyAlerts: true);
            }
        }

        backend.StopBarracuda();
    }

    private bool WaitInterruptible(int totalMs)
    {
        if (totalMs <= 0) return !_stopRequested;
        var ev = _wakeEvent;
        if (ev == null) return false;
        try
        {
            ev.WaitOne(totalMs);
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        return !_stopRequested;
    }

    private bool FlushPendingAliases(IOctansEngineBackend backend)
    {
        bool any = false;
        while (_pendingAliases.TryDequeue(out var cmd))
        {
            if (backend.SetDeviceAlias(cmd.DeviceId, cmd.Alias))
            {
                any = true;
            }
        }
        return any;
    }

    private void RunPoll(IOctansEngineBackend backend, bool forceRescan, bool isBackground)
    {
        SetRefreshing(true);
        try
        {
            int rc = backend.Poll(forceRescan, isBackground);
            if (rc == 0)
            {
                PublishCurrentSnapshot(backend, notifyAlerts: true);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"PeripheralBatteryService poll error: {ex.Message}");
        }
        finally
        {
            SetRefreshing(false);
        }
    }

    private void PublishCurrentSnapshot(IOctansEngineBackend backend, bool notifyAlerts)
    {
        var json = backend.GetDevicesJson();
        if (json == null) return;
        var parsed = PeripheralDeviceJsonParser.Parse(json);
        UpdateSnapshot(parsed, notifyAlerts);
    }

    private void UpdateSnapshot(IReadOnlyList<PeripheralDevice> devices, bool notifyAlerts)
    {
        _devices = devices;
        if (notifyAlerts)
        {
            EvaluateLowBatteryAlerts(devices);
        }
        DevicesChanged?.Invoke(devices);
    }

    private void EvaluateLowBatteryAlerts(IReadOnlyList<PeripheralDevice> devices)
    {
        var settings = StatsManager.Instance.Settings;
        if (!settings.PeripheralBatteryEnabled || !settings.LowBatteryNotificationEnabled)
        {
            _alertTracker.Reset();
            return;
        }

        var alerts = _alertTracker.Evaluate(devices, enabled: true, settings.LowBatteryThreshold);
        foreach (var device in alerts)
        {
            NotificationService.Instance.SendLowBatteryNotification(device.Name, device.BatteryPercent);
        }
    }

    private void SetRefreshing(bool value)
    {
        if (_isRefreshing == value) return;
        _isRefreshing = value;
        RefreshStateChanged?.Invoke(value);
    }

    public void Dispose()
    {
        Stop();
    }
}
