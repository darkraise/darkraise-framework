# Closeout plan 1: the frame analysis worker Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move the editor's per-frame histogram and clip measurement off the render lane onto one dedicated worker, measuring only frames the canvas shows, and gate the 2 ms timing test to the reference machine.

**Architecture:** `ViewportFramePump` stops measuring in the engine callback. Its drain asks the canvas whether a frame is now shown (`ApplyFrame` returns bool); for a shown frame it copies the pixels into an `ArrayPool` buffer, keeps the job in a latest-wins slot and dispatches a run to a `FrameAnalysisWorker` thread (at most one run is pending; a run stops being pending when it takes its job, so one can be pending while another measures, and the single worker thread runs them in turn), which measures and posts the result back to the UI thread for `PublishAnalysis`. The hardware fingerprint moves into the portable `Darkraise.Imaging.Testing` with a `ReferenceMachine` constant, so the 2 ms test can skip by name off the reference machine.

**Tech Stack:** .NET 10, C# latest, xUnit v3 on Microsoft Testing Platform, `tools/test.sh`, `tools/build.sh`, `csharpier`.

**Spec:** docs/superpowers/specs/2026-10-18-framework-closeout-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the repo's standing rule and spec section 13 execute every closeout plan subagent-driven; three of seven tasks are heavy, two of them concurrency.

**Plan review:** 2026-10-18 — dr-superpowers:judge-opus — executability 16 / coherence 18 / coverage 17 / assumptions 16 (round 1)

**Parallelism:** sequential — the spec's execution strategy is sequential: `tools/test.sh` and `tools/capture.sh` kill each other's runs, and Tasks 5 and 6 edit the canvas files in turn.

## Global Constraints

- Target `net10.0` for `Darkraise.Imaging.Testing` (portable: no P/Invoke, no Windows-only API, `IsAotCompatible` stays true); the editor and its tests stay as they are.
- `TreatWarningsAsErrors` with `AnalysisLevel=latest-recommended` is on in `Darkraise.Imaging.Editor`, `Darkraise.Imaging.Testing` and `Darkraise.Imaging.Benchmarks`: a task adds no warning, and none is suppressed.
- No test creates a real window or popup HWND (`CLAUDE.md`, Testing and Build Gotchas).
- No file in `../darkfoto` or `../darkraise-modder` is edited. Building darkfoto to verify (Task 1) writes only its `bin`/`obj`.
- Build and test through `tools/build.sh` and `tools/test.sh`; they shut the build servers down. Any raw `dotnet` command is followed by `dotnet build-server shutdown`.
- Timing tests are Release figures: run them with `-c Release`. Debug runs skip them.
- Format every changed `.cs` file with `csharpier format <files>` (the standalone CLI, not `dotnet csharpier`) before committing.
- Commits are local, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period), one per task, no push. Files under `docs/superpowers/` are git-ignored: add new ones with `git add -f`.
- A test that reads an analysis result from a canvas sets `CanvasControl.AnalyseOnForTest` so the run happens on the test's thread; only `FrameAnalysisWorkerTests` and the tests in `FrameAnalysisDeliveryTests` that say so use a real worker thread, and they dispose it.
- Comments follow the repository: explain why, never what; keep existing comments unless the code they describe changes.

## Contracts

- **`HardwareFingerprint`** (Task 1) — `tests/Darkraise.Imaging.Testing/HardwareFingerprint.cs`, namespace `Darkraise.Imaging.Testing`: `public sealed class HardwareFingerprint` with `string CpuBrand`, `long RamBytes`, `int OsBuild`, `static HardwareFingerprint Current()`, `bool Matches(ReferenceFingerprint reference)`, `string Describe()`. Same members as today's `Darkraise.Imaging.Benchmarks.HardwareFingerprint`.
- **`ReferenceFingerprint`** (Task 1) — same file and namespace: `public readonly record struct ReferenceFingerprint(string CpuBrandRegex, long MinRamBytes, int MinOsBuild)`, moved unchanged from `tests/Darkraise.Imaging.Benchmarks/BenchmarkTargets.cs`.
- **`ReferenceMachine`** (Task 2) — `tests/Darkraise.Imaging.Testing/ReferenceMachine.cs`, namespace `Darkraise.Imaging.Testing`: `public static class ReferenceMachine` with `static ReferenceFingerprint Fingerprint { get; }` equal to `new("Ryzen 7 5800X|Core.* i7-12700", 34_359_738_368, 22631)`, `static bool IsCurrent { get; }`, `static string SkipReason { get; }`.
- **Timing collection** (Task 3) — `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs`: `[CollectionDefinition(Name, DisableParallelization = true)] public sealed class FrameAnalysisTimingCollection { public const string Name = "FrameAnalysisTiming"; }` and `[Collection(FrameAnalysisTimingCollection.Name)] public sealed class FrameAnalysisTimingTests` with `private const int Width = 1920`, `private const int Height = 1080`, `private static bool IsDebugBuild`.
- **`FrameAnalysisWorker`** (Task 4) — `src/Darkraise.Imaging.Editor/Canvas/FrameAnalysisWorker.cs`, namespace `Darkraise.Imaging.Editor.Canvas`: `internal sealed class FrameAnalysisWorker : IDisposable` with `public const string ThreadName = "Darkraise frame analysis"`, `public FrameAnalysisWorker()`, `public void Post(Action work)`, `public void Dispose()`, `internal bool IsRunningForTest { get; }`.
- **`CanvasControl.ApplyFrame`** (Task 5) — `private bool ApplyFrame(IFramePayload payload, RectI dirty)`: true exactly where it published the analysis before (no bitmap yet; uploaded; upload threw `DrawingBackendException`), false where it dropped it (withheld by the compare capture; `UploadRegion` refused).
- **`CanvasControl.AnalyseOnForTest`** (Task 5 declares it as an auto-property; Task 6 makes it forward to the pump) — `internal Action<Action>? AnalyseOnForTest { get; set; }`: null runs analyses on the pump's worker.
- **`ViewportFramePump`** (Task 6) — `src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs`:
  - `ViewportFramePump(IFrameSource source, Action<IFramePayload, RectI> uiApply, Action<Action>? post = null)` (unchanged; every frame counts as shown, nothing is measured).
  - `ViewportFramePump(IFrameSource source, Func<IFramePayload, RectI, bool> uiApply, Action<FrameAnalysisResult>? uiAnalysis, Action<Action>? post = null)` (replaces the `Action<IFramePayload, RectI, FrameAnalysisResult?>` constructor).
  - `FrameAnalysisRequest Analysis { get; set; }`, `internal Action<Action>? AnalyseOnForTest { get; set; }`, `internal Action? AnalysingForTest { get; set; }`, `internal int ResultsCreatedForTest`, `internal int BuffersOutstandingForTest`, `internal int SparesForTest`, `internal void Recycle(FrameAnalysisResult result)`, `void Dispose()`.
  - Removed: the three-argument callback constructor, `MeasuredForTest`.
- **Commit subjects** (Task 7 finds the commits by them): Task 1 `refactor(testing): move HardwareFingerprint`, Task 3 `test(canvas): gate the 2 ms test by machine`, Task 6 `perf(canvas): measure frames on a worker thread`.

## Assumptions (evidence)

- Step 1 of spec section 8 is already measured: the 2 ms test alone in Release took a best of nine of 4.47 ms on 2026-10-18 (`.superpowers/run/test-editor-20261018-194340.log`), so no regression row is needed and this plan does not re-measure it.
- darkfoto keeps building after the move: both callers already import the target namespace (`../darkfoto/tests/Darkfoto.Benchmarks/DfverifyProgram.cs:16` and `Spikes/SpikeApplication.cs:2` read `using Darkraise.Imaging.Testing;`), and darkfoto reaches that assembly through `Darkfoto.Verification.Core` (`tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj:11` comment). Unverified by a build — Task 1 verifies it.
- `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes` equals kernel32's `ullTotalPhys` and is populated before any collection: a file-based app printed `collections=0 gcTotal=17159335936` and `ullTotalPhys=17159335936` on this machine, 2026-10-18.
- `MessageLoop.BeginInvoke` may be called from a thread other than the UI thread: the pump's engine-thread callback already posts through it (`src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs:124`).
- The editor tests reach `Darkraise.Imaging.Testing` through the transitive reference of `Darkraise.Imaging.Editor.Testing` (`tests/Darkraise.Imaging.Editor.Testing/Darkraise.Imaging.Editor.Testing.csproj:15`), and four editor test files already import it (for example `tests/Darkraise.Imaging.Editor.Tests/WindowsTestBackends.cs`).
- darkfoto's build honours `-p:DarkraisePath` and otherwise defaults to this checkout (`../darkfoto/Directory.Build.props:23-25`), so Task 1 Step 6 builds darkfoto against this branch.
- Execution starts from a clean worktree: the spec's revision 3, this plan and register row 1's `planned` state are committed at the handoff before Task 1, so Task 7's `git add -f` adds only its own edits.
- `EditorTestHost` posts synchronously: `DevelopClippingSwitchTests.AnAnalysedFrame_LightsTheHighlightTriangle` asserts right after one `Emit` (`tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopClippingSwitchTests.cs:170-173`).
- `ApplyFrame`'s publish and drop points are the ones listed under Contracts (`src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs:2117-2154`, master `44b9b906`).
- The Execution line names `subagent` although only three of seven tasks are heavy, which `plan-lint` may dispute: `CLAUDE.md` ("Plans are executed subagent-driven") and spec section 13 require it.

## Task index

1. Move the hardware fingerprint into Darkraise.Imaging.Testing
2. Pin the reference machine as a constant
3. Run the 2 ms test alone and only on the reference machine
4. The frame analysis worker thread
5. ApplyFrame reports whether a frame is shown
6. Measure shown frames on the worker
7. Close the register rows

---

