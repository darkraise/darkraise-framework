# Darkraise framework: the one roadmap

**Written:** 2026-12-27, from a check of every worktree, branch, plan and handoff note.
**Replaces as the place to start:** `docs/dforge/roadmap.md`, `docs/dforge/roadmaps/*.md` and the programme plans. They stay as the detail behind the rows below.
**Keep it current:** when a branch lands or a programme moves, change its row here in the same commit.

**Start a new session with:** `Read docs/dforge/plans/2026-12-27-framework-roadmap.md in /root/repositories/darkraise-framework and go on with item <n>.`
Run it in the worktree the item names.

## Where everything stands

| Item | Programme | State | Branch | Worktree under `/root/repositories/` |
|---|---|---|---|---|
| 1 | Join `origin/master` | done; both were at the same commit on 2026-12-30 | `master` | `darkraise-framework` |
| 2 | Webview | finished and expanded (`2026-12-28-webview-expansion.md`), merged and pushed; the faster script engine too, 2026-12-30 | `feat/webview-js-speed` | `darkraise-framework-webview` |
| 3 | Remote (SSH, SFTP, Telnet) | all 12 parts built and merged | `origin/feat/remote-windows-suite` | none on this host |
| 4 | Imaging and documents | built but for small rests, merged into local `master` 2026-12-31, not pushed; waits for its CI run | `feat/imaging-book-pages` | `darkraise-framework-imaging` |
| 5 | Data module (Entity Framework) | building: SQL front end, hardening, `UseSqlite` with every shared row (phases 1 to 19) and migrations (all but phases 15, 18, 20 and 21) are on the branch, which has `master` merged (2027-01-02); running: interchange with EF Core files, migrations under crashes, the job store on migrations, sample and benchmarks; then CI and documents, performance, release | `feat/data-sqlite-sql` | `darkraise-framework-ef` |
| 6 | Syntax engine (tree-sitter) | building, paused by the owner on 2026-12-27 | `dforge/2026-12-26-2314-syntax-engine-json` | `darkraise-framework-tree-sitter` |
| 7 | Asset viewer | built and merged; acceptance and release open | `master` | `darkraise-framework` |
| 8 | Framework improvement | M0 to M2 closed, M3 to M16 not started | none yet | to be decided |

Landed with this check: `feat/data-performance` (data performance, phases 1 to 5a). Closed: the plans of the portable TIFF codec and of the SQLite storage engine.

## Merge order, and what conflicts

Files in conflict when tried on 2026-12-27:

| Branch | with local `master` | with the imaging stack |
|---|---|---|
| `origin/master` | 2 | 6 |
| `feat/webview-scripting` | 10 | 19 |
| `origin/feat/remote-windows-suite` | 24 | 34 |
| `feat/imaging-book-pages` (2026-12-30) | 0 | - |
| `feat/data-sqlite-sql` (its commits only) | 1 | not tried |
| syntax engine | 0 | 8 |

`origin/master`, webview and remote have landed. Next: the imaging stack; the data and syntax branches whenever they are done. The imaging stack is the largest and still grows, so what is finished should land before it.

## 1. Join `origin/master`

Done.

## 2. Webview

- Report: `docs/dforge/plans/2026-12-17-webview.verify-b.md`; expansion: `2026-12-28-webview-expansion.md`.
- Left, on Windows by hand: the save, `confirm` and `prompt` dialogs, and typing Japanese, Chinese and Korean.
- Preview packages have not been published. A preview no longer waits for macOS; a version tag does.

## 3. Remote

- Merged. Design and part table: `docs/dforge/work/2026-12-22-0433-remote-module/design.md`; its "Put off" table lists
  five follow-ups that no part takes up.

## 4. Imaging and documents

- Programme plan: `docs/dforge/plans/2026-12-16-portable-media-stack.md`; note: `docs/dforge/work/2026-12-23-1245-imaging-wave-b/handoff.md`. Read both in the imaging worktree. A session works there: ask before starting a second one.
- Built and merged into `master`: codecs and their hardening, canvas, glyphs, text backend, SVG, PDF, EPUB and FictionBook, archives and comics, Kindle with KFX, DjVu, Markdown and the HTML sanitizer, Office, audio tags, conversion to EPUB 3, text recognition, media containers, audio and video decoders and encoders, streaming packages, transcoding, books laid out on pages and as PDF, and the hinting of TrueType glyphs.
- Pushed on 2026-12-31: `master` at `8cda72957d` is green on Linux and Windows (run 52917653121), and the packages are published as `2.0.0-preview.63`. macOS and Arm wait for the nightly run. Records: `docs/dforge/work/2026-12-29-1000-imaging-hardening/plan.md`, `docs/dforge/work/2026-12-30-1500-book-pages/plan.md` and `docs/dforge/work/2026-12-31-0230-glyph-hinting/plan.md`.
- Left: text from right to left across elements and vertical writing in pages.
- The Windows part `core` takes 17 of its 20 minutes: split it before more tests join it.
- Two tests failed once each on CI and passed in the next run: `ScenariosTests.A_server_that_refuses_a_tunnel_is_named_by_forward_and_jump` (Remote) and `Postgres.CancellationTests.A_command_completing_despite_cancel_closes_its_connection` (Data).
- The nightly fuzz job of `figure-read` will probably end red without a finding: the merge of its corpus takes more than the 30 minutes of `tools/fuzz/run.py`.
- `feat/net11` moves the framework to .NET 11. It is not merged without the owner's word, and doment and the modder must follow.

## 5. Data module

