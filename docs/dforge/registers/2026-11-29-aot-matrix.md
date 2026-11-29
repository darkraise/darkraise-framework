# NativeAOT platform matrix — requirements

**Source:** programme spec (docs/dforge/specs/2026-11-24-portable-media-stack-design.md), M1 epic #8, R58; owner's answers of 2026-11-29 in this epic's brainstorm
**Covers:** docs/dforge/specs/2026-11-29-aot-matrix-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R58: A NativeAOT-published test app exercises every module and passes in CI on linux-x64, linux-arm64, win-x64 and osx-arm64 | docs/dforge/plans/2026-11-29-aot-matrix.md | A1-A8, A14, A18 | doing | - |
| 2 | R58: every SIMD kernel has a scalar path and an Arm (AdvSimd) path beside its x86 paths | docs/dforge/plans/2026-11-29-aot-matrix.md | A9-A11, A13, A21, A22 | doing | - |
| 3 | Hosted, after billing (owner, 2026-11-29: windows-latest, macos-latest and ubuntu-24.04-arm; the epic proves linux-x64 on the pool and closes only after billing is restored and one dispatch passes on all four platforms) | docs/dforge/plans/2026-11-29-aot-matrix.md | A15, A18 | doing | A18 owed: one aot=true dispatch green on all five steps once hosted billing is restored; gate 10 (NativeAOT matrix; gate 9 is the data review since the master merge) at the M1 close |
| 4 | Add 128-bit paths here (owner, 2026-11-29: this epic adds a Vector128 path to each engine kernel family that has only 256-bit and scalar paths, bit-identical to scalar, with forced-path tests) | docs/dforge/plans/2026-11-29-aot-matrix.md | A10, A19 | doing | - |
| 5 | Programme modules (owner, 2026-11-29: the app exercises the programme's folders, Imaging codecs, pixels, the engine's kernels and a document round trip, and IO, plus each later epic's folder as it lands) | docs/dforge/plans/2026-11-29-aot-matrix.md | A7, A12 | doing | - |
| 6 | Push x64, hosted at close (owner, 2026-11-29: every push runs the app on the pool; ci.yml input aot=true runs all four platforms; gate 9 requires that dispatch green at a milestone close only) | docs/dforge/plans/2026-11-29-aot-matrix.md | A14-A17 | doing | - |
| 7 | Hand-written check app (owner, 2026-11-29: a new tests project with plain registered checks, no reflection, all of core rooted, SIMD paths compared with scalar, a results file and a non-zero exit on any failure) | docs/dforge/plans/2026-11-29-aot-matrix.md | A1-A5 | doing | - |
| 8 | Data epic 7: link tests/Darkraise.AotTests/TrxReport.cs (TrxResult input, namespace Darkraise.Testing.Trx) instead of a second writer | - | - | deferred | the data app's writer takes SuiteResult; the data session decides when its app links this file |
| 9 | Sharpening.Apply and Sharpening.Analyse throw ArgumentException (Math.Clamp min > max) when a pixel's whole clamped 3x3 luma neighbourhood is NaN | - | - | deferred | pre-existing, found in this epic's Task 13; the Sharpening SIMD check replaces NaN inputs with 0.5 until fixed; fix: clamp tolerating lo > hi as ColorRows.Clamp does, then drop the check's filter |
| 10 | tools/tests/test_data_gates_acceptance.py: test_a1_manifest_declares_nine_gates_with_the_prefix_line_and_its_tool_tests_pass asserts ten gates since the NativeAOT matrix became gate 10; rename it | - | - | deferred | the data programme's file: this branch changed only the owner-approved counts and titles (2026-11-29); the data session renames the method |