### Task 1: Move the hardware fingerprint into Darkraise.Imaging.Testing

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/HardwareFingerprint.cs`
- Delete: `tests/Darkraise.Imaging.Benchmarks/HardwareFingerprint.cs`
- Modify: `tests/Darkraise.Imaging.Benchmarks/BenchmarkTargets.cs:8` (the `ReferenceFingerprint` record moves out)
- Modify: `tests/Darkraise.Imaging.Benchmarks/BenchmarkHarness.cs:1`, `tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs:1-2`, `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkHarnessTests.cs:1` (a `using`)
- Test: `tests/Darkraise.Tests/Imaging/Verification/HardwareFingerprintTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `HardwareFingerprint` and `ReferenceFingerprint` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing portable test**

Create `tests/Darkraise.Tests/Imaging/Verification/HardwareFingerprintTests.cs`:

```csharp
using System.Reflection;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Tests.Verification;

[Portable]
public sealed class HardwareFingerprintTests
{
    [Fact]
    public void TheCurrentMachine_ReportsItsMemoryAndProcessor()
    {
        var current = HardwareFingerprint.Current();

        Assert.True(current.RamBytes > 0, current.Describe());
        Assert.NotEmpty(current.CpuBrand);
    }

    [Fact]
    public void AReferenceNoMachineReaches_DoesNotMatch()
    {
        Assert.False(HardwareFingerprint.Current().Matches(new ReferenceFingerprint(".*", long.MaxValue, 0)));
    }

    [Fact]
    public void TheTestingAssembly_DeclaresNoPlatformInvokeMethods()
    {
        const BindingFlags everyMethod =
            BindingFlags.DeclaredOnly
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance;

        string[] offenders = typeof(HardwareFingerprint)
            .Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(everyMethod).Select(method => (type, method)))
            .Where(pair => (pair.method.Attributes & MethodAttributes.PinvokeImpl) != 0)
            .Select(pair => $"{pair.type.FullName}.{pair.method.Name}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            offenders.Length == 0,
            "Darkraise.Imaging.Testing loads on Linux and macOS; these methods call native code:\n" + string.Join("\n", offenders)
        );
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `tools/test.sh --project core HardwareFingerprintTests`
Expected: FAIL at build: `CS0246` (or `CS0103`) for `HardwareFingerprint` and `ReferenceFingerprint`, which `Darkraise.Imaging.Testing` does not have yet.

- [ ] **Step 3: Move the types**

Create `tests/Darkraise.Imaging.Testing/HardwareFingerprint.cs`:

```csharp
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.RegularExpressions;

namespace Darkraise.Imaging.Testing;

/// <summary>The least a machine must have to count as the machine the timing budgets were set on.</summary>
public readonly record struct ReferenceFingerprint(string CpuBrandRegex, long MinRamBytes, int MinOsBuild);

/// <summary>
/// What this machine is, for figures that hold on the reference machine only. Portable, because this assembly also
/// loads on Linux and macOS: memory is the GC's figure, which is the operating system's physical total unless a
/// container or heap limit is set, and the brand string is read only where x86 CPUID exists.
/// </summary>
public sealed class HardwareFingerprint
{
    public string CpuBrand { get; }
    public long RamBytes { get; }
    public int OsBuild { get; }

    private HardwareFingerprint(string cpu, long ram, int build)
    {
        CpuBrand = cpu;
        RamBytes = ram;
        OsBuild = build;
    }

    public static HardwareFingerprint Current()
    {
        long ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        int build = int.TryParse(
            RuntimeInformation.OSDescription.Split(' ').LastOrDefault()?.Split('.').LastOrDefault(),
            out var b
        )
            ? b
            : 0;
        return new HardwareFingerprint(CpuBrandString(), ram, build);
    }

    public bool Matches(ReferenceFingerprint reference) =>
        RamBytes >= reference.MinRamBytes
        && OsBuild >= reference.MinOsBuild
        && Regex.IsMatch(CpuBrand, reference.CpuBrandRegex, RegexOptions.IgnoreCase);

    public string Describe() => $"cpu='{CpuBrand}' ram={RamBytes / (1024 * 1024 * 1024)}GiB osBuild={OsBuild}";

    private static string CpuBrandString()
    {
        // CPUID leaves 0x80000002..0x80000004 hold the 48-char brand string — in-box, AOT-safe,
        // no registry/WMI and no package on the plain net10.0 harness (doc 14 §Benchmark harness NFR-01 pin).
        if (!X86Base.IsSupported)
            return "unknown";
        var sb = new StringBuilder(48);
        for (int leaf = unchecked((int)0x80000002); leaf <= unchecked((int)0x80000004); leaf++)
        {
            var (eax, ebx, ecx, edx) = X86Base.CpuId(leaf, 0);
            foreach (int reg in stackalloc[] { eax, ebx, ecx, edx })
                for (int b = 0; b < 4; b++)
                {
                    char ch = (char)((reg >> (b * 8)) & 0xFF);
                    if (ch != '\0')
                        sb.Append(ch);
                }
        }
        return sb.ToString().Trim();
    }
}
```

Then:
- Delete `tests/Darkraise.Imaging.Benchmarks/HardwareFingerprint.cs`: `git rm tests/Darkraise.Imaging.Benchmarks/HardwareFingerprint.cs`.
- In `tests/Darkraise.Imaging.Benchmarks/BenchmarkTargets.cs`, delete the line `public readonly record struct ReferenceFingerprint(string CpuBrandRegex, long MinRamBytes, int MinOsBuild);` and the blank line after it. The file already has `using Darkraise.Imaging.Testing;`.
- Add `using Darkraise.Imaging.Testing;` as the first line of `tests/Darkraise.Imaging.Benchmarks/BenchmarkHarness.cs` (followed by a blank line before `namespace`).
- In `tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs`, add `using Darkraise.Imaging.Testing;` after `using Darkraise.Imaging.Benchmarks;`.
- In `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkHarnessTests.cs`, add `using Darkraise.Imaging.Testing;` after `using Darkraise.Imaging.Benchmarks;`.

- [ ] **Step 4: Build the solution and find every other caller**

Run: `tools/build.sh`
Expected: 0 errors. If a file reports `CS0246` for `HardwareFingerprint` or `ReferenceFingerprint`, add `using Darkraise.Imaging.Testing;` to that file's usings in alphabetical position and rebuild; touch nothing else.

- [ ] **Step 5: Run the tests**

Run: `tools/test.sh --project core HardwareFingerprintTests`
Expected: PASS, 3 tests.

Run: `tools/test.sh --project win32ui BenchmarkTargetsTests`
Then: `tools/test.sh --project win32ui BenchmarkHarnessTests`
Expected: PASS both, including `CurrentFingerprint_Describes_AndMatchIsDeterministic`, which keeps working through its existing `using Darkraise.Imaging.Testing;`.

- [ ] **Step 6: Verify darkfoto still builds against this branch**

Run (from this repository's root; no darkfoto file is edited):

```bash
timeout 900 dotnet build ../darkfoto/tests/Darkfoto.Benchmarks/Darkfoto.Benchmarks.csproj -c Debug -p:DarkraisePath="$(pwd -W)" 2>&1 | tail -5; dotnet build-server shutdown
```

Expected: `Build succeeded.` with 0 errors. If it fails for any reason other than this move (a darkfoto-side error unrelated to `HardwareFingerprint`), report it and continue; if it fails on `HardwareFingerprint` or `ReferenceFingerprint`, stop and report BLOCKED, because the darkfoto compatibility assumption was wrong.

- [ ] **Step 7: Format and commit**

```bash
csharpier format tests/Darkraise.Imaging.Testing/HardwareFingerprint.cs tests/Darkraise.Tests/Imaging/Verification/HardwareFingerprintTests.cs tests/Darkraise.Imaging.Benchmarks/BenchmarkTargets.cs tests/Darkraise.Imaging.Benchmarks/BenchmarkHarness.cs tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkHarnessTests.cs
git add tests/Darkraise.Imaging.Testing/HardwareFingerprint.cs tests/Darkraise.Tests/Imaging/Verification/HardwareFingerprintTests.cs tests/Darkraise.Imaging.Benchmarks tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkHarnessTests.cs
git commit -m "refactor(testing): move HardwareFingerprint" -m "Moves HardwareFingerprint and ReferenceFingerprint into the portable
Darkraise.Imaging.Testing so the editor tests can gate on them. Memory
now comes from the GC instead of a kernel32 import. darkfoto already
imports the namespace, so it builds unchanged."
```

Include any extra file Step 4 had to touch in the `git add` and `csharpier format` lists.

### Task 2: Pin the reference machine as a constant

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/ReferenceMachine.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkTargetsTests.cs`

**Interfaces:**
- Consumes: `HardwareFingerprint`, `ReferenceFingerprint` (Contracts, Task 1).
- Produces: `ReferenceMachine` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkTargetsTests.cs`, add this test after `CurrentFingerprint_Describes_AndMatchIsDeterministic` (inside the class):

```csharp
    [Fact]
    public void TheShippedTargets_NameTheReferenceMachine()
    {
        Assert.Equal(ReferenceMachine.Fingerprint, BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath).Reference);
    }
```

The file already has `using Darkraise.Imaging.Benchmarks;` (for `ImagingBenchmarks`) and `using Darkraise.Imaging.Testing;`.

- [ ] **Step 2: Run it to verify it fails**

Run: `tools/test.sh --project win32ui TheShippedTargets_NameTheReferenceMachine`
Expected: FAIL at build: `CS0103: The name 'ReferenceMachine' does not exist in the current context`.

- [ ] **Step 3: Write the constant**

Create `tests/Darkraise.Imaging.Testing/ReferenceMachine.cs`:

```csharp
namespace Darkraise.Imaging.Testing;

