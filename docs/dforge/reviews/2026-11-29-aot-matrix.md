# Review record: 2026-11-29-aot-matrix

Plan: docs/dforge/plans/2026-11-29-aot-matrix.md
Retained: 2026-11-29

Review depth: full (spec)
Acceptance QA: complete — 17 pass, 2 fail, 0 flaky, 0 cannot-test, 3 demo
Final review: clean (commits 1f1386693..9edbe50a2)

## Amendments

## A1 — Task 10
Reason: Step 3.1 allows a change to `SimdOps.cs`, but the commit neither formats nor stages it.
Cost if wrong: none; staging an unchanged tracked file is a no-op.
### Old
````text
csharpier format src/Darkraise/Imaging/Compositing tests/Darkraise.AotTests tests/Darkraise.Tests
git add src/Darkraise/Imaging/Compositing tests/Darkraise.AotTests tests/Darkraise.Tests .github/workflows
````
### New
````text
csharpier format src/Darkraise/Imaging/Compositing tests/Darkraise.AotTests tests/Darkraise.Tests
git diff --quiet -- src/Darkraise/Imaging/Pixels/SimdOps.cs || csharpier format src/Darkraise/Imaging/Pixels/SimdOps.cs
git add src/Darkraise/Imaging/Compositing src/Darkraise/Imaging/Pixels/SimdOps.cs tests/Darkraise.AotTests tests/Darkraise.Tests .github/workflows
````

## A2 — Task 16
Reason: the commit leaves out the core and workflow files that the task's Files list modifies, which leaves the pushed minimum behind the registry.
Cost if wrong: none; the pathspecs stage nothing when nothing changed.
### Old
````text
csharpier format tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git add tests/Darkraise.AotTests tests/Darkraise.Tests
````
### New
````text
csharpier format tests/Darkraise.AotTests tests/Darkraise.Tests/Aot tests/Darkraise.Tests/Imaging/Architecture
git diff --name-only -- 'src/Darkraise/Imaging/*.cs' | xargs -r csharpier format
git add tests/Darkraise.AotTests tests/Darkraise.Tests src/Darkraise/Imaging .github/workflows
````

## A3 — Task 16
Reason: nothing checks that the full native check set fits the spec's 10-minute run-step timeout before the epic-end push; the step also counts A7's fourth guard test.
Cost if wrong: a stop for an owner decision when the dev host is slower than the pool.
### Old
````text
Expected: the three tests of `SimdGuardTests` pass. Then publish (C2), run `"$AOT_OUT/darkraise-aot" --expect v128 --minimum-expected-checks <N>` with `N` the workflows' value: exit 0; record the count and the time in the ledger.
````
### New
````text
Expected: the four tests of `SimdGuardTests` pass. Then publish (C2), run `"$AOT_OUT/darkraise-aot" --expect v128 --minimum-expected-checks <N>` with `N` the workflows' value: exit 0; record the count and the wall time in the ledger. If the run takes more than 300 s (half of the 10-minute `timeout-minutes` that spec §3.7 gives every AOT run step; the pool and the hosted runners may be slower than the dev host), stop before Task 17 and report the time and the five slowest checks (from their `pass` lines): the timeout and the input counts are the spec's, so the session changes neither on its own.
````

## A4 — Task 8
Reason: Step 3.1 contradicts Step 1 and spec §3.5, which stop the task when the vector side departs from the rule.
Cost if wrong: none; the departing case already ends the task at Step 1.
### Old
````text
1. `ColorRows.MaxScalar` and `MinScalar`: the rule written once as comparisons and selects on the bits (spec §3.5), no `Math.Max`/`Math.Min`. The 256-bit `Max` and `Min` keep their comparisons-and-selects form if Step 1's record shows they follow the rule; otherwise rewrite them to it.
````
### New
````text
1. `ColorRows.MaxScalar` and `MinScalar`: the rule written once as comparisons and selects on the bits (spec §3.5), no `Math.Max`/`Math.Min`. The 256-bit `Max` and `Min` stay as they are: Step 1 has already stopped the task if they depart from the rule (spec §3.5), so this step never rewrites them.
````

## A5 — Task 13
Reason: the helper list leaves out `AccumulateLuma` and `ApplyPixels`, so a 128-bit width could silently run a scalar body.
Cost if wrong: one twin written for a method that did not need one.
### Old
````text
1. `Sharpening.Apply` and `NoiseReduction.Apply` take `SimdWidth width` instead of `bool vectorize` and pass it to `SpatialKernels` and to their own helpers (`Shrink`, `Luma`, `Chroma`, `AccumulateShrunk`, `AddInto`, `SoftThreshold`, `SmoothStep`, `Load`, `Store`), each gaining a 128-bit body; the default overloads pass `SimdSupport.Detected`.
````
### New
````text
1. `Sharpening.Apply` and `NoiseReduction.Apply` take `SimdWidth width` instead of `bool vectorize` and pass it to `SpatialKernels` and to their own helpers (`Shrink`, `Luma`, `Chroma`, `AccumulateShrunk`, `AccumulateLuma`, `AddInto`, `SoftThreshold`, `SmoothStep`, `Load`, `Store`, and `Sharpening.ApplyPixels`), and to every other method of `Sharpening.cs` and `NoiseReduction.cs` that takes `bool vectorize` or references `Vector256<T>`. Each gains a 128-bit body, written as an overload of the 256-bit one or inside the same method; `V128` never selects a scalar body. The default overloads pass `SimdSupport.Detected`.
````

