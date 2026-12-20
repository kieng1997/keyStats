#pragma once

/*
 * Compatibility shim for older MinGW-w64 toolchains whose <cfgmgr32.h>
 * omits CM_Get_Device_Interface_PropertyW (present in the Windows SDK and
 * exported by libcfgmgr32.a). Allows building upstream Octans sources
 * unmodified.
 */
#include <windows.h>
#include_next <cfgmgr32.h>

#if WINAPI_FAMILY_PARTITION(WINAPI_PARTITION_DESKTOP)

#ifdef __cplusplus
extern "C" {
#endif

CMAPI CONFIGRET WINAPI CM_Get_Device_Interface_PropertyW(
    LPCWSTR pszDeviceInterface,
    const DEVPROPKEY *PropertyKey,
    DEVPROPTYPE *PropertyType,
    PBYTE PropertyBuffer,
    PULONG PropertyBufferSize,
    ULONG ulFlags);

#ifdef __cplusplus
}
#endif

#endif /* WINAPI_FAMILY_PARTITION(WINAPI_PARTITION_DESKTOP) */