/// <summary>
/// The machine the benchmark targets and the editor's timing budgets were set on. The benchmarks' targets file names
/// it too, and a test keeps the two equal, so a test that gates on this constant gates on the same machine.
/// </summary>
public static class ReferenceMachine
{
    public static ReferenceFingerprint Fingerprint { get; } = new("Ryzen 7 5800X|Core.* i7-12700", 34_359_738_368, 22631);

    public static bool IsCurrent => HardwareFingerprint.Current().Matches(Fingerprint);

    /// <summary>A skip message naming the machine a reference-only test wants and the machine it ran on.</summary>
    public static string SkipReason =>
        $"Reference machine only (cpu /{Fingerprint.CpuBrandRegex}/, at least {Fingerprint.MinRamBytes / (1024 * 1024 * 1024)} GiB, OS build {Fingerprint.MinOsBuild} or later); this machine is {HardwareFingerprint.Current().Describe()}";
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh --project win32ui BenchmarkTargets`
Expected: PASS, including `TheShippedTargets_NameTheReferenceMachine`.

- [ ] **Step 5: Format and commit**

```bash
csharpier format tests/Darkraise.Imaging.Testing/ReferenceMachine.cs tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkTargetsTests.cs
git add tests/Darkraise.Imaging.Testing/ReferenceMachine.cs tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkTargetsTests.cs
git commit -m "test(testing): pin the reference machine"
```

### Task 3: Run the 2 ms test alone and only on the reference machine

**Files:**
- Create: `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTests.cs:1-2,153-225` (the timing test and `Photo` move out)

**Interfaces:**
- Consumes: `ReferenceMachine` (Contracts, Task 2).
- Produces: the timing collection (Contracts).

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: See the test fail as it stands**

Run: `tools/test.sh --project editor -c Release BinningATwoMegapixelFrame`
Expected: FAIL: `the best of nine passes took 4.xx ms` (this machine is not the reference machine; 4.47 ms was measured on 2026-10-18).

- [ ] **Step 2: Move the test into its own non-parallel class with the reference gate**

Create `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs`:

```csharp
using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FrameAnalysisTimingCollection
{
    public const string Name = "FrameAnalysisTiming";
}

/// <summary>
/// Spec §6.1's timing budgets, each run with nothing beside it: next to the parallel Canvas classes the 4 ms
/// measurement read 63 to 76 ms (closeout spec section 8), which measured the machine's load rather than the code.
/// </summary>
[Collection(FrameAnalysisTimingCollection.Name)]
public sealed class FrameAnalysisTimingTests
{
    private const int Width = 1920;
    private const int Height = 1080;

    private static bool IsDebugBuild =>
        typeof(FrameAnalysisResult).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;

    /// <summary>
    /// Spec §6.1's budget: a two-megapixel viewport binned in at most 2 ms, single pass, no allocation. The figure holds
    /// on the reference machine only, so the test skips elsewhere, and a Debug build skips too. Alone on the
    /// development machine, which is not the reference machine, it measured 4.47 ms on 2026-10-18.
    /// </summary>
    [Fact]
    [Trait("Category", "Timing")]
    public void BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget()
    {
        Assert.SkipWhen(
            IsDebugBuild,
            "The 2 ms budget (spec §6.1) is measured in Release: run tools/test.sh --project editor -c Release FrameAnalysisTiming"
        );
        Assert.SkipUnless(ReferenceMachine.IsCurrent, ReferenceMachine.SkipReason);
        var pixels = Photo(Width, Height);
        var result = new FrameAnalysisResult();
        for (int i = 0; i < 3; i++)
            FrameAnalyzer.Analyze(
                pixels,
                Width * 4,
                Width,
                Height,
                FrameAnalysisRequest.Histogram,
                ClippingLimits.Default,
                result
            );

        var best = TimeSpan.MaxValue;
        for (int i = 0; i < 9; i++)
        {
            long start = Stopwatch.GetTimestamp();
            FrameAnalyzer.Analyze(
                pixels,
                Width * 4,
                Width,
                Height,
                FrameAnalysisRequest.Histogram,
                ClippingLimits.Default,
                result
            );
            var elapsed = Stopwatch.GetElapsedTime(start);
            if (elapsed < best)
                best = elapsed;
        }

        Assert.Equal((long)Width * Height, result.PixelCount);
        Assert.True(best <= TimeSpan.FromMilliseconds(2), $"the best of nine passes took {best.TotalMilliseconds:F2} ms");
    }

    /// <summary>
    /// Gradients with a little noise: long runs of one bin on neighbouring pixels are the slow case for a histogram,
    /// and a photograph has them.
    /// </summary>
    private static byte[] Photo(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        uint state = 2463534242;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            int noise = (int)(state & 3);
            int o = ((y * width) + x) * 4;
            pixels[o] = (byte)Math.Min(255, (x * 255 / width) + noise);
            pixels[o + 1] = (byte)Math.Min(255, (y * 255 / height) + noise);
            pixels[o + 2] = (byte)(((x + y) / 8) & 0xFF);
            pixels[o + 3] = 255;
        }
        return pixels;
    }
}
```

In `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTests.cs`:
- Delete the whole `BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget` test, from its `/// <summary>` ("Spec §6.1's budget: a two-megapixel viewport ...") through its closing brace.
- Delete the `Photo` method, from its `/// <summary>` ("Gradients with a little noise ...") through its closing brace.
- Delete `using System.Diagnostics;` and `using System.Reflection;` (nothing else in the file uses them).

- [ ] **Step 3: Run it to verify it now skips by name**

Run: `tools/test.sh --project editor -c Release FrameAnalysis`
Expected: 0 failed. `BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget` is reported skipped with a message that starts `Reference machine only (cpu /Ryzen 7 5800X|Core.* i7-12700/` and names this machine's `cpu='...'`. Every other `FrameAnalysis*` test passes. If the build fails with `CS0246` on `Darkraise.Imaging.Testing`, add `<ProjectReference Include="../Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj" />` to the `ProjectReference` item group of `tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj` and include that file in the commit.

- [ ] **Step 4: Format and commit**

```bash
csharpier format tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTests.cs
git add tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTests.cs
git commit -m "test(canvas): gate the 2 ms test by machine" -m "Moves the 2 ms frame-analysis budget into a non-parallel collection and
skips it off the reference machine with a message naming both machines.
Alone it measured 4.47 ms here, so the earlier 63-76 ms was contention."
```

### Task 4: The frame analysis worker thread

**Files:**
- Create: `src/Darkraise.Imaging.Editor/Canvas/FrameAnalysisWorker.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisWorkerTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `FrameAnalysisWorker` (Contracts).

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 3 = 6

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisWorkerTests.cs`:

```csharp
using System.Collections.Concurrent;
using Darkraise.Imaging.Editor.Canvas;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class FrameAnalysisWorkerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void PostedWork_RunsInOrder_OnOneNamedBackgroundThread()
    {
        using var worker = new FrameAnalysisWorker();
        var ran = new ConcurrentQueue<(int Order, string? Thread, bool Background)>();
        using var done = new ManualResetEventSlim();

        for (int i = 0; i < 3; i++)
        {
            int order = i;
            worker.Post(() => ran.Enqueue((order, Thread.CurrentThread.Name, Thread.CurrentThread.IsBackground)));
        }
        worker.Post(done.Set);

        Assert.True(done.Wait(Timeout, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { 0, 1, 2 }, ran.Select(r => r.Order));
        Assert.All(ran, r => Assert.Equal(FrameAnalysisWorker.ThreadName, r.Thread));
        Assert.All(ran, r => Assert.True(r.Background));
    }

    [Fact]
    public void Dispose_FinishesTheQueuedWork_AndStopsTheThread()
    {
        var worker = new FrameAnalysisWorker();
        int ran = 0;
        worker.Post(() => Thread.Sleep(50));
        worker.Post(() => Interlocked.Increment(ref ran));

        worker.Dispose();

        Assert.Equal(1, Volatile.Read(ref ran));
        Assert.False(worker.IsRunningForTest);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor FrameAnalysisWorkerTests`
Expected: FAIL at build: `CS0246: The type or namespace name 'FrameAnalysisWorker' could not be found`.

- [ ] **Step 3: Write the worker**

Create `src/Darkraise.Imaging.Editor/Canvas/FrameAnalysisWorker.cs`:

```csharp
using System.Collections.Concurrent;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// The one thread a <see cref="ViewportFramePump"/> measures shown frames on (spec §6.1), so a measurement holds neither
/// the render lane nor the UI thread. Work runs in the order it was posted, one item at a time.
/// </summary>
internal sealed class FrameAnalysisWorker : IDisposable
{
    public const string ThreadName = "Darkraise frame analysis";

    /// <summary>
    /// Long enough for a measurement already running to finish (a 2-megapixel frame takes a few milliseconds); a run
    /// that never returns is left to its background thread rather than hanging the UI thread that disposes.
    /// </summary>
    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(2);

    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;

    public FrameAnalysisWorker()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = ThreadName };
        _thread.Start();
    }

    internal bool IsRunningForTest => _thread.IsAlive;

    public void Post(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _work.Add(work);
    }

    private void Run()
    {
        foreach (var work in _work.GetConsumingEnumerable())
            work();
    }

    /// <summary>Lets the work already posted finish, then joins the thread.</summary>
    public void Dispose()
    {
        if (_work.IsAddingCompleted)
            return;
        _work.CompleteAdding();
        // A thread still inside a run keeps enumerating the collection, so it is disposed only once the thread is gone.
        if (_thread.Join(JoinTimeout))
            _work.Dispose();
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor FrameAnalysisWorkerTests`
Expected: PASS, 2 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Canvas/FrameAnalysisWorker.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisWorkerTests.cs
git add src/Darkraise.Imaging.Editor/Canvas/FrameAnalysisWorker.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisWorkerTests.cs
git commit -m "feat(canvas): add the frame analysis worker"
```

### Task 5: ApplyFrame reports whether a frame is shown

A behaviour-preserving step: the canvas's frame apply returns whether the frame is now the picture, a private adapter keeps today's pump working, and every test that reads an analysis gets the inline seam it will need in Task 6.

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs` (around lines 557-561, 2103-2110 and 2116-2190)
- Modify: `tests/Darkraise.Imaging.Editor.Tests/DevelopCompareWiringTests.cs:363-367`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCompareCaptureTests.cs:390`, `tests/Darkraise.Imaging.Editor.Tests/Canvas/ClippingDisplayTests.cs:93,112,131`, `tests/Darkraise.Imaging.Editor.Tests/Panels/HistogramPanelViewTests.cs:24,38,107,123`, `tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopClippingSwitchTests.cs:160-170`

**Interfaces:**
- Consumes: nothing.
- Produces: `CanvasControl.ApplyFrame` returning bool and `CanvasControl.AnalyseOnForTest` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Run the affected tests as a baseline**

Run: `tools/test.sh --project editor Canvas`
Then: `tools/test.sh --project editor Histogram`
Then: `tools/test.sh --project editor DevelopCompareWiring`
Then: `tools/test.sh --project editor DevelopClippingSwitch`
Expected: each 0 failed, except `BinningATwoMegapixelFrame` which now skips (Task 3). Note the counts; Step 5 must match them.

- [ ] **Step 2: Change `ApplyFrame` and add the seam**

In `src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs`:

(a) Directly after the `ClipSourceForTest` property (the block ending `set => _clipSource = value;` and `}`), add:

```csharp

    /// <summary>
    /// Runs the frame pump's analyses on the caller's schedule instead of the pump's worker thread, so a test sees each
    /// result in order on its own thread; null, the default, is the worker.
    /// </summary>
    internal Action<Action>? AnalyseOnForTest { get; set; }
