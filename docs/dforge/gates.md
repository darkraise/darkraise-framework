# Gates

When the caller names a base, export `GATES_BASE=<sha|all>` before each `Command`. Gates 5, 6 and 13 are evaluated on
a pushed `feat/**` branch whose tree is the merge result, which gate 1 enforces: a branch waiting while another merges
must merge `master` and push again. A milestone close runs the gates from a `feat/**` branch created at `master`'s
commit, with `GATES_BASE=all`.

Gates 5, 15 and 16 are proven by one push run of `ci.yml`, and gate 13 reads the same run's jobs, so they wait together,
not in turn. A full local run counts in place of the Linux jobs (owner 2026-12-26): `python3 tools/gates/local_run.py run
--set push` for gates 5, 15 and 16 at the same commit, `--set sweep` for gate 14. Windows, macOS and Arm stay with GitHub.
A branch whose name starts with `feat/remote` has a shorter push run, which holds what a change to the
Remote module can turn red; gate 20 dispatches the rest of the suite there, on the head that lands. `Tier: sweep` gates
(4, 6 and 10) run in the nightly sweep (`nightly.yml`), not at a merge; gate 14 holds a merge while the last sweep is
red or stale. `Evidence: review` gates (7, 8, 9 and 19) are judged by the final reviewer beside the review, not in the
serial pass. Each `Budget` of a script gate is at most twice its time measured in
`docs/dforge/records/2026-12-13-build-server-sharing.md`, and at least 1 s.

