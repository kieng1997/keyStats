using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KeyStats.Helpers;
using KeyStats.Models;
using KeyStats.Services;
using KeyStats.Views;

namespace KeyStats.ViewModels;

public class KeyCountItem
{
    public string Key { get; set; } = "";
    public string Count { get; set; } = "";
}

public class AppStatsItem
{
    public string Name { get; set; } = "";
    public string KeyPresses { get; set; } = "0";
    public string Clicks { get; set; } = "0";
    public ImageSource? Icon { get; set; }
    public bool HasIcon => Icon != null;
}

public class ChartDataPoint
{
    public DateTime Date { get; set; }
    public double Value { get; set; }
}

public class PeripheralBatteryItem : ViewModelBase
{
    private string _name = "";
    private string _editingName = "";
    private bool _isEditing;

    public string Id { get; set; } = "";

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string EditingName
    {
        get => _editingName;
        set => SetProperty(ref _editingName, value);
    }

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (SetProperty(ref _isEditing, value))
            {
                OnPropertyChanged(nameof(IsNotEditing));
            }
        }
    }

    public bool IsNotEditing => !_isEditing;

    public string KindGlyph { get; set; } = "\uE964";
    public string ConnectionBadge { get; set; } = "";
    public bool HasConnectionBadge => !string.IsNullOrEmpty(ConnectionBadge);
    public string BatteryText { get; set; } = "--";
    public double BatteryRatio { get; set; }
    public string StatusText { get; set; } = "";
    public bool HasStatusText => !string.IsNullOrEmpty(StatusText);
    public string PartsSummary { get; set; } = "";
    public bool HasPartsSummary => !string.IsNullOrEmpty(PartsSummary);
    public bool IsCharging { get; set; }
    public bool IsLowBattery { get; set; }
    public bool IsPinned { get; set; }
    public string PinGlyph => IsPinned ? "\uE840" : "\uE718";
    public string PinTooltip => IsPinned
        ? KeyStats.Properties.Strings.Battery_UnpinTooltip
        : KeyStats.Properties.Strings.Battery_PinTooltip;
    public Brush BatteryBrush { get; set; } = Brushes.Gray;
    public string TooltipText { get; set; } = "";
}

public class StatsPopupViewModel : ViewModelBase
{
    private const int RefreshScopeLight = 0;
    private const int RefreshScopeFull = 1;

    private bool _isActive = true;
    private bool _needsRefresh;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly BackgroundStatsRefresher<PopupRefreshResult> _refresher;
    private HistoryQuery _query = null!;
    private int _fullRequestStamp;
    private int _fullAppliedStamp;
    private string _keyPresses = "0";
    private string _totalClicks = "0";
    private string _leftClicks = "0";
    private string _rightClicks = "0";
    private string _middleClicks = "0";
    private string _sideBackClicks = "0";
    private string _sideForwardClicks = "0";
    private bool _isSideClickRowVisible;
    private string _mouseDistance = "0 px";
    private string _scrollDistance = "0 px";
    private string _scrollUpDistance = "0 px";
    private string _scrollDownDistance = "0 px";
    private string _peakKPS = "0";
    private string _peakCPS = "0";
    private string _historicalPeakKPS = "0";
    private string _historicalPeakCPS = "0";
    private bool _isPeakPopupOpen;
    private int _selectedRangeIndex = 1;
    private int _selectedMouseTotalsRangeIndex = 3;
    private int _selectedMetricIndex;
    private int _selectedChartStyleIndex;
    private string _historySummary = string.Format(KeyStats.Properties.Strings.History_TotalFormat, "0");
    private string _historyLeftClicks = "0";
    private string _historyMiddleClicks = "0";
    private string _historyRightClicks = "0";
    private string _historySideBackClicks = "0";
    private string _historySideForwardClicks = "0";
    private string _historyMouseDistance = "0 px";
    private string _historyScrollDistance = "0 px";
    private string _historyScrollRevolutions = "0";
    private ObservableCollection<ChartDataPoint> _chartData = new();
    private bool _isPeripheralBatterySectionVisible;
    private bool _hasPeripheralBatteryItems;
    private bool _isPeripheralBatteryRefreshing;