```

(b) In `RespecViewport`, change both pump constructions from `ApplyFrame` to `ShowFrame`:

```csharp
        if (_pump is null && workspace.Frames is { } existing)
            _pump = new ViewportFramePump(existing, ShowFrame, _post) { Analysis = _analysis };
```

and

```csharp
        _pump ??= new ViewportFramePump(frames, ShowFrame, _post) { Analysis = _analysis };
```

(c) Replace the whole `ApplyFrame` method — from the line `    // UI thread, via the pump.` through the method's closing brace (the one after `Invalidate();`) — with:

```csharp
    // UI thread, via the pump.
    private void ShowFrame(IFramePayload payload, RectI dirty, FrameAnalysisResult? analysis)
    {
        if (ApplyFrame(payload, dirty))
            PublishAnalysis(analysis);
        else
            DropAnalysis(analysis);
    }

    /// <summary>
    /// Uploads a frame's pixels. True when the frame is now the shown picture, so a measurement of it describes what
    /// is on screen; false when it was withheld or could not be uploaded.
    /// </summary>
    private bool ApplyFrame(IFramePayload payload, RectI dirty)
    {
        // Before the bitmap branch below: the selection outline is independent of whether these pixels
        // could be uploaded, and a frame that returns early for a superseded spec still carries the
        // current selection. Syncing after those returns would leave the ants a frame behind whenever
        // an upload was skipped.
        SyncAnts(payload.Selection);

        // A withheld frame is the before picture, or may be: it is neither uploaded nor published, and it does not
        // promote _renderedView, since the bitmap still holds the after picture the pan offset is measured from. A
        // measurement of it would describe the before picture, so it does not count as shown.
        if (_compareCapture is { } capture && capture.Withhold(payload, _framePx, _specView))
            return false;

        if (_bitmap is not { } bitmap)
        {
            // A frame can land before the first paint has allocated a bitmap (OnPaintContent is the
            // only place that happens). There is nothing to upload into yet, but the engine has still
            // rendered _specView, and that is the state PendingPanOffset needs once a bitmap and real
            // content do exist — _bitmapFilled, untouched here, is what keeps this from ever reaching
            // an actual draw before then, so this cannot promote a blit of undefined bitmap memory.
            // No bitmap yet: this frame is still the current picture.
            _renderedView = _specView;
            return true;
        }

        var pixels = payload.PixelsBgra;
        if (UploadRegion(dirty, payload.Stride, pixels.Length, new SizeI(bitmap.Width, bitmap.Height)) is not { } rows)
        {
            // A superseded spec's frame: its pixels are never shown.
            return false;
        }

        // Whole rows rather than the dirty rect's columns: CopyFromMemory reads the span as beginning
        // at the destination rect's first pixel and demands stride x height bytes behind it, which a
        // right-hand sub-rect on the frame's last row cannot supply. The extra columns are this
        // viewport's current pixels — FramePool tracks staleness per buffer — so uploading them is free
        // of consequence beyond the bandwidth.
        try
        {
            bitmap.CopyFromMemory(
                pixels[(rows.Y * payload.Stride)..],
                payload.Stride,
                0,
                rows.Y,
                payload.Stride / 4,
                rows.Height
            );
        }
        catch (DrawingBackendException)
        {
            // A failed ID2D1Bitmap::CopyFromMemory (RetainedBitmap.cs:122 — the type's only throw site).
            // This runs on the UI thread from the pump's drain, so an escape here leaves the message
            // loop, not just this upload. Skipping leaves the bitmap as it was and _bitmapFilled
            // untouched, so a never-filled bitmap still paints as checkerboard rather than garbage.
            // The frame is still the current picture, so it counts as shown.
            return true;
        }

        _bitmapFilled = true;
        // Promoted here rather than at spec time: until pixels actually arrive, the bitmap still holds
        // the PREVIOUS view's content, and offsetting against the newer view would shift the wrong image.
        _renderedView = _specView;
        Invalidate();
        return true;
    }
```

