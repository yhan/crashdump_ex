# Solutions (spoilers)

Only read a section after you have written your own diagnosis. For each scenario: **symptom → root cause → evidence path → fix**.

---

## native-av
- **Symptom:** AV in `SignalCore!sc::ChainFilter::apply`. `mov rax,[rcx]` with `rcx = 0`, a null vtable read on the consumer thread.
- **Root cause:** `make_filter` returns `nullptr` for unknown names (`notch`) (`native/src/filters.cpp:90`). The session
  validates only the *top-level* filter (`session.cpp`, `if (!f)`), so a null *stage* inside `chain(...)` gets stored.
  `ChainFilter::apply` then calls through it (`filters.cpp:53`).
- **Evidence:** `.ecxr` → `dx -r2 (SignalCore!sc::ChainFilter*)<this>` shows `stages_` with one empty `unique_ptr`. The
  filter spec is in `Session::filter_spec_`.
- **Default capture vs `-FirstChance`:** in the default capture the CLR sees a native AV under a P/Invoke, prints `Fatal error. 0xC0000005`
  and the managed stack, and terminates the process itself, so only createdump writes a dump.
- **Fix:** throw `std::invalid_argument` for unknown names (or validate every child in `chain`).

## cpp-exception
- **Symptom:** second-chance `e06d7363` with `coreclr!PropagateForeignExceptionThroughNativeFrames` on the stack, and
  `System.Runtime.InteropServices.SEHException` on the managed side. Happens on the main thread during `SignalSession.Create`.
- **Root cause:** `"lowpass(1e-400)"` makes `std::stod` throw `std::out_of_range` (underflow) (`filters.cpp:148`).
  `sc_create_session` catches only `std::invalid_argument` (`api.cpp:70`), so a C++ exception crosses the C ABI into managed frames.
- **Evidence:** `.exr -1` → parameter 1 = exception object. Parameter 2 = `ThrowInfo`, which leads to the type name
  `class std::out_of_range`. `da` on the object's message gives `"stod argument out of range"`.
- **Fix:** `catch (const std::exception&)` (plus `catch (...)`) in *every* exported function. Never let exceptions cross `extern "C"`.

## native-stackoverflow
- **Symptom:** first-chance `c00000fd`. Thousands of `FilterSpecParser::parse_filter` frames.
- **Root cause:** the recursive-descent parser has no depth limit (`filters.cpp:121`). The generated spec nests `chain(` 100,000 times.
- **Evidence:** `kf` shows the frame size (~0x140 bytes per `parse_filter` level in the Release build). `!teb` StackBase and
  `DeallocationStack` give the reserved stack size. Divide it by the frame size to get the depth at which the stack runs out (thousands).
  `dx` on the parser's `src_` shows the string length.
- **Fix:** add a maximum nesting depth (e.g. 32) and throw `invalid_argument` beyond it. Also validate the input size on the managed side.

## managed-nre
- **Symptom:** `NullReferenceException` on thread `reporter`, in the lambda inside `ReporterLoop` (`TelemetryPipeline.cs:238`).
- **Root cause:** `SensorRegistry.Get` returns `null` for unknown ids and hides it with `!` (`Sensors.cs:19`).
  Sensors 8–11 are producing data but are not registered, and the highest ids alert most, so they show up in the "top" list.
- **Evidence:** `!pe` / `!clrstack -a`. `!dumpheap -type SensorRegistry` → `!do` → `_byId` has 8 entries.
  `StatsAggregator._alertsBySensor` contains keys 8–11.
- **Fix:** make the lookup return `SensorInfo?` with a fallback name. Treat unprovisioned sensors as a first-class state.

## managed-stackoverflow
- **Symptom:** `c00000fd` in managed code. Thousands of `ProfileResolver.Resolve(String)` frames.
- **Root cause:** profile inheritance has no cycle detection (`Profiles.cs:43`). `site-a → site-b → site-a`.
- **Evidence:** `!clrstack -p` (or `!dso`) on a few frames: the `name` argument alternates between `site-a` and `site-b`.
- **Fix:** track visited names (a `HashSet<string>`) and throw a configuration error on a cycle.

