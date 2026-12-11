using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using Forms = System.Windows.Forms;

namespace KeyStats.Helpers;

internal readonly struct TaskbarMonitorOption
{
    public TaskbarMonitorOption(string deviceName, string label)
    {
        DeviceName = deviceName;
        Label = label;
    }

    public string DeviceName { get; }
    public string Label { get; }
}

internal readonly struct TaskbarCandidate
{
    public TaskbarCandidate(IntPtr handle, string monitorDeviceName, bool isPrimary)
    {
        Handle = handle;
        MonitorDeviceName = monitorDeviceName;
        IsPrimary = isPrimary;
    }

    public IntPtr Handle { get; }
    public string MonitorDeviceName { get; }
    public bool IsPrimary { get; }
}

internal readonly struct TaskbarPlacementInfo
{
    public TaskbarPlacementInfo(
        IntPtr taskbarHandle,
        string monitorDeviceName,
        TaskbarRect barRect,
        TaskbarRect monitorRect,
        int spaceStart,
        int spaceEnd,
        bool isVertical,
        uint dpi)
    {
        TaskbarHandle = taskbarHandle;
        MonitorDeviceName = monitorDeviceName;
        BarRect = barRect;
        MonitorRect = monitorRect;
        SpaceStart = spaceStart;
        SpaceEnd = spaceEnd;
        IsVertical = isVertical;
        Dpi = dpi;
    }

    public IntPtr TaskbarHandle { get; }
    public string MonitorDeviceName { get; }
    public TaskbarRect BarRect { get; }
    public TaskbarRect MonitorRect { get; }
    public int SpaceStart { get; }
    public int SpaceEnd { get; }
    public bool IsVertical { get; }
    public uint Dpi { get; }
}

[StructLayout(LayoutKind.Sequential)]
internal struct TaskbarRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Right <= Left || Bottom <= Top;
}

/// <summary>
/// Probes primary and secondary Windows 10/11 taskbars and finds the widest unoccupied
/// span on the chosen monitor for rendering battery capsules.
/// Safe to execute on a background thread.
/// </summary>
internal static class TaskbarSpaceProbe
{
    public static IReadOnlyList<TaskbarMonitorOption> GetAvailableMonitorOptions(string? currentDeviceName = null)
    {
        var list = new List<TaskbarMonitorOption>
        {
            new TaskbarMonitorOption(string.Empty, KeyStats.Properties.Strings.Settings_TaskbarBatteryMonitor_Primary)
        };

        var screens = Forms.Screen.AllScreens;
        bool matchedCurrent = string.IsNullOrWhiteSpace(currentDeviceName);
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            var suffix = s.Primary
                ? KeyStats.Properties.Strings.Settings_TaskbarBatteryMonitor_PrimarySuffix
                : string.Empty;
            var label = string.Format(
                KeyStats.Properties.Strings.Settings_TaskbarBatteryMonitor_ItemFormat,
                i + 1,
                suffix,
                s.Bounds.Width,
                s.Bounds.Height);
            list.Add(new TaskbarMonitorOption(s.DeviceName, label));

            if (!matchedCurrent && string.Equals(s.DeviceName, currentDeviceName, StringComparison.OrdinalIgnoreCase))
            {
                matchedCurrent = true;
            }
        }

        if (!matchedCurrent && !string.IsNullOrWhiteSpace(currentDeviceName))
        {
            list.Add(new TaskbarMonitorOption(currentDeviceName!, currentDeviceName!));
        }