Before replacing, compare the method you delete with this text: apart from the `bool` return, the removed `DropAnalysis(analysis)`/`PublishAnalysis(analysis)` calls and three comments (the withheld-frame comment's last sentence, the superseded-spec comment, and the added "counts as shown" line in the `DrawingBackendException` branch), the two must be identical. If the file's version has code this text lacks, keep that code and report it.

- [ ] **Step 3: Pass two arguments where a test invokes `ApplyFrame` by reflection**

In `tests/Darkraise.Imaging.Editor.Tests/DevelopCompareWiringTests.cs`, in `Present`, change `.Invoke(workspace.Canvas, [payload, payload.DirtyRect, null]);` to:

```csharp
            .Invoke(workspace.Canvas, [payload, payload.DirtyRect]);
```

- [ ] **Step 4: Give every analysis-reading canvas rig the inline seam**

(a) `tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCompareCaptureTests.cs`, replace `NewCanvas`:

```csharp
    private static CanvasControl NewCanvas() =>
        new(post: action => action())
        {
            Width = LogicalWidth,
            Height = LogicalHeight,
            AnalyseOnForTest = action => action(),
        };
```

(b) `tests/Darkraise.Imaging.Editor.Tests/Canvas/ClippingDisplayTests.cs`: in `GainingAMeasure_AsksForAFullFrame_SoNoStaleFlagsAreDrawn`, `TheOverlayAsTheOnlyRequest_StillPublishesClipResults` and `ANewAnalysis_InvalidatesTheCachedClippingPicture_EvenWhenThePoolHandsBackTheSameObject`, change

```csharp
        using var canvas = new CanvasControl(post: action => action()) { Width = 800, Height = 600 };
```

to

```csharp
        using var canvas = new CanvasControl(post: action => action())
        {
            Width = 800,
            Height = 600,
            AnalyseOnForTest = action => action(),
        };
```

(c) `tests/Darkraise.Imaging.Editor.Tests/Panels/HistogramPanelViewTests.cs`, in the `Rig` constructor change

```csharp
            Canvas = new CanvasControl(Posted.Enqueue) { Width = 800, Height = 600 };
```

to

```csharp
            Canvas = new CanvasControl(Posted.Enqueue)
            {
                Width = 800,
                Height = 600,
                AnalyseOnForTest = Posted.Enqueue,
            };
```

add this method to `Rig`, directly after `public Queue<Action> Posted { get; } = new();`:

```csharp

        /// <summary>Runs what the canvas posted, including what that posts in turn: a drain, its analysis, the delivery.</summary>
        public void DrainPosted()
        {
            while (Posted.Count > 0)
                Posted.Dequeue()();
        }
```

and in `AMeasuredFrame_ReachesThePlot` and `APlotNarrowerThan256_DrawsNoBinNarrowerThanAPixel`, replace `rig.Posted.Dequeue()();` with `rig.DrainPosted();`.

(d) `tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopClippingSwitchTests.cs`, in `AnAnalysedFrame_LightsTheHighlightTriangle`: directly after `var workspace = h.AddWorkspace();` add

```csharp
        workspace.Canvas.AnalyseOnForTest = action => action();
```

and change the comment `// Spec §6.1: the pump bins a refined frame in its own callback and the result reaches the canvas with it.` to `// Spec §6.1: a shown frame's measurement reaches the histogram's clipping triangles.`

- [ ] **Step 5: Run the tests to verify nothing changed**

Run the four commands of Step 1 again.
Expected: the same counts, 0 failed.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs tests/Darkraise.Imaging.Editor.Tests/DevelopCompareWiringTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCompareCaptureTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/ClippingDisplayTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/HistogramPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopClippingSwitchTests.cs
git add src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs tests/Darkraise.Imaging.Editor.Tests/DevelopCompareWiringTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCompareCaptureTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/ClippingDisplayTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/HistogramPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopClippingSwitchTests.cs
git commit -m "refactor(canvas): ApplyFrame reports a shown frame"
```

### Task 6: Measure shown frames on the worker

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs` (whole file)
- Modify: `src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs` (the Task 5 seam, `RespecViewport`, `ShowFrame`, `PublishAnalysis`, `DropAnalysis`)
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs` (whole file)
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCompareCaptureTests.cs:53-105`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs`

**Interfaces:**
- Consumes: `FrameAnalysisWorker` (Task 4), `CanvasControl.ApplyFrame` and `CanvasControl.AnalyseOnForTest` (Task 5), the timing collection (Task 3) — all in Contracts.
- Produces: the new `ViewportFramePump` surface (Contracts).

**Items:** 1

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 3 = 6

- [ ] **Step 1: Write the failing pump and canvas tests**

Replace the whole of `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs` with:

```csharp
using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class FrameAnalysisDeliveryTests
{
    private static readonly TimeSpan RaceTimeout = TimeSpan.FromSeconds(5);

    private static byte[] Pixels(params (byte B, byte G, byte R, byte A)[] pixels)
    {
        var bytes = new byte[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++)
        {
            bytes[i * 4] = pixels[i].B;
            bytes[(i * 4) + 1] = pixels[i].G;
            bytes[(i * 4) + 2] = pixels[i].R;
            bytes[(i * 4) + 3] = pixels[i].A;
        }
        return bytes;
    }

    private static FakeFramePayload Frame(byte red, bool preview = false) =>
        new(Pixels((0, 0, red, 255), (0, 0, 0, 0)), 8, new RectI(0, 0, 2, 1), preview);

    private static void DrainAll(Queue<Action> posted)
    {
        while (posted.Count > 0)
            posted.Dequeue()();
    }

    private static void DrainAll(ConcurrentQueue<Action> posted)
    {
        while (posted.TryDequeue(out var action))
            action();
    }

    /// <summary>Drains and analysis runs share one queue, so a test runs them in the order they were posted.</summary>
    private static ViewportFramePump NewPump(
        FakeFrameSource source,
        Queue<Action> posted,
        List<FrameAnalysisResult> seen,
        Func<IFramePayload, RectI, bool>? apply = null
    ) =>
        new(source, apply ?? ((_, _) => true), seen.Add, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalyseOnForTest = posted.Enqueue,
        };

    /// <summary>Holds the first measurement on its analysing thread until released; later ones run straight through.</summary>
    private sealed class HeldFirstMeasurement : IDisposable
    {
        private int _calls;

        public ManualResetEventSlim Entered { get; } = new();
        public ManualResetEventSlim Release { get; } = new();

        /// <summary>The thread the held measurement ran on.</summary>
        public string? ThreadName { get; private set; }

        public void Hook()
        {
            if (Interlocked.Increment(ref _calls) != 1)
                return;
            ThreadName = Thread.CurrentThread.Name;
            Entered.Set();
            Release.Wait(RaceTimeout);
        }

        public void Dispose()
        {
            Release.Set();
            Entered.Dispose();
            Release.Dispose();
        }
    }

    // ── The pump ──────────────────────────────────────────────────────────

    [Fact]
    public void AShownFrame_IsMeasuredAfterTheDrain_AndItsResultDelivered()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);

        source.Emit(Frame(30));
        posted.Dequeue()(); // the drain: shown and copied, not measured
        Assert.Empty(seen);
        DrainAll(posted); // the analysis run, then its delivery

        var result = Assert.Single(seen);
        Assert.Equal(1, result.PixelCount);
        Assert.Equal(1, result.R[30]);
        Assert.Equal(2, result.Width);
        Assert.Equal(1, result.Height);
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public void WithNothingRequested_NoFrameIsCopiedOrMeasured()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);
        pump.Analysis = FrameAnalysisRequest.None;

        source.Emit(Frame(30));
        posted.Dequeue()();

        Assert.Empty(posted); // no analysis run was dispatched
        Assert.Empty(seen);
        Assert.Equal(0, pump.ResultsCreatedForTest);
    }

    [Fact]
    public void AFrameTheCanvasDidNotShow_IsNotMeasured()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen, apply: (_, _) => false);

        source.Emit(Frame(30));
        posted.Dequeue()();

        Assert.Empty(posted);
        Assert.Empty(seen);
    }

    [Fact]
    public void APreviewFrame_IsMeasuredOnlyWhenPreviewFramesAreAskedFor()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);

        source.Emit(Frame(30, preview: true));
        DrainAll(posted);
        Assert.Empty(seen);

        pump.Analysis = FrameAnalysisRequest.Histogram | FrameAnalysisRequest.IncludePreviewFrames;
        source.Emit(Frame(40, preview: true));
        DrainAll(posted);

        Assert.Equal(1, Assert.Single(seen).R[40]);
    }

    [Fact]
    public void ADisplacedFrame_IsNeverMeasured()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);

        source.Emit(Frame(10));
        source.Emit(Frame(20)); // displaces the first frame before any drain
        DrainAll(posted);

        Assert.Equal(1, Assert.Single(seen).R[20]);
        Assert.Equal(1, pump.ResultsCreatedForTest);
    }

    [Fact]
    public void ANewerJob_ReplacesAQueuedOne_AndReturnsItsBuffer()
    {
        var posted = new Queue<Action>();
        var runs = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = new ViewportFramePump(source, (_, _) => true, seen.Add, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalyseOnForTest = runs.Enqueue,
        };

        source.Emit(Frame(10));
        posted.Dequeue()();
        source.Emit(Frame(20));
        posted.Dequeue()(); // replaces the unstarted job

        Assert.Single(runs); // one run outstanding, not one per frame
        Assert.Equal(1, pump.BuffersOutstandingForTest);
        runs.Dequeue()();
        DrainAll(posted);

        Assert.Equal(1, Assert.Single(seen).R[20]);
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public void ARecycledResult_IsReusedForTheNextFrame()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);

        source.Emit(Frame(10));
        DrainAll(posted);
        pump.Recycle(seen[0]);
        source.Emit(Frame(20));
        DrainAll(posted);

        Assert.Same(seen[0], seen[1]);
        Assert.Equal(1, seen[1].R[20]);
        Assert.Equal(0, seen[1].R[10]);
    }

    [Fact]
    public void AResultRecycledTwice_IsHandedOutOnce()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);
        source.Emit(Frame(10));
        DrainAll(posted);
        var first = seen[0];

        pump.Recycle(first);
        pump.Recycle(first);
        source.Emit(Frame(20));
        DrainAll(posted); // the receiver now holds `first` again
        source.Emit(Frame(30));
        DrainAll(posted);

        // Handed out a second time it would be measured into while the receiver still reads it.
        Assert.Same(first, seen[1]);
        Assert.NotSame(first, seen[2]);
    }

    [Fact]
    public void AMeasurementThatThrows_DeliversNothing_AndTheNextFrameMeasuresAgain()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);
        bool fail = true;
        pump.AnalysingForTest = () =>
        {
            if (fail)
                throw new InvalidOperationException("measurement failed");
        };

        source.Emit(Frame(10));
        DrainAll(posted);
        Assert.Empty(seen);
        Assert.Equal(0, pump.BuffersOutstandingForTest);

        fail = false;
        source.Emit(Frame(20));
        DrainAll(posted);

        Assert.Equal(1, Assert.Single(seen).R[20]);
        Assert.Equal(1, pump.ResultsCreatedForTest); // the failed run's result went back to the pool
    }

    [Fact]
    public void ASlowMeasurement_DoesNotDelayTheNextFrame()
    {
        // The real worker thread: the first measurement is held on it while the UI side keeps going.
        var posted = new ConcurrentQueue<Action>();
        var source = new FakeFrameSource();
        var applied = new List<IFramePayload>();
        var seen = new List<FrameAnalysisResult>();
        using var hold = new HeldFirstMeasurement();
        var pump = new ViewportFramePump(
            source,
            (payload, _) =>
            {
                applied.Add(payload);
                return true;
            },
            seen.Add,
            posted.Enqueue
        )
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalysingForTest = hold.Hook,
        };
        try
        {
            source.Emit(Frame(10));
            Assert.True(posted.TryDequeue(out var firstDrain));
            long start = Stopwatch.GetTimestamp();
            firstDrain();
            // A drain that measured inline would sit in the held measurement until RaceTimeout.
            Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(1));
            Assert.True(hold.Entered.Wait(RaceTimeout, TestContext.Current.CancellationToken));
            Assert.Equal(FrameAnalysisWorker.ThreadName, hold.ThreadName);

            source.Emit(Frame(20));
            Assert.True(posted.TryDequeue(out var secondDrain));
            secondDrain();
            Assert.Equal(2, applied.Count); // shown while the first frame is still being measured
            Assert.False(hold.Release.IsSet);

            hold.Release.Set();
            Assert.True(SpinWait.SpinUntil(() => posted.Count == 2, RaceTimeout));
            DrainAll(posted);

            Assert.Equal(2, seen.Count);
            Assert.Equal(1, seen[0].R[10]);
            Assert.Equal(1, seen[1].R[20]);
        }
        finally
        {
            hold.Release.Set();
            pump.Dispose();
        }
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public async Task AnOlderResult_ArrivingAfterANewerOne_IsDropped()
    {
        var posted = new ConcurrentQueue<Action>();
        var runs = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var hold = new HeldFirstMeasurement();
        using var pump = new ViewportFramePump(source, (_, _) => true, seen.Add, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalyseOnForTest = runs.Enqueue,
            AnalysingForTest = hold.Hook,
        };

        source.Emit(Frame(10));
        DrainAll(posted);
        var measuring = Task.Run(runs.Dequeue(), TestContext.Current.CancellationToken); // takes the first job, then holds
        Assert.True(hold.Entered.Wait(RaceTimeout, TestContext.Current.CancellationToken));

        source.Emit(Frame(20));
        DrainAll(posted); // a run already measuring is not pending, so a second run is dispatched
        runs.Dequeue()();
        DrainAll(posted);
        Assert.Equal(1, Assert.Single(seen).R[20]);

        hold.Release.Set();
        await measuring.WaitAsync(RaceTimeout, TestContext.Current.CancellationToken);
        DrainAll(posted);

        Assert.Single(seen); // the older picture's result never replaces the newer one
        Assert.Equal(2, pump.ResultsCreatedForTest);
        Assert.Equal(1, pump.SparesForTest); // it went back to the pool instead
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public async Task DisposingMidMeasurement_ReturnsEveryBuffer_AndDeliversNothing()
    {
        var posted = new ConcurrentQueue<Action>();
        var runs = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var hold = new HeldFirstMeasurement();
        var pump = new ViewportFramePump(source, (_, _) => true, seen.Add, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalyseOnForTest = runs.Enqueue,
            AnalysingForTest = hold.Hook,
        };

        source.Emit(Frame(10));
        DrainAll(posted);
        var measuring = Task.Run(runs.Dequeue(), TestContext.Current.CancellationToken);
        Assert.True(hold.Entered.Wait(RaceTimeout, TestContext.Current.CancellationToken));
        source.Emit(Frame(20));
        DrainAll(posted); // a second job waits behind the held run
        Assert.Equal(2, pump.BuffersOutstandingForTest);

        pump.Dispose();
        Assert.Equal(1, pump.BuffersOutstandingForTest); // the waiting job's buffer came back at once

        hold.Release.Set();
        await measuring.WaitAsync(RaceTimeout, TestContext.Current.CancellationToken);
        DrainAll(posted);
        runs.Dequeue()(); // the second run finds no job

        Assert.Empty(seen);
        Assert.Equal(0, pump.BuffersOutstandingForTest);
        Assert.Equal(1, pump.SparesForTest);
    }

    [Fact]
    public void ConcurrentEmits_DisposeEveryPayloadOnce_AndReturnEveryBuffer()
    {
        // The real worker thread, so its runs overlap the drains.
        var posted = new ConcurrentQueue<Action>();
        var source = new FakeFrameSource();
        var payloads = new ConcurrentBag<FakeFramePayload>();
        var pump = new ViewportFramePump(source, (_, _) => true, _ => { }, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
        };
        var gate = new object();

        Parallel.For(
            0,
            400,
            i =>
            {
                var payload = Frame((byte)(i % 256));
                payloads.Add(payload);
                source.Emit(payload);
                lock (gate)
                    DrainAll(posted);
            }
        );
        DrainAll(posted);
        pump.Dispose();

        Assert.Equal(400, payloads.Count);
        Assert.All(payloads, p => Assert.Equal(1, p.DisposeCount));
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    // ── The canvas ────────────────────────────────────────────────────────

    private sealed record Rig(CanvasControl Canvas, Queue<Action> Posted, FakeDocumentSurface Surface) : IDisposable
    {
        /// <summary>Runs what the canvas posted, including what that posts in turn: a drain, its analysis, the delivery.</summary>
        public void DrainPosted()
        {
            while (Posted.Count > 0)
                Posted.Dequeue()();
        }

        public void Dispose() => Canvas.Dispose();
    }

    private static Rig NewRig()
    {
        var posted = new Queue<Action>();
        var canvas = new CanvasControl(posted.Enqueue)
        {
            Width = 800,
            Height = 600,
            AnalyseOnForTest = posted.Enqueue,
        };
        return new Rig(canvas, posted, new FakeDocumentSurface());
    }

    private static EditorDocument NewWorkspace(FakeDocumentSurface surface) =>
        new(surface, "photo.jpg", post: action => action());

    private static readonly object Owner = new();

    [Fact]
    public async Task AskingForAHistogram_RequestsAFullFrame()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        int before = rig.Surface.Frames!.FullFrameCount;
        var other = new object();

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram); // unchanged: no second request
        rig.Canvas.RequestAnalysis(other, FrameAnalysisRequest.Histogram); // the union gains nothing

        Assert.Equal(before + 1, rig.Surface.Frames.FullFrameCount);
    }

    [Fact]
    public void RequestsFromDifferentOwners_AddUp_AndEachOwnerWithdrawsOnlyItsOwn()
    {
        using var rig = NewRig();
        var first = new object();
        var second = new object();

        rig.Canvas.RequestAnalysis(first, FrameAnalysisRequest.Histogram);
        rig.Canvas.RequestAnalysis(second, FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask);
        Assert.Equal(FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask, rig.Canvas.Analysis);

        rig.Canvas.RequestAnalysis(first, FrameAnalysisRequest.None);
        Assert.Equal(FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask, rig.Canvas.Analysis);

        rig.Canvas.RequestAnalysis(second, FrameAnalysisRequest.Histogram);
        Assert.Equal(FrameAnalysisRequest.Histogram, rig.Canvas.Analysis);

        rig.Canvas.RequestAnalysis(second, FrameAnalysisRequest.None);
        Assert.Equal(FrameAnalysisRequest.None, rig.Canvas.Analysis);
    }

    [Fact]
    public void RemovingAnOwnerThatNeverAsked_ChangesNothing()
    {
        using var rig = NewRig();
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);

        rig.Canvas.RequestAnalysis(new object(), FrameAnalysisRequest.None);

        Assert.Equal(FrameAnalysisRequest.Histogram, rig.Canvas.Analysis);
    }

    [Fact]
    public async Task WithdrawingOneOwner_KeepsTheLatestAnalysis_WhileAnotherStillMeasures()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        var other = new object();
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Canvas.RequestAnalysis(other, FrameAnalysisRequest.Histogram);
        rig.Surface.Frames!.Emit(Frame(10));
        rig.DrainPosted();

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.None);

        Assert.Equal(1, rig.Canvas.LatestAnalysis!.R[10]);
    }

    [Fact]
    public async Task AMeasuredFrame_BecomesTheLatestAnalysis_AndRaisesAnalysisUpdated()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        int raised = 0;
        rig.Canvas.AnalysisUpdated += (_, _) => raised++;

        rig.Surface.Frames!.Emit(Frame(200));
        rig.DrainPosted();

        Assert.Equal(1, raised);
        Assert.Equal(1, rig.Canvas.LatestAnalysis!.R[200]);
    }

    [Fact]
    public async Task ANewerResult_ReplacesTheLatest_AndTheReplacedOneIsReused()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        var frames = rig.Surface.Frames!;

        frames.Emit(Frame(10));
        rig.DrainPosted();
        var first = rig.Canvas.LatestAnalysis;
        frames.Emit(Frame(20));
        rig.DrainPosted();
        var second = rig.Canvas.LatestAnalysis;
        frames.Emit(Frame(30));
        rig.DrainPosted();

        Assert.NotSame(first, second);
        Assert.Same(first, rig.Canvas.LatestAnalysis);
        Assert.Equal(1, rig.Canvas.LatestAnalysis!.R[30]);
    }

    [Fact]
    public async Task DroppingTheRequest_ClearsTheLatestAnalysis()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Surface.Frames!.Emit(Frame(10));
        rig.DrainPosted();
        int raised = 0;
        rig.Canvas.AnalysisUpdated += (_, _) => raised++;

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.None);

        Assert.Null(rig.Canvas.LatestAnalysis);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task AResultArrivingAfterTheRequestWasDropped_IsNotPublished()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Surface.Frames!.Emit(Frame(10));
        rig.Posted.Dequeue()(); // shown, and its copy queued for the worker

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.None);
        rig.DrainPosted(); // the measurement runs and is delivered

        Assert.Null(rig.Canvas.LatestAnalysis);
    }

    [Fact]
    public async Task DetachingTheWorkspace_ClearsTheLatestAnalysis()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Surface.Frames!.Emit(Frame(10));
        rig.DrainPosted();

        rig.Canvas.Workspace = null;

        Assert.Null(rig.Canvas.LatestAnalysis);
    }

    [Fact]
    public async Task ARequestMadeBeforeTheWorkspace_ReachesThePumpItBuilds()
    {
        using var rig = NewRig();
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        await using var workspace = NewWorkspace(rig.Surface);

        rig.Canvas.Workspace = workspace;
        rig.Surface.Frames!.Emit(Frame(40));
        rig.DrainPosted();

        Assert.Equal(1, rig.Canvas.LatestAnalysis!.R[40]);
    }

    [Fact]
    public async Task WithoutTheTestSeam_TheMeasurementArrivesFromTheWorker()
    {
        var posted = new ConcurrentQueue<Action>();
        using var canvas = new CanvasControl(posted.Enqueue) { Width = 800, Height = 600 };
        var surface = new FakeDocumentSurface();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);

        surface.Frames!.Emit(Frame(70));

        // The test thread stands in for the UI thread: it runs the drain, then each delivery the worker posts.
        Assert.True(
            SpinWait.SpinUntil(
                () =>
                {
                    DrainAll(posted);
                    return canvas.LatestAnalysis is not null;
                },
                RaceTimeout
            )
        );
        Assert.Equal(1, canvas.LatestAnalysis!.R[70]);
    }
}
```

In `tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCompareCaptureTests.cs`:
- In `AWithheldFrame_LeavesTheLatestAnalysisUnchanged`, change the comment `// Measured on the render lane (preview frames are asked for), then withheld as the before picture.` to `// Preview frames are asked for, so only the withholding keeps this frame from being measured.`
- Replace the whole `AWithheldFramesAnalysis_GoesBackToThePumpsPool` test with:

