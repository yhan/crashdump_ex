cmake_minimum_required(VERSION 3.20)
project(SignalCore LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# Native and managed binaries land side by side in <repo>/out/<Config>.
set(SC_OUT_DIR ${CMAKE_CURRENT_SOURCE_DIR}/../out/$<CONFIG>)

add_library(SignalCore SHARED
    include/signalcore.h
    src/alert_dispatcher.cpp
    src/alert_dispatcher.h
    src/api.cpp
    src/compressor.cpp
    src/compressor.h
    src/diagnostics.cpp
    src/diagnostics.h
    src/filters.cpp
    src/filters.h
    src/ring_buffer.h
    src/session.cpp
    src/session.h
    src/stats.h
)

target_include_directories(SignalCore PUBLIC include)
target_compile_definitions(SignalCore PRIVATE SIGNALCORE_EXPORTS UNICODE _UNICODE NOMINMAX WIN32_LEAN_AND_MEAN)

# Optimised code *with* full PDBs - the realistic production setup you will
# meet in real crash dumps.
target_compile_options(SignalCore PRIVATE /W4 /EHsc /Zi /permissive- /utf-8)
target_link_options(SignalCore PRIVATE /DEBUG:FULL $<$<CONFIG:Release>:/OPT:REF /OPT:ICF>)

set_target_properties(SignalCore PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY ${SC_OUT_DIR}
    PDB_OUTPUT_DIRECTORY     ${SC_OUT_DIR}
    ARCHIVE_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/lib/$<CONFIG>
    MSVC_RUNTIME_LIBRARY     "MultiThreaded$<$<CONFIG:Debug>:Debug>DLL"
)
