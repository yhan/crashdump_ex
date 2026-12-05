// SignalCore - native signal processing core for the Telemetry host.
//
// Flat C ABI consumed from C# via P/Invoke. All functions are cdecl (the only
// convention on x64 anyway). Handles are opaque pointers.
#pragma once

#include <stdint.h>

#ifdef SIGNALCORE_EXPORTS
#define SC_API __declspec(dllexport)
#else
#define SC_API __declspec(dllimport)
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct sc_session sc_session; /* opaque */

typedef enum sc_status {
    SC_OK = 0,
    SC_E_INVALIDARG = 1,
    SC_E_FULL = 2,
    SC_E_INTERNAL = 3,
} sc_status;

typedef struct sc_session_config {
    int32_t     sensor_count;       /* number of sensor channels (ids 0..sensor_count-1) */
    int32_t     window_size;        /* samples kept per sensor for compression        */
    double      alert_threshold;    /* |filtered value| above this raises an alert     */
    uint8_t     enable_compression; /* 0/1                                             */
    const char* filter_spec;        /* e.g. "lowpass(0.2)", "chain(highpass(0.01),movavg(8))" */
} sc_session_config;

typedef struct sc_reading {
    int32_t sensor_id;
    int32_t flags;
    int64_t timestamp_us;
    double  value;
} sc_reading;

typedef struct sc_batch_stats {
    int32_t count;
    double  min;
    double  max;
    double  mean;
    double  stddev;
    int32_t alerts;
} sc_batch_stats;

/* Invoked from the dispatcher thread (or from sc_flush_alerts' caller). */
typedef void (*sc_alert_callback)(int32_t sensor_id, double value, const char* message, void* user);

SC_API const char* sc_version(void);
SC_API int32_t     sc_get_last_error(char* buffer, int32_t buffer_len);

SC_API sc_status sc_create_session(const sc_session_config* config, sc_session** out_session);
SC_API void      sc_destroy_session(sc_session* session);

SC_API sc_status sc_push_readings(sc_session* session, const sc_reading* readings, int32_t count);
SC_API sc_status sc_process_batch(sc_session* session, sc_batch_stats* out_stats);

SC_API sc_status sc_compress_window(sc_session* session, int32_t sensor_id, uint8_t** out_buffer, int32_t* out_length);
SC_API void      sc_free_buffer(uint8_t* buffer);

SC_API sc_status sc_set_alert_callback(sc_session* session, sc_alert_callback callback, void* user);
SC_API sc_status sc_start_dispatcher(sc_session* session);
SC_API sc_status sc_flush_alerts(sc_session* session);

#ifdef __cplusplus
}
#endif
