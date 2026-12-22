# Review record: 2026-12-12-m2-merge-review-fixes

Plan: docs/dforge/plans/2026-12-12-m2-merge-review-fixes.md
Retained: 2026-12-12

Review depth: full (spec,task-risk:3)
Acceptance QA: complete — 33 pass, 0 fail, 0 flaky, 0 cannot-test, 4 demo
final review lens test-quality — 0 Critical, 2 Important, 0 Minor; fixed 2, rejected 0
final review lens silent-failures — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts none
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
Test ratio: 3555 test / 993 code lines (1d069b0..d4ac0ff)
Final review: clean (commits 1d069b0..d4ac0ff, 1 parked)

## Amendments

## A1 — Task 3
Reason: Spec decision 8 says `ToString()` never throws; `HtmlComment.ToString()` goes through the writer and would throw under a raw-text parent.
Cost if wrong: one more one-line file edit and one more assertion.
### Old
````text
2. `HtmlDocument.ToString()` and `HtmlElement.ToString()` catch nothing: they run the writer in a mode where a refused raw-text element's buffer is written escaped as C3 states; their xmldoc says so.
````
### New
````text
2. `HtmlDocument.ToString()`, `HtmlElement.ToString()` and `HtmlComment.ToString()` catch nothing: they run the writer in a mode where whatever the check would refuse (a raw-text element's buffer, or a node written on its own under a raw-text parent) is written escaped as C3 states, because spec decision 8 says `ToString()` never throws; their xmldoc says so. `src/Darkraise/Text/Html/Core/HtmlComment.cs` joins this task's Modify files and its Step 5 `git add`. `ToString_of_refused_raw_text_does_not_throw` also asserts that `ToString()` of a comment child holding `</script>` under a DOM-built `script` element returns without an exception.
````

## A2 — Task 6
Reason: Step 1 says the one-tick renewal test fails today, but Step 2's Expected list leaves it out.
Cost if wrong: none, the list only becomes complete.
### Old
````text
Expected: FAIL for the two options theories, `An_infinite_timeout_sweeps_nothing` and `A_maximal_timeout_calls_no_store_method`.
````
### New
````text
Expected: FAIL for the two options theories, `An_infinite_timeout_sweeps_nothing`, `A_maximal_timeout_calls_no_store_method` and `A_one_tick_timeout_renews_at_most_every_millisecond`; `Infinite_intervals_run_no_maintenance` and `No_renewal_runs_when_the_timeout_is_infinite` pass (pins).
````

## A3 — Task 10
Reason: `ServiceContainer.Dispose` clears `_descriptors`, so a descriptor read after the dispose is null in the singleton row.
Cost if wrong: none, reading the descriptor earlier changes nothing else.
### Old
````text
- `T/DependencyInjection/ServiceScopeConcurrencyTests.cs::A_resolve_past_the_disposed_check_does_not_run_the_factory_again` (unit), theory over scoped (in a scope) and singleton (root container): a disposable service whose factory counts calls and blocks its first call on a `ManualResetEventSlim`; thread A resolves and the test waits until the factory is entered; the scope (or container) is disposed; then the test calls the internal entry past the public disposed check (`((ServiceScope)scope).GetOrCreate(container.GetDescriptor(typeof(T))!, factory)` for the scoped row, the container's internal `ResolveDescriptor` for the singleton row); asserts `ObjectDisposedException` at once (C7's check before the lock, so no deadlock) and the call count is 1; releasing the gate, thread A's resolve throws `ObjectDisposedException` and its instance `IsDisposed`; fails today because the second call runs the factory (count 2) and A's instance is cached undisposed.
````
### New
````text
- `T/DependencyInjection/ServiceScopeConcurrencyTests.cs::A_resolve_past_the_disposed_check_does_not_run_the_factory_again` (unit), theory over scoped (in a scope) and singleton (root container): a disposable service whose factory counts calls and blocks its first call on a `ManualResetEventSlim`; the test reads `var descriptor = container.GetDescriptor(typeof(T))!` before anything is disposed (the container's `Dispose` clears its descriptors); thread A resolves and the test waits until the factory is entered; the scope (or container) is disposed; then the test calls the internal entry past the public disposed check with that descriptor (`((ServiceScope)scope).GetOrCreate(descriptor, factory)` for the scoped row, `container.ResolveDescriptor(descriptor, null)` for the singleton row); asserts `ObjectDisposedException` at once (C7's check before the lock, so no deadlock) and the call count is 1; releasing the gate, thread A's resolve throws `ObjectDisposedException` and its instance `IsDisposed`; fails today because the second call runs the factory (count 2) and A's instance is cached undisposed.
````

## A4 — Task 10
Reason: Root-container transients are untracked today (the caller owns them); the step's wording invites tracking them.
Cost if wrong: if the spec meant root transients to be tracked, they keep today's documented caller-owned behaviour.
### Old
````text
2. `ServiceScope` and `ServiceContainer`: stop clearing the per-service locks in `Dispose`/`DisposeAsync`; add C7's `_disposed` checks before the lock and inside it before the factory; in the scoped, singleton and transient paths, call `BeforeTrackForTest`, then `TryTrack` before caching; on false dispose the instance (if disposable), skip the cache and throw `ObjectDisposedException`. `RegisterInstance` (both paths) uses `TryTrack` and on false throws without disposing.
````
### New
````text
2. `ServiceScope` and `ServiceContainer`: stop clearing the per-service locks in `Dispose`/`DisposeAsync`; add C7's `_disposed` checks before the lock and inside it before the factory; in the scoped path, the singleton path and the transient path of a scope (today's `scope.TrackDisposable`), call `BeforeTrackForTest`, then `TryTrack` before caching or returning; on false dispose the instance (if disposable), skip the cache and throw `ObjectDisposedException`. A transient resolved from the root container stays untracked, as today (its caller owns it, and the warning stays): no `TryTrack` there. The transient row of `An_instance_tracked_after_the_drain_is_disposed` resolves in a scope. `RegisterInstance` (both paths) uses `TryTrack` and on false throws without disposing.
````

