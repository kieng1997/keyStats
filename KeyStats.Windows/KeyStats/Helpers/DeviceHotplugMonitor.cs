using System;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace KeyStats.Helpers;

/// <summary>
/// Hidden top-level window registered for HID interface arrival/removal broadcasts.
/// Must be created and disposed on the UI thread.
/// </summary>
internal sealed class DeviceHotplugMonitor : Forms.NativeWindow, IDisposable
{
    private const int WmDeviceChange = 0x0219;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemoveComplete = 0x8004;
    private const int DbtDevNodesChanged = 0x0007;
    private const int DbtDevTypDeviceInterface = 5;
    private const uint DeviceNotifyWindowHandle = 0x00000000;

    private IntPtr _deviceNotificationHandle;
    private bool _disposed;

    public event EventHandler? DeviceChanged;

    public DeviceHotplugMonitor()
    {
        CreateHandle(new Forms.CreateParams { Caption = "KeyStatsHidHotplug" });
        RegisterHidNotification();
    }

    private void RegisterHidNotification()
    {
        if (Handle == IntPtr.Zero) return;

        try
        {
            HidD_GetHidGuid(out var hidGuid);
            var filter = new DevBroadcastDeviceInterface
            {
                Size = Marshal.SizeOf(typeof(DevBroadcastDeviceInterface)),
                DeviceType = DbtDevTypDeviceInterface,
                Reserved = 0,
                ClassGuid = hidGuid,
                Name = 0
            };

            _deviceNotificationHandle = RegisterDeviceNotificationW(
                Handle,
                ref filter,
                DeviceNotifyWindowHandle);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to register HID hotplug notification: {ex.Message}");
        }
    }

    protected override void WndProc(ref Forms.Message m)
    {
        if (!_disposed && m.Msg == WmDeviceChange)
        {
            var eventType = m.WParam.ToInt32();
            if (eventType == DbtDeviceArrival ||
                eventType == DbtDeviceRemoveComplete ||
                eventType == DbtDevNodesChanged)
            {
                DeviceChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_deviceNotificationHandle != IntPtr.Zero)
        {
            UnregisterDeviceNotification(_deviceNotificationHandle);
            _deviceNotificationHandle = IntPtr.Zero;
        }

        if (Handle != IntPtr.Zero)
        {
            DestroyHandle();
        }

        DeviceChanged = null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevBroadcastDeviceInterface
    {
        public int Size;
        public int DeviceType;
        public int Reserved;
        public Guid ClassGuid;
        public short Name;
    }

    [DllImport("hid.dll", SetLastError = true)]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr RegisterDeviceNotificationW(
        IntPtr recipient,
        ref DevBroadcastDeviceInterface notificationFilter,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterDeviceNotification(IntPtr handle);
}
