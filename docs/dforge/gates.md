# Gates

When the caller names a base, export `GATES_BASE=<sha|all>` before each `Command`. Gates 5 and 6 are evaluated on a
pushed `feat/**` branch whose tree is the merge result, which gate 1 enforces: a branch waiting while another merges
must merge `master`, push again and re-fuzz any target whose source paths changed. A milestone close runs the gates from
a `feat/**` branch created at `master`'s commit, with `GATES_BASE=all`.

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
  recorded in the epic's register.

## 3. Conformance pending marks
Command: `python3 tools/gates/conformance_pending.py`
Green: `conformance pending: none`
Evidence: output
Applies: always
Why: R5, no deviation from the reference is merged for a format the change touches; a change to shared code
  (`Imaging/Codecs/Dct/`, `IO/Compression/`, `Imaging/Pixels/`) touches no format and is covered by gates 5 and 6;
  the epic that first breaks the `Codecs/<Format>/` naming extends the mapping.

## 4. Fuzz floor
Command: `python3 tools/gates/fuzz_floor.py`
Green: `fuzz floor: met`
Evidence: output
Applies: changes under the programme paths: `src/Darkraise/`, `tests/`, `tools/`, `.github/`,
  `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.editorconfig`, `Darkraise Framework.slnx`
Why: R2 and R3, each target's current code has had at least one clean hour; satisfy it per target with
  `gh workflow run ci.yml --ref <branch> -f fuzz=<id> -f fuzz_minutes=61`, `python3 tools/fuzz/run.py take <artifact dir>`,
  and a commit of the ledger line; the full 24 hours belong to M13.

## 5. Push run green
Command: `tools/ci-wait.sh --event push`
Green: exit 0
Evidence: exit
Applies: changes under the programme paths: `src/Darkraise/`, `tests/`, `tools/`, `.github/`,
  `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.editorconfig`, `Darkraise Framework.slnx`
Why: the push run enforces the core build at zero warnings with CS1591 an error in the documented folders (R1, R7),
  `CorePortabilityTests` (R1), the fuzz replay rows (R2, R3), the commit-gate conformance rows (R5) and the
  origin-header scan (R6); a push that got no run is remedied by pushing an empty commit; a red run prints its failed
  log.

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
Green: for each such parser or decoder, the reviewer names the line where each declared size (dimensions, pixel
  count, frame count, decompressed size, nesting depth) is checked against a caller-settable cap before the
  allocation it sizes, the `CancellationToken` check in each row, block or object loop (a check once per bounded
  band of rows counts as the row loop's), and that malformed input fails only with a `FileFormatException`
  subclass; and gate 4 covered the target that reaches it
Evidence: judgment
Applies: a parser or decoder of external input added or changed
Why: R2's three clauses are not all machine-checked.

## 8. Documentation
Command: `true`
Green: each new public type is in a folder whose `.editorconfig` makes CS1591 an `error`, and each new module has a
  section in its folder's `README.md` whose sample equals the test body between `// README:<name>` and
  `// README:end`, checked by a test as `CodecDocumentationTests` does for `src/Darkraise/Imaging/README.md`
Evidence: judgment
Applies: a public type added under `src/`
Why: R7.

## 9. NativeAOT matrix
Command: `tools/ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (win-x64)" --expect-step "AOT tests (win-x64, x86-64-v3)" --expect-step "AOT tests (linux-arm64)" --expect-step "AOT tests (osx-arm64)" aot=true`
Green: exit 0
Evidence: exit
Applies: a milestone close (`GATES_BASE=all`)
Why: R58, the app passes on the four platforms with every width compiled; each push already runs the linux-x64 leg
  (gate 5).
