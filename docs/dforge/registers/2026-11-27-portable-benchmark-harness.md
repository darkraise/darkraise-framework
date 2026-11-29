# Portable benchmark harness — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R10)
**Covers:** docs/dforge/specs/2026-11-27-portable-benchmark-harness-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R10 A portable (net10.0) benchmark harness runs every R4 row and records the native baseline beside it. | docs/dforge/plans/2026-11-27-portable-benchmark-harness.md | A1-A18 (A19: row 2) | done | merged 2026-11-27; A19 carried by row 2 |
| 2 | A19: one windows=true macos=true dispatch of the branch is green (hosted runners refused to start: billing; tied to codec register row #3) | - | - | deferred | hosted runners refused to start (billing) on 2026-11-27, run 46010701732 |
| 3 | I1 (supersedes the Task 5 park preflight-26): png_bench's timed decode applies no transforms while the managed decode expands, so palette, sub-8-bit and tRNS inputs pass the same-work check while timing unequal work; add a guard before any palette or sub-8-bit corpus row | - | - | open | - |
| 4 | I3/T1: an encode row checksumming its inputs instead of its encoded outputs passes every check, and the C# encode bytesOut is never pinned to a value; add tests before an epic adds rows | - | - | open | - |
| 5 | M1: the decode checksum covers a second RGBA decode, not the timed decode's output | - | - | open | - |
| 6 | M3/C13: BenchCommand routes every non-decode row id to PngEncodeRow (RowIds and the ternary are two parallel registries) | - | - | done | fixed by data epic 9 (docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md §3.9): one row registry |
| 7 | M4: spec §3.3's build string lacks zlib; edit it to match rows.json (amendment A4) | - | - | open | - |
| 8 | M6: the A2 job summary table was never read back | - | - | open | - |
| 9 | M7 (rest): untested contract paths: timeout stderr kept, bytesOut validation, sizes from the last round, encode check skipped when only encode runs | - | - | open | - |
| 10 | M8: the harness README does not list the row and ledger fields (spec §3.9) | - | - | open | - |
| 11 | M9: host and toolchain are null in a report stopped by a harness error; pool runners show libpng 1.6.57 and 1.6.48 while spec §2 assumes 1.6.48 | - | - | open | - |
| 12 | S1-S6: build recipe substitutes {source}/{out} unquoted into bash -c; corpus checked by size not sha256 at run time; rows.json tool specs reach sudo apt-get without rejecting a leading '-'; png_bench sizeof(double)*passes not overflow-checked; hostname published in results.jsonl and the artifact; --options validated as literal {} natively but parsed as JSON in managed | - | - | open | - |
| 13 | F4-F11 and png_bench volatile: libpng warnings discarded; BenchCommand catch keeps only e.Message; malformed --options reported as 'takes no options'; commit() ignores git's return code; host facts degrade to None and stay ledger-eligible, loadavg raises; host load never judged; stderr kept only on failure; png_bench 'message' written between setjmp and longjmp is not volatile | - | - | open | - |
| 14 | Re-review: load_table checks key presence, not value types (a list id or string bar raises TypeError, no report); missing-key, unknown-native and malformed-natives branches, the '(gated)' summary text and BUILD_TIMEOUT have no test; commit() lets a git timeout or missing git raise | - | - | open | - |
| 15 | T3, T5-T12: redundant PreflightTests.test_table_row_not_listed; untested guards (invalid bytesOut, zero rounds/passes, negative warmup, resolve_corpus branches, native-side failures, OSError paths); C# CLI error inputs; C# fixtures all RGBA8; PngBenchSourceTests greps source; tests pinned to detail; expected checksum taken from code under test; environment coupling; small redundancies | - | - | open | - |
| 16 | C14-C17, C21-C23, C26: catch (Exception) prints only e.Message; options validated differently on the two sides and repeated --warmup/--passes keep the last; RowResult record over mutable arrays; shared helpers live on PngDecodeRow; run.py has no __main__ guard; ledger dedupe key is runId alone and commit() may write ''; Linux-only calls unguarded; register.json owningDoc uses a repository-root path | - | - | open | - |
| 17 | The pool host reports vector256=false (no AVX2 exposed to the VM); decide whether bench baselines need a host with AVX2 | - | - | open | - |
| 18 | Pool timing flakes seen during the run: EditorServerTests pipe-instance test, Sourced11 A17 grace-window test, RestClientBodyTimeoutTests streaming tests, CrawlClientTests robots budget test | - | - | deferred | already tracked by the conformance register's pool timing flake row |
