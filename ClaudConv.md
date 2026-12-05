# Conversation log: WinDbg crash dump lab

The full text of each question and each answer, as given in the conversation.
Only the commands and tool output Claude ran between answers are left out.

---

## 1. Learning plan and lab project

**Q:** I want to learn using windbg to analyse crashdump on a mixing of c# managed and cpp unmanaged code produced program. Make a plan of learning in a md. And setup a medium complex project as the code base of the program

**A:**

I've written the learning plan in `LEARNING_PLAN.md` and set up the project in `crashdump_ex`. Everything builds without warnings, and I ran all 14 scenarios: each one crashes, hangs or leaks the way it's meant to.

### The project
It's a small sensor-telemetry service in two halves:
- **`Telemetry.Host.exe`** (C#, .NET 10): simulated sensors, a processing pipeline (producer, consumer and reporter threads), alert routing, uploads, and profiles that can inherit from each other.
- **`SignalCore.dll`** (C++20): a ring buffer, a parser for filter descriptions, the filters themselves, a compressor, and a background thread that sends alerts back into C#.

C# calls into C++, and the C++ thread also calls back into C#, so you get the mixed stacks that make real dumps hard. The C++ is built optimized with full symbol files, like a real production build.

The code has 13 realistic bugs, and none of them is marked in the code. Each **scenario** is just a configuration that triggers one of them:
- **Native crashes:** null pointer (`native-av`), C++ exception crossing into C# (`cpp-exception`), stack overflow (`native-stackoverflow`)
- **Managed crashes:** `managed-nre`, `managed-stackoverflow` (circular profile inheritance), `async-void`
- **C#/C++ boundary bugs:** `callback-gc` (C++ calls a delegate the garbage collector already freed), `struct-mismatch` (the two sides disagree on a struct's layout)
- **Memory corruption:** `heap-corruption`, `use-after-free`
- **Hangs and leaks:** a deadlock between a C# lock and a C++ lock (`deadlock`), a busy-wait at 100% CPU (`high-cpu`), and a memory leak with both a C# and a C++ part (`memory-leak`)

### The learning plan
There are 8 phases of about 4–6 hours each:
0. Setup and symbols
1. What a healthy process looks like
2. Native crashes
3. Managed crashes with SOS
4. Mixed stacks and the C#/C++ boundary
5. Memory corruption, using page heap
6. Hangs and high CPU
7. Leaks, using UMDH
8. Advanced: Time Travel Debugging, scripting, Debug vs Release builds

Each phase lists what to learn, the commands, exercises you answer from the dump alone, and a checkpoint. It ends with a capstone (`scripts\mystery.ps1` crashes a random scenario and hands you an unnamed dump) and a cheat sheet. The answers, with file and line references, are in `SOLUTIONS.md`.

### Something I found while testing
When the .NET runtime itself decides a crash is fatal (`native-av`, `struct-mismatch`, `callback-gc`), it kills the process with exit code `0x80131623`, and an attached debugger never gets a crash event. So `scripts\capture-crash.ps1` runs two dump collectors at once:
- **cdb**, for crashes the runtime doesn't handle: fast-fail, heap corruption and stack overflow.
- **.NET's own `createdump`**, for crashes the runtime handles itself.

Dumps from `createdump` have no exception context, so `.ecxr` doesn't work on them. Phase 4 uses that as an exercise in finding the crashing thread yourself.

### Getting started
```powershell
git init; git add .; git commit -m "Lab baseline"   # the plan has you fix bugs and then revert them
.\build.ps1
.\out\Release\Telemetry.Host.exe --list
```
Then start at Phase 0 in `LEARNING_PLAN.md`. Its `setx _NT_SYMBOL_PATH` line already points at this repo's `out\Release` folder.

Each full dump is 70–100 MB and goes into `dumps\`, which is git-ignored. Phases 5 and 7 use `gflags`, which needs an admin prompt.

---

## 2. Continuing in Rider

**Q:** i want to continue this conversation in rider, how to do

**A:**

You can pick this conversation up from Rider's built-in terminal, because Claude Code saves sessions per project folder.

### 1. Install the Claude Code plugin (optional but recommended)
1. In Rider, go to **Settings → Plugins → Marketplace**.
2. Search for **"Claude Code"**, install it, and restart Rider.

The plugin shows Claude's edits as diffs in Rider's diff viewer and shares your current file and selection with Claude.

### 2. Open the project
Use **File → Open** and pick `C:\Users\hanyi\repo\crashdump_ex`. Rider will find `Telemetry.Host.csproj`. For the C++ side, open `native\` as a separate project or as a folder.

### 3. Resume the conversation in Rider's terminal
Open the terminal (**Alt+F12**). It starts in the project folder. Then run one of these:

```powershell
claude --continue      # resumes the most recent conversation in this folder (this one)
# or
claude --resume        # shows a list of past conversations to pick from
```

If you installed the plugin and Claude doesn't connect to Rider on its own, type `/ide` inside Claude and choose Rider.

### Notes
- **Close this session first**, so two sessions aren't editing the same conversation at once.
- **Both sessions must run on the same machine and Windows user.** Conversations are stored locally under `C:\Users\hanyi\.claude\projects\`, filed by folder path. Start `claude` from `C:\Users\hanyi\repo\crashdump_ex` exactly, or `--continue` won't find this conversation.
- **Rider's own debugger works on this project too.** You can debug C# and C++ together (Run configuration → enable *native debugging*), which is handy alongside WinDbg in Phase 1. But for the dump exercises in the plan, use WinDbg.

---

## 3. How the managed code references the native DLL

**Q:** how the managed code refrences the non managed dll

**A:**

The C# project has **no build-time reference** to the C++ DLL: no project reference, no `.lib`, no NuGet package. The only link is a **name string**, looked up at runtime through **P/Invoke**. It works in four layers.

### 1. The C++ side exports plain C functions
`native/include/signalcore.h`:
```cpp
#define SC_API __declspec(dllexport)        // line 10: put the function in the DLL's export table
extern "C" {                                // no C++ name mangling
SC_API sc_status sc_push_readings(sc_session*, const sc_reading*, int32_t);   // line 61
}
```
- **`extern "C"`** keeps the exported symbol named exactly `sc_push_readings`, not a mangled name like `?sc_push_readings@@YA...`.
- **`__declspec(dllexport)`** puts the function in the DLL's export table, which is the table `GetProcAddress` searches.

You can see the export table with `dumpbin /exports out\Release\SignalCore.dll`.

### 2. The C# side declares matching signatures
`managed/Telemetry.Host/Interop/NativeMethods.cs`:
```csharp
private const string Lib = "SignalCore";                                   // line 45: just a name
[DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
public static extern ScStatus sc_push_readings(IntPtr session, ScReading* readings, int count);  // line 63
```
- **`extern` with no body:** the method's code is found at runtime.
- **`"SignalCore"`:** the runtime adds `.dll` itself.
- **`ExactSpelling = true`:** look up exactly this name, with no `A`/`W` suffix probing.
- **Types must match the C layout by hand.** `IntPtr` stands in for `sc_session*`. `ScReading` is a `[StructLayout(Sequential)]` copy of `sc_reading`. Nothing checks that the two sides agree, which is exactly the bug in the `struct-mismatch` scenario.

`SignalSession.cs` wraps these raw calls in a friendlier class (for example `SignalSession.cs:54`).

### 3. Both binaries end up in the same folder
- `Telemetry.Host.csproj:18`: `<OutDir>…\out\$(Configuration)\</OutDir>`
- `native/CMakeLists.txt:36`: `RUNTIME_OUTPUT_DIRECTORY ${SC_OUT_DIR}`, which is the same `out\Release`

So `SignalCore.dll` sits next to `Telemetry.Host.dll`, the first place the runtime searches.

### 4. What happens at runtime (lazily, on the first call)
1. The **first** call to any `sc_*` method (here `sc_version()` in `TelemetryPipeline.Run`) triggers resolution.
2. The runtime searches for `SignalCore.dll`: the app folder first, then the standard Windows DLL search path. It then calls `LoadLibrary`.
3. It calls `GetProcAddress(hModule, "sc_push_readings")`.
4. It JIT-generates a **marshalling stub**, `IL_STUB_PInvoke`. The stub converts the arguments (`out` → pointer, `in` struct → pointer), switches the thread to preemptive GC mode, and calls the native function.
5. Later calls reuse the resolved address and the stub.

If the DLL or the function is missing, you get `DllNotFoundException` or `EntryPointNotFoundException`, and only at that first call, not at startup.

### The callback direction (C++ → C#)
`AlertCallback` is a delegate type marked `[UnmanagedFunctionPointer]`. When C# passes one to `sc_set_alert_callback`, the runtime creates a small native **thunk** (`UMEntryThunk`) plus an `IL_STUB_ReversePInvoke` stub. The C++ side stores the thunk's address as an ordinary function pointer. The thunk lives only as long as the delegate, which is why the `callback-gc` scenario crashes.

### Watching it happen in WinDbg
```
sxe ld:SignalCore      $$ break when SignalCore.dll loads
g
k                      $$ the stack shows the CLR's NDirect / LoadLibrary path, triggered from the first sc_* call
lm m SignalCore
x SignalCore!sc_*      $$ the exported functions
```
On any producer thread, `!clrstack -f` shows the chain `ProducerLoop → SignalSession.Push → IL_STUB_PInvoke → SignalCore!sc_push_readings`. That's Phase 1, exercise 3 of the plan.

---

## 4. How is "SignalCore" found?

**Q:**
```
    private const string Lib = "SignalCore"; how managed compiler find the unmanged dll
```

**A:**

It doesn't. **The C# compiler never looks for `SignalCore.dll`.** The build would succeed even if the DLL didn't exist. Finding the DLL happens entirely at **runtime**, done by the CLR on the first call.

### Compile time: the string goes into metadata
For a `[DllImport]` method, `csc` writes two entries into `Telemetry.Host.dll`'s metadata:
- a **ModuleRef** row containing the text `"SignalCore"`
- an **ImplMap** row saying "method `sc_push_readings` is implemented in ModuleRef `SignalCore`, entry point `sc_push_readings`, cdecl"

In a decompiler such as ILSpy or Rider's IL viewer, the method looks like this:
```
.method public static pinvokeimpl("SignalCore" cdecl) valuetype ScStatus sc_push_readings(...) cil managed preservesig
```
The method has no body and no path, only the name. That's also why the compiler can't check your signature against the C header.

### Runtime: how the CLR resolves `"SignalCore"`
The first call to any `sc_*` method starts the search. .NET (Core) tries these steps in order and stops at the first success:

1. **`NativeLibrary.SetDllImportResolver(assembly, callback)`**, if your code registered one. Your code decides and returns a handle.
2. **`AssemblyLoadContext.LoadUnmanagedDll`**, if the assembly was loaded into a custom load context (plugin scenarios).
3. **Default probing**:
   - Name variations on Windows: `SignalCore` has no extension, so it tries **`SignalCore.dll`** first, then `SignalCore`.
   - Directories, in order:
     1. the **native search directories** the host passes in, which include the **app folder** and any `runtimes/<rid>/native` folders listed in `Telemetry.Host.deps.json`
     2. the folder containing the calling assembly
     3. the normal Windows `LoadLibraryEx` search (System32, `PATH`, and so on), controlled by `[DefaultDllImportSearchPaths]`
4. The **`AssemblyLoadContext.ResolvingUnmanagedDll`** event, as a last chance.
5. If nothing worked: **`DllNotFoundException`**, which lists every path it tried.

In this project, step 3 succeeds immediately, because `build.ps1` puts `SignalCore.dll` in `out\Release\`, next to `Telemetry.Host.dll`. If you rename the DLL, the app still starts and runs until the first `sc_*` call, then throws `DllNotFoundException`.

Once the DLL is loaded, the CLR calls `GetProcAddress(handle, "sc_push_readings")`. That's why the C++ side needs `extern "C"` plus `dllexport`.

### Controlling it yourself (optional)
If the DLL lived somewhere else, for example `native\bin\`, you could hook step 1:
```csharp
NativeLibrary.SetDllImportResolver(typeof(NativeMethods).Assembly, (name, asm, searchPath) =>
    name == "SignalCore"
        ? NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "native", "bin", "SignalCore.dll"))
        : IntPtr.Zero);   // IntPtr.Zero = "not mine, fall back to default probing"
