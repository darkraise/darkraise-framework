# Darkraise.Testing feature review and NativeAOT priorities

**Scope of this review** — The findings below describe the starting commit. The [current authoring guide](../src/Darkraise.Testing/README.md) documents the implemented APIs and remaining limits. The [verification report](testing-nativeaot-results.md) covers the branch's measurements.

## Starting point

Reviewed on 2026-12-13 at `5572dfddb`. Scope includes the [runtime](../src/Darkraise.Testing), [generator](../src/Darkraise.Testing.Generators), [Microsoft.Testing.Platform adapter](../src/Darkraise.Testing.Platform) and their use in this repository. The [earlier defect review](testing-review.md) covers fixes already made.

**Keep the generated runner for portable suites.** Address the two ways a test can pass incorrectly first. Then improve theory data and add a small set of assertion overloads. Add class fixtures where setup cost warrants them. Keep the xUnit-based framework tests as an independent reference and defer migrating the editor host until its UI thread semantics can be preserved.

The reasons to keep Darkraise are its manual test registry, predictable grouping and sharding, and crash recovery from a flushed journal. NativeAOT is available in several peers. Before building a general extension model, compare the cost of maintaining it against running one representative suite on `xunit.v3.aot` or TUnit. Include a skipped data row, a shared fixture, cancellation and a crashed child in that trial. Require equivalent reporting, case selection and recovery before switching hosts.

## What can go wrong today

### 1. High priority — a failing async assertion can pass

This compiles with warnings treated as errors. The standalone host reported success and exited 0 on both JIT and win-x64 NativeAOT.

```csharp
[Fact]
public void Forgotten()
{
    Assert.ThrowsAsync<InvalidOperationException>(() => Task.CompletedTask);
}
```

