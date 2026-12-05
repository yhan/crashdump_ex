#pragma once

namespace sc::diag {

// Records the message in g_sc_fatal_message (inspectable in a dump), writes it
// to the debugger / stderr and terminates the process with __fastfail.
[[noreturn]] void fatal(const char* what, const void* object);

void set_last_error(const char* message);
const char* last_error();

} // namespace sc::diag