```
The other common options are copying the DLL to the output folder from the `.csproj` (`<None Include="..." CopyToOutputDirectory="PreserveNewest" />`), or shipping it inside a NuGet package under `runtimes/win-x64/native/`.

### Seeing it in WinDbg
```
sxe ld:SignalCore
g
k        $$ shows coreclr!NDirect... / NativeLibrary... → KERNELBASE!LoadLibraryExW, i.e. the probing above
lmvm SignalCore   $$ "Image path" shows which file was actually picked
```
Checking `Image path` is worth remembering for real dumps. When the wrong version of a native DLL gets loaded, this is where you see which file it was.

---

## 5. Where are dumps written? Is a registry setting needed?

**Q:** where the crashdump will be produced ? do i need to setup crashdump in regedit ?

**A:**

**No, you don't need to touch the registry.** The lab scripts write dumps without any system setup.

### Where the dumps go
Everything lands in **`C:\Users\hanyi\repo\crashdump_ex\dumps\`**. The scripts create the folder if it's missing.

| How you capture | File name | Setup needed |
|---|---|---|
| `.\scripts\capture-crash.ps1 native-av` | `dumps\native-av-<timestamp>.dmp` (written by cdb) **or** `dumps\native-av-<timestamp>-createdump.dmp` (written by .NET) | none |
| `.\scripts\capture-hang.ps1 -Scenario deadlock` | `dumps\deadlock-hang1-<timestamp>.dmp` | none |
| `.\scripts\mystery.ps1` | `dumps\mystery-<n>.dmp` | none |
| `.\scripts\enable-wer-localdumps.ps1` (optional) | `dumps\wer\Telemetry.Host.exe.<pid>.dmp` | **writes the registry, needs Admin** |

The scripts don't need the registry because:
- **cdb** launches the app as a debugger and writes the dump itself with `.dump /ma`.
- **createdump** is enabled through environment variables that the script sets only for that one run: `DOTNET_DbgEnableMiniDump=1`, `DOTNET_DbgMiniDumpType=4` and `DOTNET_DbgMiniDumpName=<path>`.

### When the registry *does* matter
If you run `Telemetry.Host.exe` directly and it crashes, **no full dump is written** by default. You only get the console error, and Windows Error Reporting may keep a small report under `C:\ProgramData\Microsoft\Windows\WER\`, which isn't useful for this work.

To get dumps automatically for crashes outside the scripts, which is how production machines are set up, run this once from an **Administrator** PowerShell:
```powershell
.\scripts\enable-wer-localdumps.ps1            # creates HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\Telemetry.Host.exe
.\scripts\enable-wer-localdumps.ps1 -Disable   # removes it again
```
It sets `DumpFolder = <repo>\dumps\wer`, `DumpType = 2` (full) and `DumpCount = 20`. It's worth doing once in Phase 8 ("production habits"). Until then the scripts cover everything.

One limitation: WER LocalDumps sees crashes that go through Windows' normal crash path, such as fail-fast, heap corruption and unhandled exceptions. It doesn't see the case where the .NET runtime ends the process itself (`native-av`, `callback-gc`, `struct-mismatch`). For those you need the `DOTNET_DbgEnableMiniDump` variables, which is why `capture-crash.ps1` uses both.

> *Correction added later (see section 14):* the limitation above is wrong. It only applies when a debugger is attached. Without a debugger, WER also writes a dump for `native-av`; you confirmed this.

### Other ways to get a dump without setup
- **Task Manager** → right-click the process → *Create memory dump file*. It writes to `%LOCALAPPDATA%\Temp\Telemetry.Host.DMP` and works well for hangs.
- **WinDbg** attached to the process: `.dump /ma C:\path\x.dmp`.
- **`dotnet-dump collect -p <pid>`** (`dotnet tool install -g dotnet-dump`) writes to the current folder.

Full dumps are 70–100 MB each, so clear out `dumps\` from time to time.

---

## 6. What capture-crash.ps1 does

**Q:** so the capture... ps script launch the program with scenario and creat dump if the program crashes?

**A:**

Yes. `capture-crash.ps1` starts the program with the scenario you name, and writes a dump only if the program crashes. If the run ends normally (after about 8 seconds), no dump is written and the script prints "Process exited without a crash".

### What `capture-crash.ps1 native-av` does, step by step
1. **Sets three environment variables** for this run only, so the .NET runtime writes a dump if the runtime itself ends the process:
   `DOTNET_DbgEnableMiniDump=1`, `DOTNET_DbgMiniDumpType=4` (full), `DOTNET_DbgMiniDumpName=dumps\native-av-<time>-createdump.dmp`.
2. **Launches the app under cdb**, the console version of WinDbg:
   `cdb -G -cf <commands> out\Release\Telemetry.Host.exe native-av`
   The command file tells cdb to:
   ```
   sxd av                               (skip first-chance access violations; left out with -FirstChance)
   g                                    (run the program)
   .lastevent                           (on a crash: print what stopped it)
   .dump /ma dumps\native-av-<time>.dmp (write a full dump)
   q                                    (quit, which ends the crashed process)
   ```
3. **The app runs normally.** You see its console output.
4. **When it crashes, whichever collector catches it writes the dump:**
   - fail-fast, heap corruption, stack overflow, unhandled exception → cdb stops and writes `dumps\native-av-<time>.dmp`
   - the .NET runtime's own fatal error (`native-av`, `callback-gc`, `struct-mismatch`) → createdump writes `...-createdump.dmp`
5. **The script prints the path** of the dump it wrote, and clears the environment variables.

The `-G` option tells cdb not to stop when the process exits, so a run that doesn't crash simply ends.

### `capture-hang.ps1` works differently
A hang doesn't crash, so there's no event to wait for. Instead the script:
1. starts the app with `--duration 0` (runs forever)
2. waits `-DelaySeconds` (default 6) for the hang to develop
3. attaches cdb without interrupting the process (`cdb -pv -p <pid>`) and writes a dump of the running process; with `-Count` and `-IntervalSeconds` it repeats this
4. kills the process, unless you pass `-KeepRunning`

So:
- **crash scenarios:** `capture-crash.ps1 <scenario>`
- **`deadlock`, `high-cpu`, `memory-leak`:** `capture-hang.ps1 -Scenario <scenario>`
- **any process that's already running:** `capture-hang.ps1 -ProcessId <pid>`

---

## 7. Running the exe directly produced no dump

**Q:**
```
PS C:\Users\hanyi\repo\crashdump_ex> .\out\Release\Telemetry.Host.exe native-av
Telemetry.Host  PID=44960  scenario=native-av  runtime=10.0.13
  Site switches to a new filter chain from the field team.