- Programme plan: `docs/dforge/plans/2026-12-17-data-programme.md`. **Start from the note** `docs/dforge/work/2026-12-22-1407-data-sqlite-sql/handoff.md` in the data worktree; it has the state of each part and the exact commands. The newest plans are only in that worktree and stay uncommitted until their work is.
- About 1,000 changed files there are not committed to the branch. A copy is kept in the local ref `refs/wip/data-checkout`; notes, scripts and plans in `artifacts/data-programme`.

| Epic | Done | Left |
|---|---|---|
| SQLite SQL front end (29 phases) | 1 to 11 committed; most of 12 to 26 written and reviewed | finish joins, foreign keys, pragmas; fixes for aggregates, windows, compounds, alter, update; reviews; 27 to 29; report |
| Server drivers and saving (14 phases) | 1, 11, 14 committed; 2, 5, 6, 7, 8 written | finish 3, 4, 9, 10; then 12 and 13 |
| SQLite provider (24 phases) | 7 and early files of 4, 6, 8, 9 | the rest, after the front end |
| Migrations (23 phases) | 1, 2a, 2b written | fixes for 1 and 2b; 3 to 21 |
| Performance (phases to 20) | 1 to 5a merged | 5b and on, after the epics above |
| Release (35 phases) | plan drafted, not reviewed | everything; its last step makes the API stable |

- First warm measurements against EF Core: 37 of 39 rows are within their bars. Over: `data.sqlserver.orm.list-tracked` (1.24). Undecided: `data.sqlserver.orm.projection-wide` (1.23).

## 6. Syntax engine

- Note: `docs/dforge/work/2026-12-27-0957-syntax-production-readiness/handoff.md` in its worktree, with `plan.md`, `progress.md` and `release.md` beside it. Three earlier parts have their reports.
- All five local gates are open. First: qualify the last 72 of 4,952 sample files, then mend the failures of the development set.
- The owner's rules there: stay in that worktree, no dforge plugin, no push, merge, publish or CI.

## 7. Asset viewer

- Roadmap: `docs/dforge/roadmaps/asset-viewer.md`. Its table says open, but the code of M1 to M8 is on `master` and their register rows say `verify`.
- Next: the closing audit of M1 to M8, then M9: the app tagged 1.0.0 and the owner's checklist. The app is a repository of its own on the owner's Windows machine.

## 8. Framework improvement

- Roadmap: `docs/dforge/roadmaps/framework-improvement.md`; one register for each milestone in `docs/dforge/registers/`.
- M2 (core defects): closed on 2026-12-31. What it left unfixed is M15 row 6.
- M3 frame pipeline, M4 Win32UI controls, M5 core and NativeAOT speed, M6 platform separation, M7 software renderer, M8 Linux, M9 macOS, M10 accessibility, M11 GPU backends, M12 API polish, M13 shared modules, M15 hardening, M16 release: not started. M14 (data and imaging findings) waits for items 4 and 5.

## Nightly run on `master` (52721169134, 2026-12-30)

- `figure-read` fuzzing: its large samples took more than the fuzzer's 10 s. Fixed on 2026-12-31: lines are painted about
  three times faster under the fuzzer and three samples are smaller; a local one-minute run has no finding.
- Corpora: raw.pixls.us did not answer; downloads are now tried again up to three times.
- macOS native build only, cause unknown: both cases of
  `WebPassLimitTests.A_page_that_stopped_before_its_view_had_a_size_goes_on_once_it_has_one` get no frame, and
  `CrashLogProcessTests.An_error_that_nobody_catches_is_written_and_ends_the_program_quietly("thread")` finds
  "Unhandled exception. " on the error output. Native Linux and Windows pass both.

## Questions only the owner can answer

1. Answered: `origin/master` is joined.
2. Webview has landed; which of the nine other questions of its report are still open?
3. Answered: remote has landed.
4. Does "one CI run after everything is done" mean each branch or the whole programme? Recommended: each branch, so that finished work lands.
5. Does a red nightly part hold every merge (gate 14), or only the branches that touch it? Recommended: only those.
6. .NET 11: when, and SDK 11 on this host?
7. Answered: as EF Core, the orders are kept (owner, 2026-12-31).
8. Data: the choices taken for the owner in the performance, migrations, provider and release plans are listed in the data note.

## Rules in force

- The owner pushes `master` and tags. Until a programme is done nothing is pushed or dispatched; everything is checked here, then one CI run (owner, 2026-12-26).
- Fuzz only what changed, few agents, one review, short outputs (owner, 2026-12-26).
- The primary checkout stays on `master`; each programme builds in its own worktree only.
- Heavy jobs of one session stay under 3 GB and six processors. The disk was 96 % full on 2026-12-27.

## Branches that can go

- **Merged into `master`:** `data-findings-sweep`, `data-orphan-docs`, `data-orphans-at-save`, `data-performance`, `data-refused-detection`, `data-sqlite-storage`, `data-sqlserver-provider`, `font-parsing`, `framework-verification-speed` (checked out in `darkraise-framework-speed`), `imaging-bench-netsurf-mirror`, `imaging-decode-limits-doc-restore`, four `imaging-jxl-*`, `imaging-media-plan-revision`, `imaging-metadata-rw2`, `imaging-open-items`, `imaging-origin-sync`, `imaging-tiff-codec`, `imaging-wave-a`, `imaging-windows-test-fixes`, `webview-static`, `win32ui-windows-test-fixes`, all under `feat/`.
- **From before the history was rewritten on 2026-12-15:** about 45, all `auto/*` and the old `feat/*`. Not compared with `master` one by one; do that before deleting any.