## A5 — Task 13
Reason: The Global Constraints require `<type>(<scope>): <subject>`; the subject has no scope.
Cost if wrong: none.
### Old
````text
git commit -m "docs: record the M2 merge-review rulings"
````
### New
````text
git commit -m "docs(registers): record the M2 merge-review rulings"
````

## A6 — Task 14
Reason: 5,140 counts the whole suite, but this run excludes the Timing tests; CI's floor for the same command is 4152.
Cost if wrong: a weaker floor on one local run that CI applies anyway; the JIT run of the whole suite still catches lost tests.
### Old
````text
Run: `timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`, then `timeout 900 tools/warnings.sh core`, then `python3 -m unittest discover -s tools/tests -v`, then `export OUT=$(mktemp -d -p /root/tmp)` (create `/root/tmp` first: `/tmp` is a small shared tmpfs) and the NativeAOT publish and run of `darkraise-core-tests` as `CLAUDE.md` gives it, under the memory cap (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$OUT" -m:2 --disable-build-servers`, then `"$OUT/darkraise-core-tests" --not-trait Category=Timing --minimum-expected-tests 5140`; delete `$OUT` afterwards).
````
### New
````text
Run: `timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`, then `timeout 900 tools/warnings.sh core`, then `python3 -m unittest discover -s tools/tests -v`, then `export OUT=$(mktemp -d -p /root/tmp)` (create `/root/tmp` first: `/tmp` is a small shared tmpfs) and the NativeAOT publish and run of `darkraise-core-tests` as `CLAUDE.md` gives it, under the memory cap (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$OUT" -m:2 --disable-build-servers`, then `"$OUT/darkraise-core-tests" --not-trait Category=Timing --minimum-expected-tests 4152`, the floor CI uses for the same run without the Timing tests; delete `$OUT` afterwards).
````
