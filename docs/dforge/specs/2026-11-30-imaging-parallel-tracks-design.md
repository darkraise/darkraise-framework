# Imaging parallel tracks — design

**Written 2026-11-30.** Revises how the portable media stack programme
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, roadmap M2-M14) is executed: one persistent imaging
worktree, and epics run in parallel by sub-sessions and sub-agents in temporary worktrees inside it.

**Execution strategy:** inline — one session edits the documents in `../darkraise-framework-imaging` on
`feat/imaging-parallel-tracks`.
**Depth:** light — approach

## Decisions

- Owner request, 2026-11-30: "add the rule for framework imaging implementation and related plans: always use one
  worktree darkraise-framework-imaging as worktree, Revise the remaining plans to make them can run parallel, dforge
  will run them in parallel via sub-session and sub-agent".
- Parallel model. Asked: "One checkout holds one branch at a time, and parallel builds of the same projects share
  obj/ and bin/. How should parallel imaging epics work with the single worktree ../darkraise-framework-imaging?"
  Answer: "Home + temp worktrees (Recommended)": the imaging worktree is the only persistent one and runs the
  orchestrating session; each parallel epic runs as a sub-session or sub-agent in a temporary isolated worktree on its
  own `feat/<slug>` branch, created by the harness and removed after the merge.
- Process. Asked: fast mode or the full dforge flow. Answer: "Full dforge flow (Recommended)".
- Spec review, 2026-11-30: A10 (scope: the whole media programme M2-M14 plus the Imaging engine and editor), A11
  (three epics in flight, builds sharing 10 GB), A12 (the home session merges green epics into local `master` by
  itself) and A13 (Engine on managed codecs stays in M5 with the codecs merged by then): each answered "Right".

Early CI: none

Finish: keep

Worktree: in-place

## 1. Problem

The programme spec (§7 "Parallel tracks") gives every epic its own persistent worktree
`../darkraise-framework-<slug>`. M1 left eight such worktrees beside the primary checkout, each cleaned up by hand on
2026-11-30. The owner wants one imaging worktree, like the data programme's `../darkraise-framework-ef`, while keeping
the epics parallel. No remaining epic (the 66 M2-M14 epics of the programme spec's §8 table) has a spec or plan yet, so "the
remaining plans" are the roadmap's epics: what each waits for decides which can run together.

dforge 5.3.0 executes every plan inline in one session and never creates a worktree from inside a linked worktree
(`skills/using-git-worktrees/SKILL.md`, Step 0). Parallelism therefore comes from the harness: an orchestrating
session starts sub-sessions or sub-agents with the harness's own worktree isolation, which places each worktree under
the primary checkout's `.claude/worktrees/` (`../darkraise-framework/.claude/worktrees/<name>`, git-ignored,
`.gitignore` line 382), whichever worktree the session runs in, on a branch the harness names, based at `origin/master`.

## 2. Scope

The rule covers every plan and epic of the portable media stack roadmap (M2-M14, the framework side) and any change
under `src/Darkraise/Imaging`, `src/Darkraise.Win32UI/Imaging`, `src/Darkraise.Imaging.Editor`, their test projects
(`Darkraise.Imaging.*`, `tests/Darkraise.Tests/Imaging`, the Imaging folders of `Darkraise.Win32UI.Tests`) and the
programme's tooling (`tools/conformance`, `tools/fuzz`, `tools/benchmarks`, `tests/Darkraise.Benchmarks`,
`tests/Darkraise.Fuzzing`, `tests/Darkraise.AotTests`). It does not cover the data programme (its own worktree
`../darkraise-framework-ef`), the modder, sourced, automator and darkminal worktrees, or work in the darkcloud
repository.

## 3. Design

### 3.1 The home worktree

- `../darkraise-framework-imaging` is the only persistent imaging worktree. It idles detached at `master`
  (`git switch --detach master`) between runs, like `../darkraise-framework-ef`.
- The orchestrating session (the home session) runs there. It never commits epic work itself; it starts epics, merges
  them and cleans up.
- A small change that is not an epic (a register sweep, a docs fix) may run in the home worktree on a branch cut from
  `master` by `scripts/plan-worktree cut`, while no epic sub-session depends on the home's HEAD.

### 3.2 Epic sub-sessions

- Each epic runs in one sub-session or sub-agent started by the home session with the harness's worktree isolation.
  The harness places its worktree at `../darkraise-framework/.claude/worktrees/<name>` (under the primary checkout,
  git-ignored; the primary checkout itself stays on `master`) on a branch it names, based at `origin/master`, not at
  local `master` (probe, 2026-11-30). The epic session's first commands therefore put it on `feat/<slug>` at local
  `master`: `git branch -m feat/<slug>`, then `git reset --keep master` (`git switch -c feat/<slug> master` when HEAD
  is detached); it confirms `git rev-parse HEAD` equals `git rev-parse master` before any other work.
