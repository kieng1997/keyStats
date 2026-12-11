#pragma once

/*
 * Compatibility shim for older MinGW-w64 toolchains whose <windows.devices.bluetooth.h>
 * omits IBluetoothLEDeviceStatics (present in newer LLVM-MinGW UCRT / Windows SDK).
 * Allows building upstream Octans sources unmodified.
 */
#include_next <windows.devices.bluetooth.h>

#ifndef ____FIAsyncOperation_1_Windows__CDevices__CBluetooth__CBluetoothLEDevice_FWD_DEFINED__
#define ____FIAsyncOperation_1_Windows__CDevices__CBluetooth__CBluetoothLEDevice_FWD_DEFINED__
typedef struct __FIAsyncOperation_1_Windows__CDevices__CBluetooth__CBluetoothLEDevice
    __FIAsyncOperation_1_Windows__CDevices__CBluetooth__CBluetoothLEDevice;
#endif

#ifndef ____x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics_INTERFACE_DEFINED__
#define ____x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics_INTERFACE_DEFINED__
typedef struct __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics
    __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics;

typedef struct __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStaticsVtbl {
    HRESULT (STDMETHODCALLTYPE *QueryInterface)(
        __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics *This,
        REFIID riid,
        void **ppvObject);
    ULONG (STDMETHODCALLTYPE *AddRef)(
        __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics *This);
    ULONG (STDMETHODCALLTYPE *Release)(
        __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics *This);
    HRESULT (STDMETHODCALLTYPE *GetIids)(
        __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics *This,
        ULONG *iidCount,
        IID **iids);
    HRESULT (STDMETHODCALLTYPE *GetRuntimeClassName)(
        __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics *This,
        void **className);
    HRESULT (STDMETHODCALLTYPE *GetTrustLevel)(
        __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics *This,
        int *trustLevel);
    HRESULT (STDMETHODCALLTYPE *FromIdAsync)(
        __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics *This,
        void *deviceId,
        __FIAsyncOperation_1_Windows__CDevices__CBluetooth__CBluetoothLEDevice **operation);
    HRESULT (STDMETHODCALLTYPE *FromBluetoothAddressAsync)(
        __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics *This,
        UINT64 bluetoothAddress,
        __FIAsyncOperation_1_Windows__CDevices__CBluetooth__CBluetoothLEDevice **operation);
    HRESULT (STDMETHODCALLTYPE *GetDeviceSelector)(
        __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics *This,
        void **deviceSelector);
} __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStaticsVtbl;

struct __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStatics {
    const __x_ABI_CWindows_CDevices_CBluetooth_CIBluetoothLEDeviceStaticsVtbl *lpVtbl;
};
#endif