    public string KeyPresses
    {
        get => _keyPresses;
        set => SetProperty(ref _keyPresses, value);
    }

    public string TotalClicks
    {
        get => _totalClicks;
        set => SetProperty(ref _totalClicks, value);
    }

    public string LeftClicks
    {
        get => _leftClicks;
        set => SetProperty(ref _leftClicks, value);
    }

    public string RightClicks
    {
        get => _rightClicks;
        set => SetProperty(ref _rightClicks, value);
    }

    public string MiddleClicks
    {
        get => _middleClicks;
        set => SetProperty(ref _middleClicks, value);
    }

    public string SideBackClicks
    {
        get => _sideBackClicks;
        set => SetProperty(ref _sideBackClicks, value);
    }

    public string SideForwardClicks
    {
        get => _sideForwardClicks;
        set => SetProperty(ref _sideForwardClicks, value);
    }

    public bool IsSideClickRowVisible
    {
        get => _isSideClickRowVisible;
        set => SetProperty(ref _isSideClickRowVisible, value);
    }

    public string MouseDistance
    {
        get => _mouseDistance;
        set => SetProperty(ref _mouseDistance, value);
    }

    public string ScrollDistance
    {
        get => _scrollDistance;
        set => SetProperty(ref _scrollDistance, value);
    }

    public string ScrollUpDistance
    {
        get => _scrollUpDistance;
        set => SetProperty(ref _scrollUpDistance, value);
    }

    public string ScrollDownDistance
    {
        get => _scrollDownDistance;
        set => SetProperty(ref _scrollDownDistance, value);
    }

    public string PeakKPS
    {
        get => _peakKPS;
        set => SetProperty(ref _peakKPS, value);
    }

    public string PeakCPS
    {
        get => _peakCPS;
        set => SetProperty(ref _peakCPS, value);
    }

    public string HistoricalPeakKPS
    {
        get => _historicalPeakKPS;
        set => SetProperty(ref _historicalPeakKPS, value);
    }

    public string HistoricalPeakCPS
    {
        get => _historicalPeakCPS;
        set => SetProperty(ref _historicalPeakCPS, value);
    }

    public bool IsPeakPopupOpen
    {
        get => _isPeakPopupOpen;
        set => SetProperty(ref _isPeakPopupOpen, value);
    }

    public int SelectedRangeIndex
    {
        get => _selectedRangeIndex;
        set
        {
            if (value is < 0 or > 3)
            {
                return;
            }

            if (SetProperty(ref _selectedRangeIndex, value))
            {
                StatsManager.Instance.Settings.PopupHistoryRangeIndex = value;
                StatsManager.Instance.SaveSettings();
                UpdateQuery();
                RequestRefresh(conditionsChanged: true);
            }
        }
    }

    public int SelectedMouseTotalsRangeIndex
    {
        get => _selectedMouseTotalsRangeIndex;
        set
        {
            if (value is < 0 or > 3)
            {
                return;
            }

            if (SetProperty(ref _selectedMouseTotalsRangeIndex, value))
            {
                StatsManager.Instance.Settings.PopupMouseTotalsRangeIndex = value;
                StatsManager.Instance.SaveSettings();
                UpdateQuery();
                RequestRefresh(conditionsChanged: true);
            }
        }
    }

    public int SelectedMetricIndex
    {
        get => _selectedMetricIndex;
        set
        {
            if (value is < 0 or > 3)
            {
                return;
            }

            if (SetProperty(ref _selectedMetricIndex, value))
            {
                StatsManager.Instance.Settings.PopupHistoryMetricIndex = value;
                StatsManager.Instance.SaveSettings();
                UpdateQuery();
                RequestRefresh(conditionsChanged: true);
            }
        }
    }

    public int SelectedChartStyleIndex
    {
        get => _selectedChartStyleIndex;
        set
        {
            if (value is < 0 or > 1)
            {
                return;
            }

            if (SetProperty(ref _selectedChartStyleIndex, value))
            {
                StatsManager.Instance.Settings.PopupHistoryChartStyleIndex = value;
                StatsManager.Instance.SaveSettings();
                UpdateQuery();
                RequestRefresh(conditionsChanged: true);
            }
        }
    }