Native core : SignalCore 1.4.2 (Dec  5 2026 12:57:53)
Profile     : field-notch  filter=chain(highpass(0.995),notch(50),lowpass(0.2))  signal=Sine  threshold=80
Sensors     : 8 (8 registered)
Fatal error.
0xC0000005
   at Telemetry.Host.Interop.NativeMethods.sc_process_batch(IntPtr, Telemetry.Host.Interop.ScBatchStats ByRef)
   at Telemetry.Host.Interop.SignalSession.ProcessBatch()
   at Telemetry.Host.Pipeline.TelemetryPipeline.ConsumerLoop()
   at System.Threading.Thread.StartCallback()
```
dump file not produced in dumps folder

**A:**

That's expected: you ran the exe **directly**, so nothing was set up to write a dump. Dumps only appear when the app runs through the script (or with dump collection enabled some other way).

### Run it through the script
```powershell
.\scripts\capture-crash.ps1 native-av
```
`native-av` is one of the cases where the .NET runtime ends the process itself (that's the `Fatal error. 0xC0000005` you saw). The script's createdump collector catches it and writes:
```
dumps\native-av-<timestamp>-createdump.dmp
```

For Phase 2 of the plan, capture it at the faulting instruction instead. That dump keeps the exception context, so `.ecxr` and `!analyze -v` work cleanly:
```powershell
.\scripts\capture-crash.ps1 native-av -FirstChance
```
→ `dumps\native-av-<timestamp>.dmp`

### If you want running the exe directly to produce a dump
Set the createdump variables in your PowerShell window. They last until you close that window:
```powershell
$env:DOTNET_DbgEnableMiniDump = '1'
$env:DOTNET_DbgMiniDumpType   = '4'                                   # full dump
$env:DOTNET_DbgMiniDumpName   = "$PWD\dumps\%e-%p.dmp"                # %e = exe name, %p = PID
New-Item -ItemType Directory -Force dumps | Out-Null
.\out\Release\Telemetry.Host.exe native-av
```
You'll see `[createdump] Dump successfully written ...` after the crash.

This only catches crashes the .NET runtime handles. `use-after-free` (fast-fail) and `heap-corruption` bypass the runtime, so they need cdb (the script) or WER LocalDumps (`enable-wer-localdumps.ps1`, as Admin). The script covers every case, which is why the plan uses it.

One tip: you've now seen this scenario's console output, which gives away part of the answer (look at the `filter=` line). For the other scenarios, start with the script and the dump, and read the console output afterwards. That's closer to receiving a dump from a customer.

---

## 8. How to ask questions without pasting tons of WinDbg output

**Q:** i have opened dump file in dumps folder in windbg. How would you suggest to ask you questions ? each time i type a command, there are tons of logs output in windbg

**A:**

The easiest way is to send WinDbg's output to a log file. I can read files in this repo directly, so you don't have to paste anything.

### 1. Log the WinDbg session to a file
In WinDbg, run once per session:
```
.logopen /t C:\Users\hanyi\repo\crashdump_ex\dumps\windbg.log
```
`/t` adds a timestamp to the file name, so each session gets its own log. From then on, everything you type and all the output is saved. Then ask me something like:

> "read the latest log in dumps, I ran `!analyze -v` and `.ecxr`. Why is rcx zero?"

and I'll open it and read the relevant part. Use `.logclose` when you're done. The `dumps\` folder is git-ignored, so the logs stay out of your commits.

### 2. Cut the noise at the source
Most of the clutter is symbol loading and extension chatter, plus commands that print too much:

| Noise | Fix |
|---|---|
| Symbol download / "Unable to verify checksum" lines | `!sym quiet` |
| Long stacks | `kc 10` (just module!function, 10 frames) instead of `k` |
| Every thread's stack at once | find the interesting thread first (`!threads`, `~`), then `~<n>s` and `kc` / `!clrstack` for that thread only |
| `!analyze -v` is long | fine to run once; the parts that matter are `EXCEPTION_RECORD`, `FAULTING_IP`, `STACK_TEXT` and `FAILURE_BUCKET_ID` |
| A cluttered window | `.cls` clears the command window, not the log |

### 3. A question format that works well
Send three things:
1. **What you're trying to find out**, e.g. "which object is null"
2. **The command you ran** (the output is already in the log)
3. **Your current guess**, even if it's vague

The guess matters most. It lets me correct your reasoning instead of just giving you the answer.

### 4. Choose how much help you want
This is a learning exercise, so tell me which mode you want for each question:
- **"hint"**: I point you at the next command or the concept to look at, and don't name the root cause.
- **"explain"**: I explain what the output means, line by line, without going further.
- **"check"**: you give me your 5-line diagnosis and I say what's right and what's missing.
- **"solve"**: I walk you through the whole thing.

If you don't say, I'll default to **hint**.

I could also run `cdb` against the same dump myself and analyze it. That works, but you'd learn less, so I'd save it for the end of an exercise, to compare against your own diagnosis.

---

## 9. `.logopen` blocked by secure mode

**Q:**
```
0:000> .logopen /t C:\Users\hanyi\repo\crashdump_ex\dumps\windbg.log
Log file operations are not allowed in SECURE mode
```

**A:**

WinDbg is running in **secure mode**, which blocks commands that write files (`.logopen`, and `.dump` too). Secure mode can't be switched off inside a running session. I'm not sure why it's on in your case. It's turned on by the `-secure` start option, and possibly by your WinDbg version's settings when opening a dump. Running `.secure` will confirm that it's on.

You don't need file logging, though. Here are three ways around it, easiest first.

### Option 1: copy to the clipboard and let me read it (no setup)
1. In WinDbg's command window, select the output you care about, or press **Ctrl+A** for all of it, then **Ctrl+C**.
2. Tell me "read clipboard" plus your question.

I'll read it with `Get-Clipboard` on your machine, so you don't have to paste a wall of text into the chat. Run `.cls` between questions so each Ctrl+A copies only the latest output.

### Option 2: cdb in Rider's terminal, with a log file
cdb has the same debugging engine and commands as WinDbg, without the UI or secure mode. The `-logo` option writes everything to a file:
```powershell
& "${env:ProgramFiles(x86)}\Windows Kits\10\Debuggers\x64\cdb.exe" -z .\dumps\<your-dump>.dmp -logo .\dumps\session.log
```
Type commands at the `0:000>` prompt as usual, and `q` to quit. Then just say "check the log". The trade-off: you lose WinDbg's windows (source, locals, memory views), which help a lot while learning.

### Option 3: restart WinDbg without secure mode
Close WinDbg and open the dump from a terminal:
```powershell
windbgx -z C:\Users\hanyi\repo\crashdump_ex\dumps\<your-dump>.dmp
```
Then run `.secure`. If it reports secure mode is off, `.logopen` will work. If it's still on, WinDbg is enabling it by default for your setup; use Option 1 or 2 instead.

My suggestion: **use Option 1 with WinDbg** while learning, since its UI is worth having, and switch to Option 2 when you want a full session log.

---

## 10. Reading `!analyze -v`

**Q:** now you shoudl see the log file. I run  !analyze -v, is this a good start?  tell me how to read the ouput

**A:**

Yes, `!analyze -v` is the right first command. But this run is a good example of how it can mislead you: **for this dump its conclusion is wrong**. Here's how to read the output, and how to tell.

### How to read the `!analyze -v` output

**Lines 5–86: noise.** The `Clrma...` lines are the .NET analysis plugin talking to itself. Skip them.
`*** WARNING: Unable to verify checksum` is harmless: the binaries weren't linked with a checksum, and that has nothing to do with symbols.

**`KEY_VALUES_STRING` (lines 88–187):** a summary. The important keys are:
- `CLR.Engine / CLR.Version`: confirms it's a .NET Core process
- `Failure.Exception.Code`: the exception that `!analyze` *thinks* caused the failure
- `Failure.Bucket`: a one-line verdict, built as "problem class + exception code + function"

**The middle sections, which carry the real information:**

| Section | Meaning |
|---|---|
| `EXCEPTION_RECORD` (198–201) | The exception, as `.exr -1` shows it: code, address, parameters |
| `FAULTING_THREAD` (203) | The OS thread id `!analyze` decided was the culprit |
| `STACK_TEXT` (213–248) | That thread's stack, top = most recent call |
| `STACK_COMMAND` (251) | The commands to reproduce its view yourself: `~0s; .ecxr; kb` |
| `SYMBOL_NAME / MODULE_NAME / FAILURE_BUCKET_ID` | The function it blames |
| `NTGLOBALFLAG: 70` | Debug heap checks. Windows turns these on automatically when a process is *started under a debugger*, as the capture script does. That's a clue to how this dump was taken. |

**Reading a `STACK_TEXT` line:**
```
00000090`1bb7dd30 00007ff9`fd8e9f76 : 06000000`00000001 ... : coreclr!Thread::UserSleep+0xb3
   Child-SP          RetAddr           "Args to Child"          function + offset
```
- **Child-SP:** the stack pointer of that frame.
- **RetAddr:** where execution goes back to when the function returns.
- **"Args to Child":** **ignore these on x64.** Arguments travel in registers (RCX, RDX, R8, R9), so these are just leftover stack slots.
- **Read from the bottom up** to follow the history: `RtlUserThreadStart` → … → `Program.<Main>$` → `TelemetryPipeline.Run` → `RunTimeline` → `SleepUntil` → `Thread.Sleep`.

