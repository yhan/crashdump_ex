# Learning plan: WinDbg crash dump analysis for mixed C# / C++ processes

**Goal:** given a dump of a process that runs both .NET and native C++ code, find out *what*
happened, *where*, and *why*, and know which dump to ask for when one isn't enough.

**Lab:** this repository (see [README.md](README.md)). Every exercise uses a scenario of
`Telemetry.Host.exe`. Answers are in [SOLUTIONS.md](SOLUTIONS.md). Open it only after you have
written down your own diagnosis.

**Budget:** about 8 phases × 4–6 hours. Do them in order. Each phase builds on the commands from the previous one.

---

## How to work each exercise

1. **Reproduce and capture.** Use `scripts\capture-crash.ps1 <scenario>` or `scripts\capture-hang.ps1`.
   Don't read the console output first. Treat the dump as if a customer sent it.
   Closest to production: enable WER LocalDumps once (`reg import scripts\wer-localdumps-enable.reg`, elevated),
   then run the exe directly. Dumps land in `dumps\wer\`. Use `-FirstChance` captures only to compare.
2. **Triage (5 min).** Ask: what kind of failure is it (crash, hang, leak)? Which thread? Which module?
   Managed or native frame on top?
3. **Investigate.** Work out the exact failing instruction or object. Then work backwards:
   *why* was that value bad, and who produced it?
4. **Write a 5-line report:** symptom · faulting location · root cause · evidence (commands + output) · fix.
5. **Check** SOLUTIONS.md. Then **fix the bug in the code**, rebuild, and confirm the scenario now passes.
   Revert the fix afterwards (`git stash` or `git checkout`) so you can replay the exercise.

Keep a personal `notes.md` of commands that worked. By the end it becomes your own cheat sheet.

---

## Phase 0: Setup (1–2 h)

**Do**
- Install the tools listed in the README and run `.\build.ps1`.
- Set the symbol path once, for all debuggers:
  ```powershell
  setx _NT_SYMBOL_PATH "srv*C:\symbols*https://msdl.microsoft.com/download/symbols;C:\Users\hanyi\repo\crashdump_ex\out\Release"
  ```
- Optional, for comparison later: `dotnet tool install -g dotnet-dump` and `dotnet tool install -g dotnet-sos`.
- Get to know the WinDbg UI: command window, Stack, Locals, Memory, Disassembly and Source windows, *Data Model* explorer.

**Learn**
- Symbols: public vs private PDBs, how a PDB is matched to its binary (GUID + age), symbol server, symbol cache.
- SOS: the .NET debugger extension. WinDbg loads it automatically for .NET Core dumps. Check with `.chain`.
  Help is `!sos.help` or `!soshelp`.

**Commands**
`.sympath` `.symfix` `.reload /f` `lm` `lmvm SignalCore` `!sym noisy` `.chain` `!eeversion` `.srcpath`

**Checkpoint:** in any dump of this app, `lmvm SignalCore` shows *private* symbols loaded from
`out\Release`, and `!eeversion` prints the .NET runtime version.

---

## Phase 1: Foundations on a healthy process (4–5 h)

You need to know what *normal* looks like before you can recognise abnormal.

**Do**
1. `.\out\Release\Telemetry.Host.exe ok --wait --duration 0`. Attach WinDbg (*File → Attach to process*), press Enter in the app, then break in.
2. Take a dump of the healthy process: `.\scripts\capture-hang.ps1 -Scenario ok`.
3. Open that dump and compare it with the live session.

**Learn**
- Process / thread / stack / TEB / PEB. Debugger vs. target state. Live vs. dump debugging.
- Dump flavours: minidump vs full (`.dump /ma`). Why .NET analysis needs a full dump (or `/mhi...` with the managed heap).
- First-chance vs second-chance exceptions. Unhandled-exception flow on Windows.
- x64 calling convention: RCX, RDX, R8, R9, then the stack. RAX holds the return value. Shadow space. Why `kb` "args" are unreliable on x64.
- Native frames vs JIT-compiled managed frames. Why `k` shows managed frames as `Telemetry_Host!...+0x..`
  (WinDbg resolves them through SOS) or as raw addresses (when it can't).

**Commands**
`~` `~*k` `~3s` `k` `kn` `kc` `kp` `.frame N` `dv` `dx` `r` `u` `ub` `lm` `!peb` `!teb` `.time` `.ttime`
SOS: `!threads` `!clrstack` `~*e !clrstack` `!clrstack -a` `!dumpheap -stat` `!eeheap -gc` `!threadpool`

**Exercises (answer from the dump alone)**
1. Name every thread: main, `producer-0..3`, `consumer`, `reporter`, `sc-alert-dispatcher`,
   finalizer, tiered compilation worker, and so on. Which threads are *native-only*? Which ones does the CLR know about (`!threads`)?
2. On the `sc-alert-dispatcher` thread, find the frame where native code calls into managed code. What stubs sit between them?
3. On a producer thread, find the `IL_STUB_PInvoke` frame. What is in RCX when `SignalCore!sc_push_readings` is called?
4. Use `!dumpheap -stat`. Which 5 types use the most managed memory? Find the single `TelemetryPipeline` object and `!do` it.
5. `dx -r2 @$curprocess.Threads` vs `~`: what extra information does the Data Model give you?

**Checkpoint:** you can explain each line of `!threads` output, and you can move between native and managed views of the same thread.

---

## Phase 2: Native crashes (5–6 h)

Scenarios: **`native-av`** (capture with `-FirstChance` first), **`cpp-exception`**, **`native-stackoverflow`**

**Learn**
- The exception record and the context record: `.exr -1`, `.ecxr`, `.cxr`.
- `!analyze -v`: what it is good at (bucketing, faulting IP, exception code), and when it misleads.
- Reading disassembly at the faulting IP: which register was bad? `mov rax,[rcx]` with `rcx=0` is a null
  object; reading `[rax+18h]` from a garbage `rax` means a bad vtable or a freed object.
- Using `dt` and `dx` on C++ objects with private symbols. STL containers in `dx` through NatVis.
- MSVC C++ exceptions: code `e06d7363`. `ExceptionInformation[1]` points to the thrown object and `[2]` to the `ThrowInfo`.
  Recover the exception type and its `what()` message.
- Stack overflow: `c00000fd`, guard page, `!teb` StackBase/StackLimit, and how to measure recursion depth and frame size.

**Commands**
`!analyze -v` `.exr -1` `.ecxr` `r` `u @rip` `ub @rip` `dt SignalCore!sc::ChainFilter @rcx` `dx -r2 (SignalCore!sc::ChainFilter*)@rcx`
`.exr -1` then `dps <ExceptionInformation[1]>` `da` `!teb` `k 0n50` `.kframes 0n100000` `kf` (frame sizes) `!uniqstack`

**Exercises**
- `native-av`: Which C++ object was being used? Which part of the session configuration produced it? Why did validation not catch it?
  Then capture **without** `-FirstChance` and compare the two dumps. What does the CLR's fatal-error path add to the stack?
- `cpp-exception`: What C++ exception type was thrown, and what was its message? Why did `sc_create_session` not convert it to an
  error code? How does the managed side see it? (Look for `SEHException` and the `ExceptionInformation`.)
- `native-stackoverflow`: Which function recursed, and how deep? Estimate the bytes per frame (`kf`). What input caused it? Find the
  filter-spec string in memory.

**Checkpoint:** for any native AV you can point to the bad register and explain where its value came from.

---

## Phase 3: Managed crashes with SOS (4–5 h)

Scenarios: **`managed-nre`**, **`async-void`**, **`managed-stackoverflow`**

**Learn**
- How the CLR raises managed exceptions (`e0434352`) and how a null dereference in JIT code becomes an AV and then an NRE.
- `!pe`, nested and inner exceptions, the *stack trace captured in the exception object* vs the *current stack of the thread*.
- Optimised JIT code: locals that are `<no data>`, inlined frames, `!clrstack -a` limits.
- `async void`: exceptions are rethrown on the thread pool, so the crashing thread is *not* where the bug is.
- Tiered JIT, `!ip2md`, `!u` (annotated disassembly of a managed method), `!name2ee`, `!dumpmt -md`.

**Commands**
`!threads` (the *Exception* column) `!pe` `!pe -nested` `!clrstack -a` `!clrstack -p` `!dso` (`!dumpstackobjects`) `!do` `!da`
`!dumpheap -type X` `!dumpheap -mt <MT>` `!gcroot` `!ip2md` `!u` `!name2ee Telemetry.Host!Telemetry.Host.Domain.SensorRegistry`
`!dumpasync` `!threadpool` `!sos.syncblk`

**Exercises**
- `managed-nre`: Which object was null? Which sensor id triggered it? Prove it by finding the `SensorRegistry` dictionary contents
  and the stats dictionary contents on the heap.
- `async-void`: On which thread did the process die, and on which thread was the exception *originally* thrown? Which object still
  references the closed sink, and why? (`!gcroot` on the old `AlertSink`)
- `managed-stackoverflow`: Which method recursed? Use `!clrstack -p` (or `!dso`) on a few frames to recover the `name`
  argument and find the cycle in the profile data.

**Checkpoint:** you can get from "process died" to the *source line* and the *data* that caused it in managed code.

---

## Phase 4: Mixed stacks and interop (5–6 h)

Scenarios: **`struct-mismatch`**, **`callback-gc`**, and `native-av` captured *without* `-FirstChance`

**Learn**
- P/Invoke stubs (`IL_STUB_PInvoke`), `InlinedCallFrame`, reverse P/Invoke (`IL_STUB_ReversePInvoke`, `UMEntryThunk`),
  GC transitions (preemptive vs cooperative mode).
- Blittable vs non-blittable types, struct layout, padding. Compare C and C# layouts in the debugger (`dt -v`, `?? sizeof(...)`, `!dumpvc`, `!do`).
- Delegate marshalling: a function pointer handed to native code does **not** keep the delegate alive.
- Dumps written by `createdump` have **no exception context**. You have to find the faulting thread yourself
  (`!threads`, `~*k` looking for `KiUserExceptionDispatcher` / `coreclr!...HandleFatalError`, `!analyze -v`,
  or the exception record pointer on the stack → `.cxr`).
- `!clrstack -f` / `!dumpstack`: one interleaved native + managed stack.

**Commands**
`!clrstack -f` `!dumpstack` `!threads` `~*k` `.cxr` `.exr` `dt -v SignalCore!sc_reading` `?? sizeof(SignalCore!sc_reading)`
`!dumpvc` `!da -details` `db/dd/dq` `!dumpheap -type LegacyReading` `!gcroot` `!ip2md` `!u` `!sos.bpmd` (live)
`ln <addr>` `!address <addr>`

**Exercises**
- `struct-mismatch`: The crash is in native batch processing, but the bug is elsewhere. From the bad `sc_reading` in the session's
  `scratch_` vector, work out what the bytes really were. Find the managed array they came from. Explain the mismatch with
  `sizeof` on both sides.
- `callback-gc`: What message did the runtime give, and which delegate type? Which native thread made the call, and with what
  function pointer? Why had the delegate been collected? Compare with how `AlertRouter.Attach` registers its callback.
- `native-av` (createdump dump): find the faulting thread and its exception context without `.ecxr`. Then use `!clrstack -f` to
  show one stack running from `Thread.StartCallback` through `ProcessBatch` into `ChainFilter::apply`.

**Checkpoint:** you can follow a value across the managed ↔ native boundary in both directions.

---

## Phase 5: Native memory corruption (6–8 h)

Scenarios: **`heap-corruption`**, **`use-after-free`**

**Learn**
- The NT heap: segments, the LFH, block headers, and why corruption is detected *later*, somewhere else (`c0000374`).
- `__fastfail` / `c0000409` and its subcodes. The product's own defensive check (`g_sc_fatal_message`).
- **Page heap** (`gflags`) and **Application Verifier**. They turn "crashes later somewhere else" into "crashes at the bad instruction".
  Full page heap also records allocation and free stacks.
- Freed memory patterns. Proving a pointer is stale.

**Do**
```powershell
gflags /p /enable Telemetry.Host.exe /full     # elevated; per-exe, persists until disabled
.\scripts\capture-crash.ps1 heap-corruption -FirstChance
gflags /p /disable Telemetry.Host.exe
```

**Commands**
`!heap -s` `!heap -x <addr>` `!heap -p -a <addr>` (with page heap) `!heap -i` `!address <addr>` `!analyze -v`
`da SignalCore!g_sc_fatal_message` `dt SignalCore!sc::Session <addr>` `!dumpheap -type SignalSession` `!do`

**Exercises**
- `heap-corruption` without page heap: where was the corruption *detected*? Can you tell which block overflowed its neighbour?
  Then repeat with full page heap. Where does it crash now? Compute how many bytes were written versus allocated, and why the size estimate was wrong.
- `use-after-free`: which handle was invalid? Prove it pointed to a destroyed session. Look at the magic value and use `!heap -x`.
  With page heap, get the free stack (`!heap -p -a`). Find the managed `SignalSession` objects: which one is disposed, and which thread still uses it?

**Checkpoint:** you know when to reach for page heap and how to read allocation and free stacks.

---

## Phase 6: Hangs and high CPU (5–6 h)

Scenarios: **`deadlock`**, **`high-cpu`**

**Learn**
- A hang needs *live-process* dumps. Take 2–3 a few seconds apart to separate "stuck" from "slow".
- Managed locks (`Monitor` / sync blocks, `!syncblk`) vs native locks (`CRITICAL_SECTION`: `!locks`, `!cs`; SRW locks and
  `std::mutex` keep *no owner*, so you have to infer it).
- Building a **wait chain** across the managed/native boundary: thread A holds X and waits for Y; thread B holds Y and waits for X.
- CPU analysis: `!runaway`, comparing user time across successive dumps, spin loops in disassembly.
- Separating root cause from symptoms: stalled consumers cause producers to back up and spin.
- Faulted tasks nobody observed: finding `Task` objects and their exceptions on the heap.

**Do**
```powershell
.\scripts\capture-hang.ps1 -Scenario deadlock -DelaySeconds 6
.\scripts\capture-hang.ps1 -Scenario high-cpu -DelaySeconds 6 -Count 2 -IntervalSeconds 3
```

**Commands**
`!runaway 7` `~*k` `~*e !clrstack` `!syncblk` `!locks` `!cs -l -o` `!threads` `!analyze -v -hang` `.ttime`
`!dumpheap -type System.Threading.Tasks.Task` `!do` `!pe <exception addr>` `!dumpasync` `!dumpheap -type ManualResetEventSlim`

**Exercises**
- `deadlock`: draw the wait chain (thread ids, lock objects, owners). Which design decision in `AlertDispatcher` makes this deadlock possible?
  Which managed code path completes the cycle? Why are producers burning CPU at the same time?
- `high-cpu`: which threads use the CPU, and in which instruction loop? Why does the consumer no longer drain the ring?
  Find the exception that was never observed and the event that never got set.

**Checkpoint:** you can produce a wait-chain diagram from a dump in under 15 minutes.

---

## Phase 7: Memory leaks, managed and native (5–6 h)

Scenario: **`memory-leak`** (runs until stopped)

**Learn**
- Is the growth managed or native? Compare `!address -summary` with `!eeheap -gc` and `!gcheapstat`.
- Managed: diff `!dumpheap -stat` between dumps, then `!gcroot` a sample. Static event handlers are a classic GC root.
- Native: `!heap -s`, `!heap -stat -h <heap>`, `!heap -flt s <size>`, and **UMDH** with user-mode stack traces (`gflags +ust`).
- Live monitoring with `dotnet-counters monitor -p <pid>` (already installed).

**Do**
```powershell
gflags /i Telemetry.Host.exe +ust                   # elevated; record allocation stacks
.\out\Release\Telemetry.Host.exe memory-leak        # note the PID
umdh -p:<PID> -f:dumps\umdh1.txt                    # wait ~30 s between snapshots
umdh -p:<PID> -f:dumps\umdh2.txt
umdh dumps\umdh1.txt dumps\umdh2.txt > dumps\umdh-diff.txt
.\scripts\capture-hang.ps1 -ProcessId <PID> -Count 2 -IntervalSeconds 20
gflags /i Telemetry.Host.exe -ust
```

**Commands**
`!address -summary` `!eeheap -gc` `!gcheapstat` `!dumpheap -stat` `!dumpheap -mt <MT>` `!gcroot <obj>`
`!heap -s` `!heap -stat -h <handle>` `!heap -flt s <size>` `!heap -p -a <addr>` `db <addr>`

**Exercises**
- How fast does each part (managed, native) grow per second? What type dominates the managed growth, and what root keeps it alive?
- Which native allocation size dominates? Read the start of one block (`db`) and recognise its format (hint: the compressor's header).
  Which code path allocates it, and which path forgets to free it?
- Is there a third, slower growth? Is it a leak or by design?

**Checkpoint:** given two dumps you can say "X MB/min managed via root R; Y MB/min native from call stack S".

---

## Phase 8: Advanced techniques (open-ended)

- **Time Travel Debugging (TTD).** Record `heap-corruption` and `use-after-free` (*WinDbg → File → Launch executable (advanced) → Record*).
  Then travel backwards: `g-`, `ba w8 <addr>` followed by `g-` to find the *writer*, and
  `dx @$cursession.TTD.Calls("SignalCore!sc_destroy_session")` to find the free.
- **Data Model and scripting.** For example:
  `dx @$curprocess.Threads.Where(t => t.Stack.Frames.Any(f => f.ToDisplayString().Contains("SignalCore")))`.
  Write a small JavaScript extension that prints every `sc::Session` alert queue length.
- **Debug vs Release.** Build Debug (`.\build.ps1 -Configuration Debug`). Compare stacks, inlining, locals, and the debug CRT's heap checks for `heap-corruption`.
- **dotnet-dump.** `dotnet-dump analyze <dump>` runs the same SOS commands without WinDbg. Know its limits: no native stacks.
- **Production habits.** `enable-wer-localdumps.ps1`, keeping PDBs for every shipped build (`symstore`), source indexing / SourceLink, and asking customers for the *right* dump type.

### Capstone
Run `.\scripts\mystery.ps1` five times. Diagnose each anonymous dump in ≤ 30 minutes and write the 5-line report before revealing.

---

## Cheat sheet

| Goal | Native | Managed (SOS) |
|---|---|---|
| What happened? | `!analyze -v`, `.lastevent`, `.exr -1` | `!pe`, `!threads` |
| Faulting context | `.ecxr`, `.cxr <ctx>`, `r` | `!clrstack -a` |
| All stacks | `~*k`, `!uniqstack` | `~*e !clrstack` |
| Mixed stack | `k` (with SOS loaded) | `!clrstack -f`, `!dumpstack` |
| Inspect object | `dt mod!Type addr`, `dx` | `!do`, `!da`, `!dumpvc` |
| Code at address | `u`, `ub`, `ln` | `!ip2md`, `!u` |
| Locks | `!locks`, `!cs -l` | `!syncblk` |
| CPU | `!runaway`, `.ttime` | `!threadpool` |
| Memory overview | `!address -summary`, `!heap -s` | `!eeheap -gc`, `!gcheapstat` |
| Who owns memory | `!heap -x`, `!heap -p -a` | `!gcroot` |
| Find objects | `!heap -flt s N`, `s -d` | `!dumpheap -stat / -type / -mt` |
| Symbols | `.sympath`, `.reload /f`, `lmvm`, `!sym noisy` | `!eeversion`, `.chain` |

## Resources
- Microsoft Learn: *Debugging Using WinDbg*, *Getting Started with WinDbg (User-Mode)*, *Time Travel Debugging*, *!analyze*, *GFlags & Page Heap*, *UMDH*.
- Microsoft Learn: *SOS debugging extension for .NET*, *dotnet-dump*, *Collect dumps on crash* (`DOTNET_DbgEnableMiniDump`).
- Books: *Advanced .NET Debugging* (Hewardt); *Advanced Windows Debugging* (Hewardt & Pravat); *Inside Windows Debugging* (Soulami); *Windows Internals, Part 1* (memory and threads chapters).
- *Defrag Tools* video series (Channel 9 archive / YouTube) for WinDbg walkthroughs.
