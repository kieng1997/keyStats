using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using KeyStats.Helpers;
using KeyStats.Models;
using KeyStats.Services;
using KeyStats.ViewModels;
using Forms = System.Windows.Forms;

namespace KeyStats.Views;

public partial class SettingsWindow : Window
{
    private const string GitHubUrl = "https://github.com/kieng1997/keyStats";
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/kieng1997/keyStats/releases/latest";
    private const string ReleasesUrl = GitHubUrl + "/releases";
    private const double WindowEdgeMargin = 16;
    private readonly string? _backupDirectory;
    private static readonly HttpClient UpdateHttpClient = CreateUpdateHttpClient();
    private bool _isLoadingFloatingStats = true;
    private bool _isLoadingScrollSteps = true;
    private bool _isLoadingPeripheralBattery = true;

    private static HttpClient CreateUpdateHttpClient()
    {
        var client = new HttpClient { Timeout = System.TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KeyStats");
        return client;
    }

    public SettingsWindow(string? backupDirectory)
    {
        InitializeComponent();
        _backupDirectory = backupDirectory;
        MaxHeight = System.Math.Max(1, SystemParameters.WorkArea.Height - WindowEdgeMargin * 2);
        VersionTextBlock.Text = string.Format(KeyStats.Properties.Strings.Settings_VersionFormat, GetDisplayVersion());
        ThemeComboBox.SelectedValue = StatsManager.Instance.Settings.ThemePreference;
        ThemeComboBox.SelectionChanged += ThemeComboBox_SelectionChanged;
        IgnoreBlockedKeyboardEventsCheckBox.IsChecked = StatsManager.Instance.Settings.IgnoreBlockedKeyboardEvents;
        Loaded += OnLoaded;
        Closed += OnClosed;
        Closing += OnClosing;
        LocationChanged += OnLocationChanged;
        ThemeManager.Instance.ThemeChanged += OnThemeChanged;
        DataObject.AddPastingHandler(ScrollStepsPerRevolutionTextBox, NumericOnly_Pasting);
        DataObject.AddPastingHandler(BackupIntervalDaysTextBox, NumericOnly_Pasting);
        DataObject.AddPastingHandler(BackupRetentionDaysTextBox, NumericOnly_Pasting);
        DataObject.AddPastingHandler(LowBatteryThresholdTextBox, NumericOnly_Pasting);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateMaximumHeight();
        ApplyWindowBackdrop();
        LoadFloatingStatsControls();
        LoadHeatmapColorSchemeControls();
        LoadScrollStepsControls();
        LoadBackupSettings();
        LoadPeripheralBatterySettings();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        CommitBackupSettings();
        CommitLowBatteryThreshold();
    }

    private void OnClosed(object? sender, System.EventArgs e)
    {
        ThemeManager.Instance.ThemeChanged -= OnThemeChanged;
        LocationChanged -= OnLocationChanged;
        DataObject.RemovePastingHandler(ScrollStepsPerRevolutionTextBox, NumericOnly_Pasting);
        DataObject.RemovePastingHandler(BackupIntervalDaysTextBox, NumericOnly_Pasting);
        DataObject.RemovePastingHandler(BackupRetentionDaysTextBox, NumericOnly_Pasting);
        DataObject.RemovePastingHandler(LowBatteryThresholdTextBox, NumericOnly_Pasting);
    }

    private void OnThemeChanged()
    {
        Dispatcher.BeginInvoke(new System.Action(() =>
        {
            ApplyWindowBackdrop();
            // 下拉项色条按深浅色主题分别生成，主题切换后重建
            LoadHeatmapColorSchemeControls();
        }));
    }

    private void ApplyWindowBackdrop()
    {
        WindowBackdropHelper.Apply(this, NativeInterop.DwmSystemBackdropType.TransientWindow);
    }

    private void OnLocationChanged(object? sender, System.EventArgs e)
    {
        UpdateMaximumHeight();
    }

    private void UpdateMaximumHeight()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == System.IntPtr.Zero)
        {
            return;
        }

