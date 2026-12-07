# Settings, DI and utility defects — design

**Written 2026-12-07.** Framework improvement programme, epic M2 #2
(`docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md` row 2; programme spec
`docs/dforge/specs/2026-12-06-framework-improvement-design.md` R65, audit defects D8 to D13 of
`docs/dforge/notes/2026-12-05-framework-audit.md`). darkraise-framework branch `feat/framework-improvement` in
`../darkraise-framework-improvement`, at `08d9ffd12`, which holds the finished Jobs reliability epic. Requirement
register: `docs/dforge/registers/2026-12-07-settings-di-utility-defects.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-07).

1. **Process.** The handoff asked for this spec, so fast mode was not offered.
   `Process: architectural, depth full — interface, risk, asked`.
2. **D8, how far the settings fix goes.** Offered: atomic replace and a kept copy of an unreadable file; atomic
   replace only; backup and restore as the job store does. Answer: **"Atomic + keep bad copy (Recommended)"**. As
   offered: write a temporary file, flush it, rename it over `settings.json`; an unreadable `settings.json` is copied
   to `settings.json.corrupted-<hash>` before anything overwrites it, and the app still starts on defaults with a
   warning.
3. **D10, the scope lock.** Offered: one lock per service; build unlocked and publish the first instance; keep the
   lock and rule D10 out. Answer: **"One lock per service (Recommended)"**. As offered: each scoped service has its
   own lock, as singletons have, so one instance is still created exactly once; the cost is that a circular
   dependency hit by two threads at the same moment can deadlock instead of throwing, as singletons already can
   (register row 7).
4. **D11, a debounce call that arrives while an action runs.** Offered: run after it and never overlap; run
   independently and possibly overlap. Answer: **"Run after it, never overlap (Recommended)"**. As offered: the late
   call starts a new cycle with its own task; its action runs once the running action has ended and its own quiet
   interval has passed; the latest caller's token cancels the pending run, and each caller's token cancels only its
   own wait.
5. **Where the epic starts.** The Jobs branch is finished and not merged, and `CLAUDE.md` says to ask before a new
   branch is cut. Answer: **"Stack on the Jobs branch (Recommended)"**. `feat/framework-improvement` was
   fast-forwarded to `auto/jobs-reliability` (`08d9ffd12`); nothing touches `master`, and this epic changes no Jobs
   file.
6. **Ruled without asking** (design choices made while writing this spec; each is open to the spec review):
   - The temporary file has a unique name, `settings.json.<32 hex digits>.tmp`, as `JsonConfigFileProvider` uses
     (§3.1). A fixed name would let a second process truncate a file the first is about to rename. The cost: a
     process killed between the write and the rename leaves one small file that nothing removes.
   - The temporary file is flushed to disk before the rename (§3.1), as `JsonConfigFileProvider` and the job store
     do. Without it a power loss can leave the renamed file empty.
   - A settings file that is a symbolic link is written through: the file the link points to is the one replaced
     (§3.1). A plain rename would turn the link into a regular file, which today's in-place write does not.
   - Off Windows the new file keeps the old file's permission bits (§3.1). A settings file that holds a secret and
     was restricted to its owner would otherwise become readable by others at the next save. A kept copy gets the
     same bits.
   - On Windows, access rules set on `settings.json` itself are not carried over: the new file takes the folder's
     (§3.7). `File.Replace` would keep them, but the Jobs epic ruled it out for its other failure states, it has
     the same sharing limits as the rename, and copying the rules by hand is Windows-only code this host cannot
     run. A settings file normally has no rules of its own.
   - Off Windows a `settings.json` the process cannot open for writing is not replaced: the save fails as it does
     today (§3.1 step 3, A34). A rename needs only the folder's permission, so without the check a file its owner
     made read-only would be replaced.
   - The first read is retried like the move, three attempts in all, before the store treats the file as not read
     (§3.1). Under A32 one passing refusal at startup would otherwise cost the whole run its saves.
   - A failure while writing or flushing the temporary file fails the save and never falls back to the in-place
     write (§3.1 step 6). On a full disk the in-place write would truncate the old file.
   - A refused save reports an `IOException` whose message says why (§3.1). No public type is added.
   - The rename is retried on any `IOException` or `UnauthorizedAccessException`, three attempts in all (§3.1).
     Today's retry names two Windows error codes of an in-place open; which error Windows reports for a rename over
     a file another handle holds cannot be run on this host, so the retry does not depend on it.
   - When the rename is refused on every attempt, or the temporary file cannot be created, the store writes the
     file in place as it does today (§3.1, A3; critic finding 3). On Windows a virus scanner or the indexer can hold
     a file without delete sharing for longer than the retries, and a folder can refuse new files while the file
     itself is writable; without the fallback a save would fail where today's succeeds.
   - A save never replaces content the store could not load unless a copy of it is on disk (§3.1; critic findings
     1 and 2). That adds three cases to decision 2: a copy that could not be written is tried again by the save,
     which is refused until it succeeds (A9); a file in which one section cannot be read is kept as a copy too
     (A31); and after an I/O error on the first read every save is refused (A32), which takes register row 8 into
     this epic.
   - "Unreadable" includes valid JSON whose root is not an object (§3.1). Today that loads as an empty document
     without a warning and is overwritten by the next save.
   - The kept copy is made when the content is found unreadable, named as the job store names its copies, and a
     copy that cannot be written does not stop the load (§3.1). No copy is made of the old file beside the
     executable that the per-user route reads once: no save ever writes to it.
   - No shared helper is extracted for "temporary file, flush, rename". Core then has it in three places
     (`JsonConfigFileProvider`, the job store's `DurableJsonFile`, `SettingsStore`). The three differ (stream or
     bytes, synchronous or not, backup or not), and this epic changes neither of the other two.
   - D9 also covers one container over time: every registration invalidates the cache (§3.2). The audit named
     only the second container, but the cause is the same: the choice depends on the registrations and the cache
     ignores them.
   - `DebounceDispatcher` reads time through a `TimeProvider` passed to an internal constructor (§3.4), so its
     tests run on the suite's `ManualClock`.
   - A debounce call whose token is already cancelled returns a cancelled task and changes nothing (§3.4). The
     alternative, letting it replace and then cancel a pending action of another caller, drops work nobody asked to
     drop.
   - When the latest caller's token cancels a pending cycle, every caller of that cycle sees its task cancelled
     (§3.4). Their actions were already replaced, so nothing is left to run for them.
   - `PauseAsync`'s task completes normally when `Resume` comes first (§3.5); it is not cancelled. R65 says it
     "cannot hang", and a caller that must know reads `IsPaused`.
   - A wait whose token is already cancelled does not acknowledge the pause (§3.5): that worker is leaving, not
     pausing. It is cancelled whether or not the source is paused, as .NET's own waits are.
   - A cancelled wait completes its task the way `Resume` does, never inline on the thread that cancels (§3.5,
     A33; critic finding 7).
   - `CopyFileSafe` checks its destination before it looks for the source (§3.6), so a root or empty destination
     throws even when the source is missing.
   - CI runs once, at the epic's end: one push, with the Windows and macOS dispatch (§5). `CLAUDE.md` records the
     owner's rule of 2026-11-29, "CI runs once per epic, pushed at its end", so no early run was offered.
7. **A3, a rename the system refuses.** Asked at the spec review: write in place, fail the save, or fall back only
   when the folder takes no new file. Answer: **"Write in place (Recommended)"**. As offered: the store falls back
   to today's in-place write and logs it once; no save fails where it succeeds today, and R65's "replaced
   atomically" holds for the normal path only (§3.1 step 5).
8. **Spec review.** Answer: **"Approve and run unattended"**. The session had reached its context budget, so the
   run is started and the plan written in the next session, after a handoff.

Early CI: none

Finish: keep

Worktree: in-place

## 1. Problem

The audit confirmed six defects in the settings store, the container and three shared utilities. No commit has
touched these files since the audit's `a9f07b16d`; all six were re-read on this branch and hold. Line numbers are
this branch's.

- **D8, settings can be lost.** `SettingsStore.WriteWithRetry` (`Settings/SettingsStore.cs:234-249`) writes
  `settings.json` in place with `File.WriteAllText`. A crash during the write leaves a truncated file. The next load
  (`:166-179`) reads any unreadable file as an empty document with a warning, and the next save overwrites it. The
  same path destroys a file a person edited by hand and left with a typo.
- **D9, one container uses another's constructor.** `ServiceContainer._constructorCache` (`:25`) is static and keyed
  by type alone, while `SelectConstructor` (`:449-478`) chooses by the calling container's registrations. A second
  container that lacks a dependency gets the first container's greedier constructor and throws "Cannot resolve
  parameter". Inside one container the cache is stale as soon as a registration is added.
- **D10, a scope-wide lock around user code.** `ServiceScope.GetOrCreate` (`:613-635`) runs the factory while holding
  the scope's single lock. A constructor that waits for another thread, which resolves a different scoped service of
  the same scope, never returns. A view model built on a worker thread that calls into the UI thread is the ordinary
  way to get there.
- **D11, a debounced action is dropped.** `DebounceDispatcher<T>.DebounceAsync` (`DebounceDispatcher.cs:24-79`)
  keeps `_waitingTask` set until the action has finished. A call that arrives while the action runs replaces
  `_functToInvoke`, which nobody reads again, and returns the running task. Its action never runs. Only the first
  caller's token reaches the delay (`:49`).
- **D12, a pause that cannot end.** `PauseTokenSource.Resume` (`PauseTokenSource.cs:30-50`) never completes the task
  `PauseAsync` returned (`:53-66`), so `await PauseAsync()` hangs when `Resume` runs before a worker reaches a wait.
  `WaitForResumeAsync` (`:69-100`) takes no token, so the three waits of `InterruptionToken` that check for
  cancellation first (`InterruptionToken.cs:24-54`) do not notice a cancellation that arrives while they are
  paused. `ScriptBase.StopScript` works around this by resuming before it cancels.
- **D13, a copy that throws or does nothing.** `PathHelper.CopyFileSafe` (`Helpers/PathHelper.cs:33-46`) passes the
  empty directory part of a bare file name to `Directory.CreateDirectory`, which throws, and returns without copying
  when the destination is a root path, whose directory part is null.

## 2. Scope

In: the six fixes in `src/Darkraise/Settings`, `src/Darkraise/DependencyInjection`,
`src/Darkraise/DebounceDispatcher.cs`, `src/Darkraise/PauseToken.cs`, `src/Darkraise/PauseTokenSource.cs`,
`src/Darkraise/InterruptionToken.cs` and `src/Darkraise/Helpers/PathHelper.cs`; their tests in
`tests/Darkraise.Core.Tests`; `CHANGELOG.md` and `CLAUDE.md`.

Out:

- The cost findings on the same files: P36 (constructor metadata per transient resolve, R79) and P40
  (`InterruptionToken`'s synchronous waits start a task, R83) belong to M5 and need a baseline first. §3.2 and §3.5
  leave both as they are.
- `src/Darkraise/Jobs`, `Darkraise.Jobs.EFCore`, `src/Darkraise/Data`, `src/Darkraise/Imaging`, `Darkraise.WpfEx`.
- Every Win32UI file. Its four uses of `DebounceDispatcher` and its uses of `InterruptionToken` keep compiling and
  keep their meaning (§3.7). `FileBrowserView` still replaces its dispatcher at each flush; that is harmless and
  stays.
- The adjacent findings of register rows 7 and 9, deferred there. Row 8 is taken in by §3.1 (A32).

## 3. Design

### 3.1 Settings file (D8)

**Write.** `SaveCore` serialises as today and hands the bytes to one private routine that replaces
`WriteWithRetry`:

1. The target is `ResolvedPath`, or, when that path is a symbolic link, the file the link finally points to.
2. The bytes are the ones today's code writes: a UTF-8 byte order mark, then the indented JSON.
3. Off Windows, a target that exists is first opened for writing and closed again, without changing it. When
   that open is refused, the save fails with that exception, as today's write does for a file its owner made
   read-only; nothing below runs. On Windows the move is refused for a read-only file, and so is the fallback.
   Then a file `<target>.<32 hex digits>.tmp` is created in the target's folder (create-new, no sharing). Off
   Windows, when the target exists, the file is created with the target's permission bits and set to exactly those
   bits before the first byte is written, so the content is never readable more widely than the target was. It is
   then written and flushed to disk.
4. The temporary file is moved over the target with `File.Move(temp, target, overwrite: true)`. When the move
   throws an `IOException` or an `UnauthorizedAccessException`, it is tried again after 25 ms and after 50 ms more,
   as today's retry waits, and `SaveRefusedForTest` is called before each wait.
5. **Fallback** (decision 7). When the third move is refused too, or step 3 could not create the temporary
   file, the same bytes are written in place with one `File.WriteAllBytes(target, bytes)`, which is what the store
   does today. The first time a store falls back it logs a warning that says why.
6. A failure while writing or flushing the temporary file (a full disk, a quota, an I/O error) fails the save and
   does not fall back: an in-place write would truncate the old file for the same reason. The temporary file is
   deleted, best effort, whenever the move did not consume it. A failed save, the failed in-place write included,
   goes where it goes today: logged, then `SaveFailed`. `Save` still never throws for a failed write.

Whenever the move succeeds, a reader sees the old content or the new content, never a part of either, and a
crash leaves the old file untouched. The fallback has today's exposure and no more: it runs only where the system
refuses the rename or the folder takes no new file. A save can now fail where today's write succeeds in one case
only: the temporary file was created and could not be written, which leaves the old file whole. Two processes that
save at once each write their own temporary file; the later rename wins and the file is whole.

**What the store could not load, it does not overwrite.** A save replaces `settings.json` only when the store
loaded the file's content or a copy of what it could not load is on disk. Three cases:

- **The file is unreadable**: its text is not JSON (a zero-length file is not) or its root is not an object.
  `EnsureLoaded` reads the bytes once, loads defaults and keeps the bytes as a copy (below). The bytes are decoded
  as `File.ReadAllText(path, Encoding.UTF8)` decodes them today: a UTF-8 byte order mark is dropped, and a UTF-16
  or UTF-32 mark selects that encoding.
- **A section is unreadable**: `Materialize` gets a `JsonException` for one section (a value of the wrong type, an
  enum value this build does not know). That section loads as defaults and the others load normally, as today, and
  the file as it is on disk at that moment, which is the first `Section<T>()` for that key and can be long after
  the load, is read and kept as a copy. A file that no longer exists needs none. When that read or the copy fails,
  the store has no bytes to remember: saves are refused until a later save can read the file and write the copy.
- **The file could not be read**: an `IOException` or `UnauthorizedAccessException` on the first read of a file
  that exists, after the read was tried again after 25 ms and after 50 ms more. The store loads defaults with
  today's warning. It has nothing to copy, so every save of this store is refused. The next start reads the file
  again.

A refused save is logged and raises `SaveFailed` with an `IOException` whose message says that the file was not
read, or that its copy could not be written, and that it is not replaced.

None of this applies to the old file beside the executable that the per-user route reads once: no save writes to
it.

**The kept copy** is `settings.json.corrupted-<first 16 hex digits of the SHA-256 of the bytes>` in the folder of
`ResolvedPath`. It is written through a temporary name, so a partial copy never carries the final name, and is
skipped when a file of that name exists, so one bad file is kept once however often it is loaded. Off Windows the
copy and its temporary file are created with the permission bits of the file they copy. The warning names
the file and the copy and says what runs on defaults. When the copy cannot be written (`IOException`,
`UnauthorizedAccessException`), the warning says so and the load still completes; load never throws, as today. The
store remembers the bytes, and the next save writes the copy before it replaces anything. While the copy still
cannot be written, the save is refused.

The store never deletes a kept copy or a leftover temporary file.

### 3.2 Constructor choice (D9)

`_constructorCache` becomes an instance field of `ServiceContainer`, and the container counts its registrations:
every `Register` and `RegisterInstance` overload increments a version after it has stored the registration. A
cached choice carries the version that `SelectConstructor` read before it chose, and is used only while that is
still the container's version; otherwise the choice is made again and stored with the new version. A choice
computed while a registration arrives therefore carries the old version and is never served afterwards, and a
registration allocates nothing. Scopes use their container's cache, as they use its registrations.

What stays: the choice itself (the constructor with the most parameters that are all registered or defaulted, then
the parameterless one), its error messages, and the per-resolve `GetParameters` and `Invoke` of P36.

### 3.3 Scoped creation (D10)

`ServiceScope.GetOrCreate` takes a lock per service key, held in a dictionary of the scope, in place of the scope's
one lock: look up without a lock, take the key's lock, look up again, run the factory, store and track. This is the
shape `ResolveDescriptor` already has for singletons (`ServiceContainer.cs:287`).

- One scoped service is still created at most once per scope, and a factory that throws caches nothing.
- Factories of two different scoped services of one scope can now run at the same time. Before, the scope's lock
  ran them one after another.
- On one thread nothing changes: nested scoped resolution works, and in a cycle the re-entrant lock lets the same
  thread reach `EnterResolution`, which reports it.
- Two threads that resolve a circular graph of scoped services at the same moment can now each hold one lock and
  wait for the other. The owner accepted this (decision 3, register row 7).

### 3.4 DebounceDispatcher (D11)

The dispatcher keeps two things under its lock: the **pending cycle** (the latest function, its caller's token,
the time of the latest call and one task) and the **running action**, if any.

- A call with a token that is already cancelled returns a cancelled task and changes nothing.
- Any other call replaces the pending cycle's function, token and time, or starts a new pending cycle when there is
  none. A cycle is pending until its function has been taken to run, so a call that arrives while an action runs
  finds no pending cycle and starts one, with a new task.
- A pending cycle takes its function and runs it when two conditions hold together: the interval has passed since
  the latest call, and no action of this dispatcher is running. At that moment it stops being pending and becomes
  the running action. Two actions of one dispatcher never run at the same time, and a burst of calls during a
  running action ends in one further run of the last function.
- The cycle's task completes with the function's result, faults with its exception, or is cancelled when the
  function's own task is. Whatever the outcome, the dispatcher is ready for the next call.
- **Tokens.** While a cycle is pending, cancelling the latest caller's token ends it: the function does not run and
  the cycle's task is cancelled. Cancelling the token of a caller that a later call replaced cancels only that
  caller's own task. Each caller receives the cycle's task observed through its own token
  (`Task.WaitAsync(token)`), so callers without a cancellable token receive the same task object, as today. Once a
  function has been taken to run, the dispatcher stops it for no token. `Debounce(Action, token)` still hands its
  token to the `Task.Run` that runs the action, so an action whose token is cancelled before the thread pool starts
  it does not run, as today.
- **Token callbacks.** A callback registered on a caller's token checks under the lock that its call is still the
  latest call of the pending cycle before it ends the cycle; the callback of a replaced caller therefore does
  nothing to the cycle. A token is registered only after the call is fully recorded, and is checked once more
  after the registration, because `Register` runs the callback at once on a token cancelled in between. A
  registration is never disposed while the dispatcher's lock is held: disposing waits for a running callback, and
  that callback waits for the lock.
- **Where a function runs.** Always on a thread-pool thread, as today: never while the dispatcher's lock is held
  and never inside the caller's own `DebounceAsync` call.
- **Exceptions.** The dispatcher observes the exception of every cycle's task itself. A caller whose token was
  cancelled has left through `WaitAsync`, and a function that throws after that must not surface as an unobserved
  task exception.
- **Time.** The interval and the waits read a `TimeProvider`. The public constructors pass `TimeProvider.System`;
  an internal constructor on both classes takes one.
- `DebounceDispatcher.Debounce(Action, token)` and `DebounceAsync(Func<Task>, token)` keep their bodies and get the
  new behaviour through the generic method. Actions still run on the thread pool.

### 3.5 Pause and cancellation (D12)

**Resume completes the acknowledgement.** `Resume` takes the pending acknowledgement and its context under the lock,
clears them, and completes the task after the lock is released, through the same `Reply` the waits use. The task
`PauseAsync` returned therefore completes when a worker reaches a wait or when the source is resumed, whichever is
first. A `PauseAsync` after that starts a new pause with a new task.

**A wait takes a token.** `PauseToken` gets one public overload, `WaitForResumeAsync(CancellationToken)`, over an
internal one on the source. A token that is already cancelled gives a cancelled task at once, paused or not, and
acknowledges nothing; otherwise a source that is not paused gives a completed task, as today. While paused:

- the wait acknowledges the pause as today, and its task completes on `Resume` or is cancelled, with an
  `OperationCanceledException` that carries the token, when the token is cancelled first;
- a cancelled wait removes itself from the source's waiters, so a source that stays paused does not collect them,
  and it changes no other waiter;
- a cancelled wait's task is completed through the same `Reply` as a resumed one (the captured context, or the
  thread pool), never inside the token's callback. `CancellationTokenSource.Cancel` runs callbacks on the calling
  thread, which for `ScriptBase.StopScript` is the UI thread, and a script must not continue there;
- the callback checks under the source's lock that its waiter is still waiting; the token is registered only
  after the waiter is queued and is checked once more after the registration, so a cancellation that arrives in
  between is not missed; and no registration is disposed while that lock is held, for the reason given in §3.4.

**`InterruptionToken` passes its token.** `WaitForCancelOrPauseAsync` returns a task that is cancelled when the
token is cancelled during the pause. `WaitForCancelOrPause` throws `OperationCanceledException` then, as it already
does when the token is cancelled before the call. `Wait(milliseconds)` returns then, as it already returns without
throwing when the token is cancelled during its sleep. `WaitForResumeAsync()` on `InterruptionToken` is not
changed: its name promises a wait for the resume only, the audit's D12 does not name it, and
`WaitForCancelOrPauseAsync` is the cancellable form on the same type (A27).

The two synchronous methods keep the `Task.Run` of P40.

### 3.6 CopyFileSafe (D13)

In order:

1. A null destination throws `ArgumentNullException`. A destination that is empty, or is a root path (its
   directory part is null), throws `ArgumentException` naming the parameter.
2. A missing source returns without doing anything, as today.
3. The destination's folder is created only when the directory part is not empty, so a bare file name is copied
   into the current directory.
4. `File.Copy(source, destination, overwrite)` as today, with its exceptions.

### 3.7 Public surface and compatibility

Added: `PauseToken.WaitForResumeAsync(CancellationToken)`. Nothing public is removed or renamed, and no public type
is added, so gate 8 of `docs/dforge/gates.md` does not apply.

Behaviour that changes, each a `CHANGELOG.md` line:

- `settings.json` is replaced, not rewritten. Its identity changes at every save: a file watcher sees a rename, a
  hard link to it keeps the old content, and on Windows the new file takes the folder's inherited permissions. A
  symbolic link is written through. A file whose access rules were set on the file itself, on Windows, loses them
  to the folder's. Where the system refuses the rename (another handle on the file without delete sharing, a folder
  that takes no new file), the store writes in place as before and says so once in the log.
- A save is refused, through `SaveFailed`, while a copy of an unreadable file cannot be written, and for the whole
  run of a store whose first read of an existing `settings.json` failed with an I/O error. Before, the save
  replaced the file with defaults.
- An unreadable `settings.json`, one whose root is not a JSON object, and one with a section that cannot be
  read, is kept as `settings.json.corrupted-<hash>`. A process killed during a save can leave a `settings.json.<hex>.tmp`. The store
  removes neither.
- A save flushes to disk. On the Win32UI marshal that is on the UI thread; the plan measures one save with and
  without the flush on a real disk and records both in the register.
- A container no longer inherits another container's constructor choice, and a type resolved again after a
  registration was added can be built through a different constructor than before it.
- Factories of different scoped services of one scope can run concurrently.
- `DebounceDispatcher`: a call made while an action runs now runs its own action afterwards and returns its own
  task; a call with a cancelled token is refused at once; callers that pass a cancellable token receive a task of
  their own.
- `PauseAsync` completes when the source is resumed before any worker paused. A worker cancelled while paused is
  woken: `WaitForCancelOrPause` throws, `WaitForCancelOrPauseAsync` is cancelled, `Wait` returns.
- `CopyFileSafe` copies to a bare file name, and throws for a null, empty or root destination where it returned
  silently, also when the source is missing.

Callers were checked in every repository on this host (the framework's worktrees, darkcloud, doment, darkhold):
`DebounceDispatcher` is used only through `Debounce(Action)`, whose task is discarded, in `DarkraiseScreen` and
four Win32UI files; `CopyFileSafe` only by `ModExporter`, with a combined path; the pause waits only by Win32UI's
automation scripts. The other consuming apps are not on this host and were not checked.

### 3.8 Documentation

`CHANGELOG.md` gets the entries of §3.7. `CLAUDE.md`'s Application Settings section gains the replace, the kept
copy and the leftover temporary file, and its two statements of the size of `darkraise-core-tests` (4,220) are
brought up to the count after this epic's tests. The XML documentation of every changed member says what it now
does; `DebounceDispatcher<T>`, which has none, gets a summary that states §3.4's contract, and
`InterruptionToken.WaitForResumeAsync()` says that it does not observe cancellation and names the method that
does.

## 4. Testing

- The tests live with the existing ones in `tests/Darkraise.Core.Tests` on `Darkraise.Testing`
  (`Settings/SettingsStoreTests.cs`, `DependencyInjection/`, `DebounceDispatcherTests.cs`,
  `PauseTokenSourceTests.cs`, `InterruptionTokenSourceTests.cs`, a new `Helpers/PathHelperTests.cs`), so each runs
  under the JIT and in the NativeAOT host.
- Each of D8 to D13 has at least one regression test that is run and seen to fail on the code before its fix
  (programme spec §5): A2 and A7 for D8, A10 for D9, A12 for D10, A16 for D11, A23 and A25 for D12, A28 and A29 for D13.
  A test that would hang on the old code fails through a bounded wait instead.
- D8's interrupted write is tested two ways. A2 holds a handle opened before the save and reads the old content
  through it afterwards, which needs no seam and fails on the old code; it is skipped on Windows, where a held
  handle refuses the rename. A3 uses one new internal seam that replaces the move, to fail it once, every time, or
  with either exception type. Two more internal seams replace the creation and the writing of the temporary file
  (A3) and the read of the file (A32, and the failing read of A31's refused save). A9 makes the copy fail
  by putting a directory where the copy's name would go, which works for any user, root included; the dev host
  runs as root, so permission bits refuse nothing there.
- A28 does not change the process's current directory: it copies to a unique bare file name in whatever the
  current directory is and deletes the file afterwards.
- `DebounceDispatcher` tests run on `tests/Darkraise.Core.Tests/ManualClock.cs` through the internal constructor
  and order their assertions by signals and a recorded sequence of events, not by sleeping. None carries
  `Category=Timing`. The two existing tests keep passing unchanged.
- D10's and D12's tests release their threads through signals. Where a statement says something does not happen
  (A17, A26, A27, A33), the test first makes a later event happen that could only follow it, then checks the record.
- Symbolic links and permission bits (A5, A6) are tested on Linux and macOS and skipped on Windows. A34 is also
  skipped for a privileged process, which can open any file for writing: it is skipped on the dev host, which runs
  as root, and runs on the Linux and macOS runners.
- Win32UI is compiled on this host (`-p:EnableWindowsTargeting=true`) to prove its callers still build. Its tests
  run in the Windows dispatch (§5).

## 5. CI

A push to `feat/**` runs the core suite on `ubuntu-24.04` under the JIT and NativeAOT. Windows and macOS run only
from `ci.yml`'s dispatch inputs `windows` and `macos`; this host covers neither. Three things here differ by
system: the rename over a held file (Windows), root paths (`C:\` against `/`), and the Win32UI callers of
`DebounceDispatcher`, whose tests exist only on Windows. The plan's last task pushes the branch and dispatches
`ci.yml` with `windows=true` and `macos=true`, and reads the Settings, DependencyInjection, debounce, pause and
`PathHelper` tests in the core suite and `FileBrowserSearchDebounceTests` in the Win32UI suite. The failures the
Jobs register records as foreign (rows 11 and 12 of `docs/dforge/registers/2026-12-06-jobs-reliability.md`) are
expected in those runs and are not this epic's. The epic does not merge (`Finish: keep`); the merge gates of
`docs/dforge/gates.md` run when the programme branch merges.

## Acceptance

Settings (D8)

A1. [test, high] After `Save`, `settings.json` holds every saved section, starts with the UTF-8 byte order mark as before, and its folder holds no `settings.json.*.tmp` file.
A2. [test, neg, high] On Linux and macOS, a handle opened on `settings.json` before a save still reads the complete previous content after the save: the existing file is never truncated or rewritten.
A3. [test, confirmed] When the move over `settings.json` fails once and then succeeds, with an `IOException` or with an `UnauthorizedAccessException`, the save lands; when it fails on every attempt, or the temporary file cannot be created, the store writes the file in place: the new content lands, no temporary file is left, `SaveFailed` is not raised and one warning says the file was written in place; when the in-place write fails as well, or the temporary file was created and writing it fails, `Save` does not throw, `SaveFailed` is raised once, no temporary file is left, and in the second case `settings.json` keeps its bytes.
A4. [test, high] On Windows, a save made while a reader holds `settings.json` (read access, read sharing) lands once the reader closes within the retries (the existing test, unchanged).
A5. [test, high] On Linux and macOS, when `settings.json` is a symbolic link, after a save it is still a link and the file it points to holds the new content.
A6. [test, high] On Linux and macOS, a `settings.json` readable and writable by its owner only has the same permission bits after a save, and the copy kept of such a file when it is unreadable has those bits too.
A7. [test, high] A `settings.json` that is not JSON, is zero-length, or is JSON whose root is not an object loads as defaults without throwing; a file `settings.json.corrupted-<16 hex digits>` beside it holds its exact bytes; the warning names both files; after a save `settings.json` holds the new content and the copy is unchanged.
A8. [test, neg, high] Loading the same unreadable file twice leaves one copy; a readable file, a missing file and an unreadable old file beside the executable on the per-user route leave none, and that old file is unchanged.
A9. [test, neg, high] When the copy of an unreadable file cannot be written, the load still completes on defaults and the warning says the copy could not be kept; a save then writes nothing: `settings.json` keeps its bytes and `SaveFailed` is raised with an `IOException`; once the copy can be written, the next save writes the copy and then lands.

Constructor choice (D9)

A10. [test, neg, high] For a type with a constructor taking a dependency and a parameterless one: after a container that registers the dependency has resolved the type, a second container that does not register it resolves the type through the parameterless constructor, and in the opposite order the first-mentioned container still receives the dependency.
A11. [test, high] In one container, the type resolved before the dependency is registered is built through the parameterless constructor, and the same type resolved after the dependency is registered receives it.

Scoped creation (D10)

A12. [test, high] A scoped service whose factory waits for another thread to resolve a different, not yet created scoped service of the same scope receives that service: the other thread's resolve returns while the factory is still running.
A13. [test, neg, high] Sixteen threads that resolve one not yet created scoped service of one scope at the same moment all receive the same instance, and its factory runs once.
A14. [test, high] On one thread, a scoped service that depends on a second scoped service which depends on the first throws `InvalidOperationException` with "Circular dependency detected"; a scoped factory that throws caches nothing, so the next resolve runs it again.

DebounceDispatcher (D11)

A15. [test, high] Calls made within the interval run one function, the last one, once the interval has passed since the last call; every caller's task completes with its result, and callers that passed no cancellable token hold the same task object.
A16. [test, high] A call made while an action is running returns a task other than the running one; its function runs after the running action has ended and the interval has passed since that call, and the task completes with its result; the same holds through `Debounce(Action)`.
A17. [test, neg, high] The function of a call made while an action is running does not start before that action has ended, however long the action runs past the interval.
A18. [test, high] Several calls made while an action is running lead to one further run, of the last function.
A19. [test, high] Cancelling the latest caller's token while its cycle is pending cancels the task of every caller of that cycle and the function never runs; the next call runs normally.
A20. [test, neg, high] Cancelling the token of a caller that a later call replaced cancels that caller's task only: the later function still runs and its caller receives the result.
A21. [test, neg, high] A call whose token is already cancelled returns a cancelled task, and a pending function of an earlier call still runs.
A22. [test, high] A function that throws faults its callers' tasks with that exception, and a call made afterwards, or while it was running, still runs.

Pause and cancellation (D12)

A23. [test, high] The task of `PauseAsync` completes successfully when `Resume` is called before any worker has waited, and a `PauseAsync` after that returns a task that is not complete until a worker waits or the source is resumed.
A24. [test, high] While paused, the task of `PauseToken.WaitForResumeAsync(token)` is cancelled with an `OperationCanceledException` carrying that token when the token is cancelled, and a wait whose token is already cancelled is cancelled at once and leaves the task of `PauseAsync` incomplete; on a source that is not paused, a cancelled token still gives a cancelled task and any other token a completed one.
A25. [test, high] While paused, cancelling an `InterruptionTokenSource` cancels the task of `WaitForCancelOrPauseAsync`, makes a blocked `WaitForCancelOrPause` throw `OperationCanceledException`, and makes a blocked `Wait(5000)` return, each without a `Resume`.
A26. [test, neg, high] A cancelled wait releases no other waiter: a second wait on the same source completes only at `Resume`, which still releases every waiter that was not cancelled.
A27. [test, neg, high] `InterruptionToken.WaitForResumeAsync()` is not changed: while paused its task stays incomplete when the source is cancelled and completes at `Resume`.

CopyFileSafe (D13)

A28. [test, high] `CopyFileSafe` with a destination that is a bare file name copies the source into the current directory.
A29. [test, neg, high] `CopyFileSafe` with an empty destination or a root path throws `ArgumentException` and with a null destination `ArgumentNullException`, whether or not the source exists, and copies nothing.
A30. [test, high] `CopyFileSafe` still returns without creating anything when the source is missing, still creates the destination's missing folders, and still throws `IOException` when the destination exists and `overwrite` is false.

Added after the architecture critic

A31. [test, high] A `settings.json` in which one section cannot be read (a value of the wrong type) loads that section as defaults and the others normally, and a file `settings.json.corrupted-<16 hex digits>` holds the file's exact bytes; after a save the copy is unchanged; when the file cannot be read at that moment, a save writes nothing and raises `SaveFailed` until a later save can read it and write the copy.
A32. [test, neg, high] When `settings.json` exists and its first read fails with an I/O error on all three attempts, the store loads defaults, and every save of that store writes nothing: the file keeps its bytes and `SaveFailed` is raised with an `IOException` that says the file was not read; when the read fails once and then succeeds, the file loads normally and saves land.
A33. [test, neg, high] The continuation of `WaitForCancelOrPauseAsync` that follows a cancellation during a pause does not run inside `Cancel`: `Cancel` returns while that continuation is still blocked.

Added after the Fable review

A34. [test, neg, high] On Linux and macOS, for a process that is not privileged, a save over a `settings.json` whose write permission was removed writes nothing: the file keeps its bytes and permission bits, no temporary file is left and `SaveFailed` is raised, as before this change.

## Riskiest assumption

That replacing `settings.json` by a rename works on Windows often enough to be the normal path, in the one
situation that differs by system: another handle holds the file or the new temporary file.

- The technique itself is not new here: `JsonConfigFileProvider` has replaced configuration files with
  `File.Move(tempPath, filePath, overwrite: true)` since before the audit
  (`src/Darkraise/Configurations/JsonConfigFileProvider.cs:45`), and the job store restores files the same way
  (`src/Darkraise/Jobs/Storage/DurableJsonFile.cs:161`).
- On Linux and macOS a rename over a file that is open succeeds, and A2 rests on exactly that.
- On Windows the rename is refused while another handle without delete sharing is open. This host cannot run it,
  so neither the exception .NET raises there nor how often a scanner causes it is verified. The design does not
  depend on either: the move is retried on `IOException` and on `UnauthorizedAccessException` alike, and when it
  stays refused the store writes in place (§3.1 step 5), so the worst outcome on Windows is today's behaviour.

unverified — the plan's first task verifies it as far as this host can (A1 to A3 and A5 to A9 on Linux); the
Windows half is A4, the existing Windows-only test, read in the dispatch of the plan's last task (§5). If A4 fails
there, the change is confined to §3.1 steps 4 and 5.

## Critic findings

Architecture critic, 2026-12-07 (`.dforge/critic-2026-12-07-settings-di-utility-defects-design-report.md`):
1 Blocker, 2 High, 6 Medium, 5 Nit. The Blocker and both High findings are fixed in the design.

1. **Blocker, fixed.** When the kept copy could not be written, the next save still replaced the only copy of the
   unreadable file, and the read-error path lost the file the same way. §3.1 now has the rule "what the store
   could not load, it does not overwrite" (A9, A32), and register row 8 is in scope.
2. **High, fixed.** A section that fails to deserialise was saved over with defaults and no copy was kept. §3.1
   keeps a copy of the file then (A31).
3. **High, fixed.** On Windows a scanner or the indexer can refuse the rename for longer than the 75 ms of
   retries, so a save that works today would fail. §3.1 step 5 falls back to the in-place write (A3).
4. Medium, fixed: the permission bits were applied after the content was written. §3.1 step 3 creates the file
   with them. On Windows the file's own access rules are still lost, which §3.7 now says.
5. Medium, fixed: a save needed write permission on the folder. The fallback covers it and §3.7 lists it.
6. Medium, fixed: §3.4 and §3.5 did not say how token registrations are dropped without a deadlock. Both now
   state the rule. The stress acceptance rows the critic asked for are not added: a race test of that kind cannot
   fail deterministically, and the final review reads the two classes for the rule.
7. Medium, fixed: a cancelled wait could continue the script on the thread that called `Cancel`. §3.5 completes
   it through `Reply` (A33).
8. Medium, fixed: A9 named no way to make the copy fail on a host that runs as root. §4 names it.
9. Medium, not taken: a recovery from an unreadable file is reported only through the optional logger; the critic
   suggests a public property or event. A refused save now reaches `SaveFailed`; a load that kept its copy still
   has no report beyond the log.
10. Nit, fixed: `Debounce(Action, token)` hands its token to the inner `Task.Run`; §3.4 says so.
11. Nit, answered: A28 does not change the current directory (§4).
12. Nit, not taken: leftover `settings.json.<hex>.tmp` files are never removed (decision 6).
13. Nit, fixed: §3.3's sentence about the order of the lock and `EnterResolution`.
14. Nit, fixed: §3.2 uses a registration version in place of a new dictionary per registration.

## Review rulings

Fable, spec review round 1, 2026-12-07
(`.dforge/spec-review-2026-12-07-settings-di-utility-defects-design-1-report.md`): 24 rulings, 1 undecided, open
0 Blocker and 0 High. No second round ran.

- Decisions 1, 3, 4, 5 — the design matches each answer.
- Decision 2 — built in full; the design goes beyond it in four places, all listed in decision 6.
- Critic finding 1 (Blocker) — closed; refusing a save while the copy cannot be written stays inside decision 2.
- Critic finding 2 (High) — closed by §3.1's unreadable-section case and A31.
- Critic finding 3 (High) — the fallback closes it but leaves decision 2 as offered and R65's "replaced
  atomically"; it needs the owner (A3).
- A27 — `InterruptionToken.WaitForResumeAsync()` stays unchanged; the statement is `high`; its XML documentation
  says it does not observe cancellation (§3.8).
- A31 — a file with one unreadable section is kept as a copy; the statement is `high`; §3.1 states what happens
  when the read or the copy at that moment fails.
- A32 — after an I/O error on the first read every save of that store is refused; the statement is `high`;
  register row 8 stays in this epic.
- §3.1 steps 3, 5, 6 and A3 — a failure while writing or flushing the temporary file fails the save with no
  in-place write (applied).
- §4 and A3 — the temporary file that cannot be created needs a named mechanism: a seam on the creation (applied).
- §3.1 "The kept copy" — the copy and its temporary file take the source file's permission bits (applied, A6).
- §3.1 step 4 and §3.7 — off Windows a `settings.json` without write permission was refused before and would be
  replaced: the refusal is kept (applied, step 3 and A34).
- §3.1 "The file could not be read" — the first read is retried on the move's schedule (applied, A32).
- §3.4 and §3.5 token callbacks — the check is "still the latest call of the pending cycle", and a token is
  registered after the cycle or waiter is recorded and checked again afterwards (applied).
- §3.4 — the dispatcher observes the exception of every cycle's task (applied).
- §3.4 — a function is never invoked under the dispatcher's lock or inside the caller's own call (applied).
- Decision 6, permission bits — the Windows half was missing: added to decision 6 with its reason.
- Decision 6, no shared helper — accepted for this epic; the duplication and `JsonConfigFileProvider`'s own link
  and permission losses are register row 10, deferred.
- §3.7 `CopyFileSafe` — a null destination throws too, and all three throw even when the source is missing
  (applied).
- §3.5 — `WaitForResumeAsync(CancellationToken)` on a source that is not paused: a cancelled token gives a
  cancelled task (applied, A24).
- A9, A32 — a refused save hands `SaveFailed` an `IOException` (applied).
- §3.1 — the decode keeps today's byte order mark detection (applied).
- §3.8 — `CLAUDE.md`'s count of `darkraise-core-tests` is updated (applied).
- Acceptance statements — each can be a deterministic test; A4 runs only in the Windows dispatch, and A13 cannot
  fail on every run of wrong code, which is acceptable beside A12.

Undecided, asked at the spec review: A3, whether the store writes in place when the rename is refused. The owner
answered "Write in place" (decision 7).
