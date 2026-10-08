# Imaging Step 4-2 — Single Instance With File Forwarding Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Plan review:** 2026-10-08 — dr-superpowers:judge-opus — executability 15 / coherence 18 / coverage 17 / assumptions 13 (round 1)

**Goal:** Give Win32UI's single-instance option a way to hand a second launch's command line to the running copy, and turn it on in darkfoto so a picture opened while darkfoto is running opens in the running window, after its recovery prompt.

**Architecture:** Spec §3.3. Task 1 takes the baseline. Task 2 builds `ArgumentChannel` (a current-user named pipe carrying length-prefixed UTF-8 arguments); Task 3 gives `DarkraiseApplication` its arguments, the `ForwardArguments` option and the held-until-started dispatch; Task 4 wires the channel into startup and shutdown. Task 5 documents the framework side. Tasks 6 to 10 are darkfoto: a source-neutral batch-open status message, a launch-file queue that waits for the recovery prompt, arguments through `SmokeRunner`, the wiring in `DarkfotoApplication`, and the removal of the unwired gate and channel. Task 11 is the checkpoint with the live second-launch check.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Win32UI (Win32, NativeAOT, `GenerateDocumentationFile`), `System.IO.Pipes`, xUnit 2.9.3 under VSTest (`Darkraise.Tests`), xUnit v3 under Microsoft Testing Platform (darkfoto), csharpier at width 130, PowerShell 7, Git Bash.

**Spec:** `docs/superpowers/specs/2026-10-08-imaging-step4-design.md` — read §1.3, §2 (D-S4-4, D-S4-5, D-S4-6, D-S4-9), §3.3, §5, §6 and §9 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — Tasks 2 and 4 carry concurrency risk (risk 3) and are delegated; the other nine are self-implemented, the highest of them totalling 4.

## Global Constraints

