# Handoff notes — docs/dforge/plans/2026-11-24-codec-architecture.md

## Owner constraints
- Finish action: merge back to master locally (owner answer, 2026-11-24).
- Early CI every task: pushing feat/codec-architecture with ALLOW_PUSH=1 is consented (spec Decisions).
- "skip CI for now, run the suite on local only" (2026-11-24): Task checks run the portable suite locally (see ledger Ruling).
- Task 7 timing gate: local Linux run accepted ("accept it, keep going"); after the miss, "redesign the sink path, keep going".

## Gotchas
- Task checks run locally while CI is off: capped scope (CPUQuota=300%, MemoryMax=6G), build tests/Darkraise.Tests Release -m:2, run the dll with --filter-not-trait Category=Timing --filter-not-trait Category=Corpus; baseline failures are listed in the ledger rulings.
- Mutation checks: back the file up and restore with cp, never `git checkout <file>` — that wiped uncommitted task work once (Task 15, re-applied).
- The analyzer refuses `new IndexOutOfRangeException()` and friends (CA2201) even in tests; suppress locally with a reason.
- `docs/dforge/` is gitignored: `git add -f`.
- Judge seats cannot write report files (hook refuses); take the report from the reply and save it yourself.

- CI baseline (amendment A11): a Task check passes on a red run when only baseline tests fail; read `gh run view <id> --log-failed`, never the exit code. Hosted runners are SDK 10.0.404; master CI red since 2026-11-10 (owner should know before merge).
- WIC work compiles on Linux only (`dotnet build tests/Darkraise.Win32UI.Tests -p:EnableWindowsTargeting=true`); WicDecodeCodecTests and WicEncodeCodecTests have never run. Unverified WIC behaviour they arbitrate (Task 19/20 rulings): the EXIF form App1 SaveEx yields, IPTC read by walking embedded readers, IPTC write (JPEG APP13 resource, TIFF top-level IPTC block), XMP reserialisation.
- The Win32UI shell resets cwd to /root/repositories/darkcloud each call when launched from there: prefix every command with `cd <worktree> &&`.
- `.dforge/sdd/2026-11-24-codec-architecture/ci-check.sh <run-id>` waits for a CI run and classifies every failing test as baseline or NEW-FAIL (baseline list inside; keep it in step with the ledger rulings).

- Corpus classes ([Corpus], e.g. PsdTieredOpenTests) read Git LFS pointer files in this worktree: a focused --filter-class run must add --filter-not-trait Category=Corpus or they fail spuriously.
- Task 29 deleted the old seam (Formats.CodecRegistry, IRasterSink, FileFormat, CodecSource, SystemCodecs, MemoryRasterSink): only Codecs.CodecRegistry remains; test sinks are MemoryPixelSink; test PNG encode/decode goes through Darkraise.Imaging.Testing.TestPng.
- Darkraise.Imaging.Testing has its own PixelBuffer struct: inside that namespace write Pixels.PixelBuffer; elsewhere alias it if both namespaces are imported.
- A background security review runs on each commit; Task 28's ruling records one it raised (Scml decode bounds).

## Do not
- Build and test locally (owner 2026-11-24, CI skipped for billing): capped scope, one run at a time. Do not push master; never switch or branch in /root/repositories/darkraise-framework.

## Open questions
- Tasks 19-20 and much of Part 2 are Windows-only (WIC, editor): locally only compilation (EnableWindowsTargeting) is checkable; their tests, and the WIC EXIF prefix form Task 19 must record, wait for a Windows CI run. Assumed: proceed per the owner's local-only ruling, record each unrun class.
- GitHub Actions billing blocks hosted jobs (2026-11-24); Windows and macOS legs of Tasks 2-6 are unchecked until CI returns.
- Homelab pool for the ubuntu leg ([self-hosted, homelab, darkraise-linux]) must be registered in ghr by the owner; until then and until runner-probe.yml is on master, every run falls back to ubuntu-latest.
- Task 24 export IPTC/XMP/EXIF through WIC JPEG and TIFF, and the editor export shards (Tasks 24-26), are unverified until Windows CI runs RegistryExportTests and the editor tests.