### Why the verdict is wrong here
Look at what it found:
- `ExceptionCode: 80000003` (breakpoint) at `ExceptionAddress: 0000000000000000`, with 0 parameters
- `FAULTING_THREAD: 51e4`, which is thread **0**: the main thread, sitting in `Thread.Sleep` inside `RunTimeline`

A thread calmly sleeping didn't crash anything. This is the **createdump** dump (`...-createdump.dmp`). As I mentioned when we set up the scripts, createdump dumps carry **no exception context**. With no real exception recorded, `!analyze` falls back to a fake "breakpoint" on the current thread, which is thread 0.

So, lesson one: **always sanity-check `!analyze`.** If the "faulting" stack shows nothing actually failing (it's sleeping or waiting), the real problem is on another thread.

### Hint: what to do next
Your job now is to **find the thread that actually crashed**. Two approaches, try both:

1. `!threads`: the SOS list of managed threads. Look at the **Exception** column on the right.
2. `~*kc 8`: the top 8 frames of every thread. Look for one that isn't just sleeping or waiting, with frames that look like exception handling or a fatal error inside `coreclr`.

When you find it, switch to it (`~<n>s`) and run `kc 30`, then `!clrstack -f`. Then tell me: which thread is it, and what's the last *SignalCore* function before the runtime's error handling takes over?

Optional comparison: `.\scripts\capture-crash.ps1 native-av -FirstChance` writes a dump taken at the faulting instruction itself. On that one, `!analyze -v` gets it right immediately. It's worth seeing both, because dumps from production usually look like this one.

---

## 11. Why is 51e4 thread 0?

**Q:** why 51e4 is thread 0

**A:**

There are two numbering systems for the same thread, and .NET adds a third.

### Debugger index vs OS thread ID
| Name | Example | Who assigns it | Meaning |
|---|---|---|---|
| **Debugger index** | `0`, `1`, `2`… | WinDbg | Just a position in WinDbg's thread list, in the order the threads appear in the dump (roughly creation order). Valid only inside this debugging session. |
| **OS thread ID (TID)** | `51e4` (hex) | Windows | The real thread ID, unique system-wide while the thread lives. This is what Task Manager, Process Explorer, ETW traces and logs show. |

The main thread is created first, so it's almost always index **0**. Its OS ID here happens to be `0x51e4`. You can see this in the `!analyze` output itself:
- `STACK_COMMAND: ~0s; ...` refers to thread index 0.
- The stack ends in `Telemetry_Host_exe!wmain` → `Program.<Main>$`, which is the main thread.

To see the mapping, run `~`. Each line looks like this:
```
.  0  Id: <pid>.51e4 Suspend: 0 Teb: ... Unfrozen
   ^       ^     ^
   index   PID   TID
```
The `.` marks the current thread. A `#` marks the thread where the last event happened; createdump dumps usually don't have one.

Two ways to switch threads:
```
~5s            switch by debugger index
~~[51e4]s      switch by OS thread ID
```

### The third number: the managed thread ID
`!threads` (SOS) shows all three side by side:
```
     DBG   ID     OSID  ThreadOBJ  State  ...  Exception
       0    1     51e4  ...
      11   10     2600  ...
```
- **DBG:** the debugger index, which is what you use with `~<n>s`
- **ID:** the .NET `Thread.ManagedThreadId`, which is what your C# code would log
- **OSID:** the Windows TID

Some threads never appear in `!threads`: the purely native ones, like `sc-alert-dispatcher` before it first calls into C#. In the `!analyze` log, those are the `ClrmaThread::Initialize FAILED managed thread not found` lines.

In practice: **use the index for navigating in WinDbg**, and **use the OS ID when matching against anything outside the debugger** (logs, Process Explorer, a crash report saying "thread 0x2600 faulted").

---

## 12. Hint after `~*kc 8` and `!threads`

**Q:** look at the log again, show me hint

**A:**

Good progress. You've already found the thread, maybe without noticing.

### What your log shows

**1. `~*kc 8` gave you the answer.** Compare the threads:
- 0, 12–15, 17 (main, producers, reporter): `Thread.Sleep`, a normal state.
- 1–10: runtime and thread-pool workers, all waiting. Also normal.
- 11, `sc-alert-dispatcher`: a pure native thread (no `coreclr` frames), sleeping inside `SignalCore`. Normal.
- **16, `"consumer"`: this one stands out**:
  ```
  02 coreclr!LaunchCreateDump
  03 coreclr!CreateCrashDumpIfEnabled
  04 coreclr!CrashDumpAndTerminateProcess
  06 coreclr!EEPolicy::HandleFatalError
  07 coreclr!ProcessCLRException
  ```
  Read it bottom-up: the runtime was processing an exception (`ProcessCLRException`), decided it was fatal (`HandleFatalError`), and is waiting while createdump writes the dump you're now looking at. **That's your crashing thread.** You only saw the top 8 frames. What *caused* the exception is further down.

**2. Your `!threads` isn't the SOS one.** The output with `Index TID TEB StackBase...` and every TID as `8000ffff` comes from a different extension that also defines `!threads`, and it hid SOS's. Use the explicit name:
```
!sos.threads        (or !clrthreads)
```
That gives you the DBG / ID / OSID columns and the **Exception** column I mentioned earlier.

**3.** The long `. commands:` list in the middle is help text. You probably typed `.help` or `.` by accident. Harmless.

### Hint: next steps
1. Switch to the consumer thread and see its whole stack:
   ```
   ~16s
   kn 40
   ```
   `kn` adds frame numbers. Look **below** `ProcessCLRException` for a frame named **`ntdll!KiUserExceptionDispatcher`**. Windows calls it when a CPU exception (such as an access violation) happens. Everything **below** it is the code that was running when the fault occurred.

2. Recover the exception context that createdump didn't record. When `KiUserExceptionDispatcher` starts, the fault's register context sits at its stack pointer:
   ```
   .cxr <Child-SP of the KiUserExceptionDispatcher frame>
   kc 15
   ```
   After `.cxr`, WinDbg shows the registers and instruction *at the moment of the fault*, as `.ecxr` would have on a better dump. `.cxr` with no argument switches back.

3. Then answer these from the output:
   - Which **SignalCore** function was executing at the fault?
   - What's the faulting instruction (`u @rip L1`, or just read the `.cxr` output), and which register holds the bad value?
   - Which managed method called into native code? (`!clrstack -f` shows the native and managed frames in one list.)

Once you have those three answers, your next question is *where that bad value came from*. Tell me your guess and I'll give the next hint.

---

## 13. A .reg file for full dumps without the scripts

**Q:** write a regedit key to allow full dump + just run the crash scenario and let produce dump file without using your scripts

**A:**

I created two files:
- `scripts\wer-localdumps-enable.reg`
- `scripts\wer-localdumps-disable.reg`

My session isn't running as Administrator, so I couldn't import the key or test it myself. You'll need to do that step.

The key it adds:
```
HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\Telemetry.Host.exe
    DumpFolder  = C:\Users\hanyi\repo\crashdump_ex\dumps\wer
    DumpType    = 2     (full dump)
    DumpCount   = 20    (keeps the newest 20)
```

### Steps
1. **Import the key** (needs Admin). Either double-click `scripts\wer-localdumps-enable.reg` and accept the UAC prompt, or run this from an elevated PowerShell:
   ```powershell
   reg import C:\Users\hanyi\repo\crashdump_ex\scripts\wer-localdumps-enable.reg
   ```
2. **Create the folder** (WER may not create it itself):
   ```powershell
   New-Item -ItemType Directory -Force C:\Users\hanyi\repo\crashdump_ex\dumps\wer
   ```
3. **Run a scenario directly**, in a normal (non-admin) shell:
   ```powershell
   .\out\Release\Telemetry.Host.exe use-after-free
   ```
   After the crash, wait a few seconds, then look in `dumps\wer\` for a file like `Telemetry.Host.exe.<pid>.dmp`.

To turn it off again: `reg import scripts\wer-localdumps-disable.reg` (elevated).

### Things to know
- **Close the debugger and don't use the scripts while testing this.** If a debugger is attached, it handles the crash instead of WER, and no WER dump is written.
- **Earlier I said WER wouldn't catch the CLR's own fatal errors** (`native-av`, `struct-mismatch`, `callback-gc`). I based that on runs under cdb, where the runtime terminated the process directly. Without a debugger, the runtime should report the crash to Windows, which WER can catch. I haven't verified that, so test with `native-av` and tell me whether a dump appears. If none does, also set the createdump variables in your shell (`DOTNET_DbgEnableMiniDump` etc., from my earlier answer).
- **`DumpCount` deletes old dumps.** Once there are 20 in the folder, the oldest is removed. Move any dump you want to keep.
- **The dump is taken at the crash, after the exception was raised.** For fail-fast and heap corruption crashes, `.ecxr` and `!analyze -v` work well on these dumps. For the CLR's own fatal errors, you may again have to find the faulting thread yourself, as you just did with the consumer thread.

---

## 14. WER confirmed for native-av; production dumps

**Q:** Earlier I said WER wouldn't catch the CLR's own fatal errors (native-av, struct-mismatch, callback-gc). >> on production we can only analyse dump file after the crash , impossible to attach windbg on the process; native-av did produced wer dump file

**A:**

You were right, and I was wrong earlier. I only saw the CLR's fatal errors under cdb, where the runtime ends the process without the debugger seeing a crash. Without a debugger attached, the runtime reports the crash to Windows, and WER writes the dump. I've corrected the README and added WER to step 1 of the learning plan as the recommended, production-like way to collect dumps.

### For production
- **WER LocalDumps is the right primary mechanism.** It needs no extra tools on the machine and no debugger. The `.reg` file is all you deploy.
- **`DOTNET_DbgEnableMiniDump` is a useful backup** for .NET apps, set as environment variables in the service configuration. It's useful when you can't change HKLM, or on Linux and containers.
- **Hangs and leaks don't need WinDbg in production either.** Task Manager → *Create memory dump file*, `procdump -ma <pid>`, or `dotnet-dump collect -p <pid>` take a snapshot of the running process and move on. Only crashes need a collector set up beforehand.
- **Archive the PDBs for every build you ship.** A dump without matching symbols for `SignalCore.dll` is close to useless. Keep the PDBs in a symbol store (`symstore add`) next to each release.

### Worth checking on your WER dump
Open the `native-av` dump from `dumps\wer\` and run:
```
.ecxr
!analyze -v
```
Compare with the createdump dump you analysed before, which had no exception context, so `!analyze` blamed the sleeping main thread. If the WER dump keeps the exception context, `!analyze -v` should point straight at the consumer thread and the faulting SignalCore instruction. Tell me what you see. Whether a dump carries exception context is exactly what decides how much work the analysis takes.

---

## 15. Embedded PDBs vs PDB files

**Q:** if my dll has pdb embeded, is equivalent to pdb file ? how to use them in windbg session

**A:**

It depends on whether the DLL is managed (C#) or native (C++). "Embedded PDB" really exists only on the .NET side.

### Managed DLL (C#): yes, it's equivalent
.NET can embed its **portable PDB** inside the DLL:
```xml
<DebugType>embedded</DebugType>   <!-- instead of portable, in Telemetry.Host.csproj -->
```
The embedded copy has the same content as a separate `.pdb` file (compressed into the DLL's debug directory): source file names, line numbers and local variable names. There's nothing to configure. SOS finds it automatically.

You don't need a PDB to see managed **method names**. SOS reads those from the DLL's metadata. The PDB only adds **file and line** (`[TelemetryPipeline.cs @ 67]`) and local variable names in `!clrstack -a`.

One catch: SOS reads the embedded PDB from the DLL's image. A **full dump** (`/ma`, WER `DumpType=2`) contains the image, so it works anywhere. A **minidump** usually doesn't, so SOS then needs the DLL file itself, found through the symbol path.

How to check in WinDbg:
```
!clrstack            frames show [file @ line] when the PDB was found
```

### Native DLL (C++): no such option
MSVC can't embed the PDB in a DLL. The linker always writes a separate `SignalCore.pdb`, and the DLL keeps only a **pointer** to it: the PDB's path, a GUID and an age. (`/Z7` embeds debug info in the `.obj` files during the build, but the final output is still a separate PDB.)

WinDbg loads a native PDB **only if its GUID and age match the DLL exactly**. A PDB from a different build, even of the same source, is rejected. That's why you must keep the PDB of every build you ship.

Using native PDBs in a session:
```
.sympath+ C:\Users\hanyi\repo\crashdump_ex\out\Release    add a folder (or a symbol server)
.reload /f SignalCore.dll                                  force-load now
lmvm SignalCore                                            check: "private pdb symbols" + the PDB path
```
If it doesn't load:
```
!sym noisy           log every place WinDbg looks and why it rejects a file
.reload /f SignalCore.dll
!sym quiet
```
`!lmi SignalCore` shows the GUID and age the DLL expects. Compare them with the PDB you have.

### What you see in `lmvm` / `lm`
| Shown | Meaning |
|---|---|
| `(private pdb symbols)` | Full PDB: types, locals, source lines. This is what you want for your own DLLs. |
| `(pdb symbols)` | Public symbols only: function names, no types or locals. Typical for Windows DLLs from Microsoft. |
| `(export symbols)` | No PDB found. Only exported function names, so stacks are often wrong. |
| `(deferred)` | Not loaded yet. WinDbg loads symbols lazily, and `.reload /f` forces it. |

In your current setup both kinds already load from `out\Release`: the managed PDB, which is why your log showed `TelemetryPipeline.cs @ 67`, and `SignalCore.pdb`. In production, you'd point `.sympath` at your symbol store instead of the build folder.

---

## 16. Create ClaudConv.md

**Q:** when you answers me, write in the same time to ClaudConv.md; now create the file and write from the beginning

**A:**

I created `ClaudConv.md` in the repo root. It has all 16 questions and answers so far, including this one, as numbered sections with **Q:** and **A:**. It contains only the questions and answers, not the commands I ran in between.

From now on I'll add each new question and answer to the file in the same turn as I reply. I also saved this as a standing instruction for this project, so it carries over when you resume with `claude --continue` in Rider.

In section 5, where I first said WER misses the CLR's own fatal errors, I added a note pointing to the later answer where you showed it doesn't.

---

## 17. Write everything word for word

**Q:** you have not written all text of this conversation to conv md
for ex : kn adds frame numbers.
write faithfully all, do not recap

**A:**

You're right. In the first version I shortened several answers: I dropped sentences such as "`kn` adds frame numbers" and merged some paragraphs. I've rewritten `ClaudConv.md` so every answer is now the exact text I gave you, sentence for sentence, and every question is your message as you typed it, including the console output you pasted in section 7 and the WinDbg error in section 9.

The only thing I added is the correction note in section 5, marked *"Correction added later"*, because that answer was wrong. Nothing else is summarized or changed.

From now on I'll append each answer word for word, not summarized. I've updated my saved instruction for this project to say so.

---

## 18. What goes in `.cxr <...>`

**Q:** .cxr <Child-SP of the KiUserExceptionDispatcher frame> : read the log, tell me what is <>

**A:**

`<...>` is a **placeholder**: you replace the whole thing, including the `<` and `>`, with a number. WinDbg doesn't understand angle brackets, which is why every attempt said `Address expression missing`.

### Which number
Your `kn 40` output has three columns: frame number, **Child-SP**, **RetAddr**. The line you need is frame `0a`:

```
 # Child-SP          RetAddr               Call Site
0a 00000090`1d1fed40 00007ffa`4dc936aa     ntdll!KiUserExceptionDispatch+0x2e
   ^^^^^^^^^^^^^^^^^
   this one
```

So the command is:
```
.cxr 00000090`1d1fed40
```
(The backtick is optional: `.cxr 0x901d1fed40` is the same address.)

Why your three tries were wrong, even without the brackets:
- `00007ffa`4dc936aa` is the **RetAddr** column. That's a code address inside `SignalCore.dll` (where execution would return to), not a stack address.
- `00000090`1d1fed40` is the right number. Only the brackets broke it.
- `1d1fed40` drops the high half (`00000090`), so it points to a completely different address. On x64, always use the full 64-bit value.

### Why this address
When an access violation happens, Windows saves all the registers into a `CONTEXT` structure on the thread's stack and then starts `KiUserExceptionDispatcher` with its stack pointer pointing right at that structure. So the Child-SP of that frame **is** the address of the saved registers. `.cxr` loads them, and the debugger then shows the thread as it was at the instant of the fault. (In your build the symbol shows as `KiUserExceptionDispatch`; it's the same function.)