- **Starts after 4-1 is merged.** Cut both branches only once `feat/imaging-4-1-moves` is merged to framework `master` and darkfoto `main` (CLAUDE.md: merge finished work before a new branch). Task 1 checks it.
- **Repositories and branches.** Framework: `C:/Repositories/Personal/darkraise-framework` (`FW`), a new branch `feat/imaging-4-2-single-instance` from `master`. darkfoto: `C:/Repositories/Personal/darkfoto` (`DF`), a new branch `feat/imaging-4-2-single-instance` from `main`, in place, never a worktree (darkfoto builds against the framework's working tree through `DarkraisePath`). darkraise-modder: `C:/Repositories/Personal/darkraise-modder` (`MD`), built, never changed, by Tasks 1 and 11. New files under `FW/docs/superpowers/` need `git add -f`.
- **Local commits only; the owner pushes and merges.** One conventional commit per task and repository (subject ≤ 50 characters, imperative, no period).
- **darkfoto commits name their paths:** `git -C "$DF" commit -m "…" -- <paths>`; afterwards `git -C "$DF" show --stat HEAD | grep -c '\.claude/'` prints `0`.
- **Behaviour without the option is unchanged:** an application that leaves `ForwardArguments` false starts, refuses a second launch and shuts down exactly as before; `Run()` and `RunAot()` behave as `Run([])` and `RunAot([])`.
- **Threads (spec §9, Majors).** The listener never resumes on the Win32UI synchronization context: it runs under `Task.Run` and every `await` in `ArgumentChannel` uses `ConfigureAwait(false)`. The second launch connects with the synchronous `Connect(int)`, because no pump ever runs in it. The only hop to the UI thread is one `MessageLoop.BeginInvoke` per payload.
- **Tests never create a real window handle** (CLAUDE.md). Framework tests drive `ArgumentChannel` over a real pipe and the application's internal dispatch methods on an application that never ran; darkfoto tests drive `LaunchFileOpener` and `BatchOpenStatusMessage` directly. Only Task 11's live check starts darkfoto.
- **Warnings.** Every touched project builds with zero new warnings. `src/Darkraise.Win32UI` prints pre-existing warnings: a new or changed line under `Application/ArgumentChannel.cs`, `Application/DarkraiseApplication.cs`, `Application/ApplicationConfiguration.cs` or `Core/NativeMethods.User32.cs` must not warn. Win32UI generates XML documentation, so every new public or protected member has a doc comment and every `cref` resolves unambiguously. Win32UI stays `IsAotCompatible`: no reflection, no JSON.
- **Formatting:** `csharpier format <paths>` (the standalone CLI), width 130, on every C# file a task touches before its commit.
- **Commands** (Release; explicit timeouts; never a watch mode; kill only processes you started, with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`):
  - Win32UI build: `timeout 1200 dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -E "Application[\\/](ArgumentChannel|DarkraiseApplication|ApplicationConfiguration)|NativeMethods\.User32" | awk '!s[$0]++'` from `FW`: must print nothing.
  - `Darkraise.Tests`: `timeout 1000 bash tools/test.sh --timeout 900 <substring>` from `FW`; whole suite `timeout 3900 bash tools/test.sh --timeout 3600` as a background task watched with Monitor.
  - darkfoto build: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'` from `DF`: must print nothing. App executable `DF/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe` (`--filter-class <class>` or `--filter-namespace <ns>`, one kind per call; read `| grep -aE '^\s+(total|failed):|^failed '`). App suite `bash T/app-sequence.sh`. Verification suite `DF/tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe`. GuiVerify `DF/tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe` (timeout 1800 s, desktop free). Gates from `DF`, timeout 1800 s each: `pwsh build/verify-format.ps1`, `verify-register.ps1`, `verify-licenses.ps1`, `verify-startup-path.ps1`, `verify-tolerances.ps1`, `verify-aot.ps1` — **`verify-aot.ps1` only with no darkfoto running** (spec §6: its windowed smoke would forward to a running copy and exit).
  - darkfoto app: `DF/src/Darkfoto.App/bin/Release/net10.0-windows/Darkfoto.App.exe`.
  - Modder build (build only): `pwsh -NoProfile -File scripts/build.ps1 -Repo modder` from `MD`, timeout 1500 s.
  - After any build or test run: `dotnet build-server shutdown` in the repository you built; confirm no `testhost`, `Darkraise.*Tests`, `Darkfoto.*` or `dfverify` process you started is running.
- **Scratch files** under `C:/Users/Darkraise/AppData/Local/Temp/imaging-4-2/` (`T`), never committed. **`T/app-sequence.sh`** (saved by Task 1):

  ```bash
  #!/usr/bin/env bash
  # The App suite one namespace per process, free memory checked first.
  cd C:/Repositories/Personal/darkfoto
  EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
  for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
    free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
    if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
    echo "== $ns (free $free GB)"
    timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
  done
  ```

  A green run prints `failed: 0` for every namespace. Two known flakes, neither caused by this plan: `Darkfoto.App.Tests.Desktop` inside the sequence when Windows refuses the foreground, and `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load. Rerun either alone; only a failure that repeats alone is a finding.
- **Comments:** none unless the WHY is non-obvious; never reference a task, a register row or this plan in a comment.
- **Register:** `docs/superpowers/registers/2026-10-08-imaging-step4.md`; this plan discharges row 3. Task 11 sets it with `bash C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register set`.

## Contracts

- **`ArgumentChannel`** (Task 2): `internal static class ArgumentChannel` in `FW/src/Darkraise.Win32UI/Application/ArgumentChannel.cs`, namespace `Darkraise.Win32UI.Application`: `const int MaxPayloadBytes = 1048576`; `static readonly TimeSpan ConnectTimeout` (2 s); `static readonly TimeSpan ReadTimeout` (5 s); `string PipeName(string applicationName, int sessionId)` → `$"Darkraise.{applicationName}.{sessionId}.args"`; `string PipeNameForCurrentSession(string applicationName)`; `byte[] Encode(IReadOnlyList<string> args)`; `bool TryDecode(ReadOnlySpan<byte> payload, out string[] args)`; `bool TrySend(string pipeName, IReadOnlyList<string> args, TimeSpan timeout)`; `Task ListenAsync(string pipeName, Action<string[]> onPayload, CancellationToken cancellationToken)`. Payload: little-endian `int32` count, then per argument a little-endian `int32` byte length and its UTF-8 bytes, nothing after; refused when shorter than 4 bytes, over `MaxPayloadBytes`, with a negative or impossible count or length, or with trailing bytes.
- **`DarkraiseApplication`** (Task 3): `public void Run(string[] args)` (same trimming attributes as `Run()`), `public void RunAot(string[] args)`, `public IReadOnlyList<string> Arguments { get; }` (empty until a run starts), `protected virtual void OnArgumentsForwarded(IReadOnlyList<string> args)` (never called with an empty list), `internal void ReceiveForwardedArguments(IReadOnlyList<string> args)`, `internal void ReleaseHeldForwards()`, `internal void DispatchForwardedArguments(IReadOnlyList<string> args)`.
- **`ApplicationConfiguration.ForwardArguments`** (Task 3): `public bool ForwardArguments { get; set; }`, default false, read only with `SingleInstance`.
- **`NativeMethods.AllowSetForegroundWindow(uint)`** and **`NativeMethods.ASFW_ANY`** (`uint.MaxValue`) (Task 4), internal, in `FW/src/Darkraise.Win32UI/Core/NativeMethods.User32.cs`.
- **`BatchOpenStatusMessage.For(int attempted, BatchOpenOutcome? opened, Exception? error, string noun)`** (Task 6): `public static class` in `DF/src/Darkfoto.App/Shell/BatchOpenStatusMessage.cs`, namespace `Darkfoto.App.Shell`; `DropStatusMessage.For(outcome)` returns `BatchOpenStatusMessage.For(outcome.DroppedCount, outcome.Opened, outcome.Error, "dropped files")`.
- **`LaunchFileOpener`** (Task 7): `public sealed class LaunchFileOpener(Func<IReadOnlyList<string>, Task> open)` in `DF/src/Darkfoto.App/Shell/LaunchFileOpener.cs`: `static IReadOnlyList<string> PathsFrom(IReadOnlyList<string> args)` (drops arguments beginning with `--`), `Task ReceiveAsync(IReadOnlyList<string> args)`, `Task ReadyAsync(IReadOnlyList<string> commandLine)`, `bool IsReady { get; }`.
- **darkfoto's entry** (Task 8): `SmokeRunner.Run(string[] args, TextWriter stdout, Func<string[], int>? interactive = null)`; `DarkfotoApplication.RunInteractive(string[] args)`.
- **The checkpoint note** (Task 11): `FW/docs/superpowers/notes/2026-10-08-imaging-4-2-checkpoint.md`; the baseline (Task 1): `T/baseline.md`; the live check's script and captures: `T/live-check.ps1`, `T/after-forward.png`, `T/after-raise.png`.

## Assumptions (evidence)

- **Startup order** (`FW/src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`, read 2026-10-08): `MessageLoop.Initialize()` at `:59`, the container at `:67`, `Configure(config)` at `:75-76`, the guard at `:79-89`, `OnStarted(rootWindow)` at `:156`, the message loop under `try` at `:160-163`, teardown in `finally` ending `D2DFactoryManager.Shutdown(); instanceGuard?.Dispose();` at `:181-182`. The second launch's exit path does not dispose the container today.
- **`MessageLoop.BeginInvoke` posts from any thread once `Initialize` has run, and nested and modal pumps drain it** (`MessageLoop.cs:180-185`, `:229-231`); `MessageLoop.ProcessInvokeQueue()` is internal for tests (`:296`).
- **`Window.Activate()`** restores a minimised window, shows it, sets `Visible = true` and calls `SetForegroundWindow`, and does nothing without a handle (`Controls/Window.cs:578-585`). `WindowShowMode` is in `Darkraise.Win32UI.Controls` (`Controls/WindowShowMode.cs:1`); the root's mode is `ApplicationConfiguration.RootWindowShowMode` (`ApplicationConfiguration.cs:73`).
- **Win32UI P/Invokes use `LibraryImport` in `internal static partial class NativeMethods`** (`Core/NativeMethods.User32.cs:5`, `:110-112`); `AllowSetForegroundWindow` is not declared (`rg AllowSetForegroundWindow FW/src` is empty, 2026-10-08).
- **Win32UI generates XML documentation** (`Darkraise.Win32UI.csproj:13`), so `<see cref="Run"/>` becomes ambiguous once `Run(string[])` exists; Task 3 rewrites those crefs as `Run()`.
- **Framework application tests construct an application subclass without running it** and call its internal methods (`FW/tests/Darkraise.Tests/Win32UI/ApplicationExceptionHandlingTests.cs:10-60`).
- **`NamedPipeClientStream.Connect(int)` waits for a server that does not exist yet until the timeout**, which the pipe tests rely on when the listener has not created its server instance; .NET documents `Connect(Int32)` as waiting for the server within the timeout (learn.microsoft.com, `NamedPipeClientStream.Connect(Int32)`). unverified on this machine — Task 2's round-trip test verifies it.
- **darkfoto's shell already exposes what the open needs:** `ShellComposition.OpenRouter` (`DF/src/Darkfoto.App/Shell/ShellComposition.cs:90`) and `ShellWindow.StatusModel` with a settable `Message` (`ShellWindowBuilder.cs:53`, `StatusBarViewModel.cs:64`), so the spec's "ShellWindow exposes the status write" needs no new member.
- **The drop's catch is the model:** `DropController.RouteCoreAsync` catches every exception from `OpenManyAsync` and reports it (`DropController.cs:321-337`), because it is the top of its call stack; the launch-file open is too.
- **`DarkfotoApplication.OnStarted` ends with `_ = ShowRecoveryPromptAsync(composition, rootWindow, reportError);`** (`DarkfotoApplication.cs:175`) under a four-line comment (`:171-174`), and `RecoveryPromptLauncher.RunAsync` never faults (`StartupTests.cs`, the scan-failure fact before `:129`).
- **The window title names the active document** (`WindowTitle.For`, `DF/src/Darkfoto.App/Shell/WindowTitle.cs`: `"{fileName} — darkfoto"`), which Task 11's live check reads.
- **The live check writes to the owner's real darkfoto profile:** the opened picture joins the recent files (`DiagnosticsBootstrap.DefaultRoot()` is `%APPDATA%/darkfoto`). Recorded in the checkpoint note; nothing else in the profile changes.
- **Names that differ from the spec:** the forwarded-arguments tests are `ForwardedArgumentsTests` (the spec says `DispatchForwardedArgumentsTests`; the class covers holding and releasing as well as dispatch), and `BatchOpenStatusMessage.For` takes `(attempted, opened, error, noun)`: a batch can fail before producing outcomes, which needs the error.
- **A handler that throws stops the drain:** if `OnArgumentsForwarded` throws, the exception reaches the dispatch exception handler and forwards still queued wait for the next one to arrive. Accepted: darkfoto's handler only queues work.
- **Only foreground-started launches carry foreground rights.** `AllowSetForegroundWindow(ASFW_ANY)` passes on only the rights the second launch has; a process started by an agent's background shell has none, so Task 11's scripted foreground lines may read `False` with correct code. Task 11 records them, and the owner's launch from the Run dialog decides.
- **Plan review round 1 scored assumptions 13 (borderline):** all four Important findings (pipe drain before close, absolute paths before forwarding, the foreground expectations of the live check, the merge check) and the Minor ones were applied, except the startup-wiring test seam, which stays a read-through plus the live check; no finding was Critical and no score was 8 or below, so no second round ran.
- **No external executor is offered:** `scripts/executors list` names only `codex`, whose gate printed `usable=false reason=plugin-not-enabled review=false lane=false` (2026-10-08).

## Task index

1. Branch and baseline
2. The argument channel
3. Arguments, the forwarding option and held dispatch
4. Forwarding in startup and shutdown
5. Framework documentation
6. A source-neutral batch-open message
7. The launch-file queue
8. Arguments through SmokeRunner
9. darkfoto turns single instance on
10. darkfoto drops its unwired gate and channel
11. Checkpoint and the live second-launch check

---

### Task 1: Branch and baseline

**Files:**
- Create: `T/app-sequence.sh`, `T/baseline.md` (scratch)

**Interfaces:**
- Consumes: nothing
- Produces: `T/baseline.md` (Contracts)

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Check 4-1 is merged and cut the branches**

```bash
FW=C:/Repositories/Personal/darkraise-framework; DF=C:/Repositories/Personal/darkfoto
git -C "$FW" merge-base --is-ancestor feat/imaging-4-1-moves master && echo "framework: 4-1 merged"
git -C "$DF" merge-base --is-ancestor feat/imaging-4-1-moves main && echo "darkfoto: 4-1 merged"
test -f "$FW/src/Darkraise/Diagnostics/CrashDump.cs" && echo "4-1 on framework master"
git -C "$FW" status --short; git -C "$DF" status --short -- src tests docs
git -C "$FW" switch -c feat/imaging-4-2-single-instance master
git -C "$DF" switch -c feat/imaging-4-2-single-instance main
```

Expected: both `merged` lines (if the owner deleted a merged branch, its `merge-base` line errors instead; then `git -C <repo> log --oneline -20` must show the 4-1 commits), the `test` prints its line, both status commands print nothing. If 4-1 is not merged, or a status prints anything, stop and ask the owner.

- [ ] **Step 2: Scratch folder and App sequence**

`mkdir -p C:/Users/Darkraise/AppData/Local/Temp/imaging-4-2`, write `T/app-sequence.sh` with the exact content in Global Constraints, and `chmod +x` it.

- [ ] **Step 3: Run the baseline**

One at a time, each as a background task watched with Monitor, recording every summary in `T/baseline.md`: `Darkraise.Tests` (whole suite), the darkfoto build then `bash T/app-sequence.sh`, the Verification suite, GuiVerify, the six darkfoto gates (`verify-aot.ps1` with no darkfoto running), and the modder build. Also run the Win32UI build with its filter (Commands) and record its output (expected empty; a pre-existing line is recorded and excluded from later checks). Record the name of every failing test, not only the counts. Also record `rg -c '\[Fact' DF/tests/Darkfoto.App.Tests/Startup/SingleInstanceGateTests.cs`.

- [ ] **Step 4: Clean up**

`dotnet build-server shutdown` in `FW` and `DF`; confirm no process you started is running.

---

### Task 2: The argument channel

**Files:**
- Create: `FW/src/Darkraise.Win32UI/Application/ArgumentChannel.cs`
- Test: `FW/tests/Darkraise.Tests/Win32UI/ArgumentChannelTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `ArgumentChannel` (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 3 = 6

- [ ] **Step 1: Write the failing tests**

Create `FW/tests/Darkraise.Tests/Win32UI/ArgumentChannelTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Darkraise.Win32UI.Application;

public class ArgumentChannelTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private static string UniquePipe() => $"darkraise-test-{Guid.NewGuid():N}";

    private static (Task Listener, CancellationTokenSource Cts) Listen(string pipe, ConcurrentQueue<string[]> received)
    {
        var cts = new CancellationTokenSource();
        var listener = Task.Run(() => ArgumentChannel.ListenAsync(pipe, received.Enqueue, cts.Token));
        return (listener, cts);
    }

    private static async Task<string[]> FirstAsync(ConcurrentQueue<string[]> received)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < Bound)
        {
            if (received.TryDequeue(out var args))
                return args;
            await Task.Delay(20);
        }
        throw new TimeoutException("No payload arrived.");
    }

    private static void SendRaw(string pipe, byte[] bytes)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)Bound.TotalMilliseconds);
            client.Write(bytes);
            client.Flush();
            client.WaitForPipeDrain();
        }
        catch (IOException)
        {
            // The listener drops an oversized payload mid-write, which breaks the pipe under the writer.
        }
    }

    [Fact]
    public void PipeName_NamesTheApplicationAndTheSession()
    {
        Assert.Equal("Darkraise.darkfoto.3.args", ArgumentChannel.PipeName("darkfoto", 3));
    }

    [Fact]
    public void EncodeThenDecode_RoundTripsPathsWithSpacesAndNonAscii()
    {
        string[] args = [@"C:\Pictures\my photo.png", @"D:\Ảnh\ảnh đẹp.jpg", ""];

        Assert.True(ArgumentChannel.TryDecode(ArgumentChannel.Encode(args), out var decoded));
        Assert.Equal(args, decoded);
    }

    [Fact]
    public void EncodeThenDecode_RoundTripsAnEmptyList()
    {
        Assert.True(ArgumentChannel.TryDecode(ArgumentChannel.Encode([]), out var decoded));
        Assert.Empty(decoded);
    }

    [Fact]
    public void Decode_RefusesMalformedPayloads()
    {
        byte[] good = ArgumentChannel.Encode(["a.png"]);
        byte[] negativeCount = BitConverter.GetBytes(-1);
        byte[] negativeLength = [.. BitConverter.GetBytes(1), .. BitConverter.GetBytes(-5)];
        byte[] pastTheEnd = [.. BitConverter.GetBytes(1), .. BitConverter.GetBytes(100), 1, 2];
        byte[] trailing = [.. good, 0];

        Assert.False(ArgumentChannel.TryDecode([], out _));
        Assert.False(ArgumentChannel.TryDecode(good.AsSpan(0, good.Length - 1), out _));
        Assert.False(ArgumentChannel.TryDecode(trailing, out _));
        Assert.False(ArgumentChannel.TryDecode(negativeCount, out _));
        Assert.False(ArgumentChannel.TryDecode(negativeLength, out _));
        Assert.False(ArgumentChannel.TryDecode(pastTheEnd, out _));
        Assert.False(ArgumentChannel.TryDecode(new byte[ArgumentChannel.MaxPayloadBytes + 1], out _));
    }

    [Fact]
    public async Task Send_ReachesTheListener()
    {
        var pipe = UniquePipe();
        var received = new ConcurrentQueue<string[]>();
        var (listener, cts) = Listen(pipe, received);
        try
        {
            Assert.True(ArgumentChannel.TrySend(pipe, [@"C:\a b\ảnh.png", "--flag"], Bound));

            Assert.Equal(new[] { @"C:\a b\ảnh.png", "--flag" }, await FirstAsync(received));
        }
        finally
        {
            cts.Cancel();
            await listener.WaitAsync(Bound);
        }
    }

    [Fact]
    public async Task AnEmptyListArrivesAsAnEmptyPayload()
    {
        var pipe = UniquePipe();
        var received = new ConcurrentQueue<string[]>();
        var (listener, cts) = Listen(pipe, received);
        try
        {
            Assert.True(ArgumentChannel.TrySend(pipe, [], Bound));

            Assert.Empty(await FirstAsync(received));
        }
        finally
        {
            cts.Cancel();
            await listener.WaitAsync(Bound);
        }
    }

    [Fact]
    public void Send_WithNothingListening_FailsWithinTheBound()
    {
        var watch = Stopwatch.StartNew();

        Assert.False(ArgumentChannel.TrySend(UniquePipe(), ["a.png"], TimeSpan.FromMilliseconds(300)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task MalformedAndOversizedPayloadsAreSkipped_AndListeningContinues()
    {
        var pipe = UniquePipe();
        var received = new ConcurrentQueue<string[]>();
        var (listener, cts) = Listen(pipe, received);
        try
        {
            SendRaw(pipe, [1, 2, 3]);
            SendRaw(pipe, new byte[ArgumentChannel.MaxPayloadBytes + 1]);
            Assert.True(ArgumentChannel.TrySend(pipe, ["good.png"], Bound));

            Assert.Equal(new[] { "good.png" }, await FirstAsync(received));
            Assert.True(received.IsEmpty);
        }
        finally
        {
            cts.Cancel();
            await listener.WaitAsync(Bound);
        }
    }

    [Fact]
    public async Task Cancelling_StopsTheListener()
    {
        var (listener, cts) = Listen(UniquePipe(), new ConcurrentQueue<string[]>());

        cts.Cancel();

        await listener.WaitAsync(Bound);
        Assert.True(listener.IsCompletedSuccessfully);
    }
}
```

- [ ] **Step 2: Run and see it fail**

`timeout 1000 bash tools/test.sh --timeout 900 ArgumentChannelTests` from `FW`. Expected: a build failure naming `ArgumentChannel` (`CS0103`).

- [ ] **Step 3: Write the channel**

Create `FW/src/Darkraise.Win32UI/Application/ArgumentChannel.cs`:

```csharp
namespace Darkraise.Win32UI.Application;

using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;

/// <summary>
/// Carries a second launch's command-line arguments to the running copy over a named pipe that only the
/// current user's processes can open. The payload is a little-endian count, then each argument as a
/// little-endian byte length and its UTF-8 bytes.
/// </summary>
internal static class ArgumentChannel
{
    internal const int MaxPayloadBytes = 1024 * 1024;

    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    // A writer that connects and never closes must not hold the only listening instance hostage.
    internal static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    // The session id keeps two users signed in to one machine from meeting on one pipe name.
    internal static string PipeName(string applicationName, int sessionId) => $"Darkraise.{applicationName}.{sessionId}.args";

    internal static string PipeNameForCurrentSession(string applicationName)
    {
        using var process = Process.GetCurrentProcess();
        return PipeName(applicationName, process.SessionId);
    }

    internal static byte[] Encode(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var parts = new byte[args.Count][];
        int total = sizeof(int);
        for (int i = 0; i < args.Count; i++)
        {
            parts[i] = Encoding.UTF8.GetBytes(args[i]);
            total += sizeof(int) + parts[i].Length;
        }

        var payload = new byte[total];
        BinaryPrimitives.WriteInt32LittleEndian(payload, args.Count);
        int offset = sizeof(int);
        foreach (byte[] part in parts)
        {
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(offset), part.Length);
            offset += sizeof(int);
            part.CopyTo(payload, offset);
            offset += part.Length;
        }
        return payload;
    }

    internal static bool TryDecode(ReadOnlySpan<byte> payload, out string[] args)
    {
        args = [];
        if (payload.Length < sizeof(int) || payload.Length > MaxPayloadBytes)
            return false;

        int count = BinaryPrimitives.ReadInt32LittleEndian(payload);
        if (count < 0 || count > (payload.Length - sizeof(int)) / sizeof(int))
            return false;

        var decoded = new string[count];
        int offset = sizeof(int);
        for (int i = 0; i < count; i++)
        {
            if (payload.Length - offset < sizeof(int))
                return false;
            int length = BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]);
            offset += sizeof(int);
            if (length < 0 || length > payload.Length - offset)
                return false;
            decoded[i] = Encoding.UTF8.GetString(payload.Slice(offset, length));
            offset += length;
        }

        if (offset != payload.Length)
            return false;
        args = decoded;
        return true;
    }

    /// <summary>
    /// Sends <paramref name="args"/> to the running copy's listener. Synchronous on purpose: a second launch
    /// never pumps messages, so a continuation posted to its synchronization context would never run. It waits
    /// for the listener to read the payload before closing: a client that writes and closes before the server
    /// has finished accepting the connection loses its bytes (the accept fails with ERROR_NO_DATA).
    /// </summary>
    internal static bool TrySend(string pipeName, IReadOnlyList<string> args, TimeSpan timeout)
    {
        byte[] payload = Encode(args);
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)timeout.TotalMilliseconds);
            client.Write(payload);
            client.Flush();
            client.WaitForPipeDrain();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Accepts one connection at a time until <paramref name="cancellationToken"/> is cancelled, handing every
    /// well-formed payload to <paramref name="onPayload"/> on a pool thread. A malformed or oversized payload, or
    /// a writer that drops mid-payload, is skipped and listening continues.
    /// </summary>
    internal static async Task ListenAsync(string pipeName, Action<string[]> onPayload, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
                );
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another user's process holds the name; this copy cannot receive forwards.
                return;
            }

            await using (server.ConfigureAwait(false))
            {
                try
                {
                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var read = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    read.CancelAfter(ReadTimeout);
                    byte[]? payload = await ReadBoundedAsync(server, read.Token).ConfigureAwait(false);
                    if (payload is not null && TryDecode(payload, out string[] args))
                        onPayload(args);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (OperationCanceledException)
                {
                    // A writer that stalled past ReadTimeout; drop it and accept the next launch.
                }
                catch (IOException)
                {
                    // A writer that disconnected mid-payload is one bad launch, not a reason to stop listening.
                }
            }
        }
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxPayloadBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
```

- [ ] **Step 4: Build clean and run the tests**

Run the Win32UI build (Commands): no output. Then `timeout 1000 bash tools/test.sh --timeout 900 ArgumentChannelTests`. Expected: 9 tests, 0 failed. Run it twice more; all three runs green (the pipe tests are timing-sensitive, and a flake here is a finding, not noise).

- [ ] **Step 5: Prove the trailing-byte check can fail**

Delete the two lines `if (offset != payload.Length)` and `return false;` near the end of `TryDecode`, run `ArgumentChannelTests` again: expected `Decode_RefusesMalformedPayloads` fails (the payload with a trailing byte is accepted). Undo the edit by hand (the file is not committed), rebuild and run: 0 failed.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Win32UI/Application/ArgumentChannel.cs tests/Darkraise.Tests/Win32UI/ArgumentChannelTests.cs
git add src/Darkraise.Win32UI/Application/ArgumentChannel.cs tests/Darkraise.Tests/Win32UI/ArgumentChannelTests.cs
git commit -m "feat(win32ui): add the argument forwarding pipe"
dotnet build-server shutdown
```

---

### Task 3: Arguments, the forwarding option and held dispatch

**Files:**
- Modify: `FW/src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`, `FW/src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs`
- Test: `FW/tests/Darkraise.Tests/Win32UI/ForwardedArgumentsTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `DarkraiseApplication` members and `ApplicationConfiguration.ForwardArguments` (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

Create `FW/tests/Darkraise.Tests/Win32UI/ForwardedArgumentsTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;

public class ForwardedArgumentsTests
{
    private sealed class RecordingApp : DarkraiseApplication
    {
        public List<string[]> Forwarded { get; } = [];

        protected override void ConfigureServices(IServiceRegistry services) { }

        protected override void OnArgumentsForwarded(IReadOnlyList<string> args) => Forwarded.Add([.. args]);
    }

    [Fact]
    public void AnApplicationThatNeverRanHasNoArguments()
    {
        Assert.Empty(new RecordingApp().Arguments);
    }

    [Fact]
    public void ForwardingIsOffByDefault()
    {
        Assert.False(new ApplicationConfiguration().ForwardArguments);
    }

    [Fact]
    public void Dispatch_WithArguments_ReachesOnArgumentsForwarded()
    {
        var app = new RecordingApp();

        app.DispatchForwardedArguments(["a.png", "b.png"]);

        Assert.Equal(new[] { new[] { "a.png", "b.png" } }, app.Forwarded);
    }

    [Fact]
    public void Dispatch_WithNoArguments_OnlyRaisesTheWindow()
    {
        var app = new RecordingApp();

        app.DispatchForwardedArguments([]);

        Assert.Empty(app.Forwarded);
    }

    [Fact]
    public void ForwardsBeforeStartup_AreHeld_ThenDispatchedInArrivalOrder()
    {
        var app = new RecordingApp();

        app.ReceiveForwardedArguments(["first.png"]);
        app.ReceiveForwardedArguments(["second.png"]);
        Assert.Empty(app.Forwarded);

        app.ReleaseHeldForwards();

        Assert.Equal(new[] { new[] { "first.png" }, new[] { "second.png" } }, app.Forwarded);
    }

    [Fact]
    public void ForwardsAfterStartup_DispatchAtOnce()
    {
        var app = new RecordingApp();
        app.ReleaseHeldForwards();

        app.ReceiveForwardedArguments(["late.png"]);

        Assert.Equal(new[] { new[] { "late.png" } }, app.Forwarded);
    }
}
```

- [ ] **Step 2: Run and see it fail**

`timeout 1000 bash tools/test.sh --timeout 900 ForwardedArgumentsTests` from `FW`. Expected: a build failure naming `Arguments`, `ForwardArguments` or `DispatchForwardedArguments`.

- [ ] **Step 3: Add the configuration option**

In `FW/src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs`, insert after the `public bool SingleInstance { get; set; }` line:

```csharp

    /// <summary>
    /// With <see cref="SingleInstance"/>, a second launch hands its command-line arguments to the running copy
    /// and exits: the running copy brings its window to the front and receives them through
    /// <c>DarkraiseApplication.OnArgumentsForwarded</c>. A second launch with no arguments only brings the window
    /// forward. Arguments travel exactly as given: a host that accepts relative paths makes them absolute
    /// before calling <c>Run(args)</c>, because the running copy's working directory is not the second launch's.
    /// Ignored without <see cref="SingleInstance"/>.
    /// </summary>
    public bool ForwardArguments { get; set; }
```

- [ ] **Step 4: Add the arguments and the held dispatch**

In `FW/src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`:

(a) After the field `private EventHandler<DispatchExceptionEventArgs>? _dispatchExceptionHandler;` add:

```csharp
    private readonly Queue<IReadOnlyList<string>> _heldForwards = new();
    private bool _forwardsReleased;
    private bool _drainingForwards;
    private Controls.Window? _forwardTarget;
    private Controls.WindowShowMode _forwardTargetShowMode;

    /// <summary>
    /// The command-line arguments the application was started with: empty for <see cref="Run()"/> and
    /// <see cref="RunAot()"/>, and before a run starts.
    /// </summary>
    public IReadOnlyList<string> Arguments { get; private set; } = [];
```

(b) Replace

```csharp
    public void Run() => RunCore(useReflectionBootstrap: true);
```

with

```csharp
    public void Run() => Run([]);

    /// <summary>Starts the application as <see cref="Run()"/> does, with <paramref name="args"/> as its
    /// <see cref="Arguments"/>.</summary>
    [RequiresUnreferencedCode("Application bootstrapping uses reflection for ViewModel/View scanning.")]
    [RequiresDynamicCode("Convention-based application bootstrapping can create runtime generic view types.")]
    public void Run(string[] args) => RunCore(useReflectionBootstrap: true, args);
```

(c) In the doc comment above `public void RunAot()`, replace `<see cref="Run"/> retains` with `<see cref="Run()"/> retains`, and replace

```csharp
    public void RunAot() => RunCore(useReflectionBootstrap: false);
```

with

```csharp
    public void RunAot() => RunAot([]);

    /// <summary>Starts the application as <see cref="RunAot()"/> does, with <paramref name="args"/> as its
    /// <see cref="Arguments"/>.</summary>
    public void RunAot(string[] args) => RunCore(useReflectionBootstrap: false, args);
```

(d) Replace `private void RunCore(bool useReflectionBootstrap)` and its first statement `Current = this;` with:

```csharp
    private void RunCore(bool useReflectionBootstrap, string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        Current = this;
        Arguments = [.. args];
```

(the method's opening brace is the one already there; keep a single `{`).

(e) Replace

```csharp
        // Post-show hook (capture harnesses, automation, etc.)
        OnStarted(rootWindow);
```

with

```csharp
        _forwardTarget = rootWindow;
        _forwardTargetShowMode = config.RootWindowShowMode;

        // Post-show hook (capture harnesses, automation, etc.)
        OnStarted(rootWindow);
        ReleaseHeldForwards();
```

(f) In the doc comments of `OnUnhandledException` and `Shutdown`, replace `<see cref="Run"/>` with `<see cref="Run()"/>`.

(g) Before `protected virtual void OnExit() { }`, add:

```csharp
    /// <summary>
    /// Called on the UI thread with the arguments a second launch forwarded
    /// (<see cref="ApplicationConfiguration.ForwardArguments"/>), after <see cref="OnStarted"/> has returned and
    /// after the root window has been brought to the front. Never called with an empty list.
    /// </summary>
    protected virtual void OnArgumentsForwarded(IReadOnlyList<string> args) { }

    // On the UI thread. Holds what arrives before OnStarted has returned, so a host never sees a forward
    // before its own startup is done.
    internal void ReceiveForwardedArguments(IReadOnlyList<string> args)
    {
        _heldForwards.Enqueue(args);
        if (_forwardsReleased)
            DrainHeldForwards();
    }

    internal void ReleaseHeldForwards()
    {
        _forwardsReleased = true;
        DrainHeldForwards();
    }

    internal void DispatchForwardedArguments(IReadOnlyList<string> args)
    {
        if (_forwardTarget is { } window && _forwardTargetShowMode != Controls.WindowShowMode.Hidden)
            window.Activate();
        if (args.Count > 0)
            OnArgumentsForwarded(args);
    }

    private void DrainHeldForwards()
    {
        // A forward that arrives while one is being handled (a nested pump inside the handler) waits its turn,
        // so forwards are handled in the order they arrived.
        if (_drainingForwards)
            return;
        _drainingForwards = true;
        try
        {
            while (_heldForwards.TryDequeue(out var next))
                DispatchForwardedArguments(next);
        }
        finally
        {
            _drainingForwards = false;
        }
    }
```

- [ ] **Step 5: Build clean and run the tests**

Win32UI build (Commands): no output. `timeout 1000 bash tools/test.sh --timeout 900 ForwardedArgumentsTests`: 6 tests, 0 failed. Then `timeout 1000 bash tools/test.sh --timeout 900 ApplicationExceptionHandlingTests` and `... SingleInstanceGuardTests`: 0 failed each.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Win32UI/Application/DarkraiseApplication.cs src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs tests/Darkraise.Tests/Win32UI/ForwardedArgumentsTests.cs
git add src/Darkraise.Win32UI/Application/DarkraiseApplication.cs src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs tests/Darkraise.Tests/Win32UI/ForwardedArgumentsTests.cs
git commit -m "feat(win32ui): hold forwarded arguments until started"
dotnet build-server shutdown
```

---

### Task 4: Forwarding in startup and shutdown

**Files:**
- Modify: `FW/src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`, `FW/src/Darkraise.Win32UI/Core/NativeMethods.User32.cs`

**Interfaces:**
- Consumes: `ArgumentChannel` (Task 2), `DarkraiseApplication` members and `ForwardArguments` (Task 3) (Contracts)
- Produces: `NativeMethods.AllowSetForegroundWindow`, `NativeMethods.ASFW_ANY` (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 3 = 6

- [ ] **Step 1: Declare AllowSetForegroundWindow**

In `FW/src/Darkraise.Win32UI/Core/NativeMethods.User32.cs`, after the `SetForegroundWindow` declaration (`internal static partial bool SetForegroundWindow(IntPtr hWnd);`), add:

```csharp

    internal const uint ASFW_ANY = uint.MaxValue;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(uint dwProcessId);
```

- [ ] **Step 2: Forward from a second launch, listen in the primary**

In `FW/src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`:

(a) After the field `private Controls.WindowShowMode _forwardTargetShowMode;` add:

```csharp
    private CancellationTokenSource? _forwardListenerCts;
    private Task? _forwardListener;
```

(b) Replace the whole guard block

```csharp
        SingleInstanceGuard? instanceGuard = null;
        if (config.SingleInstance)
        {
            instanceGuard = SingleInstanceGuard.TryAcquire($"Darkraise:{config.ApplicationName}");
            if (instanceGuard is null)
            {
                UnwireExceptionHandling();
                MessageLoop.NotifyPumpAbandoned(); // no pump will run — stop blocking marshalers waiting for one
                return; // another instance is already running
            }
        }
```

with

```csharp
        SingleInstanceGuard? instanceGuard = null;
        if (config.SingleInstance)
        {
            instanceGuard = SingleInstanceGuard.TryAcquire($"Darkraise:{config.ApplicationName}");
            if (instanceGuard is null)
            {
                if (config.ForwardArguments)
                    ForwardToPrimary(config.ApplicationName, Arguments);
                UnwireExceptionHandling();
                Container.Dispose();
                MessageLoop.NotifyPumpAbandoned(); // no pump will run — stop blocking marshalers waiting for one
                return; // another instance is already running
            }

            // Before the slower startup below, so a second launch made while this one is still coming up
            // finds a listener; what arrives is held until OnStarted has returned.
            if (config.ForwardArguments)
                StartForwardListener(config.ApplicationName);
        }
```

(c) In the `finally` block, replace

```csharp
            D2DFactoryManager.Shutdown();
            instanceGuard?.Dispose();
```

with

```csharp
            D2DFactoryManager.Shutdown();
            // Before the guard is released, so a new primary never finds a pipe a dying one still owns.
            StopForwardListener();
            instanceGuard?.Dispose();
```

(d) After the `RequestSettingsSave` method, add:

```csharp
    private static void ForwardToPrimary(string applicationName, IReadOnlyList<string> args)
    {
        // Lets the primary take the foreground when it raises its window; without it Windows' foreground
        // lock leaves that window behind whatever the person launched from.
        Core.NativeMethods.AllowSetForegroundWindow(Core.NativeMethods.ASFW_ANY);
        ArgumentChannel.TrySend(ArgumentChannel.PipeNameForCurrentSession(applicationName), args, ArgumentChannel.ConnectTimeout);
    }

    private void StartForwardListener(string applicationName)
    {
        var cts = new CancellationTokenSource();
        string pipeName = ArgumentChannel.PipeNameForCurrentSession(applicationName);
        // Task.Run keeps the listener off the Win32UI synchronization context entirely; its one way back to the
        // UI thread is the BeginInvoke.
        _forwardListener = Task.Run(
            () =>
                ArgumentChannel.ListenAsync(
                    pipeName,
                    args => MessageLoop.BeginInvoke(() => ReceiveForwardedArguments(args)),
                    cts.Token
                ),
            CancellationToken.None
        );
        _forwardListenerCts = cts;
    }

    private void StopForwardListener()
    {
        if (_forwardListenerCts is not { } cts)
            return;
        cts.Cancel();
        bool stopped;
        try
        {
            stopped = _forwardListener?.Wait(TimeSpan.FromSeconds(2)) ?? true;
        }
        catch (AggregateException)
        {
            // The listener's own failure must not take the rest of the shutdown down with it.
            stopped = true;
        }
        // A listener still unwinding keeps reading its token; disposing the source under it could throw there.
        if (stopped)
            cts.Dispose();
        _forwardListenerCts = null;
        _forwardListener = null;
    }
```

- [ ] **Step 3: Build clean**

Win32UI build (Commands): no output. Also `timeout 1200 dotnet build "Darkraise Framework.slnx" -c Release -v q -nologo 2>&1 | grep -E " error " | awk '!s[$0]++'` from `FW`: no output (every sample and consumer of `Run()`/`RunAot()` still compiles).

- [ ] **Step 4: Run the application tests**

`timeout 1000 bash tools/test.sh --timeout 900 Darkraise.Tests.Win32UI` from `FW` as a background task watched with Monitor. Expected: no failed test except one that Task 1's baseline lists by name.

- [ ] **Step 5: Review the threading by reading**

Confirm, by reading the final file, each of: the second-launch path calls nothing that awaits; `StartForwardListener` runs only after `TryAcquire` succeeded; `ReceiveForwardedArguments` is reached only through `MessageLoop.BeginInvoke`; `StopForwardListener` runs before `instanceGuard?.Dispose()`; the second-launch path disposes `Container`. Write the five confirmations, each with its line number, into `T/task4-review.md`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Win32UI/Application/DarkraiseApplication.cs src/Darkraise.Win32UI/Core/NativeMethods.User32.cs
git add src/Darkraise.Win32UI/Application/DarkraiseApplication.cs src/Darkraise.Win32UI/Core/NativeMethods.User32.cs
git commit -m "feat(win32ui): forward a second launch's arguments"
dotnet build-server shutdown
```

---

### Task 5: Framework documentation

**Files:**
- Modify: `FW/src/Darkraise.Win32UI/README.md`, `FW/CHANGELOG.md`, `FW/CLAUDE.md`

**Interfaces:**
- Consumes: `DarkraiseApplication` members and `ForwardArguments` (Contracts)
- Produces: nothing

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: README, CHANGELOG, CLAUDE.md**

In `FW/src/Darkraise.Win32UI/README.md`, under `## Highlights`, after the `- **Data binding** — …` bullet, add:

```markdown
- **Single instance** — `ApplicationConfiguration.SingleInstance` keeps one running copy; with `ForwardArguments`, a
  second launch hands its command line to it (`OnArgumentsForwarded`, after `OnStarted`) and its window comes forward.
  Start with `Run(args)` or `RunAot(args)` to make the command line available as `Arguments`.
```

In `FW/CHANGELOG.md`, append to `### Added` under `## [Unreleased]`:

```markdown
- `Darkraise.Win32UI`: `ApplicationConfiguration.ForwardArguments`. With `SingleInstance`, a second launch
  sends its arguments to the running copy over a current-user named pipe and exits; the running copy brings
  its window forward and receives them in `OnArgumentsForwarded`, never before `OnStarted` has returned.
  `Run(string[])`, `RunAot(string[])` and `Arguments` carry the command line.
```

In `FW/CLAUDE.md`, in the Win32UI section, replace the line beginning `- **Application/** - ` with:

```markdown
- **Application/** - `DarkraiseApplication` (DI, ViewModel scanning, message loop, `Run(args)`/`RunAot(args)`, single instance with argument forwarding: `SingleInstance`, `ForwardArguments`, `OnArgumentsForwarded`), `ApplicationConfiguration`, `ApplicationBootstrapper`
```

- [ ] **Step 2: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Win32UI/README.md CHANGELOG.md CLAUDE.md
git commit -m "docs(win32ui): document argument forwarding"
```

---

### Task 6: A source-neutral batch-open message

**Files:**
- Create: `DF/src/Darkfoto.App/Shell/BatchOpenStatusMessage.cs`
- Modify: `DF/src/Darkfoto.App/Shell/DropController.cs` (`DropStatusMessage.For`)
- Test: `DF/tests/Darkfoto.App.Tests/Shell/BatchOpenStatusMessageTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `BatchOpenStatusMessage.For` (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

Create `DF/tests/Darkfoto.App.Tests/Shell/BatchOpenStatusMessageTests.cs`:

```csharp
using Darkfoto.App.Shell;
using Xunit;

namespace Darkfoto.App.Tests.Shell;

public sealed class BatchOpenStatusMessageTests
{
    [Fact]
    public void AFailureBeforeAnyOutcome_NamesTheBatch()
    {
        Assert.Equal(
            "Couldn't open the files: boom",
            BatchOpenStatusMessage.For(2, null, new InvalidOperationException("boom"), "files")
        );
    }

    [Fact]
    public void NoOutcomeAndNoError_IsEmpty()
    {
        Assert.Equal("", BatchOpenStatusMessage.For(0, null, null, "files"));
    }

    [Fact]
    public void SeveralUnopenedFiles_AreCountedAgainstTheAttemptedCount()
    {
        var opened = new BatchOpenOutcome(
            [OpenOutcome.Failed(@"C:\x\a.png", new IOException("locked")), OpenOutcome.Failed(@"C:\x\b.png", new IOException("locked"))]
        );

        Assert.Equal("Couldn't open 3 of 3 files.", BatchOpenStatusMessage.For(3, opened, null, "files"));
    }

    [Fact]
    public void OneUnopenedFile_IsNamed()
    {
        var opened = new BatchOpenOutcome([OpenOutcome.Failed(@"C:\x\a.png", new IOException("locked"))]);

        Assert.Equal("Couldn't open \"a.png\": locked", BatchOpenStatusMessage.For(1, opened, null, "files"));
    }

    [Fact]
    public void TheDropWordingIsUnchanged()
    {
        var opened = new BatchOpenOutcome(
            [OpenOutcome.Failed(@"C:\x\a.png", new IOException("x")), OpenOutcome.Failed(@"C:\x\b.png", new IOException("x"))]
        );

        Assert.Equal(
            "Couldn't open 2 of 2 dropped files.",
            DropStatusMessage.For(new DropRouteOutcome(DropZone.Canvas, 2, opened, null))
        );
        Assert.Equal(
            "Couldn't open the dropped files: boom",
            DropStatusMessage.For(new DropRouteOutcome(DropZone.Canvas, 2, null, new InvalidOperationException("boom")))
        );
    }
}
```

- [ ] **Step 2: Build and see it fail**

darkfoto build without the warning filter: expected `error CS0103: The name 'BatchOpenStatusMessage' does not exist`.

- [ ] **Step 3: Extract the message**

Create `DF/src/Darkfoto.App/Shell/BatchOpenStatusMessage.cs`:

```csharp
namespace Darkfoto.App.Shell;

/// <summary>
/// The one status-bar line for files opened together — a drop, or the files a second launch handed over —
/// or <c>""</c> when nothing went wrong. Empty is a value the caller is meant to write: it resets the bar to its
/// resting text, which is what clears an earlier batch's failure once a later batch has succeeded.
/// </summary>
public static class BatchOpenStatusMessage
{
    /// <param name="attempted">How many paths the batch carried. Not recoverable from <paramref name="opened"/>:
    /// <see cref="OpenRouter.OpenManyAsync"/> stops the batch on a cancellation, so the paths after it never
    /// reach <see cref="BatchOpenOutcome.Results"/>, and reporting against the results would write those files
    /// out of existence.</param>
    /// <param name="opened">The per-file results, or null when <paramref name="error"/> says the batch produced none.</param>
    /// <param name="error">A failure the router did not report as an outcome of its own.</param>
    /// <param name="noun">What the message calls the batch, for example "dropped files".</param>
    public static string For(int attempted, BatchOpenOutcome? opened, Exception? error, string noun)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(noun);

        if (error is not null)
            return $"Couldn't open the {noun}: {error.Message}";
        if (opened is null)
            return "";

        // Split on WHETHER A DOCUMENT OPENED, which is what OpenOutcome.Workspace says, rather than on
        // OpenStatus: NeedsDevelop carries a workspace exactly when it opened, which since v0.20 is every raw
        // file a batch can reach.
        var unopened = opened.Results.Where(r => r.Workspace is null).ToArray();
        int landed = opened.Results.Count(r => r.Workspace is not null);

        int bad = attempted - landed;
        if (bad > 0)
        {
            // The named form needs the one file it names. Several bad files, or a lone cancellation that took
            // untried paths down with it, report the count instead.
            if (bad > 1 || unopened.Length != 1)
                return $"Couldn't open {bad} of {attempted} {noun}.";

            var only = unopened[0];
            string failedName = System.IO.Path.GetFileName(only.Path);
            return only.Status switch
            {
                OpenStatus.Canceled => $"Opening \"{failedName}\" was canceled.",
                _ => $"Couldn't open \"{failedName}\": {only.Error?.Message ?? "the file could not be read"}",
            };
        }

        // Everything opened. A raw file still needs saying: it arrives showing its undeveloped camera-space
        // pixels, so the person has the file but not the view that makes it look like a photograph.
        var raw = opened.Results.Where(r => r.Status == OpenStatus.NeedsDevelop && r.Workspace is not null).ToArray();
        if (raw.Length == 1)
        {
            string rawName = System.IO.Path.GetFileName(raw[0].Path);
            return $"\"{rawName}\" opened as camera RAW; choose Image ▸ Develop to develop it.";
        }
        if (raw.Length > 1)
            return $"{raw.Length} camera RAW files opened; choose Image ▸ Develop to develop them.";

        return "";
    }
}
```

In `DF/src/Darkfoto.App/Shell/DropController.cs`, replace the whole body of `public static string For(DropRouteOutcome outcome)` (from its `{` to its matching `}`, including every comment inside) with:

```csharp
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return BatchOpenStatusMessage.For(outcome.DroppedCount, outcome.Opened, outcome.Error, "dropped files");
    }
```

- [ ] **Step 4: Build clean and run**

darkfoto build with its filter (Commands): no output. Then:

```bash
cd C:/Repositories/Personal/darkfoto
EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
timeout 1800 $EXE --filter-class Darkfoto.App.Tests.Shell.BatchOpenStatusMessageTests 2>&1 | grep -aE '^\s+(total|failed):'
timeout 1800 $EXE --filter-class Darkfoto.App.Tests.Shell.DropControllerTests 2>&1 | grep -aE '^\s+(total|failed):'
```

Expected: `total: 5`, `failed: 0`; and `DropControllerTests` `failed: 0` (every drop wording is unchanged).

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
P="src/Darkfoto.App/Shell/BatchOpenStatusMessage.cs src/Darkfoto.App/Shell/DropController.cs tests/Darkfoto.App.Tests/Shell/BatchOpenStatusMessageTests.cs"
csharpier format $P
git add $P
git commit -m "refactor(shell): name a batch open's source" -- $P
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

---

### Task 7: The launch-file queue

**Files:**
- Create: `DF/src/Darkfoto.App/Shell/LaunchFileOpener.cs`
- Test: `DF/tests/Darkfoto.App.Tests/Shell/LaunchFileOpenerTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `LaunchFileOpener` (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing tests**

Create `DF/tests/Darkfoto.App.Tests/Shell/LaunchFileOpenerTests.cs`:

```csharp
using Darkfoto.App.Shell;
using Xunit;

namespace Darkfoto.App.Tests.Shell;

public sealed class LaunchFileOpenerTests
{
    private static (LaunchFileOpener Opener, List<string[]> Opened) New()
    {
        var opened = new List<string[]>();
        var opener = new LaunchFileOpener(paths =>
        {
            opened.Add([.. paths]);
            return Task.CompletedTask;
        });
        return (opener, opened);
    }

    [Fact]
    public void Switches_AreNeverPaths()
    {
        Assert.Equal(new[] { "a.png", "b.png" }, LaunchFileOpener.PathsFrom(["--verify-smoke", "a.png", "--x", "b.png"]));
    }

    [Fact]
    public async Task AForwardBeforeReady_IsHeld_ThenOpensAfterTheCommandLine()
    {
        var (opener, opened) = New();

        await opener.ReceiveAsync(["forwarded.png"]);
        Assert.Empty(opened);
        Assert.False(opener.IsReady);

        await opener.ReadyAsync(["own.png"]);

        Assert.True(opener.IsReady);
        Assert.Equal(new[] { new[] { "own.png" }, new[] { "forwarded.png" } }, opened);
    }

    [Fact]
    public async Task AForwardAfterReady_OpensAtOnce()
    {
        var (opener, opened) = New();
        await opener.ReadyAsync([]);

        await opener.ReceiveAsync(["late.png"]);

        Assert.Equal(new[] { new[] { "late.png" } }, opened);
    }

    [Fact]
    public async Task OnlySwitches_OpenNothing()
    {
        var (opener, opened) = New();

        await opener.ReadyAsync(["--verify-smoke"]);
        await opener.ReceiveAsync(["--x"]);

        Assert.Empty(opened);
    }

    [Fact]
    public async Task AForwardWhileAnOpenIsRunning_WaitsItsTurn()
    {
        var opened = new List<string>();
        var firstOpen = new TaskCompletionSource();
        var opener = new LaunchFileOpener(async paths =>
        {
            opened.Add(paths[0]);
            if (paths[0] == "first.png")
                await firstOpen.Task;
        });

        var ready = opener.ReadyAsync(["first.png"]);
        var forward = opener.ReceiveAsync(["second.png"]);
        Assert.Equal(new[] { "first.png" }, opened);

        firstOpen.SetResult();
        await ready;
        await forward;

        Assert.Equal(new[] { "first.png", "second.png" }, opened);
    }
}
```

- [ ] **Step 2: Build and see it fail**

darkfoto build without the filter: expected `CS0246` naming `LaunchFileOpener`.

- [ ] **Step 3: Write the queue**

Create `DF/src/Darkfoto.App/Shell/LaunchFileOpener.cs`:

```csharp
namespace Darkfoto.App.Shell;

/// <summary>
/// Opens the files named on the command line and the ones a second launch forwards, once the shell is ready
/// for them: the launch's own files first, then every forward in the order it arrived. Used on the UI thread
/// only.
/// </summary>
public sealed class LaunchFileOpener(Func<IReadOnlyList<string>, Task> open)
{
    private readonly Queue<IReadOnlyList<string>> _pending = new();
    private bool _draining;

    public bool IsReady { get; private set; }

    /// <summary>The arguments that name files: everything but switches, which begin with <c>--</c>.</summary>
    public static IReadOnlyList<string> PathsFrom(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return [.. args.Where(a => !a.StartsWith("--", StringComparison.Ordinal))];
    }

    /// <summary>A forwarded command line: held until <see cref="ReadyAsync"/>, opened in turn after it.</summary>
    public Task ReceiveAsync(IReadOnlyList<string> args)
    {
        var paths = PathsFrom(args);
        if (paths.Count > 0)
            _pending.Enqueue(paths);
        return IsReady ? DrainAsync() : Task.CompletedTask;
    }

    /// <summary>The shell is ready: opens <paramref name="commandLine"/>'s files, then everything held.</summary>
    public Task ReadyAsync(IReadOnlyList<string> commandLine)
    {
        var own = PathsFrom(commandLine);
        if (own.Count > 0)
        {
            var held = _pending.ToArray();
            _pending.Clear();
            _pending.Enqueue(own);
            foreach (var forward in held)
                _pending.Enqueue(forward);
        }
        IsReady = true;
        return DrainAsync();
    }

    private async Task DrainAsync()
    {
        // A forward that arrives while an open is awaited queues behind it instead of opening alongside it.
        if (_draining)
            return;
        _draining = true;
        try
        {
            while (_pending.TryDequeue(out var paths))
                await open(paths).ConfigureAwait(true);
        }
        finally
        {
            _draining = false;
        }
    }
}
```

- [ ] **Step 4: Build clean and run**

darkfoto build with its filter: no output. `--filter-class Darkfoto.App.Tests.Shell.LaunchFileOpenerTests`: `total: 5`, `failed: 0`.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
P="src/Darkfoto.App/Shell/LaunchFileOpener.cs tests/Darkfoto.App.Tests/Shell/LaunchFileOpenerTests.cs"
csharpier format $P
git add $P
git commit -m "feat(shell): queue launch files until ready" -- $P
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

---

### Task 8: Arguments through SmokeRunner

**Files:**
- Modify: `DF/src/Darkfoto.App/Program.cs`, `DF/src/Darkfoto.App/Shell/DarkfotoApplication.cs` (`RunInteractive`), `DF/tests/Darkfoto.App.Tests/SmokeArgsTests.cs`

**Interfaces:**
- Consumes: `DarkraiseApplication.RunAot(string[])` (Task 3)
- Produces: darkfoto's entry (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing test**

In `DF/tests/Darkfoto.App.Tests/SmokeArgsTests.cs`, change every `() =>` lambda passed as `SmokeRunner.Run`'s third argument to `_ =>` (two places), and add this fact after `NoArgs_RoutesToTheInteractiveShell_AndReturnsItsExitCode`:

```csharp
    [Fact]
    public void FileArguments_ReachTheInteractiveShell_AsAbsolutePaths()
    {
        var sw = new StringWriter(new StringBuilder());
        string[]? seen = null;

        SmokeRunner.Run(
            ["a.png", @"C:\x\b.png", "--flag"],
            sw,
            args =>
            {
                seen = args;
                return 0;
            }
        );

        // A second launch forwards its files to a running copy whose working directory differs.
        Assert.Equal(new[] { Path.GetFullPath("a.png"), @"C:\x\b.png", "--flag" }, seen);
    }
```

- [ ] **Step 2: Build and see it fail**

darkfoto build without the filter: expected an error converting a lambda with one parameter to `Func<int>` (`CS1593`).

- [ ] **Step 3: Pass the arguments on**

In `DF/src/Darkfoto.App/Program.cs`, change the signature `public static int Run(string[] args, TextWriter stdout, Func<int>? interactive = null)` to `public static int Run(string[] args, TextWriter stdout, Func<string[], int>? interactive = null)` and the last line `return (interactive ?? DarkfotoApplication.RunInteractive)();` to `return (interactive ?? DarkfotoApplication.RunInteractive)(AbsolutePaths(args));`, and add to `SmokeRunner`:

```csharp
    // A second launch forwards these to a running copy, whose working directory is not this one's.
    private static string[] AbsolutePaths(string[] args) =>
        [
            .. args.Select(a =>
            {
                if (a.StartsWith("--", StringComparison.Ordinal))
                    return a;
                try
                {
                    return Path.GetFullPath(a);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    return a;
                }
            }),
        ];
```

In `DF/src/Darkfoto.App/Shell/DarkfotoApplication.cs`, change `public static int RunInteractive()` to `public static int RunInteractive(string[] args)` and `new DarkfotoApplication().RunAot();` to `new DarkfotoApplication().RunAot(args);`.

- [ ] **Step 4: Build clean and run**

darkfoto build with its filter: no output. `--filter-class Darkfoto.App.Tests.SmokeArgsTests`: `failed: 0`, total one more than before. `--filter-class Darkfoto.App.Tests.Shell.CompositionRootTests`: `failed: 0`.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
P="src/Darkfoto.App/Program.cs src/Darkfoto.App/Shell/DarkfotoApplication.cs tests/Darkfoto.App.Tests/SmokeArgsTests.cs"
csharpier format $P
git add $P
git commit -m "feat(app): pass the command line to the shell" -- $P
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

---

### Task 9: darkfoto turns single instance on

**Files:**
- Modify: `DF/src/Darkfoto.App/Shell/DarkfotoApplication.cs`

**Interfaces:**
- Consumes: `ForwardArguments`, `OnArgumentsForwarded`, `Arguments` (Task 3), `BatchOpenStatusMessage.For` (Task 6), `LaunchFileOpener` (Task 7) (Contracts)
- Produces: nothing

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 2 = 4

- [ ] **Step 1: Turn the option on**

In `DF/src/Darkfoto.App/Shell/DarkfotoApplication.cs`, in `Configure`, after `config.ApplicationName = "darkfoto";` add:

```csharp
        // One running copy per signed-in user: a second launch hands its files to it and exits (FR-FILE-15).
        config.SingleInstance = true;
        config.ForwardArguments = true;
```

- [ ] **Step 2: Wait for the recovery prompt, then open launch files**

(a) After the field `private ShellWindow? _window;` add `private LaunchFileOpener? _launchFiles;`.

(b) Replace

```csharp
        // Verified startup order (task 13 pre-flight — full account in ShowRecoveryPromptAsync's doc
        // comment): the window built just above is the last thing OnStarted does today, so this call is
        // both correctly placed now and already in the slot a later gate/channel/file-open would need it
        // in once wired ahead of it.
        _ = ShowRecoveryPromptAsync(composition, rootWindow, reportError);
```

with

```csharp
        // Files named on the command line or forwarded by a second launch wait for the recovery prompt:
        // opening one under the prompt would put a document behind a question the person has not answered.
        _launchFiles = new LaunchFileOpener(OpenLaunchFilesAsync);
        _ = StartAsync(composition, rootWindow, reportError);
```

(c) Replace the doc paragraph

```csharp
    /// <para><b>Startup order, verified rather than assumed.</b> Program.Main threads no command-line
    /// arguments into <see cref="RunInteractive"/> at all, and neither
    /// <c>Darkfoto.App.Startup.SingleInstanceGate</c> nor <c>Darkfoto.App.Startup.InstanceChannel</c> is
    /// called anywhere in this assembly (<c>docs/d1-wiring-backlog.md</c> entry 7 records the gap, open
    /// since it was written). So the only thing that happens after <see cref="ShellWindowBuilder.Build"/>
    /// returns is this call: "after the gate resolves this process as primary, before any file argument
    /// opens, without a second scan for a forwarded argument" is therefore trivially satisfied today.</para>
```

with

```csharp
    /// <para><b>Startup order.</b> The framework's single-instance guard has resolved this process as the
    /// primary before <see cref="OnStarted"/> runs, so a second launch never starts a scan of its own, and
    /// <see cref="StartAsync"/> awaits this prompt before <see cref="LaunchFileOpener"/> opens any
    /// command-line or forwarded file.</para>
```

(d) In `ShowRecoveryPromptAsync`, replace the two comment lines `// _window was assigned two statements above this call site with no await in between, so it is` and `// never null here today; the check guards a future reordering rather than anything reachable now.` with `// OnStarted assigns _window before StartAsync calls this, so it is never null here today; the check` and `// guards a future reordering rather than anything reachable now.`.

(e) Before `private async Task ShowRecoveryPromptAsync(`, add:

```csharp
    private async Task StartAsync(ShellComposition composition, Window rootWindow, Action<string> reportError)
    {
        await ShowRecoveryPromptAsync(composition, rootWindow, reportError).ConfigureAwait(true);
        if (_launchFiles is { } launchFiles)
            await launchFiles.ReadyAsync(Arguments).ConfigureAwait(true);
    }

    protected override void OnArgumentsForwarded(IReadOnlyList<string> args) => _ = _launchFiles?.ReceiveAsync(args);

    private async Task OpenLaunchFilesAsync(IReadOnlyList<string> paths)
    {
        if (_composition is not { } composition || _window is not { } window)
            return;

        BatchOpenOutcome? opened = null;
        Exception? error = null;
        try
        {
            opened = await composition.OpenRouter.OpenManyAsync(paths).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // The top of this open's call stack, as a drop's is: an exception let go here reaches nothing.
            error = ex;
        }
        window.StatusModel.Message = BatchOpenStatusMessage.For(paths.Count, opened, error, "files");
    }
```

- [ ] **Step 3: Build clean and run the shell and startup tests**

darkfoto build with its filter: no output. Then `--filter-namespace Darkfoto.App.Tests.Shell` and `--filter-namespace Darkfoto.App.Tests.Startup`: `failed: 0` each.

- [ ] **Step 4: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.App/Shell/DarkfotoApplication.cs
git commit -m "feat(app): open forwarded files after recovery" -- src/Darkfoto.App/Shell/DarkfotoApplication.cs
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

---

### Task 10: darkfoto drops its unwired gate and channel

**Files:**
- Delete: `DF/src/Darkfoto.App/Startup/SingleInstanceGate.cs`, `DF/src/Darkfoto.App/Startup/InstanceChannel.cs`, `DF/src/Darkfoto.App/Startup/StartupJsonContext.cs`, `DF/tests/Darkfoto.App.Tests/Startup/SingleInstanceGateTests.cs`
- Modify: `DF/tests/Darkfoto.App.Tests/Shell/StartupTests.cs:129-133`, `DF/docs/d1-wiring-backlog.md` (entry 7), `DF/CHANGELOG.md`

**Interfaces:**
- Consumes: darkfoto after Task 9
- Produces: nothing

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Delete**

```bash
cd C:/Repositories/Personal/darkfoto
rg -n 'SingleInstanceGate|InstanceChannel|StartupJsonContext' src tests --path-separator // -g '*.cs' | rg -v 'Startup/(SingleInstanceGate|InstanceChannel|StartupJsonContext)\.cs|SingleInstanceGateTests\.cs'
git rm -q src/Darkfoto.App/Startup/SingleInstanceGate.cs src/Darkfoto.App/Startup/InstanceChannel.cs src/Darkfoto.App/Startup/StartupJsonContext.cs tests/Darkfoto.App.Tests/Startup/SingleInstanceGateTests.cs
```

Expected: the `rg` prints only the comment lines in `StartupTests.cs` (rewritten in Step 2) and nothing in code.

- [ ] **Step 2: Update the comment, the backlog and the CHANGELOG**

In `DF/tests/Darkfoto.App.Tests/Shell/StartupTests.cs`, replace the five comment lines beginning `// NOT reachable from this suite, and left for Task 16's on-screen check` with:

```csharp
    // A second launch never scans: the framework's single-instance guard turns it away before startup.
    // A forwarded file waits for the prompt: LaunchFileOpenerTests pins the queue, and the live
    // second-launch check covers the wiring.
```

In `DF/docs/d1-wiring-backlog.md`, after the line `scoping (needs a two-user session) and abandoned-mutex recovery (needs a killed primary and a relaunch).` add a blank line and:

```markdown
> **Note added 2026-10-08, at imaging step 4-2.** Resolved. Single instance now comes from the framework
> (`ApplicationConfiguration.SingleInstance` and `ForwardArguments`: a named semaphore and a current-user pipe),
> and `SingleInstanceGate` and `InstanceChannel` are deleted. A second launch hands its files to the running
> copy, which opens them after the recovery prompt (`LaunchFileOpener`). The `Local\` scoping and a killed
> primary's relaunch are still verified only by hand.
```

In `DF/CHANGELOG.md`, insert immediately before the line `## v0.35` (with a blank line after it):

```markdown
Opening a picture while darkfoto is already running opens it in the running window instead of starting a
second copy, and brings that window to the front. If darkfoto is still asking whether to recover your last
session, the picture opens once you have answered.
```

- [ ] **Step 3: Build clean and run**

darkfoto build with its filter: no output. `--filter-namespace Darkfoto.App.Tests.Startup` and `--filter-class Darkfoto.App.Tests.Shell.StartupTests`: `failed: 0` each; the Startup total is the baseline's minus the `SingleInstanceGateTests` count recorded in Task 1.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.App.Tests/Shell/StartupTests.cs
git commit -m "chore(startup): drop the unwired single instance" -- src/Darkfoto.App/Startup/SingleInstanceGate.cs src/Darkfoto.App/Startup/InstanceChannel.cs src/Darkfoto.App/Startup/StartupJsonContext.cs tests/Darkfoto.App.Tests/Startup/SingleInstanceGateTests.cs tests/Darkfoto.App.Tests/Shell/StartupTests.cs docs/d1-wiring-backlog.md CHANGELOG.md
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

---

### Task 11: Checkpoint and the live second-launch check

**Files:**
- Create: `T/live-check.ps1` (scratch), `FW/docs/superpowers/notes/2026-10-08-imaging-4-2-checkpoint.md`
- Modify: `FW/docs/superpowers/registers/2026-10-08-imaging-step4.md` (row 3)

**Interfaces:**
- Consumes: `T/baseline.md` and every earlier task (Contracts)
- Produces: the checkpoint note (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: The live check**

Close every running darkfoto first (`pwsh -NoProfile -Command "Get-Process Darkfoto.App -ErrorAction SilentlyContinue"` prints nothing; if one is running, ask the owner to close it). Build darkfoto (Commands). Copy `FW/tests/Darkraise.Imaging.Tests/assets/verification/golden/blend-modes/inputs/source.png` to `T/forwarded.png`. Write `T/live-check.ps1`:

```powershell
$ErrorActionPreference = 'Stop'
$T = 'C:/Users/Darkraise/AppData/Local/Temp/imaging-4-2'
$exe = 'C:/Repositories/Personal/darkfoto/src/Darkfoto.App/bin/Release/net10.0-windows/Darkfoto.App.exe'
Add-Type -Namespace W -Name U -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
'@
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
function Shot([string]$name) {
    $b = [Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
    $bmp.Save("$T/$name.png"); $g.Dispose(); $bmp.Dispose()
}
function WaitFor([scriptblock]$cond, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while (-not (& $cond) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    & $cond
}

$primary = Start-Process $exe -PassThru
"primary pid $($primary.Id)"
[void]$primary.WaitForInputIdle(30000)
[void](WaitFor { $primary.Refresh(); $primary.MainWindowHandle -ne 0 } 30)
"If a recovery prompt is showing, answer it now; the check waits up to 60 s for the title to change."

$second = Start-Process $exe -ArgumentList "`"$T/forwarded.png`"" -PassThru
"second exited: $($second.WaitForExit(10000)) code $($second.ExitCode)"
"title shows the file: $(WaitFor { $primary.Refresh(); $primary.MainWindowTitle -like 'forwarded.png*' } 60)"
"title: $($primary.MainWindowTitle)"
"foreground is primary: $([W.U]::GetForegroundWindow() -eq $primary.MainWindowHandle)"
Shot 'after-forward'

[void][W.U]::ShowWindow($primary.MainWindowHandle, 6) # SW_MINIMIZE
Start-Sleep -Milliseconds 500
$third = Start-Process $exe -PassThru
"no-argument launch exited: $($third.WaitForExit(10000)) code $($third.ExitCode)"
"primary restored: $(WaitFor { -not [W.U]::IsIconic($primary.MainWindowHandle) } 10)"
"foreground is primary: $([W.U]::GetForegroundWindow() -eq $primary.MainWindowHandle)"
Shot 'after-raise'

Stop-Process -Id $primary.Id -Force
"primary stopped"
```

If darkfoto shows a recovery prompt at its first start, ask the owner to answer it; the script waits 60 s for the title. Run it: `timeout 300 pwsh -NoProfile -File C:/Users/Darkraise/AppData/Local/Temp/imaging-4-2/live-check.ps1`. Expected lines: `second exited: True code 0`, `title shows the file: True`, a title `forwarded.png — darkfoto`, `no-argument launch exited: True code 0`, `primary restored: True`, `primary stopped`; a `False` on any of these is a finding. The two `foreground is primary` lines are recorded but not judged here (Assumptions: a process this shell starts has no foreground rights to pass on). Open `T/after-forward.png` and `T/after-raise.png` with the Read tool and describe what each shows. Confirm afterwards that no `Darkfoto.App` process is running.

Then ask the owner for one launch by hand: with darkfoto running and another window in front, press Win+R and run `C:\Repositories\Personal\darkfoto\src\Darkfoto.App\bin\Release\net10.0-windows\Darkfoto.App.exe C:\Users\Darkraise\AppData\Local\Temp\imaging-4-2\forwarded.png`, and report whether the running darkfoto came to the front with the picture open. Record the answer verbatim in the note; a "no" is a finding.

- [ ] **Step 2: Suites and gates**

With no darkfoto running, run Task 1 Step 3's list again the same way and record each result beside its baseline. Expected: `Darkraise.Tests` +15 (9 channel, 6 forwarding), failed unchanged; the App sequence `+5` (batch message) `+5` (launch queue) `+1` (smoke arguments) `−` the `SingleInstanceGateTests` count, failed unchanged; Verification, GuiVerify and the six gates as at baseline; the modder builds.

- [ ] **Step 3: Write the checkpoint note**

Create `FW/docs/superpowers/notes/2026-10-08-imaging-4-2-checkpoint.md` with: the branches and heads in `FW` and `DF`; the live check's output verbatim and the two screenshots' paths with what each shows; the baseline-versus-now table; the fact accounting of Step 2; Task 4's five confirmations from `T/task4-review.md`; the note that the live check added `forwarded.png` to the owner's darkfoto recent files; any finding with its evidence; and "Merge order on the owner's 'merge it': framework first, then darkfoto."

- [ ] **Step 4: Close the register row**

```bash
cd C:/Repositories/Personal/darkraise-framework
R=docs/superpowers/registers/2026-10-08-imaging-step4.md; S=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts
bash $S/register set $R 3 done --note "4-2: Win32UI ForwardArguments, OnArgumentsForwarded, Run(args); darkfoto single instance with LaunchFileOpener; live check in notes/2026-10-08-imaging-4-2-checkpoint.md"
bash $S/register check $R
```

If the live check or a suite found a regression the plan caused, leave the row at `planned` and record the finding instead.

- [ ] **Step 5: Commit and clean up**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -f docs/superpowers/notes/2026-10-08-imaging-4-2-checkpoint.md docs/superpowers/registers/2026-10-08-imaging-step4.md
git commit -m "docs(imaging): record the 4-2 checkpoint"
dotnet build-server shutdown
```

Confirm no process you started is running (`pwsh -NoProfile -File tools/orphans.ps1` lists none of yours, and no `Darkfoto.App` is left).
