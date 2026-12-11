using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using KeyStats.Helpers;
using KeyStats.Models;
using KeyStats.Services;
using Forms = System.Windows.Forms;

namespace KeyStats.Views;

/// <summary>
/// Non-activating layered taskbar capsule strip showing live wireless peripheral battery levels
/// directly inside the unoccupied taskbar space on the chosen monitor (no extra tray icon).
/// </summary>
public partial class TaskbarBatteryCapsuleWindow : Window, IDisposable
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopMost = new(-1);

    private const int CapsuleDipWidth = 70;
    private const int CapsuleDipHeight = 26;
    private const int CapsuleDipGap = 4;

    private readonly ObservableCollection<CapsuleItem> _items = new();
    private readonly DispatcherTimer _maintenanceTimer;
    private TaskbarPlacementInfo? _lastPlacement;
    private int _probeInFlight;
    private bool _disposed;
    private bool _allowClose;

    public sealed class CapsuleItem
    {
        public string DeviceId { get; set; } = string.Empty;
        public string KindGlyph { get; set; } = "\uE964";
        public string BatteryText { get; set; } = "--";
        public bool IsCharging { get; set; }
        public string TooltipText { get; set; } = string.Empty;
        public Brush BackgroundBrush { get; set; } = Brushes.Transparent;
        public Brush BorderBrush { get; set; } = Brushes.Transparent;
        public Brush IconBrush { get; set; } = Brushes.White;
        public Brush TextBrush { get; set; } = Brushes.White;
        public Brush AccentBrush { get; set; } = Brushes.White;
    }

    public TaskbarBatteryCapsuleWindow()
    {
        InitializeComponent();
        CapsulesItemsControl.ItemsSource = _items;

        SourceInitialized += OnSourceInitialized;
        Closing += OnClosing;
        SizeChanged += OnSizeChanged;

        _maintenanceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(750)
        };
        _maintenanceTimer.Tick += OnMaintenanceTick;

        PeripheralBatteryService.Instance.DevicesChanged += OnDevicesChanged;
        ThemeManager.Instance.ThemeChanged += OnThemeChanged;

        RebuildItems();
        _maintenanceTimer.Start();
        TriggerAsyncProbe();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            int exStyle = GetWindowLong(hwnd, GwlExStyle);
            SetWindowLong(hwnd, GwlExStyle, exStyle | WsExToolWindow | WsExNoActivate);
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        RepositionAndEnsureZOrder();
    }

    private void OnDevicesChanged(IReadOnlyList<PeripheralDevice> _)
    {
        if (_disposed || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed) return;
            RebuildItems();
            RepositionAndEnsureZOrder();
        }));
    }

    private void OnThemeChanged()
    {
        if (_disposed || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed) return;
            RebuildItems();
        }));
    }

    private void OnMaintenanceTick(object? sender, EventArgs e)
    {
        if (_disposed) return;
        TriggerAsyncProbe();
        RepositionAndEnsureZOrder();
    }

    private void TriggerAsyncProbe()
    {
        if (_disposed || Interlocked.CompareExchange(ref _probeInFlight, 1, 0) != 0)
        {
            return;
        }

        var preferredMonitor = StatsManager.Instance.Settings.TaskbarBatteryMonitorDeviceName;

        Task.Run(() =>
        {
            try
            {
                var placement = TaskbarSpaceProbe.ProbeTaskbar(preferredMonitor);
                if (!_disposed && !Dispatcher.HasShutdownStarted)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_disposed) return;
                        _lastPlacement = placement;
                        RebuildItems();
                        RepositionAndEnsureZOrder();
                    }));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TaskbarSpaceProbe error: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _probeInFlight, 0);
            }
        });
    }

    private void RebuildItems()
    {
        var settings = StatsManager.Instance.Settings;
        if (!settings.PeripheralBatteryEnabled || !settings.TaskbarBatteryCapsuleEnabled)
        {
            _items.Clear();
            Hide();
            return;
        }

        var devices = PeripheralBatteryService.Instance.GetTaskbarCapsuleDevices();
        if (devices.Count == 0)
        {
            _items.Clear();
            Hide();
            return;
        }

        int maxVisible = devices.Count;
        if (_lastPlacement.HasValue)
        {
            var p = _lastPlacement.Value;
            double scale = p.Dpi / 96.0;
            int cellPx = (int)Math.Ceiling((p.IsVertical ? CapsuleDipHeight : CapsuleDipWidth) * scale);
            int gapPx = (int)Math.Ceiling(CapsuleDipGap * scale);
            maxVisible = TaskbarCapsuleLayout.FitCapsules(p.SpaceStart, p.SpaceEnd, cellPx, gapPx, devices.Count);
        }

        if (maxVisible <= 0)
        {
            _items.Clear();
            Hide();
            return;
        }

        bool isDark = ThemeManager.Instance.IsDarkTheme;
        var bgBrush = new SolidColorBrush(isDark
            ? Color.FromArgb(0xE8, 0x2B, 0x2B, 0x30)
            : Color.FromArgb(0xF2, 0xF5, 0xF6, 0xF8));
        var borderBrush = new SolidColorBrush(isDark
            ? Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x1E, 0x00, 0x00, 0x00));
        var defaultTextBrush = new SolidColorBrush(isDark
            ? Color.FromRgb(0xF4, 0xF4, 0xF6)
            : Color.FromRgb(0x1F, 0x23, 0x28));
        var chargingBrush = new SolidColorBrush(isDark
            ? Color.FromRgb(0x4A, 0xDE, 0x80)
            : Color.FromRgb(0x1A, 0x7F, 0x37));
        var lowBrush = new SolidColorBrush(isDark
            ? Color.FromRgb(0xF8, 0x71, 0x71)
            : Color.FromRgb(0xD1, 0x24, 0x2F));
        var mutedBrush = new SolidColorBrush(isDark
            ? Color.FromRgb(0xA1, 0xA1, 0xAA)
            : Color.FromRgb(0x6E, 0x77, 0x81));

        bgBrush.Freeze();
        borderBrush.Freeze();
        defaultTextBrush.Freeze();
        chargingBrush.Freeze();
        lowBrush.Freeze();
        mutedBrush.Freeze();

        int threshold = settings.LowBatteryThreshold;
        _items.Clear();
        for (int i = 0; i < maxVisible; i++)
        {
            var dev = devices[i];
            bool isLow = dev.HasBatteryReading && !dev.IsCharging && !dev.IsOffline &&
                         (dev.IsLowBattery || dev.BatteryPercent <= threshold);
            var accent = dev.IsCharging || dev.IsFull
                ? chargingBrush
                : isLow
                    ? lowBrush
                    : dev.IsSleeping
                        ? mutedBrush
                        : defaultTextBrush;

            _items.Add(new CapsuleItem
            {
                DeviceId = dev.Id,
                KindGlyph = dev.KindGlyph,
                BatteryText = dev.DisplayBatteryText,
                IsCharging = dev.IsCharging,
                TooltipText = dev.BuildTooltipText(),
                BackgroundBrush = bgBrush,
                BorderBrush = borderBrush,
                IconBrush = accent,
                TextBrush = isLow || dev.IsCharging ? accent : defaultTextBrush,
                AccentBrush = accent
            });
        }
    }

    private void RepositionAndEnsureZOrder()
    {
        if (_disposed) return;

        var settings = StatsManager.Instance.Settings;
        if (!settings.PeripheralBatteryEnabled || !settings.TaskbarBatteryCapsuleEnabled || _items.Count == 0)
        {
            if (IsVisible) Hide();
            return;
        }

        if (!_lastPlacement.HasValue)
        {
            if (IsVisible) Hide();
            return;
        }

        var p = _lastPlacement.Value;
        if (IsForegroundFullscreenOnMonitor(p.MonitorRect))
        {
            if (IsVisible) Hide();
            return;
        }

        double targetScale = p.Dpi / 96.0;
        if (targetScale <= 0) targetScale = 1.0;

        if (!IsVisible)
        {
            // Place near the target monitor first so PerMonitorV2 DPI settles quickly.
            Left = p.BarRect.Left / targetScale;
            Top = p.BarRect.Top / targetScale;
            Show();
        }

        UpdateLayout();
        var source = PresentationSource.FromVisual(this);
        double windowScaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? targetScale;
        double windowScaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? targetScale;
        if (windowScaleX <= 0) windowScaleX = targetScale;
        if (windowScaleY <= 0) windowScaleY = targetScale;

        double widthDip = ActualWidth > 1 ? ActualWidth : _items.Count * (CapsuleDipWidth + CapsuleDipGap);
        double heightDip = ActualHeight > 1 ? ActualHeight : CapsuleDipHeight;
        int widthPx = (int)Math.Ceiling(widthDip * windowScaleX);
        int heightPx = (int)Math.Ceiling(heightDip * windowScaleY);
        int gapPx = (int)Math.Ceiling(CapsuleDipGap * targetScale);

        int xPx;
        int yPx;
        if (p.IsVertical)
        {
            xPx = p.BarRect.Left + (p.BarRect.Width - widthPx) / 2;
            yPx = p.SpaceEnd - gapPx - heightPx;
        }
        else
        {
            xPx = p.SpaceEnd - gapPx - widthPx;
            yPx = p.BarRect.Top + (p.BarRect.Height - heightPx) / 2;
        }

        if (xPx < p.BarRect.Left + gapPx) xPx = p.BarRect.Left + gapPx;
        if (yPx < p.BarRect.Top) yPx = p.BarRect.Top;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            // Position using physical screen pixels so mixed-DPI multi-monitor setups align accurately.
            SetWindowPos(hwnd, HwndTopMost, xPx, yPx, 0, 0, SwpNoSize | SwpNoActivate | SwpShowWindow);
        }
    }

    private bool IsForegroundFullscreenOnMonitor(TaskbarRect monitorRect)
    {
        if (!FullscreenWindowDetector.IsForegroundWindowFullscreen())
        {
            return false;
        }

        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        var fgScreen = Forms.Screen.FromHandle(fg);
        var b = fgScreen.Bounds;
        return b.Left == monitorRect.Left &&
               b.Top == monitorRect.Top &&
               b.Right == monitorRect.Right &&
               b.Bottom == monitorRect.Bottom;
    }

    private void Capsule_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        App.CurrentApp?.ShowStatsPanel();
    }

    private void Capsule_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu();

        var refreshItem = new MenuItem { Header = KeyStats.Properties.Strings.Battery_RefreshTooltip };
        refreshItem.Click += (_, _) => PeripheralBatteryService.Instance.RequestManualRefresh();
        menu.Items.Add(refreshItem);

        var openStatsItem = new MenuItem { Header = KeyStats.Properties.Strings.Tray_OpenMainWindow };
        openStatsItem.Click += (_, _) => App.CurrentApp?.ShowStatsPanel();
        menu.Items.Add(openStatsItem);

        // Quick monitor switcher when multiple displays are attached
        if (Forms.Screen.AllScreens.Length > 1)
        {
            var currentMonitor = StatsManager.Instance.Settings.TaskbarBatteryMonitorDeviceName ?? string.Empty;
            var monitorMenu = new MenuItem { Header = KeyStats.Properties.Strings.Settings_TaskbarBatteryMonitor };
            foreach (var opt in TaskbarSpaceProbe.GetAvailableMonitorOptions(currentMonitor))
            {
                var deviceName = opt.DeviceName;
                var item = new MenuItem
                {
                    Header = opt.Label,
                    IsCheckable = true,
                    IsChecked = string.Equals(currentMonitor, deviceName, StringComparison.OrdinalIgnoreCase)
                };
                item.Click += (_, _) =>
                {
                    StatsManager.Instance.Settings.TaskbarBatteryMonitorDeviceName =
                        string.IsNullOrWhiteSpace(deviceName) ? null : deviceName;
                    StatsManager.Instance.SaveSettings();
                    App.CurrentApp?.ApplyPeripheralBatterySettings();
                };
                monitorMenu.Items.Add(item);
            }
            menu.Items.Add(monitorMenu);
        }

        menu.Items.Add(new Separator());

        var hideCapsuleItem = new MenuItem
        {
            Header = KeyStats.Properties.Strings.Settings_TaskbarBatteryCapsule,
            IsCheckable = true,
            IsChecked = true
        };
        hideCapsuleItem.Click += (_, _) =>
        {
            StatsManager.Instance.Settings.TaskbarBatteryCapsuleEnabled = false;
            StatsManager.Instance.SaveSettings();
            App.CurrentApp?.ApplyPeripheralBatterySettings();
        };
        menu.Items.Add(hideCapsuleItem);

        menu.IsOpen = true;
    }

    public void RefreshVisibility()
    {
        if (_disposed) return;
        _lastPlacement = null;
        RebuildItems();
        TriggerAsyncProbe();
        RepositionAndEnsureZOrder();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _allowClose = true;

        _maintenanceTimer.Stop();
        _maintenanceTimer.Tick -= OnMaintenanceTick;
        PeripheralBatteryService.Instance.DevicesChanged -= OnDevicesChanged;
        ThemeManager.Instance.ThemeChanged -= OnThemeChanged;
        SourceInitialized -= OnSourceInitialized;
        Closing -= OnClosing;
        SizeChanged -= OnSizeChanged;

        try
        {
            Close();
        }
        catch (Exception)
        {
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);
}