The exception record is stored just after the context. This should show it, with the exception code and the address that was read:
```
.exr 00000090`1d1fed40+0x4f0
```

### Two things already visible in your log
- `!clrthreads` (both it and `!sos.threads` worked) shows thread 16 with **`System.ExecutionEngineException`** in the Exception column. That's how the runtime labels a native access violation it decided was fatal.
- `kn 40` already shows frames below `KiUserExceptionDispatch`: `0b` to `0f` are SignalCore frames, then the P/Invoke stub, then `SignalSession.ProcessBatch` and `ConsumerLoop`. So you already have the answer to the first and third hint questions. `.cxr` is for the second one.

### Hint: after `.cxr`
1. Read the line WinDbg prints at the end: it's the **faulting instruction**. Note which register appears inside the `[ ]` (the memory being read).
2. Look at that register's value in the register dump printed by `.cxr`.
3. Run `kc 10` to confirm the stack now starts at the faulting frame.
4. Then ask yourself: what does that register *hold* in this function, given the source line (`filters.cpp @ 54`)? Open `native\src\filters.cpp` around line 54 next to the disassembly.

Run `.cxr` with no argument when you want to go back to the normal view of the thread.

---

## 19. Don't show the md changes

**Q:** in this conversation, do not output what you have modifed in the md, that is noise

**A:**

Understood. From now on I won't mention or repeat the `ClaudConv.md` updates in my answers. I'll write to the file quietly at the end of each turn.

One limitation: Claude Code itself shows each tool call in the terminal, so a short line for the file write will still appear. I write the file with a single append command rather than an edit, which keeps that line short instead of printing a diff of the whole answer.

---

## 20. How does WinDbg find the source code?

**Q:** [screenshot of WinDbg: `filters.cpp` open with line 54 `x = stage->apply(x);` highlighted, after `.cxr 00000090`1d1fed40`] how come windbg find the source code