        return list;
    }

    internal static TaskbarCandidate? SelectTaskbarCandidate(
        IReadOnlyList<TaskbarCandidate> candidates,
        string? preferredMonitorDeviceName)
    {
        if (candidates.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(preferredMonitorDeviceName))
        {
            foreach (var c in candidates)
            {
                if (string.Equals(c.MonitorDeviceName, preferredMonitorDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return c;
                }
            }
        }

        foreach (var c in candidates)
        {
            if (c.IsPrimary) return c;
        }

        return candidates[0];
    }

    public static TaskbarPlacementInfo? ProbeTaskbar(string? preferredMonitorDeviceName = null)
    {
        var candidates = EnumerateVisibleTaskbars();
        var selected = SelectTaskbarCandidate(candidates, preferredMonitorDeviceName);
        if (!selected.HasValue)
        {
            return null;
        }

        var bar = selected.Value.Handle;
        if (!GetWindowRect(bar, out var barRect) || barRect.IsEmpty)
        {
            return null;
        }

        var screen = Forms.Screen.FromHandle(bar);
        var monitorRect = new TaskbarRect
        {
            Left = screen.Bounds.Left,
            Top = screen.Bounds.Top,
            Right = screen.Bounds.Right,
            Bottom = screen.Bounds.Bottom
        };

        bool vertical = barRect.Height > barRect.Width;
        uint dpi = GetDpiForWindowSafe(bar);
        int barStart = vertical ? barRect.Top : barRect.Left;
        int barEnd = vertical ? barRect.Bottom : barRect.Right;

        // First try UIAutomation (works across Windows 11 centered/left taskbars and Win10, primary & secondary).
        if (TryProbeViaUiAutomation(bar, barRect, vertical, out int uiaStart, out int uiaEnd) &&
            uiaEnd > uiaStart)
        {
            return new TaskbarPlacementInfo(
                bar,
                selected.Value.MonitorDeviceName,
                barRect,
                monitorRect,
                uiaStart,
                uiaEnd,
                vertical,
                dpi);
        }

        // Fallback: anchor just before TrayNotifyWnd if present (primary taskbar).
        var trayNotify = FindChildByClass(bar, "TrayNotifyWnd");
        if (trayNotify != IntPtr.Zero && GetWindowRect(trayNotify, out var trayRect) && !trayRect.IsEmpty)
        {
            int trayStart = vertical ? trayRect.Top : trayRect.Left;
            if (trayStart > barStart + 80)
            {
                return new TaskbarPlacementInfo(
                    bar,
                    selected.Value.MonitorDeviceName,
                    barRect,
                    monitorRect,
                    barStart + 40,
                    trayStart,
                    vertical,
                    dpi);
            }
        }

        return new TaskbarPlacementInfo(
            bar,
            selected.Value.MonitorDeviceName,
            barRect,
            monitorRect,
            barStart,
            barEnd,
            vertical,
            dpi);
    }

    private static List<TaskbarCandidate> EnumerateVisibleTaskbars()
    {
        var result = new List<TaskbarCandidate>(4);

        var primary = FindWindowW("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero && IsWindowVisible(primary))
        {
            var screen = Forms.Screen.FromHandle(primary);
            result.Add(new TaskbarCandidate(primary, screen.DeviceName, isPrimary: true));
        }

        IntPtr secondary = IntPtr.Zero;
        while ((secondary = FindWindowExW(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            if (!IsWindowVisible(secondary)) continue;
            var screen = Forms.Screen.FromHandle(secondary);
            result.Add(new TaskbarCandidate(secondary, screen.DeviceName, isPrimary: false));
        }

        return result;
    }

    private static bool TryProbeViaUiAutomation(
        IntPtr taskbarHandle,
        TaskbarRect barRect,
        bool vertical,
        out int bestStart,
        out int bestEnd)
    {
        bestStart = 0;
        bestEnd = 0;

        try
        {
            var root = AutomationElement.FromHandle(taskbarHandle);
            if (root == null) return false;

            var cacheRequest = new CacheRequest
            {
                TreeScope = TreeScope.Descendants,
                TreeFilter = Automation.ControlViewCondition
            };
            cacheRequest.Add(AutomationElement.ControlTypeProperty);
            cacheRequest.Add(AutomationElement.BoundingRectangleProperty);
            cacheRequest.Add(AutomationElement.IsOffscreenProperty);

            AutomationElementCollection controls;
            using (cacheRequest.Activate())
            {
                controls = root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);
            }

            int barStart = vertical ? barRect.Top : barRect.Left;
            int barEnd = vertical ? barRect.Bottom : barRect.Right;
            int barLen = barEnd - barStart;
            if (barLen <= 0) return false;

            var occupied = new List<(int First, int End)>(64);
            for (int i = 0; i < controls.Count; i++)
            {
                AutomationElement elem;
                try
                {
                    elem = controls[i];
                    if (elem.Cached.IsOffscreen) continue;
                    var ct = elem.Cached.ControlType;
                    if (!IsInteractiveControl(ct)) continue;

                    Rect r = elem.Cached.BoundingRectangle;
                    if (r.IsEmpty || double.IsInfinity(r.Width) || double.IsInfinity(r.Height)) continue;

                    int left = Math.Max(barRect.Left, (int)Math.Floor(r.Left));
                    int top = Math.Max(barRect.Top, (int)Math.Floor(r.Top));
                    int right = Math.Min(barRect.Right, (int)Math.Ceiling(r.Right));
                    int bottom = Math.Min(barRect.Bottom, (int)Math.Ceiling(r.Bottom));
                    if (right <= left || bottom <= top) continue;

                    int itemStart = vertical ? top : left;
                    int itemEnd = vertical ? bottom : right;
                    int itemLen = itemEnd - itemStart;
                    if (itemLen * 100 >= barLen * 85) continue;

                    occupied.Add((itemStart, itemEnd));
                    if (occupied.Count >= 256) break;
                }
                catch (ElementNotAvailableException)
                {
                }
            }

            if (occupied.Count == 0) return false;

            occupied.Sort((a, b) => a.First.CompareTo(b.First));

            int cursor = barStart;
            int winStart = 0;
            int winEnd = 0;

            for (int i = 0; i <= occupied.Count; i++)
            {
                int gapEnd = i < occupied.Count ? occupied[i].First : barEnd;
                // Prefer >= so when left/right gaps tie (e.g. centered Win11 taskbar), we pick the right gap next to the tray.
                if (gapEnd - cursor >= winEnd - winStart)
                {
                    winStart = cursor;
                    winEnd = gapEnd;
                }

                if (i < occupied.Count && occupied[i].End > cursor)
                {
                    cursor = occupied[i].End;
                }
            }

            bestStart = winStart;
            bestEnd = winEnd;
            return bestEnd > bestStart;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool IsInteractiveControl(ControlType? ct)
    {
        if (ct == null) return false;
        return ct == ControlType.Button ||
               ct == ControlType.CheckBox ||
               ct == ControlType.ComboBox ||
               ct == ControlType.Edit ||
               ct == ControlType.Hyperlink ||
               ct == ControlType.ListItem ||
               ct == ControlType.MenuItem ||
               ct == ControlType.ProgressBar ||
               ct == ControlType.Slider ||
               ct == ControlType.SplitButton ||
               ct == ControlType.TabItem ||
               ct == ControlType.Text;
    }

    private static IntPtr FindChildByClass(IntPtr parent, string targetClass)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parent, (hwnd, _) =>
        {
            var sb = new StringBuilder(64);
            if (GetClassNameW(hwnd, sb, sb.Capacity) > 0 &&
                string.Equals(sb.ToString(), targetClass, StringComparison.Ordinal))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static uint GetDpiForWindowSafe(IntPtr hwnd)
    {
        try
        {
            uint dpi = GetDpiForWindow(hwnd);
            return dpi >= 72 ? dpi : 96u;
        }
        catch (EntryPointNotFoundException)
        {
            return 96u;
        }
        catch (DllNotFoundException)
        {
            return 96u;
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowExW(
        IntPtr hwndParent,
        IntPtr hwndChildAfter,
        string? lpszClass,
        string? lpszWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out TaskbarRect lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
