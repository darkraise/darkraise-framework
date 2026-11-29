# NativeAOT platform matrix — requirements

**Source:** programme spec (docs/dforge/specs/2026-11-24-portable-media-stack-design.md), M1 epic #8, R58; owner's answers of 2026-11-29 in this epic's brainstorm
**Covers:** docs/dforge/specs/2026-11-29-aot-matrix-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R58: A NativeAOT-published test app exercises every module and passes in CI on linux-x64, linux-arm64, win-x64 and osx-arm64 | - | - | open | - |
| 2 | R58: every SIMD kernel has a scalar path and an Arm (AdvSimd) path beside its x86 paths | - | - | open | - |
| 3 | Hosted, after billing (owner, 2026-11-29: windows-latest, macos-latest and ubuntu-24.04-arm; the epic proves linux-x64 on the pool and closes only after billing is restored and one dispatch passes on all four platforms) | - | - | open | - |
| 4 | Add 128-bit paths here (owner, 2026-11-29: this epic adds a Vector128 path to each engine kernel family that has only 256-bit and scalar paths, bit-identical to scalar, with forced-path tests) | - | - | open | - |
| 5 | Programme modules (owner, 2026-11-29: the app exercises the programme's folders, Imaging codecs, pixels, the engine's kernels and a document round trip, and IO, plus each later epic's folder as it lands) | - | - | open | - |
| 6 | Push x64, hosted at close (owner, 2026-11-29: every push runs the app on the pool; ci.yml input aot=true runs all four platforms; gate 9 requires that dispatch green at a milestone close only) | - | - | open | - |
| 7 | Hand-written check app (owner, 2026-11-29: a new tests project with plain registered checks, no reflection, all of core rooted, SIMD paths compared with scalar, a results file and a non-zero exit on any failure) | - | - | open | - |