    public string HistorySummary
    {
        get => _historySummary;
        set => SetProperty(ref _historySummary, value);
    }

    public string HistoryLeftClicks
    {
        get => _historyLeftClicks;
        set => SetProperty(ref _historyLeftClicks, value);
    }

    public string HistoryMiddleClicks
    {
        get => _historyMiddleClicks;
        set => SetProperty(ref _historyMiddleClicks, value);
    }

    public string HistoryRightClicks
    {
        get => _historyRightClicks;
        set => SetProperty(ref _historyRightClicks, value);
    }

    public string HistorySideBackClicks
    {
        get => _historySideBackClicks;
        set => SetProperty(ref _historySideBackClicks, value);
    }

    public string HistorySideForwardClicks
    {
        get => _historySideForwardClicks;
        set => SetProperty(ref _historySideForwardClicks, value);
    }

    public string HistoryMouseDistance
    {
        get => _historyMouseDistance;
        set => SetProperty(ref _historyMouseDistance, value);
    }

    public string HistoryScrollDistance
    {
        get => _historyScrollDistance;
        set => SetProperty(ref _historyScrollDistance, value);
    }

    public string HistoryScrollRevolutions
    {
        get => _historyScrollRevolutions;
        set => SetProperty(ref _historyScrollRevolutions, value);
    }

    public ObservableCollection<KeyCountItem> Column1Items { get; } = new();
    public ObservableCollection<KeyCountItem> Column2Items { get; } = new();
    public ObservableCollection<KeyCountItem> Column3Items { get; } = new();
    
    public ObservableCollection<AppStatsItem> AppStatsItems { get; } = new();

    public ObservableCollection<PeripheralBatteryItem> PeripheralBatteryItems { get; } = new();

    public bool IsPeripheralBatterySectionVisible
    {
        get => _isPeripheralBatterySectionVisible;
        set => SetProperty(ref _isPeripheralBatterySectionVisible, value);
    }

    public bool HasPeripheralBatteryItems
    {
        get => _hasPeripheralBatteryItems;
        set
        {
            if (SetProperty(ref _hasPeripheralBatteryItems, value))
            {
                OnPropertyChanged(nameof(IsPeripheralBatteryEmpty));
            }
        }
    }

    public bool IsPeripheralBatteryEmpty => IsPeripheralBatterySectionVisible && !HasPeripheralBatteryItems;

    public bool IsPeripheralBatteryRefreshing
    {
        get => _isPeripheralBatteryRefreshing;
        set => SetProperty(ref _isPeripheralBatteryRefreshing, value);
    }

    public ObservableCollection<ChartDataPoint> ChartData
    {
        get => _chartData;
        set => SetProperty(ref _chartData, value);
    }

    public ICommand QuitCommand { get; }
    public ICommand RefreshPeripheralBatteryCommand { get; }
    public ICommand TogglePinBatteryDeviceCommand { get; }

    public StatsPopupViewModel()
    {
        var settings = StatsManager.Instance.Settings;
        _selectedRangeIndex = settings.PopupHistoryRangeIndex;
        _selectedMouseTotalsRangeIndex = settings.PopupMouseTotalsRangeIndex;
        _selectedMetricIndex = settings.PopupHistoryMetricIndex;
        _selectedChartStyleIndex = settings.PopupHistoryChartStyleIndex;
        _query = HistoryQuery.FromSelection(
            _selectedRangeIndex, _selectedMetricIndex, _selectedMouseTotalsRangeIndex);

        QuitCommand = new RelayCommand(Quit);
        RefreshPeripheralBatteryCommand = new RelayCommand(() => PeripheralBatteryService.Instance.RequestManualRefresh());
        TogglePinBatteryDeviceCommand = new RelayCommand(param =>
        {
            if (param is string deviceId && !string.IsNullOrWhiteSpace(deviceId))
            {
                PeripheralBatteryService.Instance.TogglePinnedDevice(deviceId);
            }
        });

        _refresher = new BackgroundStatsRefresher<PopupRefreshResult>(
            PostToUi,
            () => StatsManager.Instance.HistoryRevision,
            ComputeRefresh,
            ApplyRefresh);

        RequestRefresh(RefreshScopeFull, conditionsChanged: true);

        StatsManager.Instance.StatsChanged += OnStatsChanged;
        PeripheralBatteryService.Instance.DevicesChanged += OnPeripheralDevicesChanged;
        PeripheralBatteryService.Instance.RefreshStateChanged += OnPeripheralRefreshStateChanged;
        ApplyPeripheralDevices(PeripheralBatteryService.Instance.Devices);
        IsPeripheralBatteryRefreshing = PeripheralBatteryService.Instance.IsRefreshing;
    }

