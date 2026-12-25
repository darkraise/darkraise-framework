# Remote part 6: forwarding, jump hosts, reconnect and ssh_config

**Asked:** 9. Forwarding (R15) 10. Reaching the host: jump hosts, proxies, agent forwarding, reconnect (R16) 11. The `~/.ssh/config` parser (R17)
**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 6 of 12
**Approved:** 2026-12-22, by the owner's instruction of that day to implement the whole programme with workflows. The owner did not read this plan
or its contract before it was built.
**Branch:** feat/remote-forwarding, cut from `feat/remote-sftp` at `27f8b4b91`
**Closed:** -

## What binds the builders

`contract.md` in this folder: every public signature, the internal seams and the numbered rules, each of which is a test, and the table of work packages. The
contracts of parts 3 and 4 (`docs/dforge/work/2026-12-23-0110-remote-ssh/contract-*.md`) hold for it too.

## Design decisions

- D1: Local, remote and dynamic (SOCKS5) forwards, over TCP and Unix sockets, belong to the connection; a broken SSH side resets the local socket, so that
  nobody takes half a body for a whole one.
- D2: A jump host is a route: a connection through a connection, as deep as the limit allows. The proxies of item 10 came with part 3.
- D3: A forwarded agent lists keys and signs; `ssh-add` on the server can neither add nor remove one. Beside those two requests only the binding to a session
  and the question for extensions pass. **For the owner.**
- D4: Reconnecting restores forwards, never what had a remote process behind it.
- D5: `ssh_config` is read in one pass from the top, as `ssh` reads it. A keyword `ssh` does not know stops the resolver, unless `IgnoreUnknown` names it. **For
  the owner.** So does one that bears on security and is not applied, unless the application allows it.
- D6: `StrictHostKeyChecking no` acts as `accept-new`. **For the owner.** `Match exec` is never run; it is reported.
- D7: A connection that is lost in place of the answer to a password, or to what the user has typed, is a refused login, and reconnecting stops. Some servers hang up
  on a wrong password without a word, and sent again at every attempt it would lock the account. The price: a link that really breaks in that moment ends the
  reconnecting too. **For the owner.** A server that keeps the link and does not answer is another case: that is a time limit, after which the next attempt sends
  the password again. Since the review of 2026-12-25 the same holds for a proxy that hangs up in place of its answer to the login, and a server that has refused
  something and then does not answer ends the reconnecting too.
