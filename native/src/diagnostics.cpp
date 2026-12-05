#include "diagnostics.h"

#include <windows.h>

#include <intrin.h>

#include <cstdio>
#include <string>

// Globals with C linkage so they are easy to find in a dump:
//     da signalcore!g_sc_fatal_message
extern "C" {
char g_sc_fatal_message[256] = {};
extern const char g_sc_build_info[] = "SignalCore 1.4.2 (" __DATE__ " " __TIME__ ")";
}

namespace sc::diag {

namespace {
thread_local std::string t_last_error;
}

void fatal(const char* what, const void* object) {
    _snprintf_s(g_sc_fatal_message, sizeof(g_sc_fatal_message), _TRUNCATE,
                "SignalCore fatal: %s (object=%p)\n", what, object);
    OutputDebugStringA(g_sc_fatal_message);
    std::fputs(g_sc_fatal_message, stderr);
    std::fflush(stderr);
    __fastfail(FAST_FAIL_INVALID_ARG);
}

void set_last_error(const char* message) {
    t_last_error = message ? message : "";
}

const char* last_error() {
    return t_last_error.c_str();
}

} // namespace sc::diag