- Sub-agents (the harness's `isolation: "worktree"`) are the unattended default: the probe found the Skill and Agent
  tools and `plan-worktree check` exit 4 there. A headless sub-session (`claude -p -w <name>`) is refused every Bash
  command that needs approval, so the home session starts one only after the owner has given sub-sessions a
  permission mode or allowlist; it never chooses one itself.
- Inside it, the sub-session runs the full dforge flow for its epic as a single session does today: brainstorming,
  spec, plan, execution, gates, final review. Inside a linked worktree dforge creates no further worktree.
- An epic starts only when every epic in its "Waits for" cell (§4) is merged into `master`, and a darkcloud epic only
  after the owner has pushed the release tag it names.
- The H.264, HEVC and AAC parts start only after the owner's licensing ruling (programme spec §10, unchanged).

### 3.3 Width and memory

- At most three epics are in flight at once (A11).
- Every build and test command of an epic sub-session runs in the shared slice `darkraise-build.slice`:
  `systemd-run --scope -q --slice=darkraise-build.slice -p MemoryMax=6G -p CPUQuota=800% -- …`, then
  `dotnet build-server shutdown`. The slice itself is capped once per host boot with
  `systemctl set-property --runtime darkraise-build.slice MemoryMax=10G`, so concurrent builds share 10 GB and an
  overrun kills a build inside the slice, never the host. The home session sets the property before it starts the
  first epic of a boot. Checked on this host 2026-11-30 with a probe slice: `systemd-run --scope --slice=…` ran and
  `systemctl set-property --runtime` set `MemoryMax` on the slice (`LoadState=loaded`).

### 3.4 Finishing an epic

- At its end the sub-session pushes `feat/<slug>` (`ALLOW_PUSH=1`, the `feat/**` exception) for the one CI run per
  epic, and its gates pass on that run.
- The home session merges the branch into `master` in the primary checkout, in completion order, not roadmap order.
  Before the merge the sub-session merges `master` into its branch and reruns the gates that read changed paths
  (`docs/dforge/gates.md`) when `master` moved since its gates ran (A12).
- After the merge the home session removes the temporary worktree (`git worktree remove`), after `git worktree unlock`
  when the harness left it locked, and deletes the local branch (`git branch -d`). The harness removes an unchanged
  worktree by itself; an epic's worktree is never unchanged, so this step is the home session's.
- Milestones still close in order, through dforge:closing-a-milestone.

## 4. Epic dependencies

"Waits for" lists the epics that must be merged into `master` before an epic starts. It is inferred from the
requirements (§4 of the programme spec) and the layering of its §7; an epic session that finds a missing dependency
adds it to the programme spec's §8 table and to this table, recomputes the waves downstream of it, and records the
change as a ruling (`tools/tests/test_media_epic_dependencies.py` holds the two tables equal). "Wave" is the
earliest round in which the epic can start when every epic takes one round: 1 + the highest wave it waits for. The
programme spec's §8 table carries the same two columns.

| Epic | Milestone | Waits for | Wave |
|---|---|---|---|
| JPEG codec | M2 | - | 1 |
| PNG and APNG | M2 | - | 1 |
| GIF codec | M2 | - | 1 |
| WebP codec | M2 | - | 1 |
| Simple formats: BMP, ICO, TGA, PNM, QOI | M2 | - | 1 |
| Resampling and colour | M2 | - | 1 |
| Image metadata | M2 | - | 1 |
| Serving pipeline | M2 | JPEG codec, Resampling and colour, Image metadata | 2 |
| darkcloud off ImageSharp and MetadataExtractor | M2 | every other M2 epic; tag v2.1.0 | 3 |
| Font parsing | M3 | - | 1 |
| Vector canvas | M3 | - | 1 |
| Glyph rasterization | M3 | Font parsing, Vector canvas | 2 |
| Shaping and layout | M3 | Font parsing | 2 |
| Portable text backend and subsetting | M3 | Glyph rasterization, Shaping and layout | 3 |
| SVG renderer | M3 | Vector canvas, Glyph rasterization, Shaping and layout | 3 |
| darkcloud sketches and SVG thumbnails | M3 | SVG renderer; tag v2.2.0 | 4 |
| PDF parser and security | M4 | - | 1 |
| PDF image filters: JBIG2, CCITT, JPEG 2000 | M4 | - | 1 |
| PDF text extraction | M4 | PDF parser and security, Font parsing | 2 |
| PDF renderer | M4 | PDF parser and security, PDF image filters: JBIG2, CCITT, JPEG 2000, Vector canvas, Glyph rasterization, JPEG codec, Resampling and colour | 3 |
| darkcloud PDF on the framework | M4 | PDF renderer, PDF text extraction; tag v2.3.0 | 4 |
| PDF writer | M5 | PDF parser and security, Portable text backend and subsetting | 4 |
| PDF editing, forms and signatures | M5 | PDF writer; the CMS ruling (programme spec §10) | 5 |
| TIFF codec | M5 | JPEG codec, PDF image filters: JBIG2, CCITT, JPEG 2000 | 2 |
| Engine on managed codecs | M5 | JPEG codec, PNG and APNG, GIF codec, WebP codec, Simple formats: BMP, ICO, TGA, PNM, QOI, TIFF codec, PDF image filters: JBIG2, CCITT, JPEG 2000 | 3 |
| EPUB polish | M6 | - | 1 |
| Kindle formats | M6 | - | 1 |
| FictionBook | M6 | - | 1 |
| DjVu | M6 | - | 1 |
| Archives and comics | M6 | - | 1 |
| HTML5 DOM and sanitizer | M6 | - | 1 |
| Markdown | M6 | HTML5 DOM and sanitizer | 2 |
| Office documents | M6 | - | 1 |
| Audio metadata | M6 | - | 1 |
| darkcloud library on the framework | M6 | every other M6 epic; tag v2.5.0 | 3 |
| CSS parsing and cascade | M7 | HTML5 DOM and sanitizer | 2 |
| Layout engine | M7 | CSS parsing and cascade, Shaping and layout | 3 |
| Pagination and page rendering | M7 | Layout engine, Glyph rasterization, EPUB polish, Kindle formats, FictionBook | 4 |
| Ebook conversion | M7 | Pagination and page rendering, PDF writer, DjVu | 5 |
| AVIF decode | M8 | - | 1 |
| AVIF encode | M8 | AVIF decode | 2 |
| HEIC decode | M8 | - | 1 |
| HEIC encode | M8 | HEIC decode | 2 |
| JPEG XL codec | M8 | JPEG codec | 2 |
| darkcloud HEIC/AVIF without heif-convert | M8 | AVIF decode, HEIC decode, Serving pipeline; tag v2.7.0 | 3 |
| DNG decode | M9 | TIFF codec, JPEG codec | 3 |
| Vendor raw decode | M9 | DNG decode | 4 |
| Inference kernels | M10 | - | 1 |
| OCR preprocessing and layout | M10 | Resampling and colour | 2 |
| OCR recognition | M10 | Inference kernels, OCR preprocessing and layout | 3 |
| Searchable PDF and darkcloud OCR | M10 | OCR recognition, PDF writer; tag v2.9.0 | 5 |
| Media containers | M11 | - | 1 |
| Royalty-free video decode | M11 | Media containers, AVIF decode, WebP codec | 2 |
| H.264 and HEVC decode | M11 | Media containers, HEIC decode; the licensing ruling | 2 |
| Audio decode | M11 | Media containers (AAC part: the licensing ruling) | 2 |
| Streaming packaging | M11 | Media containers | 2 |
| Royalty-free video encode | M12 | Royalty-free video decode, AVIF encode | 3 |
| H.264 and HEVC encode | M12 | H.264 and HEVC decode, HEIC encode; the licensing ruling | 3 |
| Audio encode | M12 | Audio decode (AAC part: the licensing ruling) | 3 |
| Transcoding pipeline | M12 | Royalty-free video decode, Royalty-free video encode, Audio decode, Audio encode, Resampling and colour, Streaming packaging | 4 |
| darkcloud off ffmpeg | M12 | every other M11 and M12 epic; tag v2.11.0 | 5 |
| Fuzz campaigns complete | M13 | every M2-M12 epic | last |
| Performance budget met | M13 | every M2-M12 epic | last |
| Ported-code notices audited | M13 | every M2-M12 epic | last |
| API documentation and samples | M13 | every M2-M12 epic | last |
| Release per milestone and final darkcloud move | M14 | every M13 epic | last |

Wave 1 holds 23 epics; with three in flight (A11) it is the first several rounds.

## 5. Deliverables

1. `CLAUDE.md`, Git Workflow: an "Imaging work has one worktree" paragraph beside the data paragraph (§2 scope,
   §3.1-§3.4 in short), and the "One worktree per project" paragraph naming the imaging worktree.
2. The programme spec: its `**Execution strategy:**` line, §7 "Parallel tracks" replaced by this design's §3 in
   short, §8's table with the "Waits for" and "Wave" columns of §4, §9's merge sentence ("in roadmap order" →
   completion order), §10's ghr-capacity risk naming the three-epic width, and a note on §8's "Engine on managed
   codecs" row that it covers the codecs merged by M5 while each later raster codec epic (AVIF, HEIC, JPEG XL, DNG,
   vendor raw) adds its format to the engine itself (A13).
