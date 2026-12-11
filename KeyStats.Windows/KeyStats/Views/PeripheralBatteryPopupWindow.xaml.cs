using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using KeyStats.Helpers;
using KeyStats.Models;
using KeyStats.Services;
using KeyStats.ViewModels;
using Forms = System.Windows.Forms;

namespace KeyStats.Views;

/// <summary>
/// Dedicated card-grid flyout popup opened when clicking a taskbar battery capsule.
/// Features circular battery gauges (Green/Orange/Red), click-to-pin, and double-click inline rename.
/// </summary>
public partial class PeripheralBatteryPopupWindow : Window, IDisposable
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const int ToggleDebounceMs = 220;

    private readonly ObservableCollection<FlyoutDeviceCard> _cards = new();
    private bool _disposed;
    private bool _allowClose;
    private long _lastDeactivatedTick;
    private int _pendingAnchorX;
    private int _pendingAnchorY;
    private TaskbarPlacementInfo? _pendingPlacement;

    public sealed class FlyoutDeviceCard : ViewModelBase
    {
        private string _name = string.Empty;
        private string _editingName = string.Empty;
        private bool _isEditing;

        public string Id { get; set; } = string.Empty;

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
        public string BatteryText { get; set; } = "--";
        public double BatteryRatio { get; set; }
        public bool IsCharging { get; set; }
        public bool IsPinned { get; set; }
        public string SubtitleText { get; set; } = string.Empty;
        public string PinGlyph => IsPinned ? "\uE840" : "\uE718";
        public string PinTooltip => IsPinned
            ? KeyStats.Properties.Strings.Battery_UnpinTooltip
            : KeyStats.Properties.Strings.Battery_PinTooltip;
        public Brush AccentBrush { get; set; } = Brushes.LimeGreen;
        public Brush RingTrackBrush { get; set; } = Brushes.LightGray;
        public Brush CardBorderBrush { get; set; } = Brushes.Transparent;
        public Thickness CardBorderThickness { get; set; } = new(1);
        public Brush PinBrush { get; set; } = Brushes.Gray;
        public Brush PrimaryTextBrush { get; set; } = Brushes.Black;
        public double ContentOpacity { get; set; } = 1.0;
        public string TooltipText { get; set; } = string.Empty;
    }

    public PeripheralBatteryPopupWindow()
    {
        InitializeComponent();
        DevicesItemsControl.ItemsSource = _cards;

        Closing += OnClosing;
        SizeChanged += OnSizeChanged;
        PeripheralBatteryService.Instance.DevicesChanged += OnDevicesChanged;
        ThemeManager.Instance.ThemeChanged += OnThemeChanged;

        RebuildCards();
    }

    internal void ToggleAt(int anchorX, int anchorY, TaskbarPlacementInfo? placement)
    {
        if (_disposed) return;

        if (IsVisible)
        {
            Hide();
            return;
        }

        // Ignore the immediate click on the capsule that just caused Deactivated to hide this popup.
        long nowTick = Environment.TickCount;
        if (Math.Abs(nowTick - _lastDeactivatedTick) < ToggleDebounceMs)
        {
            return;
        }

        _pendingAnchorX = anchorX;
        _pendingAnchorY = anchorY;
        _pendingPlacement = placement;

        RebuildCards();
        ShowAndPosition();
    }

    private void ShowAndPosition()
    {
        if (_disposed) return;

        bool wasVisible = IsVisible;
        if (!wasVisible)
        {
            // Keep completely invisible until final physical-pixel coordinates are applied so
            // the window never flashes at the top-left of the screen on first frame.
            Opacity = 0;

            var screen = Forms.Screen.FromPoint(new System.Drawing.Point(_pendingAnchorX, _pendingAnchorY));
            double estScale = 1.0;
            if (_pendingPlacement.HasValue && _pendingPlacement.Value.Dpi >= 72)
            {
                estScale = _pendingPlacement.Value.Dpi / 96.0;
            }

            Measure(new Size(Width, double.PositiveInfinity));
            double estW = Width;
            double estH = DesiredSize.Height > 40 ? DesiredSize.Height : 240;
            var (estX, estY) = ComputeTargetPixels(
                (int)Math.Ceiling(estW * estScale),
                (int)Math.Ceiling(estH * estScale),
                estScale,
                screen);

            Left = estX / estScale;
            Top = estY / estScale;
            Show();
        }

        RepositionNearAnchor();
        Opacity = 1;
        Activate();
    }

    private void RepositionNearAnchor()
    {
        if (_disposed || !IsVisible) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        UpdateLayout();
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
        if (scaleX <= 0) scaleX = 1.0;
        if (scaleY <= 0) scaleY = 1.0;

        int widthPx = (int)Math.Ceiling((ActualWidth > 1 ? ActualWidth : Width) * scaleX);
        int heightPx = (int)Math.Ceiling((ActualHeight > 1 ? ActualHeight : 260) * scaleY);
        var screen = Forms.Screen.FromPoint(new System.Drawing.Point(_pendingAnchorX, _pendingAnchorY));
        var (xPx, yPx) = ComputeTargetPixels(widthPx, heightPx, scaleX, screen);

        SetWindowPos(hwnd, IntPtr.Zero, xPx, yPx, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    private (int X, int Y) ComputeTargetPixels(int widthPx, int heightPx, double scale, Forms.Screen screen)
    {
        var work = screen.WorkingArea;
        int margin = (int)Math.Ceiling(8 * scale);

        int xPx;
        int yPx;
        if (_pendingPlacement.HasValue)
        {
            var p = _pendingPlacement.Value;
            int monMidX = (p.MonitorRect.Left + p.MonitorRect.Right) / 2;
            int monMidY = (p.MonitorRect.Top + p.MonitorRect.Bottom) / 2;
            if (p.IsVertical)
            {
                yPx = _pendingAnchorY - heightPx / 2;
                xPx = p.BarRect.Left < monMidX
                    ? p.BarRect.Right + margin
                    : p.BarRect.Left - margin - widthPx;
            }
            else
            {
                xPx = _pendingAnchorX - widthPx / 2;
                yPx = p.BarRect.Top < monMidY
                    ? p.BarRect.Bottom + margin
                    : p.BarRect.Top - margin - heightPx;
            }
        }
        else
        {
            xPx = _pendingAnchorX - widthPx / 2;
            yPx = _pendingAnchorY - heightPx - margin;
        }

        // Clamp strictly within the target screen working area.
        if (xPx + widthPx > work.Right - margin) xPx = work.Right - margin - widthPx;
        if (xPx < work.Left + margin) xPx = work.Left + margin;
        if (yPx + heightPx > work.Bottom - margin) yPx = work.Bottom - margin - heightPx;
        if (yPx < work.Top + margin) yPx = work.Top + margin;

        return (xPx, yPx);
    }

    private void RebuildCards()
    {
        var service = PeripheralBatteryService.Instance;
        var devices = service.Devices;
        var settings = StatsManager.Instance.Settings;
        bool isDark = ThemeManager.Instance.IsDarkTheme;

        var editingCard = _cards.FirstOrDefault(c => c.IsEditing);
        var editingId = editingCard?.Id;
        var editingDraft = editingCard?.EditingName;

        var trackBrush = new SolidColorBrush(isDark
            ? Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x22, 0x00, 0x00, 0x00));
        var neutralBorder = Application.Current?.TryFindResource("DividerBrush") as Brush
            ?? new SolidColorBrush(Color.FromArgb(0x33, 0x80, 0x80, 0x80));
        var primaryText = Application.Current?.TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.Black;
        var secondaryText = Application.Current?.TryFindResource("TextSecondaryBrush") as Brush ?? Brushes.Gray;
        var mutedPin = Application.Current?.TryFindResource("TextTertiaryBrush") as Brush ?? Brushes.Gray;
        trackBrush.Freeze();

        _cards.Clear();
        int pinnedCount = 0;

        foreach (var dev in devices)
        {
            bool isPinned = service.IsDevicePinned(dev.Id);
            if (isPinned) pinnedCount++;

            var zone = BatteryColorHelper.Classify(dev, settings.LowBatteryThreshold);
            bool isDimmed = zone == BatteryLevelZone.Sleeping || zone == BatteryLevelZone.Unknown;
            var accentBrush = BatteryColorHelper.CreateAccentBrush(zone, isDark);
            var cardBorderBrush = isPinned
                ? BatteryColorHelper.CreateSoftBorderBrush(zone, isDark)
                : neutralBorder;

            double ratio = dev.HasBatteryReading
                ? Math.Max(0.0, Math.Min(1.0, dev.BatteryPercent / 100.0))
                : 0.0;

            string subtitle = BuildSubtitle(dev);
            bool keepEditing = editingId != null && string.Equals(editingId, dev.Id, StringComparison.Ordinal);

            _cards.Add(new FlyoutDeviceCard
            {
                Id = dev.Id,
                Name = dev.Name,
                EditingName = keepEditing ? (editingDraft ?? dev.Name) : dev.Name,
                IsEditing = keepEditing,
                KindGlyph = dev.KindGlyph,
                BatteryText = dev.DisplayBatteryText,
                BatteryRatio = ratio,
                IsCharging = dev.IsCharging,
                IsPinned = isPinned,
                SubtitleText = subtitle,
                AccentBrush = accentBrush,
                RingTrackBrush = trackBrush,
                CardBorderBrush = cardBorderBrush,
                CardBorderThickness = isPinned ? new Thickness(1.4) : new Thickness(1.0),
                PinBrush = isPinned ? accentBrush : mutedPin,
                PrimaryTextBrush = isDimmed ? secondaryText : primaryText,
                ContentOpacity = isDimmed ? 0.65 : 1.0,
                TooltipText = $"{dev.BuildTooltipText()}\n{KeyStats.Properties.Strings.Battery_DoubleClickRenameHint}"
            });
        }

        bool isEmpty = _cards.Count == 0;
        EmptyStateBorder.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        DevicesItemsControl.Visibility = isEmpty ? Visibility.Collapsed : Visibility.Visible;
        DeviceCountBadge.Text = string.Format(KeyStats.Properties.Strings.Battery_DeviceCountFormat, _cards.Count);

        if (isEmpty)
        {
            FooterStatusText.Text = KeyStats.Properties.Strings.Battery_EmptyHint;
        }
        else if (pinnedCount > 0)
        {
            FooterStatusText.Text = string.Format(KeyStats.Properties.Strings.Battery_PinnedFooterFormat, pinnedCount);
        }
        else
        {
            FooterStatusText.Text = string.Format(KeyStats.Properties.Strings.Battery_AutoFooterFormat, _cards.Count);
        }
    }

    private static string BuildSubtitle(PeripheralDevice dev)
    {
        if (dev.HasBatteryParts && !string.IsNullOrEmpty(dev.PartsSummary))
        {
            return dev.PartsSummary;
        }

        var parts = new List<string>(2);
        if (!string.IsNullOrEmpty(dev.ConnectionBadge))
        {
            parts.Add(dev.ConnectionBadge);
        }

        var state = dev.PowerState switch
        {
            PeripheralPowerState.Charging => KeyStats.Properties.Strings.Battery_StatusCharging,
            PeripheralPowerState.Full => KeyStats.Properties.Strings.Battery_StatusFull,
            PeripheralPowerState.Sleeping => KeyStats.Properties.Strings.Battery_StatusSleeping,
            PeripheralPowerState.Offline => KeyStats.Properties.Strings.Battery_StatusOffline,
            _ => string.Empty
        };
        if (!string.IsNullOrEmpty(state))
        {
            parts.Add(state);
        }

        return string.Join(" · ", parts);
    }

    private void OnDevicesChanged(IReadOnlyList<PeripheralDevice> _)
    {
        if (_disposed || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed) return;
            RebuildCards();
            if (IsVisible) RepositionNearAnchor();
        }));
    }

    private void OnThemeChanged()
    {
        if (_disposed || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed) return;
            RebuildCards();
        }));
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible)
        {
            RepositionNearAnchor();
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

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_disposed || _allowClose) return;
        CommitAnyActiveRename();
        _lastDeactivatedTick = Environment.TickCount;
        Hide();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            var editing = _cards.FirstOrDefault(c => c.IsEditing);
            if (editing != null)
            {
                editing.EditingName = editing.Name;
                editing.IsEditing = false;
                e.Handled = true;
                return;
            }
            Hide();
            e.Handled = true;
        }
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        PeripheralBatteryService.Instance.RequestManualRefresh();
    }

    private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        App.CurrentApp?.ShowSettingsWindow();
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is FlyoutDeviceCard card)
        {
            PeripheralBatteryService.Instance.TogglePinnedDevice(card.Id);
            e.Handled = true;
        }
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement elem || elem.DataContext is not FlyoutDeviceCard card)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            foreach (var other in _cards)
            {
                if (!ReferenceEquals(other, card) && other.IsEditing)
                {
                    other.IsEditing = false;
                }
            }
            card.EditingName = card.Name;
            card.IsEditing = true;
            e.Handled = true;
        }
    }

    private void RenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox box && box.IsVisible)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                box.Focus();
                Keyboard.Focus(box);
                box.SelectAll();
            }), DispatcherPriority.Input);
        }
    }

    private void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || box.DataContext is not FlyoutDeviceCard card)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            CommitRename(card);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            card.EditingName = card.Name;
            card.IsEditing = false;
            e.Handled = true;
        }
    }

    private void RenameBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box && box.DataContext is FlyoutDeviceCard card && card.IsEditing)
        {
            CommitRename(card);
        }
    }

    private void CommitAnyActiveRename()
    {
        foreach (var card in _cards)
        {
            if (card.IsEditing)
            {
                CommitRename(card);
            }
        }
    }

    private static void CommitRename(FlyoutDeviceCard card)
    {
        if (!card.IsEditing) return;
        var trimmed = (card.EditingName ?? string.Empty).Trim();
        card.IsEditing = false;
        if (!string.Equals(trimmed, card.Name, StringComparison.Ordinal))
        {
            if (!string.IsNullOrEmpty(trimmed))
            {
                card.Name = trimmed;
            }
            PeripheralBatteryService.Instance.SetDeviceAlias(card.Id, trimmed);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _allowClose = true;

        Closing -= OnClosing;
        SizeChanged -= OnSizeChanged;
        PeripheralBatteryService.Instance.DevicesChanged -= OnDevicesChanged;
        ThemeManager.Instance.ThemeChanged -= OnThemeChanged;

        try
        {
            Close();
        }
        catch (Exception)
        {
        }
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
