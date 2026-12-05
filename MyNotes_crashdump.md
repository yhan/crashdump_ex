winget upgrade Anthropic.ClaudeCode



0:000> .logopen /t C:\Users\hanyi\repo\crashdump_ex\dumps\windbg.log
Log file operations are not allowed in SECURE mode

show all threads
!threads

show call stacks of all threads, show first 8 frames
 ~*kc 8

## how to use pdb in windbg session
 Using native PDBs in a session:
.sympath+ C:\Users\hanyi\repo\crashdump_ex\out\Release    add a folder (or a symbol server)
.reload /f SignalCore.dll                                  force-load now
lmvm SignalCore                                            check: "private pdb symbols" + the PDB path
If it doesn't load:
!sym noisy           log every place WinDbg looks and why it rejects a file
.reload /f SignalCore.dll
!sym quiet
!lmi SignalCore shows the GUID and age the DLL expects. Compare them with the PDB you have.





1. ~*kc 8 gave you the answer. Compare the threads:
- 0, 12–15, 17 (main, producers, reporter): Thread.Sleep, a normal state.
- 1–10: runtime and thread-pool workers, all waiting. Also normal.
- 11, sc-alert-dispatcher: a pure native thread (no coreclr frames), sleeping inside SignalCore. Normal.
- 16, "consumer": this one stands out:
02 coreclr!LaunchCreateDump
03 coreclr!CreateCrashDumpIfEnabled
04 coreclr!CrashDumpAndTerminateProcess
06 coreclr!EEPolicy::HandleFatalError
07 coreclr!ProcessCLRException
  Read it bottom-up: the runtime was processing an exception (ProcessCLRException), decided it was fatal (HandleFatalError), and is waiting while createdump writes the dump you're now looking at. That's your crashing thread. You only saw the top 8 frames. What caused the exception is further down.





# Spotted code

```cpp
double ChainFilter::apply(double x) {
    for (auto& stage : stages_) {
        x = stage->apply(x);
    }
    return x;
}
```