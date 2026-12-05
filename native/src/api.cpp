// Exported C ABI. Translates C++ exceptions into status codes so they never
// cross the P/Invoke boundary.
#include "signalcore.h"

#include <cstdlib>
#include <cstring>
#include <exception>
#include <stdexcept>

#include "diagnostics.h"
#include "session.h"

extern "C" const char g_sc_build_info[];

namespace {

sc::Session* checked(sc_session* handle) {
    auto* s = reinterpret_cast<sc::Session*>(handle);
    if (!s) {
        return nullptr;
    }
    if (s->magic != sc::Session::kMagic) {
        sc::diag::fatal("invalid or destroyed session handle", s);
    }
    return s;
}

template <typename F>
sc_status guarded(sc_session* handle, F&& body) {
    sc::Session* s = checked(handle);
    if (!s) {
        sc::diag::set_last_error("null session");
        return SC_E_INVALIDARG;
    }
    try {
        return body(*s);
    } catch (const std::exception& e) {
        sc::diag::set_last_error(e.what());
        return SC_E_INTERNAL;
    }
}

} // namespace

extern "C" {

SC_API const char* sc_version(void) {
    return g_sc_build_info;
}

SC_API int32_t sc_get_last_error(char* buffer, int32_t buffer_len) {
    const char* msg = sc::diag::last_error();
    auto len = static_cast<int32_t>(std::strlen(msg));
    if (buffer && buffer_len > 0) {
        strncpy_s(buffer, static_cast<size_t>(buffer_len), msg, _TRUNCATE);
    }
    return len;
}

SC_API sc_status sc_create_session(const sc_session_config* config, sc_session** out_session) {
    if (!config || !out_session) {
        sc::diag::set_last_error("null argument");
        return SC_E_INVALIDARG;
    }
    *out_session = nullptr;
    try {
        auto* s = new sc::Session(*config);
        *out_session = reinterpret_cast<sc_session*>(s);
        return SC_OK;
    } catch (const std::invalid_argument& e) {
        sc::diag::set_last_error(e.what());
        return SC_E_INVALIDARG;
    }
}

SC_API void sc_destroy_session(sc_session* session) {
    delete checked(session);
}

SC_API sc_status sc_push_readings(sc_session* session, const sc_reading* readings, int32_t count) {
    return guarded(session, [&](sc::Session& s) {
        if (!readings || count < 0) {
            return SC_E_INVALIDARG;
        }
        s.push(readings, count);
        return SC_OK;
    });
}

SC_API sc_status sc_process_batch(sc_session* session, sc_batch_stats* out_stats) {
    return guarded(session, [&](sc::Session& s) {
        s.process_batch(out_stats);
        return SC_OK;
    });
}

SC_API sc_status sc_compress_window(sc_session* session, int32_t sensor_id, uint8_t** out_buffer, int32_t* out_length) {
    return guarded(session, [&](sc::Session& s) {
        return s.compress_window(sensor_id, out_buffer, out_length);
    });
}

SC_API void sc_free_buffer(uint8_t* buffer) {
    std::free(buffer);
}

SC_API sc_status sc_set_alert_callback(sc_session* session, sc_alert_callback callback, void* user) {
    return guarded(session, [&](sc::Session& s) {
        s.dispatcher().set_callback(callback, user);
        return SC_OK;
    });
}

SC_API sc_status sc_start_dispatcher(sc_session* session) {
    return guarded(session, [&](sc::Session& s) {
        s.dispatcher().start();
        return SC_OK;
    });
}

SC_API sc_status sc_flush_alerts(sc_session* session) {
    return guarded(session, [&](sc::Session& s) {
        s.dispatcher().flush();
        return SC_OK;
    });
}

} // extern "C"