## A6 — Task 16
Reason: A10's per-method "Vector128 path" has no test: the type-level guard clause and the SIMD checks both pass when a method's `V128` runs the scalar body.
Cost if wrong: a few allowlist entries with reasons for 256-bit-only private helpers in the primitives.
### Old
````text
- `tests/Darkraise.Tests/Aot/SimdGuardTests.cs::Only_SimdSupport_reads_the_acceleration_flags` (unit, A11): over every method of `typeof(SimdSupport).Assembly`, compiler-generated members folded into their declaring method, asserts that the only declaring type whose IL calls `Vector128.get_IsHardwareAccelerated` or `Vector256.get_IsHardwareAccelerated` is `SimdSupport`; and that a fake type reading `Vector256.IsHardwareAccelerated` is named; fails today because `SimdGuard` does not exist (and, before Tasks 10 to 14, because of the sixteen reads outside `SimdSupport`).
````
### New
````text
- `tests/Darkraise.Tests/Aot/SimdGuardTests.cs::Only_SimdSupport_reads_the_acceleration_flags` (unit, A11): over every method of `typeof(SimdSupport).Assembly`, compiler-generated members folded into their declaring method, asserts that the only declaring type whose IL calls `Vector128.get_IsHardwareAccelerated` or `Vector256.get_IsHardwareAccelerated` is `SimdSupport`; and that a fake type reading `Vector256.IsHardwareAccelerated` is named; fails today because `SimdGuard` does not exist (and, before Tasks 10 to 14, because of the sixteen reads outside `SimdSupport`).
- `tests/Darkraise.Tests/Aot/SimdGuardTests.cs::Every_wide_method_has_a_narrow_twin` (unit, A10): `SimdGuard.MissingNarrowTwins(IReadOnlyList<SimdUse> uses, IReadOnlyDictionary<string, string> allowlist)` returns `<Type>.<Method>: references a vector above 128 bits but has no Vector128<T> twin` for each `SimdUse` (overloads merged, compiler-generated members folded in, as `Inventory` gives them) whose `Above128` is true and `Has128` false. It skips a method whose name ends in `V256` when the same type has a method with the same name ending in `V128`, and an allowlisted method (each entry with its reason). The test asserts that the function returns nothing over the `Inventory` of `typeof(SimdSupport).Assembly`. Over fake types declared in the test file, it asserts that `Wide.Run` with only a `Vector256<float>` overload is reported, that `Wide.Run` with a `Vector128<float>` overload beside it is not, and that `Wide.RunV256` beside `Wide.RunV128` is not. It fails today because `SimdGuard` does not exist. A 128-bit twin is therefore an overload of the 256-bit method, a body inside the same method, or the `V128`-named sibling of a `V256` method. A 256-bit-only method that cannot have a twin takes an allowlist entry with its reason.
````

## A7 — Task 17
Reason: the push happens before gate 1, though gates 5 and 6 count only on a pushed tree that contains `master` (`gates.md` preamble, Global Constraints), and gate 3 ("Applies: always") is not listed.
Cost if wrong: none; gate 1 is a local `merge-base` check.
### Old
````text
1. Run the Integration check (push the branch with every commit, wait for the push run). `HEAD` is now the pushed commit, so `tools/ci-dispatch.sh` accepts it.
2. Run the gates that apply through dforge:running-gates (`docs/dforge/gates.md`): 1 and 2; 4 (`tools/gates/fuzz_floor.py`; a target whose source paths the epic touches needs a 61-minute fuzz dispatch on the branch); 5, the push run; 6, `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` (the change edits `src/Darkraise/Imaging/` and `.github/workflows/`; a second pool run, not a second push). Gate 9 waits for hosted billing (decision 2). A gate that needs a fix commit is pushed again before the next dispatch.
````
### New
````text
1. Before any push, run gates 1, 2 and 3 through dforge:running-gates (`docs/dforge/gates.md`). If gate 1 fails, `git merge master` (the data session commits there; the merge brings its files, and nothing else of theirs is edited), rerun the Task check, commit the merge, and run gate 1 again until it is green. Then run the Integration check (push the branch with every commit, wait for the push run). `HEAD` is now the pushed commit that contains `master`, so `tools/ci-dispatch.sh` accepts it.
2. Run the remaining gates that apply: 4 (`tools/gates/fuzz_floor.py`; a target whose source paths the epic touches needs a 61-minute fuzz dispatch on the branch); 5, the push run; 6, `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` (the change edits `src/Darkraise/Imaging/` and `.github/workflows/`; a second pool run, not a second push). Gate 9 waits for hosted billing (decision 2). A gate that needs a fix commit is pushed again before the next dispatch. If `master` moves before gate 6 is green, merge it again, rerun the Task check, push, and rerun gates 1, 4 (for any target whose source paths the merge changed), 5 and 6, as the `gates.md` preamble requires.
````