**A:**

Through the **PDB**. The compiler writes the source location into it, and WinDbg simply opens that file from your disk.

### The chain, step by step
1. **At build time**, MSVC (`/Zi`) records in `SignalCore.pdb`:
   - a **line table**: "code bytes at offset X to Y of `ChainFilter::apply` come from line 54"
   - the **full path** of every source file, exactly as it was at compile time: `C:\Users\hanyi\repo\crashdump_ex\native\src\filters.cpp`
   - a **checksum** of each source file
2. **In the debugger**, after `.cxr` the instruction pointer is `rip = 00007ffa`4dc936aa`. WinDbg looks it up:
   - `rip` → module `SignalCore` + offset → `SignalCore.pdb` (found through the symbol path, matched by GUID + age)
   - line table → `filters.cpp`, line 54
   - the PDB's path → it opens `C:\Users\hanyi\repo\crashdump_ex\native\src\filters.cpp`
3. That file exists on your disk at exactly that path, because you're debugging on the machine that built it. So the source window opens and the yellow arrow lands on line 54.

The `[C:\Users\hanyi\repo\...\filters.cpp @ 54]` links in the `kn` output come from the same information.

Managed frames work the same way: the portable PDB (`Telemetry.Host.pdb`) stores the C# file paths and line tables, so `SignalSession.cs @ 65` is clickable too.

### When it doesn't work
On another machine, or after you move the repo, the recorded path doesn't exist, so WinDbg shows only disassembly. Fixes, from simplest to most "production":
- **`.srcpath`**: tell WinDbg where your copy of the source lives, e.g. `.srcpath C:\checkout\crashdump_ex`. It tries to match the end of the recorded path against that folder.
- **Source server / SourceLink**: at build time the PDB is "source indexed" with a command that fetches each file at the exact commit (from git, Azure DevOps, GitHub...). You can see that this already happens for the .NET runtime in your `!analyze` output:
  `FAULTING_SOURCE_SRV_COMMAND: https://raw.githubusercontent.com/dotnet/dotnet/4099f83.../threads.cpp`
  The `D:\a\_work\1\s\...` paths on the `coreclr` frames are the paths on Microsoft's build agent. WinDbg downloads the matching file from GitHub instead. For C# projects, enabling SourceLink in the `.csproj` gives you the same; for C++, `srctool`/`pdbstr` from the Debugging Tools.

