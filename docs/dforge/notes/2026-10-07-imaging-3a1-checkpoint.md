# Imaging phase 3a-1 checkpoint (2026-10-07)

`Darkraise.Imaging` and `Darkraise.Imaging.Editor` gained the seams a second host needs, with nothing a darkfoto user
can see changed: codec plug-ins that own a format of their own (`FileFormat.Plugin`, `FormatId`, `Probe`), a document's
flattened pixels (`ExportService.FlattenToRgba8`, `IExportPort.FlattenToRgba8Async`), a save that writes a flattened copy
and a fingerprint beside the `.dfp` (`DfpSaveOptions.WriteFlattened`, `SaveRefusedException`, the `IDocumentSavePort`
overload, `SourceFingerprint` on the document, surface and editor document), and recovery that can be switched off
(`RecoveryOptions.Enabled`). Plan: `docs/superpowers/plans/2026-10-07-imaging-3a1-engine.md`. Spec sections covered:
§3.1, §3.2 and D-MA13 of `docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md`. Nothing is pushed or
merged; the owner merges.

## Heads

| Repository | Branch | Head | Baseline |
|---|---|---|---|
| darkraise-framework | `feat/imaging-3a1` | the commit that adds this note (`git log -1`) | `master` at `2f9d237a` |
| darkfoto | `main` | `db72bad4`, unchanged | `main` at `db72bad4` |

Framework commits, oldest first: `d1d55ac4` export golden pin, `17908ce1` plug-in id and probe members, `4af77117`
validation and listing, `243bd154` probing after the built-ins, `652154d7` switches that never see `Plugin`, `1d0a2ffc`
`FlattenToRgba8`, `166cee03` manifest fingerprint and writer overload, `bcc3033f` save contract types, `3535642e`
flattened copy inside the save, `f59bfada` fingerprint on open, `0554e478` export port member, `04065c42` save port
overload, `21cd4659` surface and editor document fingerprint, `fa2d3323` recovery switch, `d05c05b6` documentation,
`9ab66147` tests csproj formatting.

## Results

| Check | Baseline (`T/baseline.md`) | Result |
|---|---|---|
| Part A rule: `git diff --stat master -- src/Darkraise src/Darkraise.Win32UI` | n/a | prints nothing |
| Diff scope `git diff --stat master -- src tests` | n/a | only `src/Darkraise.Imaging`, `src/Darkraise.Imaging.Editor` and the three test projects (41 files) |
| `csharpier check` (imaging, editor, the three test projects) | n/a | no unformatted file after `9ab66147` (see below) |
| Framework `Darkraise.Tests` (`tools/test.sh`) | 13,454 passed, 1 skipped | 13,454 passed, 1 skipped, 0 failed |
| Framework imaging suite (`tools/test-imaging.sh`) | 2,738 tests in 27 shards, 0 failed | 2,785 tests in 27 shards, 0 failed, exit 0 (+47, the plan's count) |
| Framework editor suite (`tools/test-imaging.sh --project editor`) | 1,890 tests in 11 shards, 0 failed | 1,903 tests in 11 shards, 0 failed, exit 0 (+13, the plan's count) |
| `ExportGoldenTests` | recorded in Task 2 | total 1, failed 0, skipped 0: every export byte-identical |
| darkfoto build | 0 diagnostics | 0 diagnostics outside the `Darkraise*` source trees |
| darkfoto App tests (list) | 1,110 | 1,110; sequence green, `Darkfoto.App.Tests.Desktop` failed inside the sequence (known foreground refusal, register row 41) and passed alone, 1 of 1 |
| darkfoto Native tests | total 29, failed 0, skipped 1 | total 29, failed 0, skipped 1 |
| darkfoto Verification tests | total 53, failed 0 | total 53, failed 0 |
| darkfoto gates | n/a | format, register, licenses, startup path, tolerances and `verify-aot.ps1` (publish and both smokes) all passed |
| GuiVerify, every check | 57/57 (the 2b figure, reused: no source commit since `3dfe2248` at baseline time) | 57/57 passed, 0 failed, exit 0 |
| Processes | n/a | no `testhost`, `Darkraise.Imaging*.Tests`, `Darkfoto.*`, `dfverify` or `VBCSCompiler` left; build servers shut down in both repositories |

The two `[SystemFontDependent]` font-golden facts passed on this machine in both the baseline and the checkpoint run, so
the imaging suite had no failures at all.

`csharpier check` failed once on `tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`: Task 2's
`ExportGoldens.json` item was a single line longer than the XML width, and Task 2 had only formatted the `.cs` file. It
was formatted and committed on its own as `9ab66147`; the behaviour is unchanged.

## What darkfoto needed

No darkfoto commit was made. Its `WebPCodecPlugin` compiles unchanged against the new default interface members; it
constructs neither `ProbeResult` nor `CodecDescriptor`; it implements none of the three editor ports this plan extends;
and its `SaveAsync(path, null, ct)` calls still bind to the unchanged three-parameter member because the new overload has
no optional parameters. darkfoto was built after Tasks 3, 12, 13 and 14, and its `Shell` namespace (714 tests) was run
after Task 13. Its `git status` shows only the staged `.claude/agents/` deletions and two untracked `.superpowers/`
directories that predate this plan.

## Deferred to 3a-2

- The Open and Place dialog filters finding: the editor has no file dialog of its own, and darkfoto's open filter is a
  hardcoded constant, so whether a second host lists plug-in extensions itself is 3a-2's and Part B's decision.
- The timing allowance of spec §5.1: this plan changes no editor behaviour and adds no work to darkfoto's open path,
  so no timing was measured.
- Register rows 3 and 31, which plan 3a-2 completes.
- Two boundary notes from the task reviews: an exception thrown by a plug-in's `Probe` propagates out of
  `CodecRegistry.ProbeAsync` unwrapped (Task 5), and the flattened-copy callback holds the full RGBA8 buffer while its
  `WicFactory` and stream are alive (Task 10).