- D8: On Windows the end of a Unix socket may go unnoticed until the server closes the channel or the forward stops, because the system does not report it. The
  README says so, and nothing in the module works around it. **For the owner.**
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`, `src/Darkraise/Remote/README.md`; on the dev host one compiler at a time, in a queue (owner, 2026-12-22 and
  2026-12-23).

## Phases

### Phase 1: The seven packages (done)
Seams, forwards, requests, face, reconnect, configuration, resolver: written without a compiler, then compiled and proved by one builder after another.

### Phase 2: The wiring (done)
Two fuzz targets, the behaviour tests, the README, `CLAUDE.md`. The native job of the framework tests is split here, because one native build of all the tests
took up to 705 s of the 840 s its step had and up to 879 s of gate 5's 900 s, and every part adds tests. The project's property `FrameworkTestsPart` compiles
the tests of the Remote module (`remote`) or all others (`others`), `framework-aot` runs once for each, side by side, and `framework-agree` compares the JIT run
with both together: counts, uids and outcomes, each test in exactly one of them. `CoreTestsPartsTests` holds the parts, and the list of files the job `remote`
compiles, to the sources, without a native build.

### Phase 3: Review (done)
Planned were four readers (protocol, concurrency, security, api) with planted faults, then one fixer. There were three: one for concurrency, one for security,
one for the reading of `ssh_config` and the protocol, each with planted faults; then one fixer. All of it was before the wiring, in a scratch copy.

## Acceptance

- A1 (asked 9 to 11): every numbered rule of the contract has a test that passes under the JIT and natively.
- A2 (asked 9, 10): against the CI servers the behaviour tests forward in all three ways, jump through a server to itself and reconnect after a cut link; a
  forwarded agent is used on the two OpenSSH servers; on both hosts with equal counts.
- A3 (asked 11): the evaluation of a configuration agrees with `ssh -G`, where `ssh` is installed, on the committed set of files.
- A4 (asked 10): a link that breaks at any step of a connect, a session or a wait comes back or ends as the contract's table says.
- A5 (asked 9 to 11): both fuzz targets are registered and replay clean; guards RG1 to RG8, the surface rules, gates 7 and 19.

## Gates

- 1 Branch contains master: `git merge-base --is-ancestor master HEAD`
- 2 No new project: `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt`
- 3 Conformance pending: `python3 tools/gates/conformance_pending.py`
- 4 Fuzz floor: `python3 tools/gates/fuzz_floor.py`
  by dispatch, for the two new targets and, because `RemoteLimits` is a source of every Remote target, for the ten older ones again
- 5 Push run green: `tools/ci-wait.sh --event push`
- 6 Full corpus: `tools/ci-dispatch.sh corpus=true`
  by the sweep, for the fuzz stores stand under `tests/assets/verification`
- 7 Untrusted input: `the reviewers`
- 8 Documentation: `the reviewers`
- 11 Start gate: `python3 tools/gates/start_gate.py`
- 12 Ratchet held: `python3 tools/gates/ratchet_held.py`
- 13 Scene budgets: `tools/ci-dispatch.sh scenes=true`
- 14 Last sweep green: `python3 tools/gates/sweep_green.py`
- 15 Core suite: `tools/test.sh --project core --exclude-trait Category=Corpus`
  by the push run
- 16 Tool tests: `python3 tools/tool-tests.py`
  by the push run
- 19 Remote review: `the reviewers`

## Log

- 2026-12-23, phase 1: the seven packages were compiled, repaired and proved in a scratch copy of the module.
- 2026-12-24, phase 3, before the wiring: the three readers made 12 findings, one high, three medium and eight low, and planted 54 faults. All 12 were real and
  are carried out. The high one: `ProxyCommand false` in a configuration, by which people block a host, was taken for no proxy at all, and the module connected
  straight to it. The medium ones: an application that disposed the connection while its link was breaking got a new one; a socket path that is too long came
  out of the resolver as an `ArgumentException`; and a password without an answer was sent again at every attempt (D7). Two faults nobody had caught got a
  test. One is found by no test, because on Windows it changes nothing that a test can see, and one is a race that a test met in one run of 20.
- 2026-12-24, phase 2: wired in: two fuzz targets with their stores, the guards' lists, the README, `CLAUDE.md`, the programme's design, five classes of behaviour
  tests. The Remote suites have a floor of 127 in CI.
- 2026-12-24, phase 2, the split: `framework-aot (remote)` compiles 4,869 tests and `framework-aot (others)` 7,811, together the 12,680 of the whole suite in the
  same order. The floors are 4,500 and 6,000, and that of the whole suite stays 8,150. Both hosts of either part write what the platform offers
  (`PlatformReport`), so each native journal has the line.
- 2026-12-24, phase 2, on this Windows PC in Release: of the module's 4,869 tests 4,795 pass and 74 are skipped under the JIT; of the 4,827 that CI selects
  natively 4,795 pass and 32 are skipped. The native build of that half took 355 s here, with two compilers at a time and other work on the PC. The native
  build of the behaviour tests alone took 70 s and lists the same 42 tests as the JIT host.
- 2026-12-24, phase 2: with four processors one JIT run of three lost `It_exchanges_keys_with_every_method`: the scripted server got no thread for ten seconds and
  `ssh` gave up. The client waits 30 s now, and each `ssh` of these tests ends by itself after 40 s.
- Not proved yet: nothing has run on Linux or macOS. The rows that want Unix have never run, and the 33 new rows of the behaviour tests have met no server. The
  two native halves run for the first time in the push run. Gate 4 waits for its dispatch.
- 2026-12-25: the session that wired the part in had died on 2026-12-24 at 06:42 between two commits. What it left was whole: every file equal to the copy saved
  after it, no merge mark and no broken file. Five files stood in an earlier state on purpose, for commits in steps; their last state was put back. Built and
  tested again, then committed in three steps.
- 2026-12-25, Verify: five reviewers and a judge. Four Medium findings were real and are repaired, each with a test that fails without the repair; verify.md has them,
  and the Low ones that stay. Two of them amend earlier contracts: `contract-login.md` A11 and `contract-transport.md` N3 of the SSH part.
- 2026-12-25, a change of the owner's: "do NOT push for CI and do not wait for any CI run. A push run takes 49 minutes and more today, and I do not want
  development to wait for it." The gates of the push run stay open until the branch feat/remote-ci-time "has made the run fast: its first push run then proves
  part 6 too."
- 2026-12-25, a standing rule of the owner's: "nobody waits more than 30 minutes for CI; a run that takes longer is cancelled, and what makes it slow is fixed
  first."
- 2026-12-25: the drafts of parts 8 to 12, their plans, their contracts and the judged changes of the public types are on the local branch `feat/remote-drafts`, cut
  from this branch, one commit for each part. They were never compiled. Built and committed again part by part, they come from there.