```csharp
    [Fact]
    public async Task AWithheldFrame_IsNotMeasured()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.RequestAnalysis(this, FrameAnalysisRequest.Histogram | FrameAnalysisRequest.IncludePreviewFrames);
        surface.Frames!.Emit(new FakeFramePayload([0, 0, 30, 255], 4, new RectI(0, 0, 1, 1)));
        Assert.Equal(1, ResultsCreated(canvas));
        var presented = canvas.LatestAnalysis;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        capture.Enabled = true;
        await capture.DrainForTest();

        surface.Frames.Emit(new FakeFramePayload([0, 0, 200, 255], 4, new RectI(0, 0, 1, 1), preview: true));
        surface.Frames.Emit(new FakeFramePayload([0, 0, 90, 255], 4, new RectI(0, 0, 1, 1), preview: true));

        // Withheld frames are the before picture: neither was copied for the worker, so no second result exists.
        Assert.Equal(1, ResultsCreated(canvas));
        Assert.Same(presented, canvas.LatestAnalysis);
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor FrameAnalysisDelivery`
Expected: FAIL at build, for example `CS1061: 'ViewportFramePump' does not contain a definition for 'BuffersOutstandingForTest'` and `CS1503`/`CS1660` on the `Func<IFramePayload, RectI, bool>` callbacks.