Requirement numbers without a prefix are the portable media stack spec's
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`); `data R<n>` are the data module spec's
(`docs/dforge/specs/2026-11-28-data-module-design.md`). `framework R<n>` are the framework improvement spec's
(`docs/dforge/specs/2026-12-06-framework-improvement-design.md`). `assets R<n>` are the asset viewer spec's
(`docs/dforge/specs/2026-12-08-asset-viewer-design.md`). `remote R<n>` are the Remote programme spec's
(`docs/dforge/specs/2026-12-07-remote-module-design.md`).

## 1. Branch contains master
Command: `git merge-base --is-ancestor master HEAD && echo "contains master"`
Green: `contains master`
Evidence: output
Tier: branch
Budget: 1s
Applies: always
Why: R1-R7 are judged on the tree that merges, so a branch must hold `master` before its CI gates count.

## 2. No new project
Command: `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt && echo "no new project"`
Green: `no new project`
Evidence: output
Tier: branch
Budget: 1s
Applies: always
Why: R1 keeps every programme module in core; a new line in `src-projects.txt` needs the owner's ruling under
  programme constraint 1 (a module needing a specific environment or a third-party library may live elsewhere),
  recorded in the epic's register. data R1 puts the data module in core as well. remote R1 puts the Remote module in
  core as well.

## 3. Conformance pending marks
Command: `python3 tools/gates/conformance_pending.py`
Green: `conformance pending: none`
Evidence: output
Tier: branch
Budget: 1s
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
Tier: sweep
Budget: 4500s
Paths: src/Darkraise/* tests/* tools/* .github/* Directory.Build.props Directory.Packages.props global.json
  .editorconfig Darkraise?Framework.slnx
CI: nightly.yml
Applies: changes under the programme paths: `src/Darkraise/`, `tests/`, `tools/`, `.github/`,
  `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.editorconfig`, `Darkraise Framework.slnx`
Why: R2 and R3, each target's current code has had at least one clean hour; the nightly sweep runs the
  61-minute campaign of every target whose current code has none and of one seventh of the others (`tools/fuzz/pick.py`), and the push run keeps the fuzz replay rows (gate 5); one target is also satisfied by
  hand with `gh workflow run ci.yml --ref <branch> -f fuzz=<id> -f fuzz_minutes=61`,
  `python3 tools/fuzz/run.py take <artifact dir>` and a commit of the ledger line; the full 24 hours belong to M13.
  data R4 gives every database parser a fuzz target; a driver epic registers it as a `fuzz.` asset, which this gate
  then reads. remote R4 gives every namespace that parses peer or file bytes a fuzz target (guard RG8); the epic that
  adds the parser registers it as a `fuzz.` asset, which this gate then reads.

## 5. Push run green
Command: `python3 tools/gates/push_green.py`
Green: exit 0
Evidence: exit
Tier: branch
Budget: 900s
Paths: src/Darkraise/* src/Darkraise.Win32UI/* src/Darkraise.Win32UI.Generators/* tests/* tools/* .github/*
  Directory.Build.props Directory.Packages.props global.json .editorconfig Darkraise?Framework.slnx
CI: ci.yml
Applies: changes under the programme paths: `src/Darkraise/`, `src/Darkraise.Win32UI/`,
  `src/Darkraise.Win32UI.Generators/`, `tests/`, `tools/`, `.github/`, `Directory.Build.props`,
  `Directory.Packages.props`, `global.json`, `.editorconfig`, `Darkraise Framework.slnx`
Why: the push run enforces the core build at zero warnings with CS1591 an error in the documented folders (R1, R7),
  `CorePortabilityTests` (R1), the fuzz replay rows (R2, R3), the commit-gate conformance rows (R5) and the
  origin-header scan (R6); a push that got no run is remedied by pushing an empty commit; a red run prints its failed
  log. While hosted runners queue, a green `local_run.py run --set push` of the same commit stands for the run's Linux
  jobs, whose steps it reads from the workflow, and only the `scenes` job of a `ci.yml` run of that commit is awaited;
  a job that already failed in the commit's push run still counts, until it is rerun. For the data module the run also holds the guard rules and the namespace guard of
  `src/Darkraise/Data/README.md` (data R1, data R2), the origin-header scan over data ports (data R6), and the
  `Category=Database` tests and the NativeAOT data test app against the same servers with matching counts (data R3 on
  linux-x64). For this programme the run also holds the native-reference ratchet test in the portable core suite
  (framework R5) and the scenes job's NativeAOT publish and scene checks on `windows-latest` (framework R7), whose
  budget verdict a push only reports (gate 13 enforces it). A branch whose name starts with `feat/remote` has the short
  push run: the core build, `CorePortabilityTests`, the fuzz replay rows, the origin-header scan and the ratchet test
  run in it; the data module's tests, the conformance rows and the web renderer's tests run in gate 20, and the scenes
  in gate 13's own dispatch. That run has 30 minutes from its push: the command cancels a later one, exits 1 and names
  the part that made it slow, which is made faster before anything else. For the Remote module the run, which is the
  push run of a branch whose name starts with `feat/remote` (no other branch starts the servers), also holds guard
  rules RG1 to RG8 of `src/Darkraise/Remote/INTERNALS.md` (remote R1 to R4) and, in its `remote` job, the
  `Category=RemoteServer` tests under the JIT and as the NativeAOT binary against the same servers with matching
  counts and the servers' offers equal to the committed record (remote R6 on linux-x64), and the client audit and the
  Terrapin scan (remote R5, remote R26), which run the module's own client and compare what it offers with
  `tools/remote/modern.json`.

## 6. Full corpus
Command: `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true`
Green: exit 0
Evidence: exit
Tier: sweep
Budget: 5400s
Paths: src/Darkraise/Imaging/* src/Darkraise/IO/* src/Darkraise/Games/DontStarve/* tests/assets/verification/*
  tests/Darkraise.Imaging.Testing/* tests/Darkraise.Tests/Imaging/* tests/Darkraise.Tests/Games/DontStarve/*
  tests/Darkraise.Acceptance.Tests/Imaging/* tests/Darkraise.Acceptance.Tests/Games/DontStarve/*
  tools/conformance/* tools/lfs-include.py .github/workflows/*
CI: nightly.yml
Applies: changes under the corpus paths: `src/Darkraise/Imaging/`, `src/Darkraise/IO/`,
  `src/Darkraise/Games/DontStarve/`, `tests/assets/verification/`, `tests/Darkraise.Imaging.Testing/`,
  `tests/Darkraise.Tests/Imaging/`, `tests/Darkraise.Tests/Games/DontStarve/`,
  `tests/Darkraise.Acceptance.Tests/Imaging/`, `tests/Darkraise.Acceptance.Tests/Games/DontStarve/`,
  `tools/conformance/`, `tools/lfs-include.py`, `.github/workflows/`
Why: R5, the `Category=Corpus` tests and every conformance gate run only in the nightly sweep's corpus leg and in this
  dispatch, as do the serving memory measures (`Category=ServingMemory`); a change to the image engine's memory use is
  measured before its merge by a nightly dispatched on the branch.

## 7. Untrusted-input contract
Command: `true`
Green: for each such parser or decoder, the reviewer names the line where each declared size is checked against a
  caller-settable cap before the allocation it sizes (for a decoder: dimensions, pixel count, frame count,
  decompressed size, nesting depth; for a database parser: packet, row and field lengths, and nesting depth or chain
  length where the format nests or chains, such as array and composite values or page chains; for a Remote parser:
  the identification line and the lines before it, packet, name-list and message lengths, channel, entry and request
  counts, key file size and line lengths, each against its `RemoteLimits` member), the `CancellationToken` check in
  each row, block, object or message loop (a check once per bounded band of rows counts as the row loop's) and, for a
  Remote parser, in its packet, message, entry and line loops, for a database parser the line where the command
  timeout ends the read, for a Remote parser of peer bytes the line where the phase deadline or the keep-alive
  deadline ends the read, and that malformed input fails only with a `FileFormatException` subclass (a decoder) or a
  `DatabaseException` subclass of the data module (a database parser) or a `RemoteException` subclass (a Remote
  parser); and the registered fuzz target that reaches it, which gate 4 covered
Evidence: review
Tier: branch
Budget: 1s
Applies: a parser or decoder of external input added or changed, a parser of bytes from a database server or a
  database file under `src/Darkraise/Data/` included, and a parser of bytes from a peer or a file under
  `src/Darkraise/Remote/`
Why: R2's three clauses and data R4's and remote R4's are not all machine-checked.

## 8. Documentation
Command: `true`
Green: each new public type is in a folder whose `.editorconfig` makes CS1591 an `error`, and each new module has a
  section in its folder's `README.md` whose sample equals the test body between `// README:<name>` and
  `// README:end`, checked by a test as `CodecDocumentationTests` does for `src/Darkraise/Imaging/README.md`; for
  `src/Darkraise/Data/` the README is `src/Darkraise/Data/README.md`: the change that adds the module's first public
  type adds its first sample section and the test that holds it, and each later change that adds a public entry
  point an application calls first (a driver's source, a provider's `Use<Provider>` method, the context) adds or
  extends a section; for `src/Darkraise/Remote/` the README is `src/Darkraise/Remote/README.md`: each change that
  adds a public entry point an application calls first (a connection, a client, an endpoint, a forward, a store) adds
  or extends a section