    private Task PostToUi(Action action)
    {
        if (_dispatcher.HasShutdownStarted)
        {
            return Task.CompletedTask;
        }

        return _dispatcher.BeginInvoke(DispatcherPriority.Background, action).Task;
    }

    private void OnStatsChanged(StatsManager.StatsUpdateKind updateKind)
    {
        // Never block the notifying thread pool thread on the UI; merge bursts through the refresher.
        PostToUi(() =>
        {
            if (!_isActive)
            {
                _needsRefresh = true;
                return;
            }

            RequestRefresh(updateKind == StatsManager.StatsUpdateKind.MouseDistanceOnly
                ? RefreshScopeLight
                : RefreshScopeFull);
        });
    }

    public void SetActive(bool active)
    {
        _isActive = active;
        if (active && _needsRefresh)
        {
            _needsRefresh = false;
            RequestRefresh(RefreshScopeFull);
        }
    }

    private void UpdateQuery()
    {
        Volatile.Write(ref _query, HistoryQuery.FromSelection(
            SelectedRangeIndex, SelectedMetricIndex, SelectedMouseTotalsRangeIndex));
    }

    private void RequestRefresh(int scope = RefreshScopeLight, bool conditionsChanged = false)
    {
        if (scope == RefreshScopeFull)
        {
            Interlocked.Increment(ref _fullRequestStamp);
        }

        _refresher.Request(conditionsChanged);
    }

    private PopupRefreshResult ComputeRefresh()
    {
        var manager = StatsManager.Instance;
        var query = _query;
        // The full scope stays pending until a result that includes the key breakdown and app
        // list is actually applied, so a discarded or deferred result cannot lose that work.
        var fullStamp = Volatile.Read(ref _fullRequestStamp);
        var isFull = fullStamp != Volatile.Read(ref _fullAppliedStamp);

        var result = new PopupRefreshResult
        {
            IsFull = isFull,
            FullStamp = fullStamp,
            Metric = query.Metric,
            Today = manager.GetCurrentStatsCopy(),
            HistoricalPeaks = manager.GetAllTimePeakRates(),
            History = manager.GetHistoryTrendSeries(query.Range, query.Metric),
            MouseTotals = manager.GetHistoryInputTotals(query.MouseTotalsRange)
        };

        if (isFull)
        {
            result.KeyBreakdown = manager.GetKeyPressBreakdownSorted();
            // Resolving an icon touches the file system, the registry and the process list, so it runs
            // here on the refresh thread instead of during the UI-thread apply. Number formatting stays
            // on the UI thread because it follows the UI culture and the current settings.
            var apps = manager.GetAppStatsSorted(int.MaxValue);
            var appRows = new List<(AppStats App, ImageSource? Icon)>(apps.Count);
            foreach (var app in apps)
            {
                appRows.Add((app, AppIconHelper.GetAppIcon(app.AppName, app.DisplayName)));
            }

            result.AppRows = appRows;
        }

        return result;
    }

    private void ApplyRefresh(PopupRefreshResult result)
    {
        if (!_isActive)
        {
            // Hidden: keep the data unapplied and refresh once the window is shown again.
            _needsRefresh = true;
            return;
        }

        ApplyTodayStats(result);
        ApplyHistorySection(result);
        ApplyMouseTotals(result);

        if (result.IsFull)
        {
            ApplyKeyBreakdown(result.KeyBreakdown!);
            ApplyAppStats(result.AppRows!);
            Interlocked.Exchange(ref _fullAppliedStamp, result.FullStamp);
        }
    }