3. The owner's memory: a new note for the imaging worktree rule, its `MEMORY.md` line, and the media fast-track
   note's point 3 ("one worktree and branch each") replaced by a link to the new note.
4. The item register `docs/dforge/registers/2026-11-30-imaging-parallel-tracks.md` with `**Covers:**` naming this
   spec.

No code changes, no CI change and no change to the data programme's documents.

## Acceptance

A1. [demo, high] `CLAUDE.md`'s Git Workflow section has an imaging paragraph naming `../darkraise-framework-imaging` as the only persistent worktree for the scope of §2, idle detached at `master` between runs.
A2. [demo, high] The imaging paragraph says each parallel epic runs as a sub-session or sub-agent with the harness's worktree isolation, in the worktree the harness places under the primary checkout's `.claude/worktrees/`, on `feat/<slug>` moved to local `master` as the epic session's first commands (the harness bases it on `origin/master`), and that the home session merges it into `master` in the primary checkout and then removes the worktree and the local branch.
A3. [demo, neg, high] No document this change edits tells a session to create `../darkraise-framework-<slug>` for imaging work: `rg -n 'darkraise-framework-<slug>' CLAUDE.md docs/dforge/specs/2026-11-24-portable-media-stack-design.md` prints nothing.
A4. [test, high] The programme spec's §8 table has the columns Epic, Milestone, Requirements, Waits for and Wave, and each of its 66 M2-M14 epics has a non-empty Waits for cell and a Wave cell.
A5. [demo, high] Every Waits for cell names only epics of the §8 table, a release tag, an owner ruling, or "every … epic", and no epic waits, directly or through others, for itself.
A6. [demo, high] The programme spec's `**Execution strategy:**` line, §7 and §9 describe the home worktree, temporary epic worktrees and completion-order merges; milestones still close in order through dforge:closing-a-milestone.
A7. [demo, neg, high] The data programme's paragraph in `CLAUDE.md`, the data specs and the data registers are unchanged (`git diff master -- docs/dforge/specs/*data* docs/dforge/registers/*data*` prints nothing).
A8. [demo, high] A memory note records the imaging worktree rule with its why and how-to-apply lines, `MEMORY.md` lists it, and the media fast-track note's point 3 points to it instead of "one worktree and branch each".
A9. [demo, high] The register `2026-11-30-imaging-parallel-tracks.md` names this spec in `**Covers:**` and `scripts/register check` reports 0 errors.
A10. [demo, confirmed] The rule's scope is the whole portable media stack roadmap (PDF, ebooks, OCR, video and audio included) plus the existing Imaging engine and editor folders, not only image codecs.
A11. [demo, confirmed] At most three imaging epics are in flight at once, and their builds and tests share `darkraise-build.slice` capped at 10 GB per boot.
A12. [demo, confirmed] The home session merges each finished epic into local `master` as soon as its gates pass, without asking, as the data programme does; the owner still pushes `master` and tags.
A13. [demo, confirmed] "Engine on managed codecs" (M5, R56) stays in M5 and covers the codecs merged by then (JPEG, PNG and APNG, GIF, WebP, the simple formats, TIFF and the PDF image filters); each later raster codec epic (AVIF, HEIC, JPEG XL, DNG, vendor raw) adds its format to the engine's import and export itself.

## Riskiest assumption

That a sub-session or sub-agent started from the home worktree with the harness's worktree isolation gets a worktree
under `../darkraise-framework-imaging/.claude/worktrees/`, based at the home's HEAD, and can run dforge's skills
there (Skill tool, `scripts/plan-worktree check` exit 4). Evidence so far: `.gitignore` lines 380-382 ignore
`.worktrees/` and `.claude/worktrees/`; the Agent tool documents `isolation: "worktree"` as "gives the agent its own
git worktree (auto-cleaned if unchanged)". Probed 2026-11-30, the assumption was wrong on placement and base: a
sub-agent (`isolation: "worktree"`) and a headless sub-session (`claude -p -w probe-subsession`), both started from
the home worktree, got `../darkraise-framework/.claude/worktrees/<name>` under the primary checkout, on a
harness-named branch (`worktree-<name>`) at `origin/master` (883e91171, 140 commits behind local `master`). The
sub-agent had the Skill and Agent tools and `plan-worktree check` exit 4, and the harness removed its unchanged
worktree; the sub-session had both tools, but its Bash call was refused for approval, and its worktree stayed locked
after exit. §1, §3.2, §3.4 and A2 follow these results.
