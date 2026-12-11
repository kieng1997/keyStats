#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>

#include <stdint.h>
#include <stddef.h>
#include <string.h>

#include "octans_core.h"
#include "octans_version.h"

#ifdef _WIN32
#define OCTANS_BRIDGE_API __declspec(dllexport)
#else
#define OCTANS_BRIDGE_API
#endif

#define OCTANS_BRIDGE_ABI_VERSION 1

OCTANS_BRIDGE_API const char *octans_dll_version(void) {
    return OCTANS_VERSION_STR;
}

OCTANS_BRIDGE_API int octans_dll_abi_version(void) {
    return OCTANS_BRIDGE_ABI_VERSION;
}

OCTANS_BRIDGE_API int octans_dll_ui_api_version(void) {
    return OCTANS_UI_API_VERSION;
}

OCTANS_BRIDGE_API void *octans_dll_create(uint32_t poll_interval_ms,
                                          uint32_t passive_listen_ms,
                                          int debug_log) {
    octans_config_t cfg;
    memset(&cfg, 0, sizeof(cfg));
    cfg.poll_interval_ms = poll_interval_ms;
    cfg.passive_listen_ms = passive_listen_ms;
    cfg.debug_log = debug_log;
    cfg.ui_notify = NULL;
    return (void *)octans_engine_create(&cfg);
}

OCTANS_BRIDGE_API void octans_dll_destroy(void *eng) {
    if (!eng) return;
    octans_engine_destroy((octans_engine_t *)eng);
}

OCTANS_BRIDGE_API int octans_dll_poll(void *eng, int force_rescan, int is_background) {
    if (!eng) return OCTANS_ERR_INVALID_ARG;
    octans_engine_t *e = (octans_engine_t *)eng;
    if (is_background) {
        return octans_engine_poll_background(e, force_rescan ? 1 : 0);
    }
    return octans_engine_poll(e, force_rescan ? 1 : 0);
}

OCTANS_BRIDGE_API uint32_t octans_dll_barracuda_wait(void *eng, uint32_t normal_wait_ms) {
    if (!eng) return normal_wait_ms;
    return octans_engine_barracuda_wait((const octans_engine_t *)eng, normal_wait_ms);
}

OCTANS_BRIDGE_API void octans_dll_service_barracuda(void *eng) {
    if (!eng) return;
    octans_engine_service_barracuda((octans_engine_t *)eng);
}

OCTANS_BRIDGE_API void octans_dll_stop_barracuda(void *eng) {
    if (!eng) return;
    octans_engine_stop_barracuda((octans_engine_t *)eng);
}

OCTANS_BRIDGE_API int octans_dll_get_devices_json(void *eng, char *utf8_buf, int buf_cap) {
    if (!eng || !utf8_buf || buf_cap < 4) return OCTANS_ERR_INVALID_ARG;
    return octans_engine_format_json((const octans_engine_t *)eng, utf8_buf, (size_t)buf_cap);
}

OCTANS_BRIDGE_API int octans_dll_set_device_alias(void *eng,
                                                  const char *device_id,
                                                  const wchar_t *alias) {
    if (!eng || !device_id || !device_id[0]) return OCTANS_ERR_INVALID_ARG;
    octans_backend_ops_t ops;
    memset(&ops, 0, sizeof(ops));
    octans_engine_bind_ui((octans_engine_t *)eng, &ops);
    if (!ops.set_device_alias) return OCTANS_ERR_NOT_FOUND;
    return ops.set_device_alias(eng, device_id, alias);
}

OCTANS_BRIDGE_API void octans_dll_reload_rules(void *eng) {
    if (!eng) return;
    octans_engine_reload_rules((octans_engine_t *)eng);
}