    private void ApplyTodayStats(PopupRefreshResult result)
    {
        var stats = result.Today;
        var manager = StatsManager.Instance;

        KeyPresses = stats.KeyPresses.ToString("N0");
        TotalClicks = stats.TotalClicks.ToString("N0");
        LeftClicks = stats.LeftClicks.ToString("N0");
        RightClicks = stats.RightClicks.ToString("N0");
        MiddleClicks = stats.MiddleClicks.ToString("N0");
        SideBackClicks = stats.SideBackClicks.ToString("N0");
        SideForwardClicks = stats.SideForwardClicks.ToString("N0");
        IsSideClickRowVisible = (stats.SideBackClicks + stats.SideForwardClicks) > 0;
        MouseDistance = manager.FormatMouseDistance(stats.MouseDistance);
        ScrollDistance = stats.FormattedScrollDistance;
        ScrollUpDistance = stats.FormattedScrollUpDistance;
        ScrollDownDistance = stats.FormattedScrollDownDistance;
        PeakKPS = FormatPeakRate(stats.PeakKPS);
        PeakCPS = FormatPeakRate(stats.PeakCPS);
        HistoricalPeakKPS = FormatPeakRate(result.HistoricalPeaks.PeakKPS);
        HistoricalPeakCPS = FormatPeakRate(result.HistoricalPeaks.PeakCPS);
    }

    private static string FormatPeakRate(double value) =>
        Math.Round(value, MidpointRounding.AwayFromZero).ToString("N0");

    private void ApplyKeyBreakdown(List<(string Key, int Count)> items)
    {
        var manager = StatsManager.Instance;

        Column1Items.Clear();
        Column2Items.Clear();
        Column3Items.Clear();

        var limitedItems = items.Take(30).ToList();

        for (int i = 0; i < limitedItems.Count; i++)
        {
            var item = new KeyCountItem
            {
                Key = limitedItems[i].Key,
                Count = manager.FormatNumber(limitedItems[i].Count)
            };

            var columnIndex = i / 10;
            switch (columnIndex)
            {
                case 0:
                    Column1Items.Add(item);
                    break;
                case 1:
                    Column2Items.Add(item);
                    break;
                case 2:
                    Column3Items.Add(item);
                    break;
            }
        }
    }

    private void ApplyAppStats(List<(AppStats App, ImageSource? Icon)> rows)
    {
        var manager = StatsManager.Instance;

        AppStatsItems.Clear();

        foreach (var (app, icon) in rows)
        {
            AppStatsItems.Add(new AppStatsItem
            {
                Name = app.DisplayName,
                KeyPresses = manager.FormatNumber(app.KeyPresses),
                Clicks = manager.FormatNumber(app.TotalClicks),
                Icon = icon
            });
        }
    }

    private void ApplyHistorySection(PopupRefreshResult result)
    {
        var manager = StatsManager.Instance;
        var trendSeries = result.History;

        ChartData = new ObservableCollection<ChartDataPoint>(
            trendSeries.Display.Select(point => new ChartDataPoint { Date = point.Date, Value = point.Value }));

        var total = trendSeries.Display.Sum(x => x.Value);
        var formatted = manager.FormatHistoryValue(result.Metric, total);
        HistorySummary = string.Format(KeyStats.Properties.Strings.History_TotalFormat, formatted);
    }

    private void ApplyMouseTotals(PopupRefreshResult result)
    {
        var manager = StatsManager.Instance;
        var totals = result.MouseTotals;
        HistoryLeftClicks = manager.FormatNumber(totals.LeftClicks);
        HistoryMiddleClicks = manager.FormatNumber(totals.MiddleClicks);
        HistoryRightClicks = manager.FormatNumber(totals.RightClicks);
        HistorySideBackClicks = manager.FormatNumber(totals.SideBackClicks);
        HistorySideForwardClicks = manager.FormatNumber(totals.SideForwardClicks);
        HistoryMouseDistance = manager.FormatMouseDistance(totals.MouseDistance);
        HistoryScrollDistance = manager.FormatCalibratedDistance(totals.ScrollDistance);
        HistoryScrollRevolutions = manager.FormatScrollRevolutions(totals.ScrollDistance);
    }