- [ ] **Step 3: Rewrite the pump**

Replace the whole of `src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs` with:

```csharp
using System.Buffers;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Core;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// Single-slot mailbox between the engine's render threads and the UI thread (doc 12 §Frame lease
/// hand-off). The engine must never block, so a frame arriving while an earlier one still waits
/// displaces it; the displaced payload's region is already folded into the accumulated dirty rect, so
/// the survivor repaints what the loser would have. At most one UI dispatch is outstanding, which is
/// what collapses a flood of engine frames into a single upload.
///
/// <para>A shown frame can also be measured (spec §6.1). The drain copies its pixels while the payload still owns
/// them and hands the copy to one analysis worker, latest-wins, so neither the render lane nor the drain waits for a
/// measurement; the result comes back to the UI thread through <c>uiAnalysis</c>. A frame that is displaced, or that
/// the canvas reports as not shown, is never copied.</para>
/// </summary>
internal sealed class ViewportFramePump : IDisposable
{
    /// <summary>
    /// One result is being measured, one can wait in a posted delivery and the canvas holds the latest, so results past
    /// this many are garbage rather than reuse.
    /// </summary>
    private const int SpareLimit = 4;

    private readonly IFrameSource _source;
    private readonly Func<IFramePayload, RectI, bool> _uiApply;
    private readonly Action<FrameAnalysisResult>? _uiAnalysis;
    private readonly Action<Action> _post;
    private readonly Lock _gate = new();
    private readonly Lock _jobGate = new();
    private readonly Lock _spareGate = new();
    private readonly Stack<FrameAnalysisResult> _spare = new();

    private IFramePayload? _slot;
    private RectI _dirty;
    private bool _dispatchPending;
    private bool _disposed;
    private int _analysis;
    private int _resultsCreated;
    private int _buffersOutstanding;

    // Guarded by _jobGate: the newest shown frame's copy that no run has taken yet.
    private AnalysisJob? _job;
    private bool _analysisPending;

    // UI thread only.
    private long _jobSequence;
    private long _delivered;
    private FrameAnalysisWorker? _worker;

    public ViewportFramePump(IFrameSource source, Action<IFramePayload, RectI> uiApply, Action<Action>? post = null)
        : this(source, AlwaysShown(uiApply), null, post) { }

    public ViewportFramePump(
        IFrameSource source,
        Func<IFramePayload, RectI, bool> uiApply,
        Action<FrameAnalysisResult>? uiAnalysis,
        Action<Action>? post = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(uiApply);
        _source = source;
        _uiApply = uiApply;
        _uiAnalysis = uiAnalysis;
        _post = post ?? MessageLoop.BeginInvoke;
        _source.FrameAvailable += OnFrameAvailable;
    }

    /// <summary>What to measure. Read when a shown frame is drained, so a change applies from the next one.</summary>
    public FrameAnalysisRequest Analysis
    {
        get => (FrameAnalysisRequest)Volatile.Read(ref _analysis);
        set => Volatile.Write(ref _analysis, (int)value);
    }

    /// <summary>Runs each analysis instead of the worker thread, so a test can order runs; null means the worker.</summary>
    internal Action<Action>? AnalyseOnForTest { get; set; }

    /// <summary>Called on the analysing thread before each measurement, so a test can hold or fail one.</summary>
    internal Action? AnalysingForTest { get; set; }

    internal int ResultsCreatedForTest => Volatile.Read(ref _resultsCreated);

    internal int BuffersOutstandingForTest => Volatile.Read(ref _buffersOutstanding);

    internal int SparesForTest
    {
        get
        {
            lock (_spareGate)
                return _spare.Count;
        }
    }

    private static Func<IFramePayload, RectI, bool> AlwaysShown(Action<IFramePayload, RectI> uiApply)
    {
        ArgumentNullException.ThrowIfNull(uiApply);
        return (payload, dirty) =>
        {
            uiApply(payload, dirty);
            return true;
        };
    }

    // Engine thread.
    private void OnFrameAvailable(IFramePayload payload)
    {
        bool post;
        lock (_gate)
        {
            if (_disposed)
            {
                // Dispose unsubscribed, but a raiser that had already read the invocation list can
                // still deliver here. The payload owns an engine frame-pool slot; dropping it strands
                // that slot permanently and the viewport eventually stops publishing.
                payload.Dispose();
                return;
            }

            var displaced = _slot;
            displaced?.Dispose();
            _dirty = displaced is null ? payload.DirtyRect : RectI.Union(_dirty, payload.DirtyRect);
            _slot = payload;

            post = !_dispatchPending;
            _dispatchPending = true;
        }

        if (post)
            _post(Drain);
    }

    // UI thread.
    private void Drain()
    {
        IFramePayload? payload;
        RectI dirty;
        lock (_gate)
        {
            payload = _slot;
            dirty = _dirty;
            _slot = null;
            _dirty = default;
            _dispatchPending = false;
        }

        if (payload is null)
            return;

        try
        {
            if (_uiApply(payload, dirty))
                QueueAnalysis(payload);
        }
        finally
        {
            // Exactly once, and only after the upload and the copy: both read the pooled buffer this
            // payload still owns.
            payload.Dispose();
        }
    }

    // UI thread, while the payload still owns its pixels.
    private void QueueAnalysis(IFramePayload payload)
    {
        var request = Analysis;
        if (_uiAnalysis is null || !FrameAnalyzer.Wants(request, payload.IsPreviewQuality))
            return;
        int stride = payload.Stride;
        var pixels = payload.PixelsBgra;
        if (stride < 4 || pixels.Length < stride)
            return;

        var buffer = ArrayPool<byte>.Shared.Rent(pixels.Length);
        Interlocked.Increment(ref _buffersOutstanding);
        pixels.CopyTo(buffer);
        var job = new AnalysisJob(++_jobSequence, buffer, pixels.Length, stride, request);

        AnalysisJob? replaced;
        bool dispatch;
        lock (_jobGate)
        {
            replaced = _job;
            _job = job;
            dispatch = !_analysisPending;
            _analysisPending = true;
        }

        if (replaced is not null)
            ReturnBuffer(replaced.Buffer);
        if (dispatch)
            Dispatch(AnalyseLatest);
    }

    // UI thread.
    private void Dispatch(Action run)
    {
        if (AnalyseOnForTest is { } test)
            test(run);
        else
            (_worker ??= new FrameAnalysisWorker()).Post(run);
    }

    // Analysis thread.
    private void AnalyseLatest()
    {
        AnalysisJob? job;
        lock (_jobGate)
        {
            job = _job;
            _job = null;
            _analysisPending = false;
        }

        // Dispose took the job and returned its buffer.
        if (job is null)
            return;

        var result = Rent();
        bool measured = false;
        try
        {
            AnalysingForTest?.Invoke();
            FrameAnalyzer.Analyze(
                job.Buffer.AsSpan(0, job.Length),
                job.Stride,
                job.Stride / 4,
                job.Length / job.Stride,
                job.Request,
                ClippingLimits.Default,
                result
            );
            measured = true;
        }
        catch (Exception)
        {
            // Nothing above this thread would catch it, and an escape would end the process; the next shown frame
            // measures again.
        }
        finally
        {
            ReturnBuffer(job.Buffer);
        }

        if (!measured)
        {
            Recycle(result);
            return;
        }

        long sequence = job.Sequence;
        _post(() => Deliver(sequence, result));
    }

    // UI thread.
    private void Deliver(long sequence, FrameAnalysisResult result)
    {
        bool disposed;
        lock (_gate)
            disposed = _disposed;

        // Runs can finish out of order when more than one thread runs them; an older picture's result arriving after a
        // newer one's would put the histogram back a frame.
        if (disposed || sequence <= _delivered || _uiAnalysis is null)
        {
            Recycle(result);
            return;
        }
        _delivered = sequence;
        _uiAnalysis(result);
    }

    private void ReturnBuffer(byte[] buffer)
    {
        ArrayPool<byte>.Shared.Return(buffer);
        Interlocked.Decrement(ref _buffersOutstanding);
    }

    private FrameAnalysisResult Rent()
    {
        lock (_spareGate)
        {
            if (_spare.TryPop(out var spare))
                return spare;
        }
        Interlocked.Increment(ref _resultsCreated);
        return new FrameAnalysisResult();
    }

    /// <summary>
    /// Takes a result back for reuse once nothing reads it: the canvas returns the one a newer result replaced. A
    /// result handed back twice is kept once, so two frames are never measured into the same object.
    /// </summary>
    internal void Recycle(FrameAnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        lock (_spareGate)
        {
            if (_spare.Count < SpareLimit && !_spare.Contains(result))
                _spare.Push(result);
        }
    }

    public void Dispose()
    {
        IFramePayload? parked;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            parked = _slot;
            _slot = null;
            _dirty = default;
        }

        _source.FrameAvailable -= OnFrameAvailable;
        parked?.Dispose();

        AnalysisJob? pending;
        lock (_jobGate)
        {
            pending = _job;
            _job = null;
        }
        if (pending is not null)
            ReturnBuffer(pending.Buffer);

        // Joins a run that is already measuring, so its buffer is back before this returns.
        _worker?.Dispose();
    }

    private sealed record AnalysisJob(long Sequence, byte[] Buffer, int Length, int Stride, FrameAnalysisRequest Request);
}
```

- [ ] **Step 4: Wire the canvas to the new pump**

In `src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs`:

(a) Replace the Task 5 auto-property (its summary stays) so a pump that already exists picks the seam up:

```csharp
    /// <summary>
    /// Runs the frame pump's analyses on the caller's schedule instead of the pump's worker thread, so a test sees each
    /// result in order on its own thread; null, the default, is the worker.
    /// </summary>
    internal Action<Action>? AnalyseOnForTest
    {
        get => _analyseOnForTest;
        set
        {
            _analyseOnForTest = value;
            if (_pump is { } pump)
                pump.AnalyseOnForTest = value;
        }
    }
```

and add the backing field directly after `private ViewportFramePump? _pump;`:

```csharp
    private Action<Action>? _analyseOnForTest;
```

(b) In `RespecViewport`, change both pump constructions to:

```csharp
        if (_pump is null && workspace.Frames is { } existing)
            _pump = new ViewportFramePump(existing, ApplyFrame, PublishAnalysis, _post)
            {
                Analysis = _analysis,
                AnalyseOnForTest = _analyseOnForTest,
            };
```

and

```csharp
        _pump ??= new ViewportFramePump(frames, ApplyFrame, PublishAnalysis, _post)
        {
            Analysis = _analysis,
            AnalyseOnForTest = _analyseOnForTest,
        };
```

(c) Delete the `ShowFrame` method Task 5 added (its `// UI thread, via the pump.` comment line included), and put that comment line directly above `ApplyFrame`'s `/// <summary>` instead.

(d) Replace `PublishAnalysis` and delete `DropAnalysis` (the two methods between the `AnalysisUpdated` event and `ClearAnalysis`) with:

```csharp
    // UI thread, via the pump: the measurement of a frame ApplyFrame reported as shown.
    private void PublishAnalysis(FrameAnalysisResult analysis)
    {
        if ((_analysis & MeasuredParts) == 0)
        {
            // Measured on the analysis worker before the request was dropped; nobody wants it now.
            _pump?.Recycle(analysis);
            return;
        }
        var replaced = LatestAnalysis;
        LatestAnalysis = analysis;
        _clipSource = null;
        if (replaced is not null && !ReferenceEquals(replaced, analysis))
            _pump?.Recycle(replaced);
        AnalysisUpdated?.Invoke(this, EventArgs.Empty);
    }
```

- [ ] **Step 5: Run the delivery and capture tests to verify they pass**

Run: `tools/test.sh --project editor FrameAnalysisDelivery`
Expected: PASS, 24 tests.

Run: `tools/test.sh --project editor CanvasCompareCapture`
Expected: PASS, including `AWithheldFrame_IsNotMeasured`.

- [ ] **Step 6: Add the drain-cost timing test, measure, and set its budget**

In `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs`, add `using Darkraise.Imaging.Editor.Testing.Fakes;` and `using Darkraise.Imaging.Primitives;` to the usings in alphabetical position, add this constant after `private const int Height = 1080;`:

```csharp
    private const int DrainBudgetMs = 0;
```

and add this test after `BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget`:

```csharp
    /// <summary>
    /// What the drain pays for a shown, measured frame since measurement moved to the worker: copying a two-megapixel
    /// frame for it. The budget is four times the best of nine measured when this test landed, rounded up to whole
    /// milliseconds; a Release figure, so a Debug build skips, and not hardware-gated.
    /// </summary>
    [Fact]
    [Trait("Category", "Timing")]
    public void DrainingATwoMegapixelFrameForAnalysis_FitsItsBudget()
    {
        Assert.SkipWhen(
            IsDebugBuild,
            "The drain budget is measured in Release: run tools/test.sh --project editor -c Release FrameAnalysisTiming"
        );
        var pixels = new byte[Width * Height * 4];
        var source = new FakeFrameSource();
        var posted = new Queue<Action>();
        var runs = new Queue<Action>();
        using var pump = new ViewportFramePump(source, (_, _) => true, _ => { }, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalyseOnForTest = runs.Enqueue,
        };

        var best = TimeSpan.MaxValue;
        for (int i = 0; i < 12; i++)
        {
            source.Emit(new FakeFramePayload(pixels, Width * 4, new RectI(0, 0, Width, Height)));
            long start = Stopwatch.GetTimestamp();
            posted.Dequeue()();
            var elapsed = Stopwatch.GetElapsedTime(start);
            if (i >= 3 && elapsed < best)
                best = elapsed;
        }

        // Each drain after the first replaced the unstarted job, so one run was dispatched and one buffer is held.
        Assert.Single(runs);
        Assert.Equal(1, pump.BuffersOutstandingForTest);
        Assert.True(
            best <= TimeSpan.FromMilliseconds(DrainBudgetMs),
            $"the best of nine drains took {best.TotalMilliseconds:F2} ms"
        );
    }
```

Run: `tools/test.sh --project editor -c Release DrainingATwoMegapixelFrameForAnalysis`
Expected: FAIL with `the best of nine drains took <m> ms`, because the budget is still 0. Read `<m>`.

Set `DrainBudgetMs` to `ceil(4 × m)` (for example, a measured 1.73 ms gives `ceil(6.92) = 7`), and change the summary's sentence "measured when this test landed" to "measured when this test landed (`<m>` ms on the development machine, 2026-10-18)", with the measured figure written in.

Run: `tools/test.sh --project editor -c Release FrameAnalysisTiming`
Expected: `DrainingATwoMegapixelFrameForAnalysis_FitsItsBudget` PASSES; `BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget` is skipped with the reference-machine message.

- [ ] **Step 7: Run the editor suite**

Run: `tools/test.sh --project editor`
Expected: 0 failed (Debug: both timing tests skip).

Run: `tools/test.sh --project editor -c Release`
Expected: 0 failed; the 2 ms test is the only skip by the reference-machine message.

- [ ] **Step 8: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCompareCaptureTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs
git add src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCompareCaptureTests.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs
git commit -m "perf(canvas): measure frames on a worker thread" -m "The render lane no longer measures frames. The drain copies a shown
frame's pixels into a pooled buffer and hands it to one analysis
worker, latest-wins; the result is posted back for PublishAnalysis.
Withheld, refused and displaced frames are never copied (spec 6.1)."
```

### Task 7: Close the register rows

**Files:**
- Modify: `docs/superpowers/registers/2026-10-18-framework-closeout.md` (row 1)
- Modify: `docs/superpowers/registers/2026-10-14-editor-redesign.md` (row 69)
- Modify: `docs/superpowers/notes/2026-10-15-editor-redesign-followups.md` (the Task 29 and Task 70 lines under "Parked" and the Task 29 line under "Discovered during tasks")

**Interfaces:**
- Consumes: the commit subjects (Contracts).
- Produces: nothing.

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Find the commits and the measured drain figure**

```bash
git log --format='%h %s' -12 | rg 'move HardwareFingerprint|gate the 2 ms test by machine|measure frames on a worker thread'
rg -n 'DrainBudgetMs =|ms on the development machine' tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTimingTests.cs
```

Write down the three short hashes (call them FP, GATE and WORKER) and the drain figure and budget (DRAIN ms, BUDGET ms).

- [ ] **Step 2: Close the rows**

In the commands below, replace FP, GATE, WORKER, DRAIN and BUDGET with the values from Step 1. `REG` is the register script: `C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register`.

```bash
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
bash "$REG" set docs/superpowers/registers/2026-10-18-framework-closeout.md 1 done --note "plan docs/superpowers/plans/2026-10-18-closeout-analysis-worker.md: step 1 measured 4.47 ms alone (contention, no regression); analysis on a worker for shown frames only (WORKER); 2 ms test gated to the reference machine (GATE, FP); drain copy DRAIN ms, budget BUDGET ms"
bash "$REG" set docs/superpowers/registers/2026-10-14-editor-redesign.md 69 done --note "closed by closeout plan 1 (docs/superpowers/plans/2026-10-18-closeout-analysis-worker.md): alone the test took 4.47 ms on 2026-10-18, so 63-76 ms was parallel contention; it now runs in a non-parallel collection and only on the reference machine (GATE); spec 6.1's worker fallback is built (WORKER)"
bash "$REG" check docs/superpowers/registers/2026-10-18-framework-closeout.md
bash "$REG" check docs/superpowers/registers/2026-10-14-editor-redesign.md
```

Expected: both `check` commands report no error.

In `docs/superpowers/notes/2026-10-15-editor-redesign-followups.md`, append to the end of each of these three lines (same line, after its last character):

- the line starting `- Task 29: cannot-verify 29-b (spec §6.1 worker fallback needed before Task 30?)` (ER-P-T29-b): ` — **Closed 2026-10-18** by closeout plan 1: spec 6.1's worker fallback is built (WORKER).`
- the line starting `- Task 70: the owner decision before Task 70 (2 ms frame-analyser gate` (ER-P-T70-gate): ` — **Closed 2026-10-18** by closeout plan 1: measured 4.47 ms alone on this non-reference machine; the gate now runs only on the reference machine (GATE) and analysis runs on a worker (WORKER).`
- the line starting `- Task 29: banking the bins is slower on this machine` (ER-D-T29): ` — **Closed 2026-10-18**: tracked as editor-redesign register row 69, closed by closeout plan 1.`

- [ ] **Step 3: Verify**

Run: `rg -c 'Closed 2026-10-18' docs/superpowers/notes/2026-10-15-editor-redesign-followups.md`
Expected: `3`.

Run: `rg -n '^\| 1 \|' docs/superpowers/registers/2026-10-18-framework-closeout.md` and `rg -n '^\| 69 \|' docs/superpowers/registers/2026-10-14-editor-redesign.md`
Expected: each row's State cell reads `done` and its note names the commits.

- [ ] **Step 4: Commit**

```bash
git add -f docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-14-editor-redesign.md docs/superpowers/notes/2026-10-15-editor-redesign-followups.md
git commit -m "docs(registers): close closeout plan 1 rows"
```
