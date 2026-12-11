# Gates

When the caller names a base, export `GATES_BASE=<sha|all>` before each `Command`. Gates 5, 6 and 13 are evaluated on
a pushed `feat/**` branch whose tree is the merge result, which gate 1 enforces: a branch waiting while another merges
must merge `master`, push again and re-fuzz any target whose source paths changed. A milestone close runs the gates from
a `feat/**` branch created at `master`'s commit, with `GATES_BASE=all`.

Requirement numbers without a prefix are the portable media stack spec's
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`); `data R<n>` are the data module spec's
(`docs/dforge/specs/2026-11-28-data-module-design.md`). `framework R<n>` are the framework improvement spec's
(`docs/dforge/specs/2026-12-06-framework-improvement-design.md`).

## 1. Branch contains master
Command: `git merge-base --is-ancestor master HEAD && echo "contains master"`
Green: `contains master`
Evidence: output
Applies: always
Why: R1-R7 are judged on the tree that merges, so a branch must hold `master` before its CI gates count.

## 2. No new project
Command: `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt && echo "no new project"`
Green: `no new project`
Evidence: output
Applies: always
Why: R1 keeps every programme module in core; a new line in `src-projects.txt` needs the owner's ruling under
  programme constraint 1 (a module needing a specific environment or a third-party library may live elsewhere),
  recorded in the epic's register. data R1 puts the data module in core as well.

## 3. Conformance pending marks
Command: `python3 tools/gates/conformance_pending.py`
Green: `conformance pending: none`
Evidence: output
Applies: always
Why: R5, no deviation from the reference is merged for a format the change touches; a change to shared code
  (`Imaging/Codecs/Dct/`, `IO/Compression/`, `Imaging/Pixels/`) touches no format and is covered by gates 5 and 6.
  A conformance directory with a `manifest.json` maps to the codec folder of its own name when one exists, otherwise
  to the folder named by the part before its first hyphen (names compared case-insensitively with hyphens removed):
  `jpeg-full` maps to `Codecs/Jpeg/`, while a `jpeg-xl` directory beside a `JpegXl` folder maps to `JpegXl`. A change
  under the directory or under its folder touches it; a directory with no folder for either name exits 2. A directory
  without `manifest.json` (`jpeg-encode`, whose manifest is `encode.json`) is not read.

## 4. Fuzz floor
Command: `python3 tools/gates/fuzz_floor.py`
Green: `fuzz floor: met`
Evidence: output
Applies: changes under the programme paths: `src/Darkraise/`, `tests/`, `tools/`, `.github/`,
  `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.editorconfig`, `Darkraise Framework.slnx`
Why: R2 and R3, each target's current code has had at least one clean hour; satisfy it per target with
  `gh workflow run ci.yml --ref <branch> -f fuzz=<id> -f fuzz_minutes=61`, `python3 tools/fuzz/run.py take <artifact dir>`,
  and a commit of the ledger line; the full 24 hours belong to M13. data R4 gives every database parser a fuzz
  target; a driver epic registers it as a `fuzz.` asset, which this gate then reads.

## 5. Push run green
Command: `tools/ci-wait.sh --event push`
Green: exit 0
Evidence: exit
Applies: changes under the programme paths: `src/Darkraise/`, `src/Darkraise.Win32UI/`,
  `src/Darkraise.Win32UI.Generators/`, `tests/`, `tools/`, `.github/`, `Directory.Build.props`,
  `Directory.Packages.props`, `global.json`, `.editorconfig`, `Darkraise Framework.slnx`
Why: the push run enforces the core build at zero warnings with CS1591 an error in the documented folders (R1, R7),
  `CorePortabilityTests` (R1), the fuzz replay rows (R2, R3), the commit-gate conformance rows (R5) and the
  origin-header scan (R6); a push that got no run is remedied by pushing an empty commit; a red run prints its failed
  log. For the data module the run also holds the guard rules and the namespace guard of
  `src/Darkraise/Data/README.md` (data R1, data R2), the origin-header scan over data ports (data R6), and the
  `Category=Database` tests and the NativeAOT data test app against the same servers with matching counts (data R3 on
  linux-x64). For this programme the run also holds the native-reference ratchet test in the portable core suite
  (framework R5) and the scenes job's NativeAOT publish and scene checks on `windows-latest` (framework R7), whose
  budget verdict a push only reports (gate 13 enforces it).

## 6. Full corpus
Command: `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true`
Green: exit 0
Evidence: exit
Applies: changes under the corpus paths: `src/Darkraise/Imaging/`, `src/Darkraise/IO/`,
  `src/Darkraise/Games/DontStarve/`, `tests/assets/verification/`, `tests/Darkraise.Imaging.Testing/`,
  `tests/Darkraise.Tests/Imaging/`, `tests/Darkraise.Tests/Games/DontStarve/`, `tools/conformance/`,
  `tools/lfs-include.py`, `.github/workflows/`
Why: R5, the `Category=Corpus` tests and every conformance gate run only in this dispatch.

## 7. Untrusted-input contract
Command: `true`
Green: for each such parser or decoder, the reviewer names the line where each declared size is checked against a
  caller-settable cap before the allocation it sizes (for a decoder: dimensions, pixel count, frame count,
  decompressed size, nesting depth; for a database parser: packet, row and field lengths, and nesting depth or chain
  length where the format nests or chains, such as array and composite values or page chains), the
  `CancellationToken` check in each row, block, object or message loop (a check once per bounded band of rows counts
  as the row loop's), for a database parser the line where the command timeout ends the read, and that malformed
  input fails only with a `FileFormatException` subclass (a decoder) or a `DatabaseException` subclass of the data
  module (a database parser); and the registered fuzz target that reaches it, which gate 4 covered
Evidence: judgment
Applies: a parser or decoder of external input added or changed, a parser of bytes from a database server or a
  database file under `src/Darkraise/Data/` included
Why: R2's three clauses and data R4's are not all machine-checked.

## 8. Documentation
Command: `true`
Green: each new public type is in a folder whose `.editorconfig` makes CS1591 an `error`, and each new module has a
  section in its folder's `README.md` whose sample equals the test body between `// README:<name>` and
  `// README:end`, checked by a test as `CodecDocumentationTests` does for `src/Darkraise/Imaging/README.md`; for
  `src/Darkraise/Data/` the README is `src/Darkraise/Data/README.md`: the change that adds the module's first public
  type adds its first sample section and the test that holds it, and each later change that adds a public entry
  point an application calls first (a driver's source, a provider's `Use<Provider>` method, the context) adds or
  extends a section
