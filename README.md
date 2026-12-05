# crashdump_ex: a mixed C# / C++ crash dump lab

A small but realistic **telemetry processing service** for practising WinDbg crash dump analysis
on a process that runs both managed (.NET 10) and native (C++) code.

* **Telemetry.Host** (C#): sensor simulators, a processing pipeline, an alert router, an uploader and a reporter.
* **SignalCore.dll** (C++20): a ring buffer, a filter-spec parser, digital filters, a compressor and an alert
  dispatcher thread that calls back into C#.

The two halves talk through P/Invoke (managed → native) **and** reverse P/Invoke callbacks
(native thread → managed), so you get the mixed stacks that make real-world dumps tricky.

The product code contains several realistic bugs. Each **scenario** is just a configuration
(a profile, a runtime event, an option) that exposes one of them. The bugs are not labelled
in the code. Finding them is the exercise.

➡ **Start with [LEARNING_PLAN.md](LEARNING_PLAN.md).** Answers are in [SOLUTIONS.md](SOLUTIONS.md) (spoilers).

## Prerequisites

| Tool | Notes |
|---|---|
| Visual Studio 2022 with *Desktop development with C++* | MSVC v143 |
| CMake ≥ 3.20 | VS's bundled cmake, CLion's, or one on `PATH` (`build.ps1` searches all three) |
| .NET SDK 10 | `dotnet --list-sdks` |
| WinDbg | `winget install Microsoft.WinDbg` |
| Debugging Tools for Windows | `cdb.exe`, `gflags.exe`, `umdh.exe` (Windows SDK installer → *Debugging Tools*) |

## Build

```powershell
.\build.ps1                      # Release: optimised + full PDBs (what the exercises assume)
.\build.ps1 -Configuration Debug # for comparison later in the plan
```

Everything lands in `out\Release\`: `Telemetry.Host.exe/.dll/.pdb` and `SignalCore.dll/.pdb`.

## Run

```powershell
.\out\Release\Telemetry.Host.exe --list            # list the scenarios
.\out\Release\Telemetry.Host.exe ok                # healthy 8-second run
.\out\Release\Telemetry.Host.exe ok --wait         # pause so you can attach WinDbg first
.\out\Release\Telemetry.Host.exe ok --duration 0   # run until Ctrl+C
```

| Scenario | Kind | What the operator did |
|---|---|---|
| `ok` | baseline | nothing; a healthy run |
| `native-av` | crash | switched to a filter chain from the field team |
| `cpp-exception` | crash | picked a profile with a very aggressive smoothing constant |
| `native-stackoverflow` | crash | loaded a generated filter cascade |
| `managed-nre` | crash | hot-plugged 4 sensors before provisioning their metadata |
| `managed-stackoverflow` | crash | edited two profiles |
| `async-void` | crash | rotated the alert sink at runtime |
| `callback-gc` | crash / interop | enabled a v1 alert plugin while a memory-hungry component runs |
| `struct-mismatch` | crash / interop | imported backlog data from old gateways |
| `heap-corruption` | crash / memory | added vibration sensors (wide-band signal) |
| `use-after-free` | crash / memory | hot-swapped the processing profile |
| `deadlock` | hang | turned on consistent snapshots with a fast report interval |
| `high-cpu` | hang / CPU | scheduled alert-history maintenance |
| `memory-leak` | leak | enabled batch tracing and tightened the upload size limit |

## Capturing dumps

```powershell
.\scripts\capture-crash.ps1 native-av                 # run under cdb + createdump, dump on crash
.\scripts\capture-crash.ps1 native-av -FirstChance    # dump at the first-chance AV instead
.\scripts\capture-hang.ps1 -Scenario deadlock         # start, wait, dump a live process
.\scripts\capture-hang.ps1 -Scenario memory-leak -Count 3 -IntervalSeconds 20
.\scripts\capture-hang.ps1 -ProcessId 1234            # dump any running process
.\scripts\mystery.ps1                                 # capture-crash.ps1 on a random scenario, renamed to mystery-<n>.dmp
```

Dumps go to `dumps\` (git-ignored). Full dumps are 70–100 MB each, so clean up from time to time.

### Production-style collection (recommended): WER LocalDumps
In production you can't attach a debugger, so you only get the dump written at crash time.
Windows Error Reporting does this with no tooling on the machine:

```powershell
reg import scripts\wer-localdumps-enable.reg     # elevated, once (or .\scripts\enable-wer-localdumps.ps1)
.\out\Release\Telemetry.Host.exe native-av       # run normally; the dump appears in dumps\wer\
reg import scripts\wer-localdumps-disable.reg    # elevated, to turn it off
```

WER catches native crashes, `__fastfail` and heap corruption. It also catches the CLR's own fatal errors
(tested with `native-av`), as long as **no debugger is attached**.

> Why does `capture-crash.ps1` use **two** collectors? Under an attached native debugger, the CLR's
> fatal-error path (native AV under a P/Invoke, callback on a collected delegate, ...) terminates the
> process without the debugger seeing a crash event. The runtime's `createdump`
> (`DOTNET_DbgEnableMiniDump=1`, also usable in production) covers that case, and cdb covers
> `__fastfail`, heap corruption and stack overflows. Without a debugger, WER sees all of these.

## Layout

```
native/                      SignalCore.dll (C++)
  include/signalcore.h         the C ABI shared with C#
  src/api.cpp                  exported functions, exception → status translation
  src/session.*                per-session state: filters, windows, ring buffer, dispatcher
  src/filters.*                filters + recursive-descent filter-spec parser
  src/compressor.*             delta/varint/RLE window compression
  src/alert_dispatcher.*       background thread delivering alerts to C#
  src/ring_buffer.h            bounded MPSC queue
  src/diagnostics.*            fatal error / last error helpers (g_sc_fatal_message)
managed/Telemetry.Host/      Telemetry.Host.exe (C#)
  Program.cs, Scenarios.cs     CLI + scenario catalogue
  Interop/                     P/Invoke declarations and the SignalSession wrapper
  Domain/                      sensors, signal generators, profile inheritance
  Pipeline/                    producers/consumer/reporter, alerts, uploads, diagnostics, legacy import
scripts/                     dump capture helpers
```