### A trap to remember
WinDbg shows the file **as it is on disk now**, not as it was compiled. If you edit `filters.cpp` after building (for example while fixing the bug), the highlighted line can point at the wrong code. WinDbg may warn about a checksum mismatch, but it's easy to miss. Rebuild, or check out the exact commit, before trusting the source view.

### About your screenshot
`.cxr` worked: you now see the registers at the fault and the faulting instruction `mov rax,qword ptr [rcx]` with `ds:00000000`00000000`. That answers the second hint question. Also look closely at the **Locals** window: two of its rows describe `stage`. What does it tell you about the stage being called?

---

## 21. Does the PDB contain the code?

**Q:** so pdb contains all the code?

**A:**

No. A normal PDB contains **information about** the code, but **not the source text itself**. It tells WinDbg *where* the source file is and *which line* each instruction came from. The text you saw in the source window was read from `native\src\filters.cpp` on your disk.

You can prove it: rename `native\src\filters.cpp`, reopen the dump and run `.cxr` again. The stack still shows `filters.cpp @ 54` (that comes from the PDB), but the source window can't open the file and you only get disassembly.

### What a native PDB (`SignalCore.pdb`) contains
| Content | What it gives you in WinDbg |
|---|---|
| Function and global names + their addresses | `SignalCore!sc::ChainFilter::apply+0x1a` instead of a raw address; `x SignalCore!*`; `da SignalCore!g_sc_fatal_message` |
| Type information (classes, structs, fields, offsets, sizes) | `dt SignalCore!sc::Session`, `dx`, `?? sizeof(...)`. Most of the 1.2 MB of `SignalCore.pdb` is STL types from the headers. |
| Local variables and parameters: names, types, and *where* they live (register or stack offset) | The **Locals** window: `<begin>$L0` in register `rbx`, `x` in `xmm1` |
| Line tables (code address ↔ file + line) | `filters.cpp @ 54`, the yellow arrow in the source window |
| Source file paths + checksums | Which file to open, and whether it still matches |
| Inline-function information | The `(Inline Function)` frames in `kn` |

The **code itself**, the machine instructions, is in `SignalCore.dll`. A full dump contains a copy of the loaded DLL, which is why disassembly works even without the DLL file.

### What a managed portable PDB (`Telemetry.Host.pdb`) contains
Less, because .NET DLLs already carry their own **metadata**: type names, method names, field names and signatures are in `Telemetry.Host.dll`. That's why `!clrstack` and `!do` work even without any PDB. The portable PDB adds only:
- source file paths + checksums
- sequence points (IL offset ↔ file + line)
- local variable names and scopes
- optionally, a SourceLink map (URL to fetch each file from the repository)

### Source *can* be embedded, mostly on the .NET side
- **C#:** `<EmbedAllSources>true</EmbedAllSources>` in the `.csproj` puts the full text of every `.cs` file into the PDB (or into the DLL with `<DebugType>embedded</DebugType>`). Then the debugger shows the source even on a machine that has no checkout.
- **C++:** standard MSVC builds don't embed the source. The usual approach is **source indexing**: the PDB stores a command or URL to fetch the exact version of each file, as with the .NET runtime sources you saw being fetched from GitHub.

So for your own production builds, keep the **PDB** (names, types, lines) plus a way to get the **exact source version**: a git tag or commit per release, or source indexing / SourceLink.

---

## 22. Is the register rcx?

**Q:**
```
Look at that register's value in the register dump printed by .cxr.
3. Run kc 10 to confirm the stack now starts at the faulting frame.
```
>>> register value = rcx ?

**A:**

Yes. The faulting instruction is:
```
00007ffa`4dc936aa 488b01   mov rax,qword ptr [rcx]   ds:00000000`00000000=????????????????
```
and the register dump shows `rcx=0000000000000000`.

### How to read that line
- `mov rax, qword ptr [rcx]`: "read 8 bytes (a qword) from the **memory address held in rcx**, and put them in rax". The square brackets mean *the memory at* that address, not the value of rcx itself.
- `ds:00000000`00000000=????????????????`: WinDbg computes the address for you (here 0) and shows what's stored there. `????` means that memory isn't readable. Address 0 is never mapped in a Windows process, so reading it raises the access violation.

So: **rcx is a pointer, its value is null, and the code dereferenced it.** A crash like this is usually called a "null pointer dereference".

### Hint: what was rcx supposed to point to?
Think about what this instruction is doing at line 54, `x = stage->apply(x);`:
- `apply` is a **virtual** function (see `class IFilter` in `native\src\filters.h`).
- In MSVC, the **first 8 bytes of an object with virtual functions** are a pointer to its vtable (the table of its virtual function addresses).
- So "read the first qword of the object at rcx" is the first step of a virtual call: fetch the vtable, then (in the next instructions) fetch `apply` from it and call it.

