# Rulings made (every ledger line containing 'Ruling:', in order)
2. Ruling: finish preference keep — project CLAUDE.md standing rule 'end of a plan: commit locally, keep the branch, no merge, no push; do not ask' — owner must merge by hand if they wanted a merge
3. Ruling: pre-flight — 6 findings and 1 park, see rulings-preflight-plan.md; 18 same-wave pairs found uncoupled, no wave serialized — none
4. Task 8: Ruling: amendment A1 — step 5 mutation 'if (false)' raises CS0162 under TreatWarningsAsErrors, replaced by a non-constant never-true condition — the pinning tests would get no red check
5. Task 10: Ruling: amendment A2 — spec 4.4 'Na me=Value' acceptance check was missing, added beside the plan's Cat(egory check — one extra short run
6. Task 12: Ruling: amendment A3 — ResolveTransform mutation 'return null;' raises CS0162, replaced by 'if (scale > 0) return null;' — translation test gets no red check
7. Task 25: Ruling: amendment A4 — dropping the culture argument raises CA1305, replaced by CultureInfo.CurrentCulture — culture test gets no red check
8. Task 28: Ruling: amendment A5 — scripts/register path made absolute (no scripts/ folder in the checkout) — none
9. Ruling: amendment A6 (Header) — Architecture line said six sub-waves of three, Parallelism line has eight with Tasks 10 and 13 alone — none, descriptive text only
10. Ruling: header amendment A6 confirmed by a second judge-opus — AMEND, same entry — if wrong, the plan's Global Constraints or Contracts carry a bad rule into every later task
11. Task 13: Ruling: preflight-22 PARK — Teardown sets _logger=null and the Logger getter can recreate a ScriptLogger after teardown when a body outlives TeardownWait; still better than today (Dispose never releases it); Task 13's report must note the edge so it can become a register row — one file handle can leak per script whose body ignores cancellation until process exit
13. Task 1: Ruling: no task review judge — the task commits nothing tracked, so there is no diff to package; I checked branch, clean tree, baseline.md, deleted folders and stray processes myself — a baseline line could be wrong, but each came from the implementer's recorded suite output
14. Ruling: register rows (41 planned rows this plan carries) set to doing and committed as 7b514646 after the branch cut, not before it — Task 1 Step 1 needs a clean tree on master — none
18. Task 2: Ruling: cv-2-1 PARK — the diff matches all 41 inventory sites for tests/Darkraise.Tests (26 CA1826, 9 CA1816, 3 CA1859, 3 CA1852) — a missed site would leave one warning that Task 3's strict build would surface
21. Task 3: Ruling: cv-3-1 PARK — strict build claim is adequately evidenced and nothing in the diff conflicts; Task 28 re-runs the strict --no-incremental build of Darkraise.Tests — a hidden warning would fail the first lane CBUILD
22. Task 3: Ruling: cv-3-2 PARK — Task 7 and Contract C2 cover renaming the Win32UI.Tests VerificationHooksCollection — a missed rename fails Task 7's strict BUILD on CA1711
26. Task 4: Ruling: cv-4-1 PARK — all 63 inventory sites for the seven rules are addressed in the diff (checked line by line) — a leftover would fail Task 7's strict BUILD
30. Task 5: Ruling: amendment A7 — the CA2016 recipe for AsyncContentTests.cs:157 passed the load token that Dispose cancels, so DisposedHost_NeverSwapsInContent never reached the disposed-host guard; recipe now uses CancellationToken.None plus a mutation check — one extra fix round if CA2016 still flags the explicit None
31. Task 5: Ruling: cv-5-1 PARK — build-count claim adequately evidenced, same as cv-3-1; Task 7's strict build catches any leftover
32. Task 5: Ruling: cv-5-2 PARK — unchecked((IntPtr)0xC0380001L) at TextBoxAltRoutingTests.cs:189,201,216 is the plan's CS8778 recipe and clears CA2020 too; Task 7's strict build catches it otherwise
37. Task 6: Ruling: cv-6-1 PARK — 30 -> 0 warning claim accepted, diff counts match, Task 7's strict BUILD catches any leftover
38. Task 6: Ruling: cv-6-2 PARK — UiThreadWatchdogTests.LongActivityOutsideAnyDispatch_IsReported is the row 83 family (same WaitForStall 5 s default) and Task 22 Step 2's 30 s fixes it; row 83's notes must also name this test at Task 22/28 — if the cause differs, Task 22's five-run check shows it
39. Task 6: Ruling: cv-6-3 PARK — the dangling 'Task 2 Step 2' reference resolves inside the plan and the implementer's pattern matches it; no amendment — none
42. Task 7: Ruling: cv-7-1 AMEND (A8, Task 28) — an incremental BUILD skips up-to-date sample projects and re-emits none of their IL2026/IL3050 warnings, so Task 7's warnings: 0 is not a gap, but Task 28 wrote an unmeasured 15 into the register; Step 1 now runs a --no-incremental solution build and counts the sample IL warnings and all others (I also added a mkdir -p for the log folder and one sentence on summing editor shard totals, both beyond the seat's text) — one extra full build in Task 28
43. Task 7: Ruling: cv-7-2 PARK — 'editor passed' suffices for Task 7, which cannot move the editor count; Task 28 sums the per-shard totals against baseline.md — none
46. Ruling: wave 8 base proven by Task 7's SUITES run on 3f02b35 (BUILD errors 0; core 5390/0, win32ui 12218 with one watchdog flake passing alone, editor passed) instead of a second run of the integration check on the same HEAD — if wrong, a lane's first CBUILD/CTEST would show a red base, and the wave 8 integration check runs the full command anyway
50. Task 8: Ruling: cv-8-1 PARK — the report's summarized red (5 of 330, failure modes named), mutation (2 of 37, exactly Gray2/Gray4) and revert (330 of 330) meet the TDD constraint's purpose; only the 'paste raw lines' wording is unmet, and the tests are committed so the run reproduces — lost literal transcript fidelity in one report
53. Task 9: Ruling: cv-9-1 PARK — DirectWriteTextLayout.Dispose sets _disposed before FinalRelease and returns early on a second call, as the brief requires — none
56. Ruling: wave 8 integration check had one failure, UiThreadWatchdogTests.LongActivityOutsideAnyDispatch_IsReported (5.0 s, the row 83 family, third full-run failure of the day); the class alone passed 10/10, so the wave counts as integrated — Task 22 fixes the 5 s default; if it were a real regression it would reproduce alone
59. Task 10: Ruling: the review's spec-deviation finding (\. changed to \. at tools/test.sh:183,189) is behaviour-neutral — I ran both spellings in bash 5.3 and they expand to identical strings — but the plan text is verbatim, so the fix round restores it; the same round adds a real mid-run interrupt check because the first trap run died inside dotnet build — one extra implementer turn
64. Ruling: hand off at the wave 10 boundary (Tasks 11-12) — context-size --wave 2 says handoff (344k of 325k) while a single task would still fit; serializing the wave would give up the plan's parallelism and reach a handoff within a task or two anyway — one fresh session reloads about one task's worth of context
65. Task 7: Ruling: stopped agent a53080b8c8477d336 at handoff — it had already reported DONE_WITH_CONCERNS and its report stands; only the stale listing is cleared — none
66. Ruling: wave 10 base not re-proven with the full integration check — wave 8 integrated green at faa0d98 and the only change since is tools/test.sh (Task 10, reviewed and exercised by its implementer), which the check itself uses — a test.sh regression would surface at wave 10's integration check
70. Task 11: parked — cv-11-1 (green runs known only from the report; PngWicParityTests scan may not cover LFS corpus PNGs) — Ruling: The code stands. The report's evidence meets the brief's acceptance steps, including the PngWicParityTests check; Task 28's full SUITES run repeats it in the framework checkout — a repository PNG with trailing bytes after its ICC checksum would fail at Task 28 instead, costing one late fix round
74. Task 12: parked — cv-12-1 (mutation results known only from the report, outputs summarised not pasted) — Ruling: The code stands. The report's mutation evidence meets the brief's Step 3; same shortfall as cv-8-1 and the tests are committed so the runs reproduce — if a mutation was never run, one pinning test could be vacuous and no later task re-checks it
75. Task 12: parked — cv-12-2 (filter text Imaging.Tests.Windows instead of Imaging.Windows) — Ruling: The substitution leaves no brief requirement unmet; all three files declare namespace Darkraise.Imaging.Tests.Windows — none in practice, Task 28's SUITES run covers any test outside the namespace
80. Task 13: Ruling: cannot-verify (csharpier applied to the three files) — I ran csharpier check on them: clean — none
84. Ruling: wave 12 base proven by the integration check at HEAD c482d1b (Task 13 merged serially as wave 11) — build errors 0 warnings 13, core 5060/0/18, win32ui 12225/0/1 — none
89. Task 14: Ruling: cannot-verify (Task 27 must carry the BMP CanEncode CHANGELOG bullet) — plan line 2697 already holds that exact bullet under Task 27 Step 2 — none
90. Task 16: parked — cv-16-1 (CBUILD/CTEST results known only from the report) — Ruling: The code stands, and the report's evidence meets Step 5; wave 12's integration check builds the whole solution and runs core and win32ui — a missed EpubFile initialiser elsewhere would fail wave 12's integration build with CS9035, costing one late fix round on Task 16
95. Task 15: Ruling: cannot-verify (usings for TiffCompression, MetadataCarry and CodecUnavailableException; mutation results) — the pasted CTEST/WTEST outputs show both test classes compiled and ran 8/8, and the fix round pasted the mutation outputs — none
98. Ruling: wave 12 check's one failure UiThreadWatchdogTests.ActivityLabel_IsCarriedByTheReport is the known 5 s WaitForStall flake in full win32ui runs (handoff.md; Task 22 fixes it) — the class passed 10/10 on three isolated reruns — if wrong, a regression hides behind the flake until Task 22/28's full runs
105. Task 17: parked — cv-17-1 (PNG bytes and 64/0 run known only from the report) — Ruling: The required evidence is there and the code stands; Task 28's SUITES run repeats the comparison on the merged tree, and a bad asset would cost a one-file fix there
106. Task 17: parked — cv-17-2 (possible orphaned using) — Ruling: No orphaned using; MalformedFileException lives in namespace Darkraise.Imaging, a parent of the test namespace, so no using ever served it — none
108. Task 18: parked — cv-18-1 (commit message not verifiable) — Ruling: not a gap, the diff shows the subject word for word as the brief requires; the subject is 57 characters against the 50-character limit, cosmetic and written into the plan — none
109. Task 18: Ruling: cv-18-2 CONFIRMED-GAP (csharpier evidence missing from the report) — I ran csharpier check on TextBackendThreadingTests.cs at the Task 18 ref: clean (Checked 1 files, exit 0) — none
112. Task 19: parked — cv-19-1 (medians and red/green runs known only from the report) — Ruling: Accept the report's evidence; J 340.790, M 1030.451, R 2.934, 3023.7 rounded up to 3050 is consistent and re-measuring here proves nothing, the target gates only on the reference machine — a wrong target is one JSON value, seen only on reference hardware
113. Task 19: parked — cv-19-2 (BenchSample init-only Worst) — Ruling: Settled; BenchmarkHarness.cs declares public double? Worst { get; init; } and three existing rows use the same initializer — none
118. Task 23: Ruling: pc-23-1 AMEND A9 — Task 23 adds two rows but neither updates nor runs ImagingBenchmarksTests, whose exact row-count assertion would fail at the wave 15 check; Step 4 now bumps 20 -> 22 and Step 5 runs WTEST ImagingBenchmarksTests (the file is not in Task 23's Files block, the Step 7 git add of the folder already stages it) — one extra one-line edit if wrong
119. Ruling: amendment A9 (Task 23) applied — see above — none
127. Task 20: parked — cv-20-1 (tile (0,0) only painted, alpha 0x7F, known from the green runs) — Ruling: The code stands; the seat read TestDocs.TwoLayerRgb8 and confirmed layer B paints only tile (0,0) with 0x7F in every channel, so the assertions are right and would fail loudly if the fixture changed
128. Task 20: parked — cv-20-2 (mutation outputs summarised, not pasted) — Ruling: Summarised evidence is enough; the CTEST grep prints exactly the lines the report reproduces, the tests are committed, and Tasks 8 and 12 parked the same shortfall — a 16-bit alpha regression would still break the 0x7F7F assertion
131. Task 21: parked — cv-21-1 (five mutation runs and the final 11/0 run known only from the report) — Ruling: The code stands; the report names each mutation and the tests it failed (mutation 3 also failed HitTestTextRange_GivesOneRectPerLine, a correct consequence a report written without running it would unlikely include), the diff touches only the test file so every mutation was reverted, and Tasks 8, 12 and 20 parked the same shortfall — if a mutation was never run, one test could be weaker than claimed on test infrastructure only
135. Task 22: parked — cv-22-1 (five runs per filter summarised, not pasted) — Ruling: The evidence stands; Step 4 asks for the totals, which the report gives (TimerTests 24, UiThreadWatchdogTests 10, FaultChannelIsolationTests 3, failed 0 in each of five runs), and Task 28's full win32ui run checks the watchdog flake again
136. Task 22: parked — cv-22-2 (scoped save fault consumed by SaveAsync and not by WriteSnapshot) — Ruling: Adequately evidenced; the test itself asserts DiskFullException from SaveAsync after WriteSnapshot with a hit count of 1, so a pass proves both halves, and it uses the sibling test's form; caveat: RecoveryStore has its own session, so this test no longer catches the recovery writer moving back onto the save.temp-write channel (the mirror test ADocumentSave_DoesNotConsume_AnArmedRecoveryFault still checks the other direction)
138. Ruling: wave 14 check's one failure ClipboardTests.SetText_UnderTransientContention_RetriesAndSucceeds ("contender thread never acquired the clipboard", 2 s) is a machine-wide clipboard contention in a full parallel run, not a wave regression — no task of the wave touches clipboard code, and the test passed 5 of 5 run alone — if wrong, a clipboard regression hides behind it until Task 28's full run; Task 28 should list it as a register candidate (new flake, name and message in hand)
144. Task 24: parked — cv-24-1 (YAML check output, --timeout flag position and commit subject not verifiable from the diff) — Ruling: No gap; tools/test.sh parses and documents --timeout and accepts any argument order, the diff matches Steps 1 and 2 exactly, the report states the npx js-yaml fallback printed ok, and a malformed workflow would surface cheaply on its first run
147. Task 23: Ruling: wave merge note — ImagingBenchmarksTests.cs is outside Task 23's Files block — that edit is what amendment A9 added to Step 4, so it is intended — none
148. Task 23: parked — cv-23-1 (SyntheticPng24 and the SizeI using not in the diff) — Ruling: No gap; SyntheticPng24 is on the branch with the C3 members, and the red step failed only on the new row types while the green WBUILD and WTEST runs (BenchmarkHarness 32/0, ImagingBenchmarksTests 1/0) could not pass otherwise
149. Task 23: parked — cv-23-2 (targets scaled on non-reference hardware) — Ruling: Step 6 is met; open.jpeg24 354.181 ms gives R 2.8235, open.png24 176.491 -> 500 and export.png24 1128.447 -> 3200 are the correct round-ups, and a wrong target is a one-line JSON change seen only on reference hardware; Task 26 depends on the row ids only
154. Task 25: Ruling: the review's cannot-verify item (the three EPUB readers end in ?? [] and the two collection Adds take _lock, in unchanged src) — the fix round's pasted mutation outputs show each of those sites turning exactly its own test red and the code reverted clean — none
158. Task 22: Ruling: pc-22-1 AMEND A10 — the watchdog flake is process-static state rewritten by MessageLoop tests running in parallel (ProcessInvokeQueue's Activity("invoke-drain") scope dispose nulls the test's label and zeroes the activity timer), so the 30 s wait alone cannot fix it; Task 22 Step 2 now also adds [Collection("MessageLoop")] to UiThreadWatchdogTests; Task 28's row 83 note should name both Task 22 commits (the wave 15 fix commit and 32cb77e) — one more fix round at the next integration check if wrong
159. Ruling: amendment A10 (Task 22) applied — see above — none
165. Task 26: parked — cv-26-1 (the three row classes, their ids and the namespace using are not in the diff) — Ruling: No gap; the seat read the framework rows and targets file, the three ids match Contract C5, the namespace is already in scope via ExportEstimateBenchRow, and the green DfverifyCommandTests run (4/0) including the coverage test proves every target has a row
173. Task 27: parked — cv-27-1 (build, Step 4 count, awk and TokenGallery results not quoted raw) — Ruling: The code stands; the report states all four Step 5 results (errors 0, count 0, awk empty, TokenGallery 2/0, RenderDirectorTests 10/0 after the fix round) and nothing contradicts them; Task 28's BUILD and SUITES re-check them on the final tree
175. Task 27 -> 28: Ruling: I (the controller) run Task 28 Steps 1, 2 (capture only) and 2a myself as one chained background script (non-incremental build, SUITES, orphan check, capture, bench, darkfoto tests), writing to <workspace>/t28-*.txt, and the implementer writes the acceptance note and register updates from those files — a subagent cannot reliably sit on an hour-long background SUITES run, and these are verification commands, not code — if wrong, a mis-recorded number in the note; the files are the evidence
176. Task 28: Ruling: besides the brief's four new register rows, the implementer adds rows for the candidates the ledger and earlier rulings reserved for Task 28 (preflight-22 PARK; Task 13 minors; Task 22 minor; the wave 14 clipboard flake) and names both Task 22 commits (32cb77e and 58b4689, amendment A10) in row 83's note — fulfils rulings already in the ledger — none
178. Task 28: Ruling: the implementer's capture finding (the Image page shows no orange tile in dark or light) is not a regression — I captured the same page at master (c735f22e, malformed solid.png) in a temporary worktree and it is identical (all three image boxes blank, including the File box, which decodes a generated PNG synchronously); the headless CaptureClient CPU render target does not draw retained bitmaps (Image.OnRender swallows a GetBitmap failure) — so the brief's Step 2 expectation cannot be met by this tooling; the asset's validity rests on PngWicParityTests (64/0, solid.png decodes to all ea580c) — cost if wrong: an Image-page rendering fault would hide behind the capture limitation; a register row records it
179. Task 28: Ruling: pc-28-1 CONFIRMED-GAP — row 40 stays done (its acceptance is §8 item 2, the tests; the asset fix is not a visual change), but its note must cite the capture result and a new open row 111 (tools/capture.sh draws no retained bitmaps); the acceptance note must say spec §8 item 6 (the demo's Image page renders the regenerated solid.png, looked at) is NOT met by this run and stays open for the owner to look at the live demo; the capture client is not fixed here (new scope) — cost if wrong: an Image-page rendering fault stays masked until the owner looks
181. Task 28: Ruling: the reviewer's cannot-verify items are settled without the seat — every commit SHA Task 28 added to the register resolves (git cat-file; the darkfoto SHAs resolve in the darkfoto repo) and the extra rows 107-110 are the controller ruling recorded above — none

# BLOCKED tasks
(none)

# Amendments made
## A1 — Task 8
Reason: The `if (false)` mutation raises CS0162, an error under the core project's TreatWarningsAsErrors, so the mutated build fails.
Cost if wrong: the pinning tests get no red check.
### Old
````text
- [ ] **Step 5: Check the pinning tests by mutation.** In `PngRowConverter.LowBitGray`, change `if (sample == _keyGray)` to `if (false)`. `CTEST PngRowConverterTests` then shows `Gray2_AKeyMatchIsTransparentBlack` and `Gray4_AKeyMatchIsTransparentBlack` failing. Revert, and rerun to `failed: 0`. Paste both outputs into the report.
````
### New
````text
- [ ] **Step 5: Check the pinning tests by mutation.** In `PngRowConverter.LowBitGray`, change `if (sample == _keyGray)` to `if (sample == _keyGray && _keyGray < -1)` (never true, but not a constant: `if (false)` raises CS0162, an error under the project's `TreatWarningsAsErrors`). `CBUILD`, then `CTEST PngRowConverterTests` shows `Gray2_AKeyMatchIsTransparentBlack` and `Gray4_AKeyMatchIsTransparentBlack` failing. Revert, `CBUILD`, and rerun to `failed: 0`. Paste both outputs into the report.
````

## A2 — Task 10
Reason: Spec §4.4 and §8 item 3 name `--exclude-trait 'Na me=Value'` as an acceptance check, and the plan never runs it.
Cost if wrong: one extra short run.
### Old
````text
bash tools/test.sh --project core --exclude-trait 'Cat(egory=Timing' HtmlParser; echo "rc=$?"
# expected: "core: passed" (the "(" in the trait name no longer breaks the filter), rc=0
````
### New
````text
bash tools/test.sh --project core --exclude-trait 'Cat(egory=Timing' HtmlParser; echo "rc=$?"
# expected: "core: passed" (the "(" in the trait name no longer breaks the filter), rc=0
bash tools/test.sh --project core --exclude-trait 'Na me=Value' HtmlParser; echo "rc=$?"
# expected: "core: passed", rc=0 (spec §4.4's check: a space in the trait name builds a valid filter)
````

## A3 — Task 12
Reason: `return null;` as the first line raises CS0162, an error under Win32UI's TreatWarningsAsErrors, so the mutation cannot build.
Cost if wrong: the translation test gets no red check.
### Old
````text
- [ ] **Step 3: Check by mutation.** In `DirectWriteTextLayout.ResolveTransform`, make the first line `return null;`. `WTEST ATranslation_MovesTheInk` fails. Revert. In `WindowsImaging.UseWindowsImaging`, change `Text = options.Text ?? Text` to `Text = Text`. `WTEST UseWindowsImaging_KeepsAHostsTextBackend` fails. Revert. Then the other two, each run with `WBUILD` first and reverted after:
````
### New
````text
- [ ] **Step 3: Check by mutation.** Each mutation below is run with `WBUILD` first and reverted after. In `DirectWriteTextLayout.ResolveTransform`, make the first line `if (scale > 0) return null;` (a bare `return null;` leaves the rest unreachable, CS0162, an error under `TreatWarningsAsErrors`). `WTEST ATranslation_MovesTheInk` fails. Revert. In `WindowsImaging.UseWindowsImaging`, change `Text = options.Text ?? Text` to `Text = Text`. `WTEST UseWindowsImaging_KeepsAHostsTextBackend` fails. Revert. Then the other two:
````

## A4 — Task 25
Reason: Dropping the `IFormatProvider` raises CA1305, an error in the core build, so the mutation cannot build.
Cost if wrong: the culture test gets no red check.
### Old
````text
  - In `ModComparator.CompareModuleInfo`, drop `CultureInfo.InvariantCulture` from the two `NoNormalResources` `ToString` calls: the culture test fails.
````
### New
````text
  - In `ModComparator.CompareModuleInfo`, replace `CultureInfo.InvariantCulture` with `CultureInfo.CurrentCulture` in the two `NoNormalResources` `ToString` calls (dropping the argument raises CA1305, an error in the core build): `CBUILD`, then the culture test fails.
````

## A5 — Task 28
Reason: The `scripts/register add` and `check` paths are relative, and no `scripts/` folder exists in the framework checkout.
Cost if wrong: none.
### Old
````text
  Then add four rows with `scripts/register add`:
````
### New
````text
  Then add four rows with `scripts/register add` (here and below, `scripts/register` means `bash C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register`, the same script as above):
````

## A6 — Header
Reason: The Architecture line contradicts the Parallelism line (six sub-waves of three, against eight sub-waves with Tasks 10 and 13 alone).
Cost if wrong: none; descriptive text only.
### Old
````text
**Architecture:** Wave 1 (Tasks 1 to 7) runs serially in the framework checkout. It records baselines, fixes the 178 strict-analysis warnings of `Darkraise.Tests` and `Darkraise.Win32UI.Tests`, then turns both strict. Wave 2 (Tasks 8 to 25) is six lanes in six sub-waves of three, each task in its own worktree and owning its files: PNG and core codecs, the Windows imaging backends, benchmarks, tooling and CI, automation lifecycle and flakes, and text and mod tools. Wave 3 (Tasks 26 to 28) runs serially: darkfoto's benchmark list, the documentation pass, then the acceptance run and the register.
````
### New
````text
**Architecture:** Wave 1 (Tasks 1 to 7) runs serially in the framework checkout. It records baselines, fixes the 178 strict-analysis warnings of `Darkraise.Tests` and `Darkraise.Win32UI.Tests`, then turns both strict. Wave 2 (Tasks 8 to 25) is six lanes in the eight sub-waves the Parallelism line names (Tasks 10 and 13 each run alone), each task in its own worktree and owning its files: PNG and core codecs, the Windows imaging backends, benchmarks, tooling and CI, automation lifecycle and flakes, and text and mod tools. Wave 3 (Tasks 26 to 28) runs serially: darkfoto's benchmark list, the documentation pass, then the acceptance run and the register.
````

## A7 — Task 5
Reason: Forwarding the load token lets `Dispose` cancel the gate wait, so `DisposedHost_NeverSwapsInContent` never reaches the disposed-host guard and would pass with that guard deleted.
Cost if wrong: one extra fix round if CA2016 still flags the explicit `CancellationToken.None`. Task 7's strict build would catch that.
### Old
````text
  - `CA2016` at `AsyncContentTests.cs:157`: the lambda's `gate.Wait(TimeSpan.FromSeconds(5))` gains the cancellation token the enclosing call receives, as the message names it (`gate.Wait(TimeSpan.FromSeconds(5), <token>)`).
````
### New
````text
  - `CA2016` at `AsyncContentTests.cs:157` (`DisposedHost_NeverSwapsInContent`): the lambda stays `load: _ =>` and its wait becomes `gate.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);`. Never pass the load token here: `Dispose` cancels it, the wait then throws, and the late callback the test exists for never reaches the disposed-host guard. Check by mutation: in `src/Darkraise.Win32UI/Controls/AsyncContent.cs`, change `if (_settled || token.IsCancellationRequested || IsDisposed)` to `if (_settled)`, then `TEST win32ui AsyncContentTests` shows `DisposedHost_NeverSwapsInContent` failing. Revert it, rerun to `win32ui: passed`, and paste both outputs into the report.
````

## A8 — Task 28
Reason: `BUILD` is incremental, so it skips sample projects that are already up to date and does not re-emit their IL2026/IL3050 warnings (Task 7 measured `warnings: 0`). Step 4 nonetheless writes "15 IL2026/IL3050" into row 91 and a new row, and nothing in the plan measures that number after the branch's changes.
Cost if wrong: one extra non-incremental solution build, a few minutes.
### Old
````text
- [ ] **Step 1: Build and run every suite** — `BUILD` (expected `errors: 0`, Task 7 Step 4 count `0`), then `SUITES` (background, Monitor). Expected: three `passed` lines. Each total is the C1 total plus the tests this branch added; list the differences per suite in the acceptance note. Then `pwsh -NoProfile -File tools/orphans.ps1`: expected, nothing this run started.
````
### New
````text
- [ ] **Step 1: Build and run every suite** — `BUILD` (expected `errors: 0`, Task 7 Step 4 count `0`). Then measure the full warning set on a non-incremental build, because an incremental `BUILD` skips up-to-date sample projects and never re-emits their warnings:

```bash
cd /c/Repositories/Personal/darkraise-framework
mkdir -p .superpowers/run
log=".superpowers/run/fullbuild-$(date +%Y%m%d-%H%M%S).log"
timeout 1800 dotnet build "Darkraise Framework.slnx" --no-incremental --nologo -v q >"$log" 2>&1; echo "rc=$?"; dotnet build-server shutdown
w=$(grep -oE "[A-Za-z]:[^(:]*\([0-9]+,[0-9]+\): warning [A-Z]+[0-9]+" "$log" | sort -u)
printf '%s\n' "$w" | grep -cE "samples[\/].*warning IL(2026|3050)"
printf '%s\n' "$w" | grep -vE "samples[\/].*warning IL(2026|3050)" | grep -c .
```

Expected: `rc=0`, then `15`, then `0`. Put both counts in the acceptance note. If the first count is not `15`, use the measured number in place of `15` in the row 91 note and in the fourth new row of Step 4. If the second count is not `0`, stop and report the warnings it lists. Then `SUITES` (background, Monitor). Expected: three `passed` lines. Each total is the C1 total plus the tests this branch added; list the differences per suite in the acceptance note. The editor total is the sum of the per-shard `total` and `skipped` values in the `SUITES` output. Then `pwsh -NoProfile -File tools/orphans.ps1`: expected, nothing this run started.
````

## A9 — Task 23
Reason: Task 23 adds two rows but neither updates nor runs `ImagingBenchmarksTests`, whose exact row-count assertion then fails at the wave 15 check.
Cost if wrong: one extra one-line edit and one short test run.
### Old
````text
- [ ] **Step 4: Register the rows.**
  - In `ImagingBenchmarks.Rows()`, add `new OpenPng24BenchRow(),` and `new ExportPng24BenchRow(),` directly after `new ExportEstimateLatencyBenchRow(),`.
  - In the targets JSON, add after the `export.estimate.ms` row: `{ "id": "open.png24", "target": 2000, "unit": "ms", "gated": true },` and `{ "id": "export.png24", "target": 5000, "unit": "ms", "gated": true },`. Step 6 replaces both targets with measured values.

- [ ] **Step 5: Run the tests** — `WBUILD`, `WTEST BenchmarkHarness`. Expected: `failed: 0`.
````
### New
````text
- [ ] **Step 4: Register the rows.**
  - In `ImagingBenchmarks.Rows()`, add `new OpenPng24BenchRow(),` and `new ExportPng24BenchRow(),` directly after `new ExportEstimateLatencyBenchRow(),`.
  - In the targets JSON, add after the `export.estimate.ms` row: `{ "id": "open.png24", "target": 2000, "unit": "ms", "gated": true },` and `{ "id": "export.png24", "target": 5000, "unit": "ms", "gated": true },`. Step 6 replaces both targets with measured values.
  - In `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/ImagingBenchmarksTests.cs` (this task modifies it too), change `Assert.Equal(20, ImagingBenchmarks.Rows().Count);` to `Assert.Equal(22, ImagingBenchmarks.Rows().Count);`. If the line holds another number, replace that number with `22`.

- [ ] **Step 5: Run the tests** — `WBUILD`, `WTEST BenchmarkHarness`, then `WTEST ImagingBenchmarksTests`. Expected: `failed: 0` for both.
````

## A10 — Task 22
Reason: The watchdog flake comes from MessageLoop tests running in parallel and rewriting the watchdog's static activity label, not from the wait being too short, so a timeout alone cannot fix it.
Cost if wrong: one more fix round at the next integration check; the attribute itself is harmless.
### Old
````text
- [ ] **Step 2: Give the watchdog wait room.** In `UiThreadWatchdogTests.WaitForStall`, change `TimeSpan.FromSeconds(5)` to `TimeSpan.FromSeconds(30)`. The wait returns on the first matching stall, so a passing run is no slower.
````
### New
````text
- [ ] **Step 2: Give the watchdog wait room and serialize it against the message loop.** In `UiThreadWatchdogTests.WaitForStall`, change `TimeSpan.FromSeconds(5)` to `TimeSpan.FromSeconds(30)`. The wait returns on the first matching stall, so a passing run is no slower. Then add `[Collection("MessageLoop")]` on its own line directly above `public class UiThreadWatchdogTests : IDisposable`. `UiThreadWatchdog` is process-static: `MessageLoop.ProcessInvokeQueue` (called by `MessageLoopTests` and `ApplicationExceptionHandlingTests`, both in collection "MessageLoop") opens `UiThreadWatchdog.Activity("invoke-drain")`, and when that runs in parallel its scope's dispose overwrites the test's "OpenProject"/"Startup" label with null and zeroes the activity timer, so the single trip report carries no label and no wait length helps. Joining that collection runs the three classes one after another; nothing else in the suite touches the watchdog's state.
````