    private static StatsManager.MouseTotalsRange MapMouseTotalsRange(int index) => index switch
    {
        0 => StatsManager.MouseTotalsRange.Week,
        1 => StatsManager.MouseTotalsRange.Month,
        2 => StatsManager.MouseTotalsRange.Year,
        3 => StatsManager.MouseTotalsRange.All,
        _ => StatsManager.MouseTotalsRange.All
    };

    private void Quit()
    {
        Application.Current.Shutdown();
    }

    private void OnPeripheralDevicesChanged(IReadOnlyList<PeripheralDevice> devices)
    {
        _ = PostToUi(() => ApplyPeripheralDevices(devices));
    }

    private void OnPeripheralRefreshStateChanged(bool refreshing)
    {
        _ = PostToUi(() => IsPeripheralBatteryRefreshing = refreshing);
    }

    private void ApplyPeripheralDevices(IReadOnlyList<PeripheralDevice> devices)
    {
        var settings = StatsManager.Instance.Settings;
        var service = PeripheralBatteryService.Instance;
        var showSection = settings.PeripheralBatteryEnabled && (service.IsAvailable || devices.Count > 0);
        IsPeripheralBatterySectionVisible = showSection;

        // Preserve inline rename state if the user is actively typing a new alias.
        var editingItem = PeripheralBatteryItems.FirstOrDefault(x => x.IsEditing);
        var editingId = editingItem?.Id;
        var editingDraft = editingItem?.EditingName;

        PeripheralBatteryItems.Clear();
        if (showSection)
        {
            var threshold = settings.LowBatteryThreshold;
            var defaultAccent = Application.Current?.TryFindResource("AccentBrush") as Brush
                ?? new SolidColorBrush(Color.FromRgb(0x2F, 0x80, 0xED));
            var chargingBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x43));
            var lowBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0x52, 0x52));
            var mutedBrush = Application.Current?.TryFindResource("TextTertiaryBrush") as Brush ?? Brushes.Gray;

            foreach (var dev in devices)
            {
                var isLow = dev.HasBatteryReading && !dev.IsCharging && !dev.IsOffline &&
                            (dev.IsLowBattery || dev.BatteryPercent <= threshold);
                var statusText = dev.PowerState switch
                {
                    PeripheralPowerState.Charging => KeyStats.Properties.Strings.Battery_StatusCharging,
                    PeripheralPowerState.Full => KeyStats.Properties.Strings.Battery_StatusFull,
                    PeripheralPowerState.Sleeping => KeyStats.Properties.Strings.Battery_StatusSleeping,
                    PeripheralPowerState.Offline => KeyStats.Properties.Strings.Battery_StatusOffline,
                    _ => string.Empty
                };

                var accent = dev.IsOffline
                    ? mutedBrush
                    : (dev.IsCharging || dev.IsFull)
                        ? chargingBrush
                        : isLow
                            ? lowBrush
                            : defaultAccent;

                bool keepEditing = editingId != null && string.Equals(editingId, dev.Id, StringComparison.Ordinal);
                var tip = $"{dev.BuildTooltipText()}\n{KeyStats.Properties.Strings.Battery_DoubleClickRenameHint}";

                PeripheralBatteryItems.Add(new PeripheralBatteryItem
                {
                    Id = dev.Id,
                    Name = dev.Name,
                    EditingName = keepEditing ? (editingDraft ?? dev.Name) : dev.Name,
                    IsEditing = keepEditing,
                    KindGlyph = dev.KindGlyph,
                    ConnectionBadge = dev.ConnectionBadge,
                    BatteryText = dev.DisplayBatteryText,
                    BatteryRatio = dev.HasBatteryReading ? Math.Max(0.0, Math.Min(1.0, dev.BatteryPercent / 100.0)) : 0.0,
                    StatusText = statusText,
                    PartsSummary = dev.PartsSummary,
                    IsCharging = dev.IsCharging,
                    IsLowBattery = isLow,
                    IsPinned = service.IsDevicePinned(dev.Id),
                    BatteryBrush = accent,
                    TooltipText = tip
                });
            }
        }

        HasPeripheralBatteryItems = PeripheralBatteryItems.Count > 0;
        OnPropertyChanged(nameof(IsPeripheralBatteryEmpty));
    }

    public void BeginRenamePeripheralDevice(PeripheralBatteryItem item)
    {
        if (item == null) return;
        foreach (var other in PeripheralBatteryItems)
        {
            if (!ReferenceEquals(other, item) && other.IsEditing)
            {
                other.IsEditing = false;
            }
        }
        item.EditingName = item.Name;
        item.IsEditing = true;
    }

    public void CommitRenamePeripheralDevice(PeripheralBatteryItem item)
    {
        if (item == null || !item.IsEditing) return;
        var trimmed = (item.EditingName ?? string.Empty).Trim();
        item.IsEditing = false;
        if (!string.Equals(trimmed, item.Name, StringComparison.Ordinal))
        {
            if (!string.IsNullOrEmpty(trimmed))
            {
                item.Name = trimmed;
            }
            PeripheralBatteryService.Instance.SetDeviceAlias(item.Id, trimmed);
        }
    }

    public void CancelRenamePeripheralDevice(PeripheralBatteryItem item)
    {
        if (item == null || !item.IsEditing) return;
        item.EditingName = item.Name;
        item.IsEditing = false;
    }

    public void Cleanup()
    {
        StatsManager.Instance.StatsChanged -= OnStatsChanged;
        PeripheralBatteryService.Instance.DevicesChanged -= OnPeripheralDevicesChanged;
        PeripheralBatteryService.Instance.RefreshStateChanged -= OnPeripheralRefreshStateChanged;
        _refresher.Close();
    }

    /// <summary>
    /// Immutable query selection captured on the UI thread before a background computation starts.
    /// </summary>
    private sealed class HistoryQuery
    {
        private HistoryQuery(
            StatsManager.HistoryRange range,
            StatsManager.HistoryMetric metric,
            StatsManager.MouseTotalsRange mouseTotalsRange)
        {
            Range = range;
            Metric = metric;
            MouseTotalsRange = mouseTotalsRange;
        }

        public StatsManager.HistoryRange Range { get; }
        public StatsManager.HistoryMetric Metric { get; }
        public StatsManager.MouseTotalsRange MouseTotalsRange { get; }

        public static HistoryQuery FromSelection(int rangeIndex, int metricIndex, int mouseTotalsRangeIndex) =>
            new(
                rangeIndex switch
                {
                    0 => StatsManager.HistoryRange.ThreeDays,
                    1 => StatsManager.HistoryRange.Week,
                    2 => StatsManager.HistoryRange.Month,
                    3 => StatsManager.HistoryRange.All,
                    _ => StatsManager.HistoryRange.Week
                },
                metricIndex switch
                {
                    0 => StatsManager.HistoryMetric.Clicks,
                    1 => StatsManager.HistoryMetric.KeyPresses,
                    2 => StatsManager.HistoryMetric.MouseDistance,
                    3 => StatsManager.HistoryMetric.ScrollDistance,
                    _ => StatsManager.HistoryMetric.Clicks
                },
                MapMouseTotalsRange(mouseTotalsRangeIndex));
    }

    /// <summary>
    /// Plain data produced off the UI thread; formatting, icons and collections are applied on the UI thread.
    /// </summary>
    private sealed class PopupRefreshResult
    {
        public bool IsFull { get; set; }
        public int FullStamp { get; set; }
        public StatsManager.HistoryMetric Metric { get; set; }
        public DailyStats Today { get; set; } = new();
        public (double PeakKPS, double PeakCPS) HistoricalPeaks { get; set; }
        public StatsManager.HistoryTrendSeries History { get; set; } =
            new(new List<(DateTime Date, double Value)>());
        public (
            int LeftClicks,
            int MiddleClicks,
            int RightClicks,
            int SideBackClicks,
            int SideForwardClicks,
            double MouseDistance,
            double ScrollDistance
        ) MouseTotals { get; set; }

        public List<(string Key, int Count)>? KeyBreakdown { get; set; }
        public List<(AppStats App, ImageSource? Icon)>? AppRows { get; set; }
    }
}
