using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace KeyStats.Services;

internal interface IOctansEngineBackend : IDisposable
{
    string Version { get; }
    int Poll(bool forceRescan, bool isBackground);
    uint GetBarracudaWaitMs(uint normalWaitMs);
    void ServiceBarracuda();
    void StopBarracuda();
    string? GetDevicesJson();
    bool SetDeviceAlias(string deviceId, string? alias);
    void ReloadRules();
}

internal sealed class NativeOctansBackend : IOctansEngineBackend
{
    private const string DllName = "octans_core.dll";
    private const int ErrBufferTooSmall = -6;
    private IntPtr _handle;
    private byte[] _jsonBuffer = new byte[32768];
    private bool _disposed;

    public string Version { get; }

    private NativeOctansBackend(IntPtr handle, string version)
    {
        _handle = handle;
        Version = version;
    }

    public static NativeOctansBackend? TryCreate(
        uint pollIntervalMs = 15000,
        uint passiveListenMs = 250,
        bool debugLog = false)
    {
        try
        {
            var dllPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DllName);
            if (!File.Exists(dllPath))
            {
                return null;
            }

            var verPtr = octans_dll_version();
            var version = verPtr != IntPtr.Zero ? (Marshal.PtrToStringAnsi(verPtr) ?? "unknown") : "unknown";
            var handle = octans_dll_create(pollIntervalMs, passiveListenMs, debugLog ? 1 : 0);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            return new NativeOctansBackend(handle, version);
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (BadImageFormatException ex)
        {
            Console.WriteLine($"octans_core.dll architecture mismatch: {ex.Message}");
            return null;
        }
        catch (EntryPointNotFoundException ex)
        {
            Console.WriteLine($"octans_core.dll entry point mismatch: {ex.Message}");
            return null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to initialize octans_core.dll: {ex.Message}");
            return null;
        }
    }

    public int Poll(bool forceRescan, bool isBackground)
    {
        if (_disposed || _handle == IntPtr.Zero) return -1;
        return octans_dll_poll(_handle, forceRescan ? 1 : 0, isBackground ? 1 : 0);
    }

    public uint GetBarracudaWaitMs(uint normalWaitMs)
    {
        if (_disposed || _handle == IntPtr.Zero) return normalWaitMs;
        return octans_dll_barracuda_wait(_handle, normalWaitMs);
    }

    public void ServiceBarracuda()
    {
        if (_disposed || _handle == IntPtr.Zero) return;
        octans_dll_service_barracuda(_handle);
    }

    public void StopBarracuda()
    {
        if (_disposed || _handle == IntPtr.Zero) return;
        octans_dll_stop_barracuda(_handle);
    }

    public string? GetDevicesJson()
    {
        if (_disposed || _handle == IntPtr.Zero) return null;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            int written = octans_dll_get_devices_json(_handle, _jsonBuffer, _jsonBuffer.Length);
            if (written >= 0)
            {
                return Encoding.UTF8.GetString(_jsonBuffer, 0, written);
            }

            if (written == ErrBufferTooSmall && _jsonBuffer.Length < 262144)
            {
                _jsonBuffer = new byte[_jsonBuffer.Length * 2];
                continue;
            }

            return null;
        }

        return null;
    }

    public bool SetDeviceAlias(string deviceId, string? alias)
    {
        if (_disposed || _handle == IntPtr.Zero || string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        return octans_dll_set_device_alias(_handle, deviceId, alias ?? string.Empty) == 0;
    }

    public void ReloadRules()
    {
        if (_disposed || _handle == IntPtr.Zero) return;
        octans_dll_reload_rules(_handle);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_handle != IntPtr.Zero)
        {
            try
            {
                octans_dll_stop_barracuda(_handle);
                octans_dll_destroy(_handle);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error destroying octans engine: {ex.Message}");
            }
            finally
            {
                _handle = IntPtr.Zero;
            }
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr octans_dll_version();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr octans_dll_create(uint pollIntervalMs, uint passiveListenMs, int debugLog);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void octans_dll_destroy(IntPtr eng);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int octans_dll_poll(IntPtr eng, int forceRescan, int isBackground);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint octans_dll_barracuda_wait(IntPtr eng, uint normalWaitMs);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void octans_dll_service_barracuda(IntPtr eng);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void octans_dll_stop_barracuda(IntPtr eng);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int octans_dll_get_devices_json(IntPtr eng, [Out] byte[] utf8Buf, int bufCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int octans_dll_set_device_alias(
        IntPtr eng,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId,
        [MarshalAs(UnmanagedType.LPWStr)] string alias);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void octans_dll_reload_rules(IntPtr eng);
}