Evidence: review
Tier: branch
Budget: 1s
Paths: src/*
Applies: a public type added under `src/`
Why: R7 and data R7 and remote R3.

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
Evidence: review
Tier: branch
Budget: 1s
Paths: src/Darkraise/Data/*
Applies: changes under `src/Darkraise/Data/`
Why: data R5 is not machine-checked until its driver epics add tests (data gates spec, decision 7), and the
  origin-header scan reads only files that open with an origin header, so a port that omits it (data R6) is seen
  only by a reviewer.

## 10. NativeAOT matrix
Command: `tools/ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (win-x64)" --expect-step "AOT tests (win-x64, x86-64-v3)" --expect-step "AOT tests (linux-arm64)" --expect-step "AOT tests (osx-arm64)" aot=true`
Green: exit 0
Evidence: exit
Tier: sweep
Budget: 2700s
CI: nightly.yml
Applies: a milestone close (`GATES_BASE=all`)
Why: R58, the app passes on the four platforms with every width compiled; the nightly sweep runs every leg, and each
  push already runs the linux-x64 leg (gate 5).

## 11. Start gate
Command: `python3 tools/gates/start_gate.py`
Green: `start gate: met`
Evidence: output
Tier: branch
Budget: 5s
Paths: docs/dforge/roadmaps/framework-improvement.md docs/dforge/registers/* docs/dforge/specs/*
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
Tier: branch
Budget: 1s
Applies: always
Why: framework R5 and framework R6, no merge loosens the native-reference baseline, a scene ceiling or a scene goal without the
  owner's ruling; the ratchet test and the budget check pass against whatever the branch commits, so only a
  comparison with the base sees a raised number. A milestone close compares every successive version, so a number
  that fell in one epic and rose in a later one is seen too.

## 13. Scene budgets
Command: `python3 tools/gates/scene_budgets.py`
Green: a line `scene budgets: within` or `scene budgets: within on the rerun (first run over)`
Evidence: output
Tier: branch
Budget: 720s
Paths: src/Darkraise.Win32UI/* src/Darkraise/* src/Darkraise.Win32UI.Generators/* tests/Darkraise.Win32UI.Scenes/*
  tools/scenes/* tools/scenes.sh .github/workflows/ci.yml Directory.Build.props tests/Directory.Build.props global.json
Applies: changes under `src/Darkraise.Win32UI/`, under `src/Darkraise/` outside `src/Darkraise/Data/`, under
  `src/Darkraise.Win32UI.Generators/`, `tests/Darkraise.Win32UI.Scenes/` or `tools/scenes/`, and to `tools/scenes.sh`,
  `.github/workflows/ci.yml`, `Directory.Build.props`, `tests/Directory.Build.props` or `global.json`
Why: framework R6 and framework R7, no merge makes a fixed scene slower than its ceiling; a push only reports the verdict
  (gate 5 is green over a ceiling), so the gate dispatches; hosted runners' timings vary, so one over report is
  dispatched once more, and `scene budgets: over twice` is final for that commit: the gate is not run on it again
  without the owner's ruling (`tests/Darkraise.Win32UI.Scenes/README.md` §Budgets). The gate has no `Known-flaky`
  line, so the runner adds no rerun of its own. Data is left out because no Win32UI or scene file names a namespace
  that reaches it (`tools/tests/test_scene_budgets_gate.py`); the image engine is not left out since 2026-12-19, by
  the owner's ruling, because Win32UI's drawing code reaches it (`Graphics/ImageSource` through the clipboard's PNG
  encoder).

## 14. Last sweep green
Command: `python3 tools/gates/sweep_green.py`
Green: `sweep: green`
Evidence: output
Tier: branch
Budget: 5s
Applies: always
Why: gates 4, 6 and 10 run in the nightly sweep, not at a merge, so a merge waits on the sweep's last result: green
  when the newest `nightly.yml` run on `master` succeeded within 36 hours, or when a `nightly.yml` run dispatched on
  the branch at its head succeeded (`gh workflow run nightly.yml --ref <branch>`; later commits that change only `docs/`
  and `tests/assets/verification/fuzz/` keep it valid), so the merge that fixes a red sweep
  can prove itself; or when the sweep's parts are green each on its own under the same rule: a local `local_run.py run
  --set sweep` (the corpus job, the serving memory tests and the fuzz floor of gate 4 from the ledgers) and a `ci.yml`
  dispatch with `aot=true`; until `nightly.yml` is on `master` it is green by its bootstrap rule. Deleted once the dforge
  verification-timing release checks sweep gates itself.

## 15. Core suite
Command: `tools/test.sh --project core --exclude-trait Category=Corpus`
Green: exit 0
Evidence: exit
Tier: branch
Budget: 900s
Paths: src/Darkraise/* src/Darkraise.Win32UI/* src/Darkraise.Win32UI.Generators/* tests/* tools/* .github/*
  Directory.Build.props Directory.Packages.props global.json .editorconfig Darkraise?Framework.slnx
CI: ci.yml
Applies: changes under gate 5's programme paths
Why: the portable core suite (`Darkraise.Tests`, `Darkraise.Acceptance.Tests` and `darkraise-core-tests`) runs in the
  push run's `test` shards and its jobs `framework-jit` and `framework-aot`, the run gate 5 waits for; a plan whose
  `**Integration check:**` is this command and whose `**CI:**` line names `ci.yml` has it covered by that run and does
  not run it on the dev host. On a branch whose name starts with `feat/remote` the push run holds the two framework
  jobs and, in its job `test-remote`, the xUnit namespaces a Remote change can turn red; gate 20 holds the
  `test` shards. A local run that gate 5 accepts covers it too.

## 16. Tool tests
Command: `python3 tools/tool-tests.py`
Green: exit 0
Evidence: exit
Tier: branch
Budget: 900s
CI: ci.yml
Applies: always
Why: the Python tool tests (`tools/tests`, the gate scripts' own tests and the manifest's checks included) run in the
  push run's `tools` job, the run gate 5 waits for, so a plan whose `**CI:**` line names `ci.yml` has them covered by
  that run. On a branch whose name starts with `feat/remote` that job leaves out the files `tools/tool-tests.py` lists
  as the rest, the tools of other areas, and gate 20 holds them. A local run that gate 5 accepts covers them too.

## 17. Asset sweep
Command: `tools/assets-sweep.sh sweep`
Green: exit 0
Evidence: exit
Tier: branch
Budget: 600s
Applies: a reader of the asset viewer programme added or changed: changes under `src/Darkraise/Assets/`,
  `src/Darkraise/Imaging/Codecs/Dds/`, `src/Darkraise/Imaging/Vector/`, `src/Darkraise/Models/`,
  `src/Darkraise/Audio/`, `src/Darkraise.Win32UI/Imaging/Svg/`, `src/Darkraise.Win32UI/Audio/`,
  `tests/Darkraise.Assets.Sweep/`
Why: assets R6 and assets R60, a reader that crashes or hangs on a file of the owner's project folders is found
  before the app meets it. The sweep runs on the dev host only, over the local manifest
  `artifacts/assets-manifest.tsv`, which `tools/assets-sweep.sh manifest` writes and which is never committed
  (it names third-party files); `--formats` narrows a run to the formats whose reader changed. A refused file does
  not fail the gate: assets R60 rules on the reasons at M8. The committed fixtures of
  `tests/assets/verification/fixtures` (assets R7) go through the same readers in every push run (gate 5).

## 18. Visual capture
Command: `true`
Green: for each control, demo page or app view whose picture the change alters, the reviewer runs
  `tools/capture.sh --mode dark,light "<Page>"` (for the app repository, its own capture), opens the dark and the
  light PNG and writes one sentence on what each shows
Evidence: image
Tier: branch
Budget: 1s
Applies: a change to what a control, a demo page or the asset viewer draws: changes under `src/Darkraise.Win32UI/`,
  `samples/Darkraise.Win32UIDemo/`
Why: assets R8, a visual change is looked at before it is reported done; no suite looks at a picture, and a
  new control, variant, size or state without a demo entry has no page to capture.

## 19. Remote review
Command: `true`
Green: the reviewer names, for each kernel of `Darkraise.Remote.Cryptography` the change touches, every line where a
  secret could reach a branch, a table index, a division or another variable-time instruction, or that there is none,
  the line that compares a tag or MAC with `CryptographicOperations.FixedTimeEquals` before a byte of the payload is
  used, and the line that clears each key and intermediate secret; for each public member the change adds that carries
  a password, a passphrase or a private key, its type, which is not `string`; for each log call and exception message
  the change adds that carries text a peer supplied, the call that escapes it, and that no payload byte and no secret
  is logged at any level; for each path the change adds that can complete a key exchange, the line where the host key
  verifier is called before the keys are used; for each hash, MAC or cipher the change names by value or by mode
  (`HashAlgorithmName`, `CipherMode`), that it is not MD5, that nothing a connection negotiates has CBC, and that
  SHA-1 is there only for an algorithm that `SshAlgorithms.Legacy` holds and `Modern` does not; and for each type the
  change adds under `src/Darkraise.Win32UI/Remote/` or `src/Darkraise.Win32UI/Platform/Windows/Remote/`, the core
  namespace that declares the contract it implements, and that it references no other Remote namespace but the root;
  a clause with nothing to name in the change is satisfied by saying so
Evidence: review
Tier: branch
Budget: 1s
Paths: src/Darkraise/Remote/* src/Darkraise.Win32UI/Remote/* src/Darkraise.Win32UI/Platform/Windows/Remote/*
Applies: changes under `src/Darkraise/Remote/`, `src/Darkraise.Win32UI/Remote/` or
  `src/Darkraise.Win32UI/Platform/Windows/Remote/`
Why: remote R5 and the constant-time rule of the programme spec's §4.5 are not machine-checked; guard RG6 sees types
  and not an algorithm named by value or a cipher's mode; and the guards scan `Darkraise.dll` only, so the Windows
  half's rules (§4.2) are seen only by a reviewer.

## 20. Rest of the suite
Command: `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`
Green: exit 0
Evidence: exit
Tier: branch
Budget: 1800s
Applies: a branch whose name starts with `feat/remote`
Why: the push run of such a branch holds only what a change to the Remote module can turn red (gates 5, 15 and 16), so
  that nobody waits more than 30 minutes for it; this dispatch runs every other portable job on the head that lands:
  the `test` shards, the data module's jobs, the web renderer's tests, the coverage run and the other tool tests.
  `serving-memory` runs in the nightly and the scenes in gate 13. The two steps are named because a dispatch with
  another input beside `rest` skips these jobs and still ends green.