## async-void
- **Symptom:** unhandled `ChannelClosedException` on a **thread-pool** thread. The current stack shows only
  `ExceptionDispatchInfo.Throw` / `AsyncMethodBuilderCore.ThrowAsync`. The original stack is inside the exception object (`!pe`).
- **Root cause:** `RotateSink` replaces `_sink`, but `AlertRouter` captured the *old* sink in its primary constructor (`Alerts.cs:64`).
  `AlertSink.Publish` is `async void` (`Alerts.cs:27`), so the write to the closed channel crashes the process instead of surfacing to a caller.
- **Evidence:** `!dumpheap -type AlertSink` shows 2 instances. `!gcroot` on generation #1 shows it is held by `AlertRouter`.
  Its channel writer is completed.
- **Fix:** route through a sink provider (or update the router on rotation). Never use `async void` except for event handlers.
  Use `TryWrite`, or return a `Task`/`ValueTask`.

## callback-gc
- **Symptom:** `Process terminated. A callback was made on a garbage collected delegate of type ...AlertCallback::Invoke`,
  exit code `0x80131623`. The stack is the `sc-alert-dispatcher` native thread calling `callback_` (`alert_dispatcher.cpp:74`).
- **Root cause:** `LegacyAlertHook.Install` passes a lambda delegate straight to native code (`Alerts.cs:73`). Nothing managed keeps
  it alive, and the GC-pressure thread collects it quickly. CoreCLR poisons the freed thunk, which is why you get a clear message instead of a random AV.
- **Evidence:** in the dispatcher frame, `dx this->callback_` gives the thunk address. Compare with `AlertRouter._callback`
  (the correct pattern: kept in a field).
- **Fix:** keep the delegate in a long-lived field (or `GCHandle.Alloc`). Better: `[UnmanagedCallersOnly]` with a static function pointer.

## struct-mismatch
- **Symptom:** native AV in `sc::Session::process_batch` (`session.cpp:60`) on the consumer thread. `r.sensor_id` is a huge or negative number.
- **Root cause:** `LegacyBacklogImporter.Import` reinterprets `LegacyReading*` (16 bytes: `int, float, long`) as `ScReading*`
  (24 bytes: `int, int, long, double`) (`LegacyImport.cs:45`). Native code reads 24-byte records over 16-byte rows.
  Ids come from timestamp bits, and values come from neighbouring rows. The `Count` passed is in *rows*, so native code also reads past the array.
- **Evidence:** `?? sizeof(SignalCore!sc_reading)` = 24 vs `!dumpvc`/`!dumpmt` on `LegacyReading` = 16.
  `dx` on `scratch_` shows garbage. `!dumpheap -type LegacyReading[]` finds the source array. Its bytes line up with the garbage.
- **Fix:** convert row by row into `ScReading`. Add a `static_assert`/size check on both sides, or pass a struct-size field in the ABI.
  Native code should validate `sensor_id < sensor_count`.

## heap-corruption
- **Symptom:** `Critical error detected c0000374` in `RtlFreeHeap` / `RtlpCoalesceFreeBlocks`, usually from `sc_free_buffer`
  or some unrelated allocation. The corruption is detected *after* it happened.
- **Root cause:** `compress::max_encoded_size` assumes ≤ 4 bytes per sample (`compressor.h:14`). Wide-band noise
  gives 5-byte varints + 1 run byte = 6 bytes per sample, so `encode` writes ~50 % past the `malloc` block (`session.cpp:95`).
- **Evidence:** with full page heap, the AV lands exactly in `put_varint`/`encode`. `!heap -p -a <addr>` shows the allocation
  stack from `compress_window` and a user size of `16 + 4n`.
- **Fix:** worst case is `16 + n * (10 + 1)` bytes (max varint + run byte). Or encode into a growable buffer and check bounds.

