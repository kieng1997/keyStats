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
/// Mirrors Octans' taskbar-relative Z-order placement so screenshot overlays, Start menu, and
/// fullscreen windows always stay above or hide the capsules.
/// </summary>
public partial class TaskbarBatteryCapsuleWindow : Window, IDisposable
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const int GwlHwndParent = -8;
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExTopMost = 0x00000008;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopMost = new(-1);

    private const uint EventSystemForeground = 0x0003;
    private const uint EventSystemCaptureStart = 0x0008;
    private const uint EventSystemCaptureEnd = 0x0009;
    private const uint EventObjectReorder = 0x8004;
    private const uint EventObjectFocus = 0x8005;
    private const int ObjidWindow = 0;
    private const uint GaRoot = 2;
    private const uint WineventOutOfContext = 0x0000;
    private const uint WineventSkipOwnProcess = 0x0002;

    private const int CapsuleDipWidth = 72;
    private const int CapsuleDipHeight = 27;
    private const int CapsuleDipGap = 5;

    private readonly ObservableCollection<CapsuleItem> _items = new();
    private readonly DispatcherTimer _maintenanceTimer;
    private readonly WinEventDelegate _winEventDelegate;
    private readonly WinEventDelegate _taskbarThreadEventDelegate;
    private IntPtr _fgHook;
    private IntPtr _taskbarCaptureHook;
    private IntPtr _taskbarReorderFocusHook;
    private uint _hookedTaskbarThreadId;
    private HwndSource? _hwndSource;

    private TaskbarPlacementInfo? _lastPlacement;
    private string _lastRenderSignature = string.Empty;
    private IntPtr _boundOwnerTaskbar;
    private int _probeInFlight;
    private bool _disposed;
    private bool _allowClose;

    public bool IsDisposedOrClosed => _disposed;

    public sealed class CapsuleItem
    {
        public string DeviceId { get; set; } = string.Empty;
        public string KindGlyph { get; set; } = "\uE964";
        public string BatteryText { get; set; } = "--";
        public double BatteryRatio { get; set; }
        public bool IsCharging { get; set; }
        public string TooltipText { get; set; } = string.Empty;
        public Brush BackgroundBrush { get; set; } = Brushes.Transparent;
        public Brush RingBrush { get; set; } = Brushes.Transparent;
        public Brush RingTrackBrush { get; set; } = Brushes.Transparent;
        public Brush IconBrush { get; set; } = Brushes.White;
        public Brush TextBrush { get; set; } = Brushes.White;
    }

    public TaskbarBatteryCapsuleWindow()
    {
        InitializeComponent();
        CapsulesItemsControl.ItemsSource = _items;

        SourceInitialized += OnSourceInitialized;
        Closing += OnClosing;
        Closed += OnClosed;
        SizeChanged += OnSizeChanged;

        _winEventDelegate = OnForegroundWindowChanged;
        _taskbarThreadEventDelegate = OnTaskbarThreadEvent;
        _fgHook = SetWinEventHook(
            EventSystemForeground,
            EventSystemForeground,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            WineventOutOfContext | WineventSkipOwnProcess);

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
            int style = GetWindowLong(hwnd, GwlStyle);
            SetWindowLong(hwnd, GwlStyle, style | WsPopup);

            int exStyle = GetWindowLong(hwnd, GwlExStyle);
            SetWindowLong(hwnd, GwlExStyle, exStyle | WsExToolWindow | WsExNoActivate | WsExTopMost);
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProcHook);

            if (_lastPlacement.HasValue)
            {
                BindOwnerToTaskbar(hwnd, _lastPlacement.Value.TaskbarHandle);
            }
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _disposed = true;
        _boundOwnerTaskbar = IntPtr.Zero;
        _maintenanceTimer.Stop();
        ReleaseTaskbarThreadHooks();
        if (_fgHook != IntPtr.Zero)
        {
            UnhookWinEvent(_fgHook);
            _fgHook = IntPtr.Zero;
        }
    }

    /// <summary>
    /// Sets GWLP_HWNDPARENT (Win32 Owner, NOT child SetParent) to the target taskbar HWND
    /// (Shell_TrayWnd or Shell_SecondaryTrayWnd). Windows kernel Z-order guarantees that an
    /// owned window ALWAYS stays atomically above its owner on every single/double click,
    /// eliminating secondary-taskbar flicker while still letting fullscreen overlays and
    /// screenshot tools sit above the taskbar+capsule group.
    /// </summary>
    private void BindOwnerToTaskbar(IntPtr selfHwnd, IntPtr barHwnd)
    {
        if (selfHwnd == IntPtr.Zero || barHwnd == IntPtr.Zero || _boundOwnerTaskbar == barHwnd)
        {
            return;
        }

        try
        {
            SetWindowLongPtr(selfHwnd, GwlHwndParent, barHwnd);
            _boundOwnerTaskbar = barHwnd;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to bind capsule owner to taskbar: {ex.Message}");
        }
    }

    private void UnbindOwnerFromTaskbar(IntPtr selfHwnd)
    {
        if (selfHwnd == IntPtr.Zero || _boundOwnerTaskbar == IntPtr.Zero)
        {
            return;
        }

        try
        {
            SetWindowLongPtr(selfHwnd, GwlHwndParent, IntPtr.Zero);
        }
        catch (Exception)
        {
        }
        finally
        {
            _boundOwnerTaskbar = IntPtr.Zero;
        }
    }

    private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }
        return IntPtr.Zero;
    }

    private void OnForegroundWindowChanged(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || Dispatcher.HasShutdownStarted) return;

        // Fast synchronous Z-order recovery if the primary or secondary taskbar (or any child
        // inside it such as MSTaskListWClass / ClockButton) received foreground.
        if (_lastPlacement.HasValue && IsVisible)
        {
            var barHwnd = _lastPlacement.Value.TaskbarHandle;
            var rootHwnd = hwnd != IntPtr.Zero ? GetAncestor(hwnd, GaRoot) : IntPtr.Zero;
            if (hwnd == barHwnd || rootHwnd == barHwnd)
            {
                var selfHwnd = new WindowInteropHelper(this).Handle;
                if (selfHwnd != IntPtr.Zero)
                {
                    EnsureAboveTaskbar(selfHwnd, barHwnd);
                }
            }
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed) return;
            RepositionAndEnsureZOrder();
        }), DispatcherPriority.Send);
    }

    private void OnTaskbarThreadEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || !IsVisible || !_lastPlacement.HasValue) return;
        if (eventType == EventObjectReorder && idObject != ObjidWindow) return;

        var barHwnd = _lastPlacement.Value.TaskbarHandle;
        var selfHwnd = new WindowInteropHelper(this).Handle;
        if (selfHwnd == IntPtr.Zero) return;

        // Immediately keep the capsule above the secondary/primary taskbar when explorer reorders
        // or captures mouse clicks on the taskbar, preventing single/double-click flicker.
        if (!TaskbarSpaceProbe.IsWindowAbove(selfHwnd, barHwnd) &&
            !TaskbarSpaceProbe.IsMonitorCoveredByFullscreen(barHwnd, selfHwnd, _lastPlacement.Value.MonitorRect))
        {
            EnsureAboveTaskbar(selfHwnd, barHwnd);
        }
    }

    private void EnsureTaskbarThreadHooks(IntPtr barHwnd)
    {
        if (barHwnd == IntPtr.Zero) return;
        uint tid = GetWindowThreadProcessId(barHwnd, out uint pid);
        if (tid == 0 || tid == _hookedTaskbarThreadId) return;

        ReleaseTaskbarThreadHooks();
        _hookedTaskbarThreadId = tid;
        _taskbarCaptureHook = SetWinEventHook(
            EventSystemCaptureStart,
            EventSystemCaptureEnd,
            IntPtr.Zero,
            _taskbarThreadEventDelegate,
            pid,
            tid,
            WineventOutOfContext | WineventSkipOwnProcess);
        _taskbarReorderFocusHook = SetWinEventHook(
            EventObjectReorder,
            EventObjectFocus,
            IntPtr.Zero,
            _taskbarThreadEventDelegate,
            pid,
            tid,
            WineventOutOfContext | WineventSkipOwnProcess);
    }

    private void ReleaseTaskbarThreadHooks()
    {
        if (_taskbarCaptureHook != IntPtr.Zero)
        {
            UnhookWinEvent(_taskbarCaptureHook);
            _taskbarCaptureHook = IntPtr.Zero;
        }
        if (_taskbarReorderFocusHook != IntPtr.Zero)
        {
            UnhookWinEvent(_taskbarReorderFocusHook);
            _taskbarReorderFocusHook = IntPtr.Zero;
        }
        _hookedTaskbarThreadId = 0;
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
            if (_items.Count > 0) _items.Clear();
            _lastRenderSignature = string.Empty;
            if (IsVisible) Hide();
            return;
        }

        var devices = PeripheralBatteryService.Instance.GetTaskbarCapsuleDevices();
        if (devices.Count == 0)
        {
            if (_items.Count > 0) _items.Clear();
            _lastRenderSignature = string.Empty;
            if (IsVisible) Hide();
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
            if (_items.Count > 0) _items.Clear();
            _lastRenderSignature = string.Empty;
            if (IsVisible) Hide();
            return;
        }

        bool isDark = TaskbarSpaceProbe.IsSystemTaskbarDark();
        int threshold = settings.LowBatteryThreshold;

        // Avoid clearing and rebuilding the WPF visual tree on every 750ms probe when nothing changed.
        var sigBuilder = new System.Text.StringBuilder(128);
        sigBuilder.Append(isDark ? 'D' : 'L').Append('|').Append(threshold).Append('|').Append(maxVisible);
        for (int i = 0; i < maxVisible; i++)
        {
            var d = devices[i];
            sigBuilder.Append('|').Append(d.Id).Append(':').Append(d.Name).Append(':')
                      .Append(d.BatteryPercent).Append(':').Append((int)d.PowerState).Append(':')
                      .Append(d.IsEstimated ? '1' : '0').Append(':').Append(d.PartsSummary);
        }
        var sig = sigBuilder.ToString();
        if (string.Equals(sig, _lastRenderSignature, StringComparison.Ordinal) && _items.Count == maxVisible)
        {
            return;
        }
        _lastRenderSignature = sig;

        var bgBrush = new SolidColorBrush(isDark
            ? Color.FromArgb(0xEC, 0x2B, 0x2B, 0x30)
            : Color.FromArgb(0xF5, 0xF5, 0xF6, 0xF8));
        var trackBrush = new SolidColorBrush(isDark
            ? Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x22, 0x00, 0x00, 0x00));
        var defaultTextBrush = new SolidColorBrush(isDark
            ? Color.FromRgb(0xF4, 0xF4, 0xF6)
            : Color.FromRgb(0x1F, 0x23, 0x28));
        var mutedBrush = new SolidColorBrush(isDark
            ? Color.FromRgb(0xA1, 0xA1, 0xAA)
            : Color.FromRgb(0x6E, 0x77, 0x81));

        bgBrush.Freeze();
        trackBrush.Freeze();
        defaultTextBrush.Freeze();
        mutedBrush.Freeze();

        _items.Clear();
        for (int i = 0; i < maxVisible; i++)
        {
            var dev = devices[i];
            var zone = BatteryColorHelper.Classify(dev, threshold);
            var ringBrush = BatteryColorHelper.CreateAccentBrush(zone, isDark);
            double ratio = dev.HasBatteryReading
                ? Math.Max(0.0, Math.Min(1.0, dev.BatteryPercent / 100.0))
                : 0.0;

            bool isDimmed = zone == BatteryLevelZone.Sleeping || zone == BatteryLevelZone.Unknown;
            var iconBrush = isDimmed ? mutedBrush : ringBrush;
            var textBrush = isDimmed ? mutedBrush : (zone == BatteryLevelZone.Red ? ringBrush : defaultTextBrush);

            _items.Add(new CapsuleItem
            {
                DeviceId = dev.Id,
                KindGlyph = dev.KindGlyph,
                BatteryText = dev.DisplayBatteryText,
                BatteryRatio = ratio,
                IsCharging = dev.IsCharging,
                TooltipText = dev.BuildTooltipText(),
                BackgroundBrush = bgBrush,
                RingBrush = ringBrush,
                RingTrackBrush = trackBrush,
                IconBrush = iconBrush,
                TextBrush = textBrush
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
        EnsureTaskbarThreadHooks(p.TaskbarHandle);
        var selfHwnd = new WindowInteropHelper(this).Handle;
        if (TaskbarSpaceProbe.IsMonitorCoveredByFullscreen(p.TaskbarHandle, selfHwnd, p.MonitorRect))
        {
            if (IsVisible) Hide();
            return;
        }

        double targetScale = p.Dpi / 96.0;
        if (targetScale <= 0) targetScale = 1.0;

        // Compute initial estimated position BEFORE Show() so the window never flashes at BarRect.Left
        // (which caused the capsule to jump onto the Start button after screenshot hide/show).
        int estWidthPx = (int)Math.Ceiling((ActualWidth > 1 ? ActualWidth : _items.Count * (CapsuleDipWidth + CapsuleDipGap)) * targetScale);
        int estHeightPx = (int)Math.Ceiling((ActualHeight > 1 ? ActualHeight : CapsuleDipHeight) * targetScale);
        var (estX, estY) = ComputeTargetPixels(p, estWidthPx, estHeightPx, targetScale);

        bool wasVisible = IsVisible;
        if (!wasVisible)
        {
            Left = estX / targetScale;
            Top = estY / targetScale;
            Show();
            selfHwnd = new WindowInteropHelper(this).Handle;
        }

        if (selfHwnd == IntPtr.Zero) return;

        BindOwnerToTaskbar(selfHwnd, p.TaskbarHandle);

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
        var (xPx, yPx) = ComputeTargetPixels(p, widthPx, heightPx, targetScale);

        // Compare against the actual live HWND rect rather than a stale cached coordinate so any
        // hide/show cycle or DPI transition always snaps back to the exact taskbar slot.
        bool needMove = !wasVisible ||
                        !GetWindowRect(selfHwnd, out var curRect) ||
                        curRect.Left != xPx ||
                        curRect.Top != yPx;
        if (needMove)
        {
            SetWindowPos(selfHwnd, IntPtr.Zero, xPx, yPx, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
        }

        EnsureAboveTaskbar(selfHwnd, p.TaskbarHandle);
    }

    private static (int X, int Y) ComputeTargetPixels(TaskbarPlacementInfo p, int widthPx, int heightPx, double targetScale)
    {
        int gapPx = (int)Math.Ceiling(CapsuleDipGap * targetScale);
        int xPx;
        int yPx;

        if (p.IsVertical)
        {
            xPx = p.BarRect.Left + (p.BarRect.Width - widthPx) / 2;
            yPx = p.SpaceEnd - gapPx - heightPx;
            if (yPx < p.SpaceStart + gapPx) yPx = p.SpaceStart + gapPx;
        }
        else
        {
            xPx = p.SpaceEnd - gapPx - widthPx;
            yPx = p.BarRect.Top + (p.BarRect.Height - heightPx) / 2;
            if (xPx < p.SpaceStart + gapPx) xPx = p.SpaceStart + gapPx;
            if (yPx < p.BarRect.Top) yPx = p.BarRect.Top;
        }

        return (xPx, yPx);
    }

    /// <summary>
    /// Mirrors Octans' EnsureAboveTaskbar: only adjusts Z-order when the capsule fell behind the
    /// taskbar, and inserts immediately above the taskbar rather than forcing global HWND_TOPMOST
    /// over screenshot overlays, Start menu, or context menus.
    /// </summary>
    private static void EnsureAboveTaskbar(IntPtr selfHwnd, IntPtr barHwnd)
    {
        if (selfHwnd == IntPtr.Zero || barHwnd == IntPtr.Zero) return;

        bool visible = IsWindowVisible(selfHwnd);
        bool above = TaskbarSpaceProbe.IsWindowAbove(selfHwnd, barHwnd);
        if (visible && above) return;

        uint flags = SwpShowWindow | SwpNoActivate | SwpNoMove | SwpNoSize;
        if (above)
        {
            SetWindowPos(selfHwnd, IntPtr.Zero, 0, 0, 0, 0, flags | SwpNoZOrder);
        }
        else
        {
            // Ensure the window is truly in the TOPMOST band (SetWindowLong alone cannot change
            // WS_EX_TOPMOST on Windows) before inserting right above the target taskbar.
            if ((GetWindowLong(selfHwnd, GwlExStyle) & WsExTopMost) == 0)
            {
                SetWindowPos(selfHwnd, HwndTopMost, 0, 0, 0, 0, flags);
            }

            IntPtr insertAfter = TaskbarSpaceProbe.FindInsertAfterTaskbar(barHwnd, selfHwnd);
            SetWindowPos(selfHwnd, insertAfter, 0, 0, 0, 0, flags);
        }

        if (!IsWindowVisible(selfHwnd) || !TaskbarSpaceProbe.IsWindowAbove(selfHwnd, barHwnd))
        {
            SetWindowPos(selfHwnd, HwndTopMost, 0, 0, 0, 0, flags);
        }
    }

    private void Capsule_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var selfHwnd = new WindowInteropHelper(this).Handle;
        int anchorX;
        int anchorY;
        if (selfHwnd != IntPtr.Zero && GetWindowRect(selfHwnd, out var winRect))
        {
            anchorX = (winRect.Left + winRect.Right) / 2;
            anchorY = winRect.Top;
        }
        else
        {
            var pt = Forms.Control.MousePosition;
            anchorX = pt.X;
            anchorY = pt.Y;
        }

        App.CurrentApp?.TogglePeripheralBatteryPopup(anchorX, anchorY, _lastPlacement);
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

        if (Forms.Screen.AllScreens.Length > 1)
        {
            menu.Items.Add(new Separator());
            var currentMonitor = StatsManager.Instance.Settings.TaskbarBatteryMonitorDeviceName ?? string.Empty;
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
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        StatsManager.Instance.Settings.TaskbarBatteryMonitorDeviceName =
                            string.IsNullOrWhiteSpace(deviceName) ? null : deviceName;
                        StatsManager.Instance.SaveSettings();
                        App.CurrentApp?.ApplyPeripheralBatterySettings();
                    }));
                };
                menu.Items.Add(item);
            }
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
            Dispatcher.BeginInvoke(new Action(() =>
            {
                StatsManager.Instance.Settings.TaskbarBatteryCapsuleEnabled = false;
                StatsManager.Instance.SaveSettings();
                App.CurrentApp?.ApplyPeripheralBatterySettings();
            }));
        };
        menu.Items.Add(hideCapsuleItem);

        // Use App's activated transient menu host so clicking outside dismisses cleanly and
        // nested monitor submenu items receive Click events reliably.
        App.CurrentApp?.ShowTransientContextMenuAtCursor(menu);
        e.Handled = true;
    }

    public void RefreshVisibility()
    {
        if (_disposed) return;
        _lastPlacement = null;
        _lastRenderSignature = string.Empty;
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

        if (_fgHook != IntPtr.Zero)
        {
            UnhookWinEvent(_fgHook);
            _fgHook = IntPtr.Zero;
        }
        ReleaseTaskbarThreadHooks();

        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProcHook);
            _hwndSource = null;
        }

        PeripheralBatteryService.Instance.DevicesChanged -= OnDevicesChanged;
        ThemeManager.Instance.ThemeChanged -= OnThemeChanged;
        SourceInitialized -= OnSourceInitialized;
        Closing -= OnClosing;
        Closed -= OnClosed;
        SizeChanged -= OnSizeChanged;

        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            UnbindOwnerFromTaskbar(hwnd);
            Close();
        }
        catch (Exception)
        {
        }
    }

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out TaskbarRect lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
    {
        return IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
            : SetWindowLong32(hWnd, nIndex, dwNewLong);
    }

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