Changing the method to `async Task` and awaiting the same call failed with “No exception was thrown” and exit 1 on both hosts. [ThrowsAsync](../src/Darkraise.Testing/Assert.Exceptions.cs#L47) returns a task. The [generated invocation](../src/Darkraise.Testing.Generators/Emit/ClassEmitter.cs) can only await a task that the test returns. `DRTEST004` catches an async void test declaration, while this example is an ordinary void method.

Add a Roslyn error for discarded `ThrowsAsync` and `ThrowsAnyAsync` calls, including explicit discards. Cover `Record.ExceptionAsync` and async lambdas passed to synchronous `Action` inspectors such as [All and Collection](../src/Darkraise.Testing/Assert.Collections.cs#L14). Accept awaited calls, returned tasks and tasks passed to an awaited `WhenAll`. Bind by symbol so other libraries are unaffected. [xUnit2021](https://xunit.net/xunit.analyzers/rules/xUnit2021) is a useful precedent. This change needs no runtime code.

### 2. High priority for larger suites — selecting one test opens unrelated providers

A temporary host had one control fact and a different theory whose provider printed a marker before yielding. Running only `--filter Control` printed the marker on both JIT and NativeAOT. A slow or blocked provider can therefore delay an unrelated test before its timeout or journal starts.

[BuildForRun](../src/Darkraise.Testing.Generators/Emit/RegistryEmitter.cs#L18) bypasses registration for replay. Otherwise [registration enumerates the provider](../src/Darkraise.Testing.Generators/Emit/ClassEmitter.cs#L146) before the [standalone CLI](../src/Darkraise.Testing/Running/TestHost.cs#L55) or [platform selector](../src/Darkraise.Testing.Platform/DarkraiseTestFramework.cs#L129) chooses cases. Skipped member theories already avoid this work. A provider exception becomes one failed method case, which may itself be filtered out.

Generate method metadata and a direct row factory. Apply only exclusions that are certain before expanding rows, then apply the full existing filters. Preserve row-specific UID selection, trait precedence, registry order and shard membership. Verify that help, replay and unrelated selections never open the provider, a selected provider runs once per discovery request, and broken selected providers still report failure. A test-body timeout alone cannot interrupt synchronous discovery.

### 3. Medium priority — member data depends on declaration order and loses type information

Two small compiler probes reproduced different issues.

| Probe | Observed behavior | Recommended change |
|---|---|---|
| Declare static `Rows(int)` before valid `Rows()` and use `[MemberData(nameof(Rows))]` | `DRTEST010`. Swapping the declarations compiled and ran the matching case. | [MemberSource](../src/Darkraise.Testing.Generators/Model/ModelBuilder.cs#L288) returns on the first unsuitable static candidate. Resolve eligible candidates before diagnosing absence or ambiguity. Test both orders and inherited providers. |
| Supply `TheoryData<string>` to an `int` parameter | Compilation succeeded. Row 0 failed inside the generated delegate with `InvalidCastException`. | [ReadsRows](../src/Darkraise.Testing.Generators/Model/ModelBuilder.cs#L341) checks conversion to `IEnumerable<object?[]>`. Validate known arity and column types at build time. Keep runtime validation with provider, row, column and expected type for untyped arrays. |

Generate typed assignments for supported conversions. An implicit numeric conversion in C# does not make an unbox from boxed `int` to `long` valid. Retain the existing shallow row snapshot for iterators that reuse buffers.

### 4. High priority — equal sets can pass a negative assertion

Given `HashSet<int> a = [1, 2], b = [2, 1];`, a side-by-side JIT check against the repository's xUnit 4.0.2 assertion assembly gave these results.

| Call | Darkraise | xUnit |
|---|---|---|
| `Assert.Equal(a, b)` | Failed at index 0 | Passed |
| `Assert.NotEqual(a, b)` | **Passed** | Failed |
| `Assert.Equal<int>(a, b)` | Passed | Passed |
| `Assert.Equal(new[] { a }, new[] { b })` | Failed | Passed |
| `Assert.Equal(left, right)` with two boxed pairs, key 1 and separate equal integer arrays | Failed | Passed |

This is a [documented limitation](../src/Darkraise.Testing/README.md#the-surface). [Acceptance case A13](../tests/Darkraise.Tests/testing-framework.acceptance.cs#L1596) is still skipped. The [typed sequence path](../src/Darkraise.Testing/Internal/SequenceEquality.cs#L42) can recognize sets. The generic value path compares enumeration order.

Use `Assert.Equal<int>(a, b)` to select the typed sequence overload, or `Assert.False(a.SetEquals(b))` for inequality with the first set's comparer. Add paired equality and inequality overloads for common concrete sets, or diagnose unsafe calls and offer explicit set assertions. Test comparer differences, nulls, duplicates, symmetry, binding changes and nested values. Direct typed key-value pairs already have special handling.

### 5. Medium priority — CI can miss different tests being skipped

[Portable CI](../.github/workflows/portable-tests.yml#L165) compares [ordered discovery UIDs](../tools/ci-list-uids.py) and [total and skipped counts](../tools/ci-summary.py#L172). Two runs can skip different cases while satisfying both comparisons. Index-based [row IDs](../src/Darkraise.Testing/Running/TestClassCases.cs#L106) can also refer to different inputs after a provider reorders data.

Compare the selected UID-to-outcome maps from the two journals on the same OS and configuration. Reject missing, duplicate or unfinished results. Add a negative test that swaps one pass and one skip. For data with a natural key, support optional unique row keys and keep positional IDs as the default for existing suites. Never derive identity from localized display names or by enumerating arbitrary arguments.

## How much xUnit compatibility matters here

The [repository pins xunit.v3 4.0.2](../tests/Directory.Build.props#L5). I counted invocations bound to `Xunit.Assert` or `Xunit.Record` in the current `Darkraise.Tests` project. **76 of 82 distinct signatures matched, covering 29,301 of 29,323 calls.** The matching methods also had the same normalized return types. This measures API demand in one project. It cannot establish full library parity, equivalent behavior, or whether a project would compile after switching namespaces.

| Missing signature | Calls | Example | NativeAOT approach |
|---|---:|---|---|
| `DoesNotMatch(Regex, string)` | 8 | [AOT checks](../tests/Darkraise.Tests/Aot/core-aot.acceptance.cs#L650) | Use the supplied instance to retain its options and timeout. |
| `IsType(Type, object)` | 7 | [Null semantics](../tests/Darkraise.Tests/Data/Query/NullSemanticsGoldenTests.cs#L84) | Check exact runtime type identity. |
| `IsNotAssignableFrom<T>(object)` | 4 | [Codec input](../tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryFrameTests.cs#L80) | Use a typed pattern and verify null behavior. |
| `IsNotType<T>(object, bool)` | 1 | [Bulk execution](../tests/Darkraise.Tests/Data/Saving/BulkExecuteTests.cs#L166) | Mirror the exact and assignable branches of `IsType<T>`. |
| `Subset<T>(ISet<T>, ISet<T>)` | 1 | [GIF manifest](../tests/Darkraise.Tests/Imaging/Conformance/GifManifestGuardTests.cs#L132) | Use typed set operations. Test argument direction with unequal sets. |
| `Equivalent(object, object, bool)` | 1 | [Skip reporting](../tests/Darkraise.Tests/Testing/Containment/ContainmentTests.cs#L159) | This caller compares two unordered string lists. Sort both ordinally and compare sequences, preserving duplicates. A general object graph walker would be unnecessary. |

The first five cover 21 of the 22 unmatched calls. Exercise each against the pinned xUnit version with pass, failure, null and overload-binding checks. A new overload can silently change existing call sites. Keep the [binding comparison](../tests/Darkraise.Tests/Testing/Census/SliceBindingTests.cs) and [differential tests](../tests/Darkraise.Tests/Testing/Assertions/DifferentialTests.cs).

**Data providers affect more migration work.** Of 313 directly declared xUnit `MemberData` attributes on methods, 71 referred to 62 distinct typed row providers across 17 consuming files. These include [per-row skip reasons](../tests/Darkraise.Tests/Imaging/Fuzzing/FuzzReplayTests.cs#L39) and [per-row display names](../tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs#L50). A class-level collection lock cannot supply the shared objects required by [EngineFixtureTests](../tests/Darkraise.Tests/Imaging/Formats/EngineFixtureTests.cs#L7) and [DataGatesAcceptance](../tests/Darkraise.Tests/Data/Guards/data-gates.acceptance.cs#L12). Three [explicit inner-run facts](../tests/Darkraise.Tests/Aot/core-aot.acceptance.cs#L846) must also remain opt-in.

**Census limitation.** The [published census](../src/Darkraise.Testing/README.md#assertion-census) covers an earlier tree. Enabling `DARKRAISE_TESTING_CENSUS` on the [opt-in test](../tests/Darkraise.Tests/Testing/Census/CallSiteCensusTests.cs#L126) failed with `DRDATA001` at `Data/data-bulk-concurrency.acceptance.cs:105`. Its in-memory compilation omits the [project suppression](../tests/Darkraise.Tests/Darkraise.Tests.csproj#L14). That failure is separate from the ordinary suite.

For this review I ran a temporary copy of [CallSiteCensus](../tests/Darkraise.Tests/Testing/Census/CallSiteCensus.cs) using the test output and ASP.NET Core references, the existing project suppression, both linked sources, and SDK generators. I used the current project sources, excluding `bin` and `obj`, without adding the old IO/Text slice. I grouped `Sites(compilation, "Xunit")` by normalized original definition and matched public Darkraise methods using `Signature` and `TypeName`. This comparison omits generic constraints, optional defaults, parameter names and nullable reference annotations. For typed rows I counted attributes with a unique static field, property or zero-argument method on the specified owner whose declared result contains `Xunit.TheoryDataRow<…>`. This is a conservative count. Update the maintained census to consume the actual project inputs before using it as an ongoing migration gate.

## Feature comparison

The following are documented capabilities of each library. Some have narrower support in NativeAOT. Local execution covered Darkraise and the pinned xUnit baseline. The other frameworks were reviewed through upstream documentation.

| Area | Darkraise today | Peer reference and decision |
|---|---|---|
| Discovery and invocation | C# incremental generator, direct calls, inherited tests, source locations, static and instance methods, `void`, `Task`, `ValueTask`. Open generic test types and generic methods are rejected. | [xUnit AOT](https://xunit.net/docs/getting-started/v3/native-aot) and [TUnit](https://tunit.dev/docs/execution/engine-modes/) also generate tests. Keep one generated path for both builds. |
| Parameterization | Inline constants, static member fields, properties and zero-argument methods, `TheoryData<T1…T8>`, object arrays. No row metadata, class sources, async providers or matrices. | [xUnit AOT member data](https://api.xunit.net/v3-aot/4.0.1/Xunit.MemberDataAttribute.html) includes typed rows, tuples and asynchronous sources. [MSTest](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-writing-tests-data-driven) and [TUnit](https://tunit.dev/docs/writing-tests/data-driven-overview/) offer combinations. [NUnit](https://docs.nunit.org/articles/nunit/writing-tests/attributes.html) adds pairwise cases. Prioritize typed rows. |
| Lifetime and sharing | Fresh instance per test, constructor output helper, async initialization, sync or async disposal. Cleanup errors can be combined with test failures. No shared fixture injection. | [xUnit](https://xunit.net/docs/shared-context) has class, collection and assembly fixtures. [MSTest](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-writing-tests-lifecycle) has class and assembly hooks. [TUnit](https://tunit.dev/docs/writing-tests/class-data-source/) supports scoped injection. Add class scope first. |
| Selection | ID substrings, include/exclude traits, listing, minimum counts, runtime and static skips, MTP UIDs and tree filters. No explicit-only mode. | [xUnit](https://api.xunit.net/v3/3.2.2/Xunit.FactAttribute.html) and [NUnit](https://docs.nunit.org/articles/nunit/writing-tests/attributes.html) distinguish explicit tests. Give both hosts identical opt-in rules. Keep Darkraise filter grammar documented separately from VSTest expressions. |
| Concurrency | [Scheduler](../src/Darkraise.Testing/Running/Scheduler.cs) caps workers, serializes a class or collection and supports exclusive runs. Lower-level cases can name multiple resources. Deterministic [shards](../src/Darkraise.Testing/Running/TestShard.cs) use the first resource, group or ID. | [MSTest](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-writing-tests-controlling-execution) opts into parallelism. [TUnit](https://tunit.dev/docs/execution/parallelism/) offers more granular limits. Preserve current defaults. Locks are process-local. Shared secondary resources can cross shards. |
| Failure handling | Per-case timeout, cancellation token, five-second default grace period, early termination and unstarted results. No automatic retry, process restart or process per case. | [NUnit](https://docs.nunit.org/articles/nunit/writing-tests/attributes.html), [MSTest](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-writing-tests-controlling-execution) and [TUnit](https://tunit.dev/docs/execution/retrying/) support retries. Defer automatic retries. If introduced, preserve every attempt and never retry after an uncontained timeout. |
| Assertions and diagnostics | 33 public assertion names, including spans, collections, precision, exceptions, type checks and runtime skips. Per-item aggregation in `All`. No general multiple-assert scope. 14 generator errors and a CA1822 suppressor. | [NUnit multiple assertions](https://docs.nunit.org/articles/nunit/writing-tests/assertions/multiple-asserts.html) are useful for comparisons. [MSTest analyzers](https://learn.microsoft.com/en-us/dotnet/core/testing/mstest-analyzers/usage-rules) show where data checks can move to compilation. Prioritize false-pass prevention. |
| Tooling and recovery | Standalone executable or MTP 2.5.1, IDE source mapping, `dotnet test`, TRX, JUnit, journal replay and JIT-only coverage. Runtime, generator and adapter are project references with packing disabled. | [MSTest.Sdk](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-sdk) simplifies setup. Provide a checked project template if adoption expands. Preserve the standalone runner and replay without user code. |

### Which comparisons transfer to NativeAOT

- **xUnit v3** added AOT packages in [release 4.0](https://xunit.net/releases/v3/4.0.0). The repository uses the ordinary package for comparison. Its [AOT guide](https://xunit.net/docs/getting-started/v3/native-aot) documents distinct APIs, including obsolete object equivalence and changed extensibility. Use the ordinary package as a behavioral reference only where the desired behavior is explicit.
- **TUnit** defaults to [source-generated discovery and execution](https://tunit.dev/docs/execution/engine-modes/). It is a useful model for richer data and fixtures. The optional reflection engine is unnecessary here.
- **MSTest** documents [automatic source generation for NativeAOT, supported shapes and fallback paths](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-sdk#reflection-source-generator). Test the published shape directly before claiming parity.
- **NUnit** is a useful reference for assertions, fixture lifetimes and combinatorial testing. Its [5.1.0-beta.1 notes](https://docs.nunit.org/articles/nunit/release-notes/framework.html) include a NativeAOT async test fix. That does not establish equivalent coverage for every runner or feature.

## Delivery order and acceptance checks

1. **Protect results.** Add the async analyzer, guard both directions of set comparison and fix member resolution. Restore the opt-in census, then compare outcomes by UID in CI. Include compiler negatives for discarded tasks and valid examples for each supported await pattern. Ensure an unawaited assertion cannot give a green build.
2. **Improve data and assertions.** Add the five small overloads, diagnose typed mismatches and separate filtering from provider expansion. Add opt-in typed row metadata for display name, skip, traits and stable key. Define merge rules, reject duplicate keys and exercise selection, sharding, TRX, JUnit and replay. Keep existing `TheoryData<T>` enumeration source-compatible. Test against the two Imaging examples before considering a larger move.
3. **Add shared lifetime only as needed.** Generate direct construction and injection for `IClassFixture<T>` with an optional output helper on the test class. Create the fixture once for selected runnable cases, dispose it once after the final case, and surface initialization and cleanup errors. Test empty selections, all-skipped classes, parallel classes, cancellation and failures. Never dispose a shared resource under a still-running test. Model collection and assembly scopes separately if a real consumer appears.
4. **Extend selectively.** Explicit tests should be visible but safe by default. Use generated factories for class data, cancellable async enumeration for async sources and bounded, deterministic matrix expansion. Rerun a small migrated slice through both engines before expanding. The [editor test host](../tests/Darkraise.Imaging.Editor.Tests/EditorTestAttributes.cs) relies on custom xUnit discovery, delayed theories and execution on its own thread. Supporting `ClassData` alone would leave that contract unmet.

### NativeAOT release criteria

- Keep [the runtime](../src/Darkraise.Testing/Darkraise.Testing.csproj) dependency-free, the Roslyn component build-only for test consumers, and [MTP](../src/Darkraise.Testing.Platform/Darkraise.Testing.Platform.csproj) optional. Generate direct, closed calls and compile-time diagnostics. Avoid runtime scanning, emit, arbitrary generic construction and broad trimming suppressions. [Native AOT limitations](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/) explain the constraints.
- Preserve `IsAotCompatible`, warnings as errors, and the [core project's](../tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj) separation of JIT coverage from native dependencies. Publish each changed host and execute the artifact. Check both generated entry points and leave the [manual AOT host](../tests/Darkraise.AotTests/README.md) usable without the generator.
- Keep the existing Linux and dispatched [RID checks](../.github/workflows/ci.yml). Exercise failure, timeout, cancellation, malformed data and journal recovery in addition to successful runs. Compare outcomes within each RID, allowing documented platform differences across RIDs.
- Track publish time, binary size, startup, list time and peak memory for large suites. Reuse [the comparison harness](../tools/testing/compare.py#L90) for workloads it covers. Its xUnit project references the ordinary package. Add a native xUnit project before drawing conclusions about relative NativeAOT performance. No comparative performance ranking was measured in this review.

## Local verification

Windows x64, .NET SDK 11.0.101, .NET 10.0.16 and Release configuration. The normal framework build completed with zero warnings and errors. These results describe the reviewed code before any proposed fixes.

| Check | Result |
|---|---|
| [Focused framework and acceptance tests](testing-review.md#verification) | 806 total, 801 passed, 5 skipped, 0 failed. Skips were A13, the opt-in census and three Unix signal cases. |
| Separate opt-in census | Failed on `DRDATA001`. Two runs of the adjusted temporary census produced identical signature tables. |
| Standalone generated host | Both the managed DLL and win-x64 native executable reproduced the forgotten await and eager provider. The native control case and replay both wrote one passing TRX result and one passing JUnit case. Replay did not open the provider. |
| Compiler and assertion probes | Reordered overloads changed `DRTEST010`. The wrong typed row failed at execution. JIT comparison confirmed the set and boxed-pair findings. |
| Portable MTP host discovery | JIT and NativeAOT listed the same 5,140 unique UIDs in the same order. The published host offered reporting and sharding without a coverage option. |
| Portable MTP execution | Excluding `Category=Timing`, each run selected 5,118 cases. Both exited 0 with 5,085 passed, 33 skipped and 0 failed. Every selected ID had exactly one terminal event and the two outcome maps matched. |

### Repeating the portable comparison

From the repository root, build the [portable project](../tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj) with `dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2`, then publish it with `dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r win-x64 -m:2 -o <native-dir>`. Use `dotnet tests/Darkraise.Core.Tests/bin/Release/net11.0/darkraise-core-tests.dll` and `<native-dir>/darkraise-core-tests.exe` as the two hosts. Run them sequentially.

1. Save each host's `--list-tests json` output separately and run `python tools/ci-list-uids.py <jit.json> <native.json>`.
2. Run each with `--not-trait Category=Timing --minimum-expected-tests 4152 --results-directory <absolute-dir> --report-trx --journal <absolute-file>`. Give each run a separate output directory and journal. Check both exit codes.
3. Compare TRX totals with `python tools/ci-summary.py --same-counts jit=<jit-dir> native=<native-dir-for-results>`. In each [journal](../src/Darkraise.Testing/README.md#the-journal), require one unique case and one terminal event per selected ID, then compare the ID-to-outcome maps. Durations and completion order may vary.

This review did not run the Linux or Arm legs, exercise an IDE interactively, benchmark competitors, or establish that every remaining xUnit assembly can publish under NativeAOT.