Evidence: judgment
Applies: a public type added under `src/`
Why: R7 and data R7.

## 9. Data review
Command: `true`
Green: the reviewer names, for each network connection a driver in the change opens, the default TLS mode and the
  line that sets it, the line that makes certificate validation the default whenever the session uses TLS, and the
  caller option that is the only way to turn validation off or to weaken the mode; for each log call, exception
  message and `ToString` override the change adds in the module, that it carries no credential and no parameter
  value, or the opt-in option that guards it; for each path the change adds from a LINQ query or the raw SQL API to
  command text, the place where each value becomes a parameter, and that the only text spliced into SQL is an
  identifier quoted by the dialect; and the files under `src/Darkraise/Data/` the change adapts, taken from the
  origins and versions the epic's spec names (architecture spec §3.13), each opening with the three-line origin
  header whose origin is in `THIRD-PARTY-NOTICES.md`, or, when that spec names an origin and no file carries a
  header, that nothing was adapted and why; a clause with nothing to name in the change is satisfied by saying so
Evidence: judgment
Applies: changes under `src/Darkraise/Data/`
Why: data R5 is not machine-checked until its driver epics add tests (data gates spec, decision 7), and the
  origin-header scan reads only files that open with an origin header, so a port that omits it (data R6) is seen
  only by a reviewer.

## 10. NativeAOT matrix
Command: `tools/ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (win-x64)" --expect-step "AOT tests (win-x64, x86-64-v3)" --expect-step "AOT tests (linux-arm64)" --expect-step "AOT tests (osx-arm64)" aot=true`
Green: exit 0
Evidence: exit
Applies: a milestone close (`GATES_BASE=all`)
Why: R58, the app passes on the four platforms with every width compiled; each push already runs the linux-x64 leg
  (gate 5).

## 11. Start gate
Command: `python3 tools/gates/start_gate.py`
Green: `start gate: met`
Evidence: output
Applies: changes to `docs/dforge/roadmaps/framework-improvement.md`, to a register it names, or to a spec named in
  such a register's `Assigned` cell
Why: framework R1, each epic spec is committed on a branch that held `master`, and no branch changes a folder of
  the media or data programme before the owner confirms that programme finished (`tools/gates/finished-programmes.txt`);
  run on the dev host: it reads `master`'s local reflog, and a spec committed on another machine is not judged
  correctly.

## 12. Ratchet held
Command: `python3 tools/gates/ratchet_held.py`
Green: a line beginning `ratchet: held`, and the reviewer has matched each `ruled:` line whose ruling the change adds
  to `tools/gates/ratchet-rulings.txt` with the owner's words in the epic's register, and accounted for each `note:`
  line
Evidence: output
Applies: always
Why: framework R5 and framework R6, no merge loosens the native-reference baseline, a scene ceiling or a scene goal without the
  owner's ruling; the ratchet test and the budget check pass against whatever the branch commits, so only a
  comparison with the base sees a raised number. A milestone close compares every successive version, so a number
  that fell in one epic and rose in a later one is seen too.

## 13. Scene budgets
Command: `python3 tools/gates/scene_budgets.py`
Green: a line `scene budgets: within` or `scene budgets: within on the rerun (first run over)`
Evidence: output
Applies: changes under `src/Darkraise.Win32UI/` outside `src/Darkraise.Win32UI/Imaging/`, under `src/Darkraise/`
  outside `src/Darkraise/Imaging/` and `src/Darkraise/Data/`, under `src/Darkraise.Win32UI.Generators/`,
  `tests/Darkraise.Win32UI.Scenes/` or `tools/scenes/`, and to `tools/scenes.sh`, `.github/workflows/ci.yml`,
  `Directory.Build.props`, `tests/Directory.Build.props` or `global.json`
Why: framework R6 and framework R7, no merge makes a fixed scene slower than its ceiling; a push only reports the verdict
  (gate 5 is green over a ceiling), so the gate dispatches; hosted runners' timings vary, so one over report is
  dispatched once more, and `scene budgets: over twice` is final for that commit: the gate is not run on it again
  without the owner's ruling (`tests/Darkraise.Win32UI.Scenes/README.md` §Budgets). The gate has no `Known-flaky`
  line, so the runner adds no rerun of its own.
