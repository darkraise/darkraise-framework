# Review record: 2026-11-27-portable-benchmark-harness

Plan: docs/dforge/plans/2026-11-27-portable-benchmark-harness.md
Retained: 2026-11-27

Review depth: full (spec)
Final review: clean (commits 373e0c69..e78adece, 1 parked)

## Amendments

## A1 — Header
Reason: The poll must not take the previous dispatch run, and it must not stop on a `null` id when the branch has no earlier dispatch run (Task 1's dispatch). The first seat's A1 does stop on `null` there, so this entry supersedes it.
Cost if wrong: One extra `gh run list` call before each dispatch and up to 120 s of polling.
### Old
````text
- **Dispatch wait** — after the conditions of Global Constraints hold, `gh workflow run ci.yml --ref feat/portable-benchmark-harness -f bench=true` (A19: `-f windows=true -f macos=true` instead); wait 15 s, then `run=$(gh run list --workflow ci.yml --branch feat/portable-benchmark-harness --event workflow_dispatch --limit 1 --json databaseId --jq '.[0].databaseId')` and `gh run watch "$run" --interval 30 --exit-status` (exit 0 green). Artifacts: `gh run download "$run" -n bench-report -D <dir>`. A run's job list: `gh run view "$run" --json jobs --jq '.jobs[] | [.name, .conclusion] | @tsv'`.
````
### New
````text
- **Dispatch wait** — after the conditions of Global Constraints hold (HEAD pushed and its push run finished), in one shell: `newest() { gh run list --workflow ci.yml --branch feat/portable-benchmark-harness --event workflow_dispatch --limit 1 --json databaseId --jq '.[0].databaseId // 0'; }`; `prev=$(newest)` (`0` when the branch has no dispatch run yet); `gh workflow run ci.yml --ref feat/portable-benchmark-harness -f bench=true` (A19: `-f windows=true -f macos=true` instead); `run=0; for i in $(seq 24); do sleep 5; r=$(newest); if [ "$r" != 0 ] && [ "$r" != "$prev" ]; then run=$r; break; fi; done`. If `$run` is still `0` (no new run within 120 s), go to the rulings ladder. Then `[ "$(gh run view "$run" --json headSha --jq .headSha)" = "$(git rev-parse HEAD)" ]` must succeed; otherwise go to the rulings ladder, because the run is not of the pushed HEAD. Then `gh run watch "$run" --interval 30 --exit-status` (exit 0 green). Artifacts: `gh run download "$run" -n bench-report -D <dir>`. A run's job list: `gh run view "$run" --json jobs --jq '.jobs[] | [.name, .conclusion] | @tsv'`.
````

## A2 — Task 5
Reason: The Smoke step's compile fails at link time with `undefined reference to symbol 'zlibVersion'`, because `--libs libpng` gives only `-lpng16`.
Cost if wrong: none beyond one extra `-lz` on the link line.
### Old
````text
cc -O2 -Wall -Wextra -o "$RUNNER_TEMP/png_bench" tools/benchmarks/png_bench.c $(pkg-config --cflags --libs libpng)
````
### New
````text
cc -O2 -Wall -Wextra -o "$RUNNER_TEMP/png_bench" tools/benchmarks/png_bench.c $(pkg-config --cflags --libs libpng zlib)
````

## A3 — Task 6
Reason: The real-table test pins rows.json to spec §3.3's object, so its SPEC_TABLE must carry the amended build string (header Contracts, A1), not the spec's literal one.
Cost if wrong: the test pins one string that differs from the spec's literal text until spec §3.3 is updated.
### Old
````text
- `tools/tests/test_bench_run.py::RowTableTests::test_real_table_holds_the_two_png_rows` (unit): `tests/Darkraise.Benchmarks/rows.json` loads to exactly spec §3.3's object (A1); fails today because the file does not exist.
````
### New
````text
- `tools/tests/test_bench_run.py::RowTableTests::test_real_table_holds_the_two_png_rows` (unit): `tests/Darkraise.Benchmarks/rows.json` loads to exactly spec §3.3's object with `natives.png.build` replaced by `cc -O2 -o {out} {source} $(pkg-config --cflags --libs libpng zlib)` (A1; Contracts `rows.json`); fails today because the file does not exist.
````

## A4 — Header
Reason: Spec §3.3's build string cannot link the `zlibVersion()` that spec §3.5 requires, because zlib is only a private dependency of libpng.pc. The table's build string adds the `zlib` module, and the rest of the table stays exactly as the spec has it.
Cost if wrong: rows.json differs from the spec's literal text in one string until the owner updates spec §3.3.
### Old
````text
- **`rows.json`** — `tests/Darkraise.Benchmarks/rows.json`, exactly spec §3.3's JSON (two rows, `natives.png` with `source`, `build`, `tools`), 2-space indent, trailing newline.
````
### New
````text
- **`rows.json`** — `tests/Darkraise.Benchmarks/rows.json`, exactly spec §3.3's JSON (two rows, `natives.png` with `source`, `build`, `tools`) except that `natives.png.build` is `cc -O2 -o {out} {source} $(pkg-config --cflags --libs libpng zlib)` (zlib named because png_bench calls `zlibVersion()` directly and libpng.pc lists zlib only as private; `tools` unchanged, since the harness's own tools carry `pkg:zlib=zlib1g-dev`), 2-space indent, trailing newline.
````