        var source = PresentationSource.FromVisual(this);
        var fallbackTransform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var screen = Forms.Screen.FromHandle(handle);
        var workingArea = MonitorGeometryHelper.GetWorkingAreaInDips(screen, fallbackTransform);
        MaxHeight = System.Math.Max(1, workingArea.Height - WindowEdgeMargin * 2);
    }

    private static string GetDisplayVersion()
    {
        var assembly = typeof(App).Assembly;
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            var safeVersion = informationalVersion ?? string.Empty;
            var separatorIndex = safeVersion.IndexOf('+');
            return separatorIndex >= 0
                ? safeVersion.Substring(0, separatorIndex)
                : safeVersion;
        }

        return assembly.GetName().Version?.ToString() ?? "0.0.0";
    }

    private void OpenStats_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp?.ShowStatsPanel();
    }

    private void ImportData_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp?.ImportData();
    }

    private void ExportData_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp?.ExportData();
    }

    private void NotificationSettings_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp?.ShowNotificationSettings();
    }

    private void IgnoreBlockedKeyboardEvents_Click(object sender, RoutedEventArgs e)
    {
        var manager = StatsManager.Instance;
        var enabled = IgnoreBlockedKeyboardEventsCheckBox.IsChecked == true;
        manager.Settings.IgnoreBlockedKeyboardEvents = enabled;
        InputMonitorService.Instance.IgnoreBlockedKeyboardEvents = enabled;
        manager.SaveSettings();
    }

    private void LoadPeripheralBatterySettings()
    {
        _isLoadingPeripheralBattery = true;
        var settings = StatsManager.Instance.Settings;
        PeripheralBatteryEnabledCheckBox.IsChecked = settings.PeripheralBatteryEnabled;
        TaskbarBatteryCapsuleCheckBox.IsChecked = settings.TaskbarBatteryCapsuleEnabled;
        LowBatteryNotificationCheckBox.IsChecked = settings.LowBatteryNotificationEnabled;
        LowBatteryThresholdTextBox.Text = settings.LowBatteryThreshold.ToString();

        var currentMonitor = settings.TaskbarBatteryMonitorDeviceName ?? string.Empty;
        TaskbarBatteryMonitorComboBox.ItemsSource = TaskbarSpaceProbe.GetAvailableMonitorOptions(currentMonitor);
        TaskbarBatteryMonitorComboBox.SelectedValue = currentMonitor;

        UpdatePeripheralBatteryControlsEnabledState();
        _isLoadingPeripheralBattery = false;
    }

    private void UpdatePeripheralBatteryControlsEnabledState()
    {
        var enabled = PeripheralBatteryEnabledCheckBox.IsChecked == true;
        var capsuleEnabled = enabled && TaskbarBatteryCapsuleCheckBox.IsChecked == true;
        TaskbarBatteryCapsuleCheckBox.IsEnabled = enabled;
        TaskbarBatteryMonitorComboBox.IsEnabled = capsuleEnabled;
        LowBatteryNotificationCheckBox.IsEnabled = enabled;
        LowBatteryThresholdTextBox.IsEnabled = enabled && LowBatteryNotificationCheckBox.IsChecked == true;
    }

    private void TaskbarBatteryMonitorComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingPeripheralBattery) return;
        var selected = TaskbarBatteryMonitorComboBox.SelectedValue as string;
        var settings = StatsManager.Instance.Settings;
        settings.TaskbarBatteryMonitorDeviceName = string.IsNullOrWhiteSpace(selected) ? null : selected;
        StatsManager.Instance.SaveSettings();
        App.CurrentApp?.ApplyPeripheralBatterySettings();
    }

    private void PeripheralBatterySettings_Changed(object sender, RoutedEventArgs e)
    {
        var manager = StatsManager.Instance;
        var settings = manager.Settings;
        settings.PeripheralBatteryEnabled = PeripheralBatteryEnabledCheckBox.IsChecked == true;
        settings.TaskbarBatteryCapsuleEnabled = TaskbarBatteryCapsuleCheckBox.IsChecked == true;
        settings.LowBatteryNotificationEnabled = LowBatteryNotificationCheckBox.IsChecked == true;
        UpdatePeripheralBatteryControlsEnabledState();
        CommitLowBatteryThreshold(save: false);
        manager.SaveSettings();
        App.CurrentApp?.ApplyPeripheralBatterySettings();
    }

    private void LowBatteryThreshold_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitLowBatteryThreshold(save: true);
    }

    private void CommitLowBatteryThreshold(bool save = true)
    {
        var manager = StatsManager.Instance;
        var settings = manager.Settings;
        if (int.TryParse(LowBatteryThresholdTextBox.Text?.Trim(), out var value))
        {
            settings.LowBatteryThreshold = value;
        }
        LowBatteryThresholdTextBox.Text = settings.LowBatteryThreshold.ToString();
        if (save)
        {
            manager.SaveSettings();
            App.CurrentApp?.ApplyPeripheralBatterySettings();
        }
    }

    private void LoadFloatingStatsControls()
    {
        _isLoadingFloatingStats = true;
        var options = FloatingStatsViewModel.AvailableMetricIds
            .Select(metricId => new FloatingMetricOption(
                metricId,
                FloatingStatsViewModel.GetMetricLabel(metricId)))
            .ToList();
        FloatingPrimaryMetricComboBox.ItemsSource = options;
        FloatingSecondaryMetricComboBox.ItemsSource = options;
        FloatingFontSizeComboBox.ItemsSource = Enumerable.Range(
            AppSettings.MinimumFloatingStatsFontSize,
            AppSettings.MaximumFloatingStatsFontSize - AppSettings.MinimumFloatingStatsFontSize + 1);
        RefreshFloatingStatsControls();
        _isLoadingFloatingStats = false;
    }

    private void RefreshFloatingStatsControls()
    {
        var settings = StatsManager.Instance.Settings;
        FloatingPrimaryMetricComboBox.SelectedValue = settings.FloatingStatsPrimaryMetric;
        FloatingSecondaryMetricComboBox.SelectedValue = settings.FloatingStatsSecondaryMetric;
        var layoutMode = string.Equals(
            settings.FloatingStatsLayoutMode,
            AppSettings.FloatingStatsDoubleRowLayoutMode,
            System.StringComparison.Ordinal)
            ? AppSettings.FloatingStatsDoubleRowLayoutMode
            : AppSettings.FloatingStatsSingleRowLayoutMode;
        FloatingLayoutComboBox.SelectedItem = FloatingLayoutComboBox.Items
            .Cast<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(
                item.Tag as string,
                layoutMode,
                System.StringComparison.Ordinal))
            ?? FloatingLayoutComboBox.Items[0];
        FloatingTopmostCheckBox.IsChecked = settings.FloatingStatsTopmost;
        FloatingLockPositionCheckBox.IsChecked = settings.FloatingStatsPositionLocked;
        FloatingFontSizeComboBox.SelectedItem = settings.FloatingStatsFontSize;
    }

    private void FloatingMetric_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingFloatingStats || sender is not ComboBox comboBox)
        {
            return;
        }

        var isPrimary = ReferenceEquals(comboBox, FloatingPrimaryMetricComboBox);
        if (comboBox.SelectedValue is not string metricId || string.IsNullOrWhiteSpace(metricId))
        {
            return;
        }

        if (!FloatingStatsViewModel.UpdateMetricSetting(isPrimary, metricId))
        {
            _isLoadingFloatingStats = true;
            RefreshFloatingStatsControls();
            _isLoadingFloatingStats = false;
            return;
        }
    }

    private void FloatingLayout_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingFloatingStats || FloatingLayoutComboBox.SelectedItem is not ComboBoxItem selectedItem)
        {
            return;
        }

        if (selectedItem.Tag is not string layoutMode)
        {
            return;
        }

        if (!string.Equals(layoutMode, AppSettings.FloatingStatsSingleRowLayoutMode, System.StringComparison.Ordinal) &&
            !string.Equals(layoutMode, AppSettings.FloatingStatsDoubleRowLayoutMode, System.StringComparison.Ordinal))
        {
            return;
        }

        var settings = StatsManager.Instance.Settings;
        if (string.Equals(settings.FloatingStatsLayoutMode, layoutMode, System.StringComparison.Ordinal))
        {
            return;
        }

        settings.FloatingStatsLayoutMode = layoutMode;
        StatsManager.Instance.SaveSettings();
        App.CurrentApp?.ApplyFloatingStatsBehaviorSettings();
    }

    private void FloatingStatsBehavior_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingFloatingStats)
        {
            return;
        }

        var settings = StatsManager.Instance.Settings;
        settings.FloatingStatsTopmost = FloatingTopmostCheckBox.IsChecked == true;
        settings.FloatingStatsPositionLocked = FloatingLockPositionCheckBox.IsChecked == true;
        StatsManager.Instance.SaveSettings();
        App.CurrentApp?.ApplyFloatingStatsBehaviorSettings();
    }

    private void FloatingFontSize_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingFloatingStats || FloatingFontSizeComboBox.SelectedItem is not int fontSize)
        {
            return;
        }

        var settings = StatsManager.Instance.Settings;
        if (settings.FloatingStatsFontSize == fontSize)
        {
            return;
        }

        settings.FloatingStatsFontSize = fontSize;
        StatsManager.Instance.SaveSettings();
        App.CurrentApp?.ApplyFloatingStatsBehaviorSettings();
    }

    private bool _isLoadingHeatmapColorScheme = true;

    private void LoadHeatmapColorSchemeControls()
    {
        _isLoadingHeatmapColorScheme = true;
        var settings = StatsManager.Instance.Settings;
        var isDarkMode = ThemeManager.Instance.IsDarkTheme;
        var customLow = HeatmapPalette.ParseColor(settings.HeatmapCustomLowColor, HeatmapPalette.DefaultCustomLowColor);
        var customHigh = HeatmapPalette.ParseColor(settings.HeatmapCustomHighColor, HeatmapPalette.DefaultCustomHighColor);

        HeatmapColorSchemeComboBox.ItemsSource = new[]
            {
                (AppSettings.HeatmapColorSchemeDefault, KeyStats.Properties.Strings.Settings_HeatmapColorScheme_Default),
                (AppSettings.HeatmapColorSchemeWarm, KeyStats.Properties.Strings.Settings_HeatmapColorScheme_Warm),
                (AppSettings.HeatmapColorSchemeSpectrum, KeyStats.Properties.Strings.Settings_HeatmapColorScheme_Spectrum),
                (AppSettings.HeatmapColorSchemeGreen, KeyStats.Properties.Strings.Settings_HeatmapColorScheme_Green),
                (AppSettings.HeatmapColorSchemeTeal, KeyStats.Properties.Strings.Settings_HeatmapColorScheme_Teal),
                (AppSettings.HeatmapColorSchemePurple, KeyStats.Properties.Strings.Settings_HeatmapColorScheme_Purple),
                (AppSettings.HeatmapColorSchemeRose, KeyStats.Properties.Strings.Settings_HeatmapColorScheme_Rose),
                (AppSettings.HeatmapColorSchemeCustom, KeyStats.Properties.Strings.Settings_HeatmapColorScheme_Custom),
            }
            .Select(option => new HeatmapSchemeOption(
                option.Item1,
                option.Item2,
                HeatmapPalette.CreatePreviewBrush(option.Item1, customLow, customHigh, isDarkMode)))
            .ToList();
        HeatmapColorSchemeComboBox.SelectedValue = settings.HeatmapColorScheme;
        if (HeatmapColorSchemeComboBox.SelectedIndex < 0)
        {
            HeatmapColorSchemeComboBox.SelectedIndex = 0;
        }

        HeatmapCustomLowSwatch.Background = new SolidColorBrush(customLow);
        HeatmapCustomHighSwatch.Background = new SolidColorBrush(customHigh);
        HeatmapCustomColorsPanel.Visibility = settings.HeatmapColorScheme == AppSettings.HeatmapColorSchemeCustom
            ? Visibility.Visible
            : Visibility.Collapsed;
        _isLoadingHeatmapColorScheme = false;
    }

    private void HeatmapColorSchemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingHeatmapColorScheme || HeatmapColorSchemeComboBox.SelectedValue is not string scheme)
        {
            return;
        }

        var settings = StatsManager.Instance.Settings;
        if (scheme == settings.HeatmapColorScheme)
        {
            return;
        }

        settings.HeatmapColorScheme = scheme;
        StatsManager.Instance.SaveSettings();
        HeatmapCustomColorsPanel.Visibility = scheme == AppSettings.HeatmapColorSchemeCustom
            ? Visibility.Visible
            : Visibility.Collapsed;
        HeatmapPalette.NotifySchemeChanged();
    }

    private void HeatmapCustomLowColor_Click(object sender, RoutedEventArgs e)
    {
        PickHeatmapCustomColor(isLow: true);
    }

    private void HeatmapCustomHighColor_Click(object sender, RoutedEventArgs e)
    {
        PickHeatmapCustomColor(isLow: false);
    }

    private void PickHeatmapCustomColor(bool isLow)
    {
        var settings = StatsManager.Instance.Settings;
        var current = isLow
            ? HeatmapPalette.ParseColor(settings.HeatmapCustomLowColor, HeatmapPalette.DefaultCustomLowColor)
            : HeatmapPalette.ParseColor(settings.HeatmapCustomHighColor, HeatmapPalette.DefaultCustomHighColor);

        using var dialog = new Forms.ColorDialog
        {
            AnyColor = true,
            FullOpen = true,
            Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B)
        };
        if (dialog.ShowDialog(new Win32WindowOwner(new WindowInteropHelper(this).Handle)) != Forms.DialogResult.OK)
        {
            return;
        }

        var hex = HeatmapPalette.ToHex(Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B));
        if (isLow)
        {
            settings.HeatmapCustomLowColor = hex;
        }
        else
        {
            settings.HeatmapCustomHighColor = hex;
        }
        StatsManager.Instance.SaveSettings();
        // 刷新下拉项色条和色块
        LoadHeatmapColorSchemeControls();
        HeatmapPalette.NotifySchemeChanged();
    }

    private void MouseCalibration_Click(object sender, RoutedEventArgs e)
    {
        App.CurrentApp?.ShowMouseCalibration();
    }

    private void MouseScrollCalibration_Click(object sender, RoutedEventArgs e)
    {
        new MouseScrollCalibrationWindow { Owner = this }.ShowDialog();
    }

    private void LoadScrollStepsControls()
    {
        _isLoadingScrollSteps = true;
        ScrollStepsPerRevolutionTextBox.Text = StatsManager.Instance.GetMouseScrollStepsPerRevolution().ToString();
        _isLoadingScrollSteps = false;
    }

    private void LoadBackupSettings()
    {
        var settings = StatsManager.Instance.Settings;
        BackupIntervalDaysTextBox.Text = settings.BackupIntervalDays.ToString();
        BackupRetentionDaysTextBox.Text = settings.BackupRetentionDays.ToString();
    }

    private void BackupDays_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitBackupSettings();
    }

    private static bool TryParsePositiveDays(string? text, out int days)
    {
        return int.TryParse(text?.Trim(), out days) && days > 0;
    }

    private void CommitBackupSettings()
    {
        var settings = StatsManager.Instance.Settings;
        var hasChanges = false;

        if (TryParsePositiveDays(BackupIntervalDaysTextBox.Text, out var intervalDays))
        {
            hasChanges |= settings.BackupIntervalDays != intervalDays;
            settings.BackupIntervalDays = intervalDays;
        }
        else
        {
            BackupIntervalDaysTextBox.Text = settings.BackupIntervalDays.ToString();
        }

        if (TryParsePositiveDays(BackupRetentionDaysTextBox.Text, out var retentionDays))
        {
            hasChanges |= settings.BackupRetentionDays != retentionDays;
            settings.BackupRetentionDays = retentionDays;
        }
        else
        {
            BackupRetentionDaysTextBox.Text = settings.BackupRetentionDays.ToString();
        }

        if (hasChanges)
        {
            StatsManager.Instance.SaveSettings();
        }
    }

    private void NumericOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !Regex.IsMatch(e.Text, @"^[0-9]+$");
    }

    private void NumericOnly_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.Text) ||
            e.DataObject.GetData(DataFormats.Text) is not string text ||
            !Regex.IsMatch(text.Trim(), @"^[0-9]+$"))
        {
            e.CancelCommand();
        }
    }

    private void ScrollStepsPerRevolution_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoadingScrollSteps)
        {
            return;
        }

        if (int.TryParse(ScrollStepsPerRevolutionTextBox.Text.Trim(), out var steps) && steps > 0)
        {
            StatsManager.Instance.UpdateMouseScrollStepsPerRevolution(steps);
        }
    }

    private void ScrollStepsPerRevolution_LostFocus(object sender, RoutedEventArgs e)
    {
        var current = StatsManager.Instance.GetMouseScrollStepsPerRevolution();
        if (!int.TryParse(ScrollStepsPerRevolutionTextBox.Text.Trim(), out var steps) || steps <= 0)
        {
            _isLoadingScrollSteps = true;
            ScrollStepsPerRevolutionTextBox.Text = current.ToString();
            _isLoadingScrollSteps = false;
            return;
        }

        if (ScrollStepsPerRevolutionTextBox.Text != steps.ToString())
        {
            _isLoadingScrollSteps = true;
            ScrollStepsPerRevolutionTextBox.Text = steps.ToString();
            _isLoadingScrollSteps = false;
        }

        StatsManager.Instance.UpdateMouseScrollStepsPerRevolution(steps);
    }

    private void OpenBackupDirectory_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_backupDirectory))
            {
                MessageBox.Show(this, KeyStats.Properties.Strings.Settings_OpenBackupFailedMessage, KeyStats.Properties.Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Directory.CreateDirectory(_backupDirectory);
            Process.Start(new ProcessStartInfo(_backupDirectory)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, KeyStats.Properties.Strings.Settings_OpenBackupFailedMessage, KeyStats.Properties.Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(GitHubUrl)
            {
                UseShellExecute = true
            });
        }
        catch
        {
            MessageBox.Show(this, KeyStats.Properties.Strings.Settings_OpenGitHubFailedMessage, KeyStats.Properties.Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        UpdateStatusTextBlock.Text = string.Empty;
        UpdateStatusTextBlock.Visibility = Visibility.Collapsed;
        CheckUpdateButton.IsEnabled = false;
        CheckUpdateButton.Content = KeyStats.Properties.Strings.Settings_CheckingUpdate;

        try
        {
            using var response = await UpdateHttpClient.GetAsync(LatestReleaseApiUrl);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            var tagName = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
            var htmlUrl = root.TryGetProperty("html_url", out var urlElement) ? urlElement.GetString() : null;

            if (IsNewerVersion(tagName))
            {
                Process.Start(new ProcessStartInfo(string.IsNullOrWhiteSpace(htmlUrl) ? ReleasesUrl : htmlUrl)
                {
                    UseShellExecute = true
                });
            }
            else
            {
                ShowUpdateStatus(KeyStats.Properties.Strings.Settings_UpdateUpToDate);
            }
        }
        catch (System.Exception ex)
        {
            ShowUpdateStatus(KeyStats.Properties.Strings.Settings_UpdateCheckFailed);
            MessageBox.Show(
                this,
                string.Format(KeyStats.Properties.Strings.Settings_UpdateCheckFailedDetailFormat, ex.Message),
                KeyStats.Properties.Strings.App_Name,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
            CheckUpdateButton.Content = KeyStats.Properties.Strings.Settings_CheckUpdate;
        }
    }

    private static bool IsNewerVersion(string? tagName)
    {
        var latestVersion = ParseVersion(tagName);
        if (latestVersion == null)
        {
            return true;
        }

        return !System.Version.TryParse(GetDisplayVersion(), out var currentVersion) ||
               latestVersion > currentVersion;
    }

    private static System.Version? ParseVersion(string? tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return null;
        }

        var normalized = tagName!.Trim().TrimStart('v', 'V');
        return System.Version.TryParse(normalized, out var version) ? version : null;
    }

    private void ShowUpdateStatus(string text)
    {
        UpdateStatusTextBlock.Text = text;
        UpdateStatusTextBlock.Visibility = Visibility.Visible;
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeComboBox.SelectedItem is not ComboBoxItem { Tag: string preference }) return;

        var manager = StatsManager.Instance;
        if (preference == manager.Settings.ThemePreference) return;

        manager.Settings.ThemePreference = preference;
        manager.SaveSettings();
        ThemeManager.Instance.SetDarkThemeOverride(manager.Settings.DarkThemeOverride);
    }

    private bool _isInitializingLanguage = true;

    private void LanguageComboBox_Loaded(object sender, RoutedEventArgs e)
    {
        var current = StatsManager.Instance.Settings.LanguagePreference ?? "system";
        LanguageComboBox.SelectedItem = LanguageComboBox.Items
            .Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == current)
            ?? LanguageComboBox.Items[0];
        _isInitializingLanguage = false;
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingLanguage) return;

        var newPref = (string?)((ComboBoxItem?)LanguageComboBox.SelectedItem)?.Tag;
        if (string.IsNullOrEmpty(newPref)) return;

        var oldPref = StatsManager.Instance.Settings.LanguagePreference ?? "system";
        if (newPref == oldPref) return;

        var result = MessageBox.Show(
            KeyStats.Properties.Strings.Language_RestartPromptMessage,
            KeyStats.Properties.Strings.Language_RestartPromptTitle,
            MessageBoxButton.OKCancel,
            MessageBoxImage.Information);

        if (result == MessageBoxResult.OK)
        {
            StatsManager.Instance.Settings.LanguagePreference = newPref!;
            // SaveSettings() is debounced (2s) — RestartApp would spawn the new
            // process before the disk write happens, so it would read the old
            // language. FlushPendingSave forces a synchronous write.
            StatsManager.Instance.FlushPendingSave();
            RestartApp();
        }
        else
        {
            // User cancelled — revert ComboBox to the previously persisted value.
            _isInitializingLanguage = true;
            LanguageComboBox.SelectedItem = LanguageComboBox.Items
                .Cast<ComboBoxItem>()
                .FirstOrDefault(i => (string)i.Tag == oldPref);
            _isInitializingLanguage = false;
        }
    }

    private static void RestartApp()
    {
        try
        {
            var exePath = Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrEmpty(exePath))
            {
                Process.Start(exePath);
            }
        }
        catch (System.Exception ex)
        {
            // If relaunch fails, the user will have to start the app manually.
            // Log so the failure is recoverable from a bug report.
            System.Console.WriteLine($"RestartApp: relaunch failed: {ex}");
        }
        Application.Current.Shutdown();
    }

    private sealed class FloatingMetricOption
    {
        public FloatingMetricOption(string id, string label)
        {
            Id = id;
            Label = label;
        }

        public string Id { get; }

        public string Label { get; }
    }

    private sealed class HeatmapSchemeOption
    {
        public HeatmapSchemeOption(string id, string label, Brush previewBrush)
        {
            Id = id;
            Label = label;
            PreviewBrush = previewBrush;
        }

        public string Id { get; }

        public string Label { get; }

        public Brush PreviewBrush { get; }
    }

    private sealed class Win32WindowOwner : Forms.IWin32Window
    {
        public Win32WindowOwner(System.IntPtr handle)
        {
            Handle = handle;
        }

        public System.IntPtr Handle { get; }
    }
}
