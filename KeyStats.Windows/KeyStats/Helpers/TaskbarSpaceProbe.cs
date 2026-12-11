using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using Microsoft.Win32;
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
/// Probes primary and secondary Windows 10/11 taskbars (matching Octans' classic MSTaskListWClass +
/// modern UIAutomation strategies), provides taskbar-relative Z-order placement helpers, and detects
/// fullscreen/overlay windows covering the target monitor above the taskbar.
/// </summary>
internal static class TaskbarSpaceProbe
{
    private const uint GwHwndPrev = 3;
    private const uint GwOwner = 4;
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const int WsCaption = 0x00C00000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExTopMost = 0x00000008;
    private const int DwmwaExtendedFrameBounds = 9;
    private const int DwmwaCloaked = 14;
    private static readonly IntPtr HwndTopMost = new(-1);

    private static readonly string[] ReservedTaskbarChildClasses =
    {
        "TrayNotifyWnd",
        "TrayClockWClass",
        "ClockButton",
        "TrayButton",
        "TrayShowDesktopButtonWClass",
        "Start",
        "TrayDummySearchControl"
    };

    public static bool IsSystemTaskbarDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                writable: false);
            if (key?.GetValue("SystemUsesLightTheme") is int lightVal)
            {
                return lightVal == 0;
            }
        }
        catch (Exception)
        {
        }

        return ThemeManager.Instance.IsDarkTheme;
    }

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

        // Strategy 1 (Windows 10 / classic taskbar, both primary & secondary):
        // MSTaskListWClass is already strictly bounded between Start/Search and TrayNotifyWnd/ClockButton.
        var classicTaskList = FindChildByClass(bar, "MSTaskListWClass");
        if (classicTaskList != IntPtr.Zero &&
            TryProbeClassicTaskList(classicTaskList, barRect, vertical, out int classicStart, out int classicEnd) &&
            classicEnd > classicStart)
        {
            return new TaskbarPlacementInfo(
                bar,
                selected.Value.MonitorDeviceName,
                barRect,
                monitorRect,
                classicStart,
                classicEnd,
                vertical,
                dpi);
        }

        // Strategy 2 (Windows 11 modern XAML taskbar):
        // Probe all visible interactive UIA controls AND reserve any known child clock/tray windows.
        if (TryProbeModernTaskbarViaUiAutomation(bar, barRect, vertical, out int uiaStart, out int uiaEnd) &&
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

        return null;
    }

    /// <summary>
    /// Returns true if <paramref name="top"/> sits above <paramref name="bottom"/> in Z-order.
    /// </summary>
    public static bool IsWindowAbove(IntPtr top, IntPtr bottom)
    {
        if (top == IntPtr.Zero || bottom == IntPtr.Zero || top == bottom) return false;
        IntPtr cur = GetWindow(bottom, GwHwndPrev);
        for (int steps = 0; cur != IntPtr.Zero && steps < 256; steps++)
        {
            if (cur == top) return true;
            cur = GetWindow(cur, GwHwndPrev);
        }
        return false;
    }

    /// <summary>
    /// Mirrors Octans' FindInsertAfterTaskbar: returns the window immediately above the taskbar
    /// (excluding our own capsule) so SetWindowPos places the capsule just above the taskbar
    /// without jumping over screenshot overlays, Start menu, or context menus.
    /// </summary>
    public static IntPtr FindInsertAfterTaskbar(IntPtr taskbar, IntPtr self)
    {
        if (taskbar == IntPtr.Zero) return HwndTopMost;

        IntPtr cur = GetWindow(taskbar, GwHwndPrev);
        for (int steps = 0; cur != IntPtr.Zero && steps < 256; steps++)
        {
            if (cur != self && GetWindow(cur, GwOwner) != self)
            {
                int exStyle = GetWindowLong(cur, GwlExStyle);
                return (exStyle & WsExTopMost) != 0 ? cur : HwndTopMost;
            }
            cur = GetWindow(cur, GwHwndPrev);
        }

        return HwndTopMost;
    }

    /// <summary>
    /// Mirrors Octans' IsMonitorCoveredByFullscreen: detects any visible window (fullscreen game,
    /// fullscreen video, or fullscreen screenshot overlay) that covers the target monitor and sits
    /// above the taskbar in Z-order.
    /// </summary>
    public static bool IsMonitorCoveredByFullscreen(IntPtr taskbar, IntPtr self, TaskbarRect monitorRect)
    {
        if (taskbar == IntPtr.Zero || monitorRect.IsEmpty) return false;

        uint ownPid = (uint)Process.GetCurrentProcess().Id;
        IntPtr shellWnd = GetShellWindow();
        bool covered = false;

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == IntPtr.Zero || hwnd == taskbar || hwnd == self || hwnd == shellWnd)
            {
                return true;
            }

            if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
            {
                return true;
            }

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == ownPid)
            {
                return true;
            }

            int exStyle = GetWindowLong(hwnd, GwlExStyle);
            // Match Octans' FullscreenEnumProc: skip tool windows and click-through layered overlays
            // so shell helper windows triggered by clicking/double-clicking the taskbar never cause flicker.
            if ((exStyle & WsExToolWindow) != 0 ||
                ((exStyle & WsExLayered) != 0 && (exStyle & WsExTransparent) != 0))
            {
                return true;
            }

            int style = GetWindowLong(hwnd, GwlStyle);
            if (IsZoomed(hwnd) && (style & WsCaption) == WsCaption)
            {
                return true;
            }

            if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                return true;
            }

            var sb = new StringBuilder(64);
            if (GetClassNameW(hwnd, sb, sb.Capacity) > 0)
            {
                var cls = sb.ToString();
                if (cls == "WorkerW" || cls == "Progman" ||
                    cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
                {
                    return true;
                }
            }

            if (TryGetWindowVisibleRect(hwnd, out var rect) &&
                CoversRect(rect, monitorRect) &&
                IsWindowAbove(hwnd, taskbar))
            {
                covered = true;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return covered;
    }

    internal static (int Start, int End) ComputeLargestGap(
        int barStart,
        int barEnd,
        List<(int First, int End)> occupied)
    {
        if (barEnd <= barStart) return (0, 0);
        if (occupied.Count == 0) return (barStart, barEnd);

        occupied.Sort((a, b) => a.First.CompareTo(b.First));

        int cursor = barStart;
        int bestStart = 0;
        int bestEnd = 0;

        for (int i = 0; i <= occupied.Count; i++)
        {
            int gapEnd = i < occupied.Count ? occupied[i].First : barEnd;
            // Use >= so ties prefer the right/bottom gap adjacent to the system tray/clock.
            if (gapEnd - cursor >= bestEnd - bestStart)
            {
                bestStart = cursor;
                bestEnd = gapEnd;
            }

            if (i < occupied.Count && occupied[i].End > cursor)
            {
                cursor = occupied[i].End;
            }
        }

        return (bestStart, bestEnd);
    }

    private static bool TryProbeClassicTaskList(
        IntPtr taskListHwnd,
        TaskbarRect barRect,
        bool vertical,
        out int spaceStart,
        out int spaceEnd)
    {
        spaceStart = 0;
        spaceEnd = 0;

        if (!GetWindowRect(taskListHwnd, out var listRect)) return false;

        int left = Math.Max(listRect.Left, barRect.Left);
        int top = Math.Max(listRect.Top, barRect.Top);
        int right = Math.Min(listRect.Right, barRect.Right);
        int bottom = Math.Min(listRect.Bottom, barRect.Bottom);
        if (right <= left || bottom <= top) return false;

        int gapStart = vertical ? top : left;
        int gapEnd = vertical ? bottom : right;

        try
        {
            var root = AutomationElement.FromHandle(taskListHwnd);
            if (root != null)
            {
                var cacheRequest = new CacheRequest
                {
                    TreeScope = TreeScope.Descendants,
                    TreeFilter = Automation.ControlViewCondition
                };
                cacheRequest.Add(AutomationElement.ControlTypeProperty);
                cacheRequest.Add(AutomationElement.BoundingRectangleProperty);
                cacheRequest.Add(AutomationElement.IsOffscreenProperty);

                AutomationElementCollection children;
                using (cacheRequest.Activate())
                {
                    children = root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);
                }

                int listLen = vertical ? (bottom - top) : (right - left);
                for (int i = 0; i < children.Count; i++)
                {
                    try
                    {
                        var el = children[i];
                        if (el.Cached.IsOffscreen) continue;
                        var ct = el.Cached.ControlType;
                        if (ct != ControlType.Button && ct != ControlType.MenuItem && ct != ControlType.ListItem) continue;
                        var r = el.Cached.BoundingRectangle;
                        if (r.IsEmpty || double.IsInfinity(r.Width) || double.IsInfinity(r.Height)) continue;

                        int il = Math.Max(left, (int)Math.Floor(r.Left));
                        int it = Math.Max(top, (int)Math.Floor(r.Top));
                        int ir = Math.Min(right, (int)Math.Ceiling(r.Right));
                        int ib = Math.Min(bottom, (int)Math.Ceiling(r.Bottom));
                        if (ir <= il || ib <= it) continue;

                        int itemLen = vertical ? (ib - it) : (ir - il);
                        if (listLen > 0 && itemLen * 100 >= listLen * 85) continue;

                        int itemEnd = vertical ? ib : ir;
                        if (itemEnd > gapStart)
                        {
                            gapStart = itemEnd;
                        }
                    }
                    catch (ElementNotAvailableException)
                    {
                    }
                }
            }
        }
        catch (Exception)
        {
            // Even if UIA fails momentarily, listRect itself still excludes Start & Clock/Tray.
        }

        spaceStart = gapStart;
        spaceEnd = gapEnd;
        return spaceEnd > spaceStart;
    }

    private static bool TryProbeModernTaskbarViaUiAutomation(
        IntPtr taskbarHandle,
        TaskbarRect barRect,
        bool vertical,
        out int bestStart,
        out int bestEnd)
    {
        bestStart = 0;
        bestEnd = 0;

        int barStart = vertical ? barRect.Top : barRect.Left;
        int barEnd = vertical ? barRect.Bottom : barRect.Right;
        int barLen = barEnd - barStart;
        if (barLen <= 0) return false;

        var occupied = new List<(int First, int End)>(64);

        // Always reserve known Win32 child windows like ClockButton / TrayNotifyWnd / TrayClockWClass
        // even if UIA classifies them as Pane.
        EnumChildWindows(taskbarHandle, (child, _) =>
        {
            if (!IsWindowVisible(child)) return true;
            var sb = new StringBuilder(64);
            if (GetClassNameW(child, sb, sb.Capacity) <= 0) return true;
            var cls = sb.ToString();
            foreach (var reserved in ReservedTaskbarChildClasses)
            {
                if (string.Equals(cls, reserved, StringComparison.Ordinal))
                {
                    if (GetWindowRect(child, out var crc))
                    {
                        AddClippedSpan(occupied, crc, barRect, vertical, barLen);
                    }
                    break;
                }
            }
            return true;
        }, IntPtr.Zero);

        try
        {
            var root = AutomationElement.FromHandle(taskbarHandle);
            if (root != null)
            {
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

                for (int i = 0; i < controls.Count; i++)
                {
                    try
                    {
                        var elem = controls[i];
                        if (elem.Cached.IsOffscreen) continue;
                        var ct = elem.Cached.ControlType;
                        if (!IsInteractiveControl(ct)) continue;

                        Rect r = elem.Cached.BoundingRectangle;
                        if (r.IsEmpty || double.IsInfinity(r.Width) || double.IsInfinity(r.Height)) continue;

                        var crc = new TaskbarRect
                        {
                            Left = (int)Math.Floor(r.Left),
                            Top = (int)Math.Floor(r.Top),
                            Right = (int)Math.Ceiling(r.Right),
                            Bottom = (int)Math.Ceiling(r.Bottom)
                        };
                        AddClippedSpan(occupied, crc, barRect, vertical, barLen);
                        if (occupied.Count >= 256) break;
                    }
                    catch (ElementNotAvailableException)
                    {
                    }
                }
            }
        }
        catch (Exception)
        {
        }

        if (occupied.Count == 0) return false;

        var gap = ComputeLargestGap(barStart, barEnd, occupied);
        bestStart = gap.Start;
        bestEnd = gap.End;
        return bestEnd > bestStart;
    }

    private static void AddClippedSpan(
        List<(int First, int End)> occupied,
        TaskbarRect rect,
        TaskbarRect barRect,
        bool vertical,
        int barLen)
    {
        int left = Math.Max(barRect.Left, rect.Left);
        int top = Math.Max(barRect.Top, rect.Top);
        int right = Math.Min(barRect.Right, rect.Right);
        int bottom = Math.Min(barRect.Bottom, rect.Bottom);
        if (right <= left || bottom <= top) return;

        int itemStart = vertical ? top : left;
        int itemEnd = vertical ? bottom : right;
        int itemLen = itemEnd - itemStart;
        if (itemLen <= 0 || itemLen * 100 >= barLen * 85) return;

        occupied.Add((itemStart, itemEnd));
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

    private static bool TryGetWindowVisibleRect(IntPtr hwnd, out TaskbarRect rect)
    {
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out rect, Marshal.SizeOf(typeof(TaskbarRect))) == 0 &&
            !rect.IsEmpty)
        {
            return true;
        }
        return GetWindowRect(hwnd, out rect) && !rect.IsEmpty;
    }

    private static bool CoversRect(TaskbarRect windowRect, TaskbarRect monitorRect)
    {
        return windowRect.Left <= monitorRect.Left + 1 &&
               windowRect.Top <= monitorRect.Top + 1 &&
               windowRect.Right >= monitorRect.Right - 1 &&
               windowRect.Bottom >= monitorRect.Bottom - 1;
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
            if (!IsWindowVisible(hwnd)) return true;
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
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out TaskbarRect lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out TaskbarRect pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
}