## use-after-free
- **Symptom:** `SignalCore fatal: invalid or destroyed session handle`, `__fastfail` subcode 5 (`FAST_FAIL_INVALID_ARG`)
  in `checked()` from `sc_process_batch`, on the consumer thread right after the `reconfigure` event.
- **Root cause:** `ConsumerLoop` copies `_session` into a local *once*, before the loop (`TelemetryPipeline.cs:187`).
  `Reconfigure` disposes the old session (`TelemetryPipeline.cs:128`). `SignalSession` has no disposed check, and its handle is a raw `IntPtr`, not a `SafeHandle`.
- **Evidence:** `da SignalCore!g_sc_fatal_message` gives the object address. `dt SignalCore!sc::Session <addr>` shows the magic is
  `0xDEADC0DE` or garbage. `!heap -x <addr>` shows the block is free. `!dumpheap -type SignalSession` finds 2 objects; the one with
  `_disposed = true` has the same handle value.
- **Fix:** read `_session` on every iteration. Use `SafeHandle` (ref-counted across P/Invoke calls) and throw `ObjectDisposedException`.
  Hand over sessions with a lock or ref-count instead of disposing while others may hold the session.

## deadlock
- **Wait chain:** `sc-alert-dispatcher` holds `AlertDispatcher::cs_` (`!locks`) and waits for the `StatsAggregator._gate`
  monitor inside `RecordAlert`. `reporter` holds `_gate` (`!syncblk`) and waits for `cs_` inside `sc_flush_alerts`
  (`TelemetryPipeline.cs:228`). The consumer also blocks on `cs_` (in `enqueue`), so the ring fills and **producers spin**
  (high CPU is a *symptom* here).
- **Root cause:** `AlertDispatcher::deliver_locked` invokes a foreign callback **while holding its lock**. The "consistent snapshot"
  mode then calls into native code while holding a managed lock that the callback also needs (lock-order inversion across the boundary).
- **Fix:** move alerts to a local list under the lock and invoke callbacks after `LeaveCriticalSection`. Never call into native code while holding `_gate`.

## high-cpu
- **Symptom:** 4 producer threads at 100 % in `RingBuffer::push_all` (`_mm_pause` loop, `ring_buffer.h:30`). Batch count frozen.
  The consumer waits in `ManualResetEventSlim.Wait` (`TelemetryPipeline.cs:192`).
- **Root cause:** the maintenance task throws `InvalidOperationException: Collection was modified` in `AlertHistory.Compact`
  (removing inside `foreach`, `Alerts.cs:106`). `_maintenanceGate.Set()` is never reached, the faulted task is never observed,
  and the native ring buffer busy-waits with no back-off or timeout.
- **Evidence:** `!runaway` points at the producers. `!dumpheap -type Task` / `!dumpasync` finds the faulted task. `!pe` on its exception.
  `!do` on the gate shows it is not set.
- **Fix:** `RemoveAll` and `try/finally { gate.Set(); }`. In native code, wait on a condition variable with a timeout and return `SC_E_FULL`.

## memory-leak
- **Managed (~1 MB/s):** every batch creates a `BatchTrace` with a 32 KB `double[]` that subscribes to the **static**
  `DiagnosticsHub.Flushing` event (`Diagnostics.cs:26`) and never unsubscribes. `!gcroot` on a trace leads to the static
  event's delegate invocation list.
- **Native (~0.25 MB/s):** compressed buffers larger than `MaxUploadBytes` are skipped with `continue` **before** the
  `try/finally` that frees them (`Uploads.cs:28`). `!heap -stat` shows a dominant size around `16 + 4·2048` bytes. `db` on a block starts
  with `53 43 5A 31` (`"SCZ1"`). UMDH points at `sc::Session::compress_window`.
- **Slow growth that is not the main bug:** `AlertHistory` keeps every alert (`history=` in the report). It grows without a bound, but slowly.
- **Fix:** unsubscribe (or use weak events / don't subscribe per batch). Free the buffer on every path (put the size check inside `try`).