Check it yourself:
```
u @rip L5      the faulting instruction and the four after it
```
You should see the vtable being read, then a `call` through it.

Then answer:
1. Which object's pointer was in rcx: `this` (the ChainFilter), or something else?
2. Look again at the **Locals** window from your screenshot: `<begin>$L0` (in `rbx`) shows `empty`, and `<end>$L0` (in `rdi`) is 16 bytes further on. These are the range-for loop's iterator and end over `stages_`. What does `empty` tell you about the current stage?
3. If a stage is empty, where did it come from? The answer is in how a `ChainFilter` gets built: look at `make_filter` and `FilterSpecParser::parse_filter` in `filters.cpp`, and at the filter spec the session was created with.

About `this` showing "Value unavailable" in Locals: in optimized code the compiler often doesn't keep `this` anywhere once it no longer needs it, so the PDB has no location for it at that instruction. That's normal in Release dumps; you work around it through registers and the other locals.

---

## 23. Was rcx the stage?

**Q:** Which object's pointer was in rcx: ==> the "stage" ?

**A:**

Yes. rcx held the pointer to the **current stage** (the `IFilter` object that `stage` refers to), not `this`. The loop is about to make the virtual call `stage->apply(x)`, and the stage pointer it loaded is null.

### Prove it from the dump
Don't take the source line's word for it; confirm it with the registers:

1. See where rcx was loaded from:
   ```
   ub @rip L4      the instructions *before* the faulting one
   ```
   You should find an instruction like `mov rcx,qword ptr [rbx]`: rcx was loaded from the memory rbx points to.
2. rbx is `<begin>$L0`, the range-for iterator. It points at the current **element of the `stages_` vector**, and each element is a `std::unique_ptr<IFilter>`, which is just one 8-byte pointer. Read it:
   ```
   dq @rbx L1      the 8 bytes at rbx: the pointer stored in this unique_ptr
   dq @rbx L2      this element and the next one
   ```
   The first value should be `00000000`00000000`. That's why the Locals window says `empty`: the `unique_ptr` holds no object.

So the chain of evidence is: **vector element (at rbx) contains null → loaded into rcx → `[rcx]` read → access violation**.

### Hint: which stage is it?
You can work out the position of this element in the vector from the two iterators:
- `rbx` = current element, `rdi` = end of the vector (`<end>$L0`)
- each element is 8 bytes
- `? @rdi - @rbx` gives the distance in bytes (`?` evaluates an expression)

How many elements are left after the current one? Then find how many elements the vector has in total. The `this` pointer is unavailable, but you can count the stages in the session's filter spec (it's in the console output you pasted earlier, and stored in the `Session` object as `filter_spec_`).

Once you know *which* stage is null, the last question is *why* the chain contains a null stage at that position. Look at what `make_filter` in `filters.cpp` returns for each name in the spec, and what the code does with that return value.

---

## 24. Reading the disassembly of ChainFilter::apply

**Q:** I don't know how to read this
```
0:016> ub @rip L4
SignalCore!sc::ChainFilter::apply+0xe [C:\Users\hanyi\repo\crashdump_ex\native\src\filters.cpp @ 53]:
00007ffa`4dc9369e 488b5908        mov     rbx,qword ptr [rcx+8]
00007ffa`4dc936a2 483bdf          cmp     rbx,rdi
00007ffa`4dc936a5 7420            je      SignalCore!sc::ChainFilter::apply+0x37 (00007ffa`4dc936c7)
00007ffa`4dc936a7 488b0b          mov     rcx,qword ptr [rbx]
```
then
```
0:016> u @rip L5
SignalCore!sc::ChainFilter::apply+0x1a [C:\Users\hanyi\repo\crashdump_ex\native\src\filters.cpp @ 54]:
00007ffa`4dc936aa 488b01          mov     rax,qword ptr [rcx]
00007ffa`4dc936ad ff5008          call    qword ptr [rax+8]
00007ffa`4dc936b0 4883c308        add     rbx,8
00007ffa`4dc936b4 0f28c8          movaps  xmm1,xmm0
00007ffa`4dc936b7 483bdf          cmp     rbx,rdi
```

**A:**

These 9 instructions are the whole `for` loop of `ChainFilter::apply`. Let's read them together with the source:

```cpp
double ChainFilter::apply(double x) {      // this = rcx, x = xmm1 (x64 calling convention)
    for (auto& stage : stages_) {          // line 53
        x = stage->apply(x);               // line 54
    }
    return x;
}
```

### Each column
```
00007ffa`4dc936a7   488b0b      mov  rcx,qword ptr [rbx]
   address          bytes       instruction (Intel syntax: destination first, then source)
```
You can ignore the bytes column. `mov a, b` means `a = b`. `qword ptr [x]` means "the 8 bytes in memory at address x".

### Line by line
| Instruction | Meaning | In C++ terms |
|---|---|---|
| `mov rbx,qword ptr [rcx+8]` | rbx = 8 bytes at `this + 8` | `rbx = stages_.begin()`. Offset 0 of a ChainFilter is its vtable pointer; the `stages_` vector starts at offset 8, and its first field is the pointer to the first element. |
| `cmp rbx,rdi` | compare rbx with rdi | rdi was loaded earlier with `stages_.end()` (a few instructions before these four). |
| `je ...apply+0x37` | jump if equal | if the vector is empty, skip the loop and go to `return x` |
| `mov rcx,qword ptr [rbx]` | rcx = 8 bytes at rbx | `rcx = stage.get()`: load the raw pointer stored in the current `unique_ptr` element |
| `mov rax,qword ptr [rcx]` ← **fault** | rax = 8 bytes at rcx | `rax = stage->vptr`: read the stage's vtable pointer. rcx is 0, so this reads address 0 and crashes. |
| `call qword ptr [rax+8]` | call the function whose address is at `vtable + 8` | `stage->apply(...)`. Slot 0 of the vtable is the destructor, slot 1 (offset 8) is `apply`. rcx (the stage) is its `this`; x is still in xmm1. |
| `add rbx,8` | rbx += 8 | `++iterator`: move to the next 8-byte element |
| `movaps xmm1,xmm0` | xmm1 = xmm0 | `x = result`: the return value (xmm0) becomes the input to the next stage (xmm1) |
| `cmp rbx,rdi` | compare | not at the end yet? Then (in the next instruction, not shown) jump back to `mov rcx,qword ptr [rbx]` for the next stage |

### Two things this shows
1. **Why `this` is "unavailable".** On entry, rcx held `this` (the ChainFilter). The instruction `mov rcx,qword ptr [rbx]` **overwrote** rcx with the stage pointer, because rcx must hold the `this` of the function being called. The ChainFilter pointer isn't kept anywhere else, so the debugger can't show it.
2. **`ub` shows the bytes *before* the address, not the path that was executed.** This is a loop: the crash may happen on the 2nd or 3rd pass, after jumping back from the `cmp` at the bottom to `mov rcx,qword ptr [rbx]`. Don't assume that `mov rbx,qword ptr [rcx+8]` ran just before the fault. Here rbx tells you where the loop really was.

### Hint: the next step
You now know rbx = address of the current element, and rdi = end of the vector. Run:
```
? @rdi - @rbx          bytes from the current element to the end
dq @rbx-10 L3          the 8-byte values two elements before, one before, and the current one
```
Each element is 8 bytes (one pointer). From the result, how many elements come after the current one, and which elements before it are valid (non-zero)?

Optional, to identify a valid stage: for a non-zero element value `P` from the `dq` output, run `dps P L1` (shows the vtable pointer stored in the object) and look at the symbol name WinDbg prints next to it. It names the filter class of that stage. Compare the positions with the filter spec.