## A8 — Header
Reason: Tasks 5 and 12 leave two verbatim copies of a generator a kept test still uses; the other seat's fix names the wrong namespace and reaches unrelated helpers.
Cost if wrong: a kept test's inputs depend on the app's copy; or one few-line `Acc.RandomBytes` copy remains.
### Old
````text
- No check pins a digest of floating-point output; expectations are round trips, identities, or two paths agreeing.
````
### New
````text
- No check pins a digest of floating-point output; expectations are round trips, identities, or two paths agreeing.
- A helper copied from a test file into a `SimdChecks.<Family>.cs` file (Task 5 Step 3.2, Task 12 Step 3.3) is not left as a second verbatim copy. When a kept test in that same test file still calls it, declare the app's copy `internal static` in its `SimdChecks.<Family>.cs` file (this overrides "private helpers" in Task 5 Step 3.2; no new file), have the kept test call `SimdChecks.<Name>` (namespace `Darkraise.AotTests.Modules`) through the app's grant to `Darkraise.Tests`, and delete the test file's copy. Two exceptions: members of `Acc` in `shared-codec-primitives.acceptance.cs` stay there, and the app keeps its own private copy, because the file's non-SIMD clauses call them; and same-named helpers in other test files (`Noise`, `SameBits` in `CoarseKernelsTests`, `CoarseParallelTests`, `ColorRowsTests` and the like) are not touched. Record each helper kept in both places in the ledger.
````

## A9 — Header
Reason: the filter term `Darkraise.Tests.Imaging.` matches no test; the engine's tests live in `Darkraise.Imaging.Tests.*`, so the kernel tasks had no regression coverage.
Cost if wrong: a Task check about 3 minutes longer, or a stop on an engine test the epic did not touch.
### Old
````text
**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "(FullyQualifiedName~Darkraise.Tests.Aot.|FullyQualifiedName~Darkraise.Tests.Imaging.)&Category!=Corpus&Category!=Timing"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests and a namespace filter on the suite's own dll, on the dev host under the memory cap (decision 7)
````
### New
````text
**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "(FullyQualifiedName~Darkraise.Tests.Aot.|FullyQualifiedName~Darkraise.Imaging.Tests.)&Category!=Corpus&Category!=Timing"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests and a namespace filter on the suite's own dll, on the dev host under the memory cap (decision 7)
````

## A10 — Header
Reason: plain runs holding ±float.MaxValue beside the NaN make a second NaN pattern inside arithmetic kernels, which spec §3.4 then requires to match bit for bit, and that cannot be met.
Cost if wrong: MaxValue is no longer checked under exact payload rules; a kernel that makes a NaN from finite plain inputs reopens the item.
### Old
````text
  - `static float[] Floats(Random random, int count, bool mixed)`: `count` seeded values (uniform in [-4, 4], one in eight in [0, 1]) into which the edge inputs are written at seeded, distinct positions: with `mixed`, in this order, `+0`, `-0`, `+∞`, `-∞`, the NaNs `0x7FC00000` and `0x7FC12345`, `float.Epsilon`, `float.MaxValue` and `-float.MaxValue` (nine); without, the same order with no infinity and only `0x7FC00000` (six). When `count` is below the number of edge inputs, the array is the first `count` edge inputs in that order and nothing is drawn;
````
### New
````text
  - `static float[] Floats(Random random, int count, bool mixed)`: `count` seeded values (uniform in [-4, 4], one in eight in [0, 1]) into which the edge inputs are written at seeded, distinct positions: with `mixed`, in this order, `+0`, `-0`, `+∞`, `-∞`, the NaNs `0x7FC00000` and `0x7FC12345`, `float.Epsilon`, `float.MaxValue` and `-float.MaxValue` (nine); without, `+0`, `-0`, `0x7FC00000` and `float.Epsilon` (four: no infinity, one NaN pattern, and no `±float.MaxValue`, whose overflow inside an arithmetic kernel would make ∞ − ∞ and a second NaN pattern in a run spec §3.4 holds bit for bit; the largest finite value is an edge input of the mixed runs). When `count` is below the number of edge inputs, the array is the first `count` edge inputs in that order and nothing is drawn;
````
