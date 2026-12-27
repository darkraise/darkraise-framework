# Remote part 5: SFTP

**Asked:** 8. SFTP (R14), with its share of 18. High performance (R7(a))
**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 5 of 12
**Approved:** 2026-12-22, by the owner's instruction of that day to implement the whole programme with workflows. The owner did not read this plan
or its contract before it was built.
**Branch:** feat/remote-sftp, cut from `feat/remote-telnet` at `3297cedf4`
**Closed:** -

## What binds the builders

`contract.md` in this folder: every public signature, the internal seams and the numbered rules, each of which is a test, and the table of work packages. The
contracts of parts 3 and 4 (`docs/dforge/work/2026-12-23-0110-remote-ssh/contract-*.md`) hold for it too.

## Design decisions

- D1: `SftpClient` over one channel, protocol version 3 as OpenSSH speaks it, with its extensions used where the server names them.
- D2: No interface over `SftpClient`: its browsing members take and return plain data that a test can construct, and an interface can come later without a
  change for callers. **For the owner.**
- D3: Transfers are pipelined, and their window grows with the round trip. A partial file next to the target takes the bytes, and the target is replaced at the
  end, unless the caller asks for `InPlace`. **For the owner:** the uploading user becomes the owner of a replaced file.
- D4: Resume trusts length and time and compares a tail; SFTP 3 has no checksum.
- D5: Names from a server never leave the target folder; what Windows cannot hold is left out and reported. **For the owner.**
- D6: A breach in SFTP ends the client and not the connection.
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`, `src/Darkraise/Remote/README.md`; on the dev host one compiler at a time, in a queue (owner, 2026-12-22 and
  2026-12-23).

## Phases

### Phase 1: The eight packages
Wire, session, scripted server, client, streams, files, trees, real servers: written side by side without a compiler, then compiled and proved by one builder
after another.

### Phase 2: The wiring
The fuzz target `remote-sftp-replies`, the guards' lists, the behaviour tests, the README, `CLAUDE.md`. The CI job `aot-framework` is split here, because it is
over gate 5's budget of 900 s and grows with every part: `framework-jit` runs the framework tests under the JIT, `framework-aot` publishes them and runs them
natively, and `framework-agree` compares what the two have uploaded, as `data-jit`, `data-aot` and `data-agree` do. The job `remote` gets 20 minutes.

### Phase 3: Review
Planned were four readers (protocol, concurrency, security, files) with planted faults and one fixer. It went otherwise: two readers, one for the session and
the streams and one for files and trees, each looking for all four; a fixer; a third reader for the repairs alone; and a second fixer. All of it was before the
wiring, in a scratch copy.

## Acceptance

- A1 (asked 8): every numbered rule of the contract has a test that passes under the JIT and natively.
- A2 (asked 8): the same steps of the client end the same way over OpenSSH's own `sftp-server`, where one is installed, and over the scripted one, so the tests'
  peer is right.
- A3 (asked 8): a transfer that breaks at any step leaves the old content or the new one whole, and says where it is. `InPlace` promises no such thing: there
  the target is left cut short.
- A4 (asked 8): the behaviour tests pass against the three CI servers on both hosts with equal counts.
- A5 (asked 18): 128 MiB down and 128 MiB up through the scripted server allocate less than 16 MiB together. The time, R7(a), is measured by the four rows that
  come with part 11.
- A6 (asked 8): the fuzz target is registered and replays clean; guards RG1 to RG8, the surface rules, gates 7 and 19.

## Gates

1, 2, 3, 12 and 14 by script; 7, 8 and 19 by the reviewers; 4 by dispatch, for the new target and, because `RemoteLimits` is a source of every Remote target,
for the nine older ones again; 6 by the sweep, for the fuzz stores stand under `tests/assets/verification`; 13 by its own dispatch; 5, 15 and 16 by the push
run.

## Log

- 2026-12-23, phase 1: packages 1 to 4 and then 5 to 8 were compiled, repaired and proved in a scratch copy of the module.
- 2026-12-23, phase 3, before the wiring: the two readers made 14 findings, three of them medium, and planted 37 faults. All 14 were real and are carried
  out: six in the code, one in the documentation, seven as tests that were missing. The three medium ones: a tree download on a Windows volume with short
  names could replace one finished file with another; a name too long for the disk was refused only after the last byte; and a link back into its own
  directory was followed again and again on a server that does not resolve links. One planted fault is found by no test, because the repairs made it
  harmless.
- 2026-12-24, phase 3: the third reader found six more, all low and all real, five of them in the repairs of the first round. The one with the worst effect:
  on a server that sends no permissions a real directory could be taken for a loop, and its files were left out. All six are carried out.
- Known and left: a server that gives neither types nor times, does not resolve links and answers every READLINK with the general failure (code 4) can lead
  a tree with `FollowLinks` down to `MaxDirectoryDepth`. An upload does not notice when the server's disk takes two names for one file, which the README
  says.
- 2026-12-24, phase 2: wired in (d96861ded, 9ff2a5601): the fuzz target and its store of 96 seeds, the guards' lists, the README with three samples,
  `CLAUDE.md`, the programme's design. The first native run found a race in a test of the transport from part 3
  (`A_stream_that_ignores_its_disposal_holds_nobody_up`): the connection could end before its receive loop had begun to read, and then there was nothing
  left to ignore the disposal. The test waits for the read now, and 2,000 runs in a row pass (dd6360073).
- 2026-12-24, phase 2, the framework job (d3c70d016): `framework-jit` and `framework-aot` fetch one LFS asset, `conformance.vorbis`, instead of the commit
  gate's, since no other test of theirs reads one; the legs of `aot=true` have done so before.
- 2026-12-24, phase 2, on this Windows PC in Release: of the module's 4,188 tests 4,129 pass and 59 are skipped, under the JIT, natively and natively with
  x86-64-v3. Of the 59, 30 want a server, 27 want Unix, one is about ssh-agent and one is the client audit's. 1,380 of the 4,188 are SFTP's. The native runs
  are of the module and its tests alone, because the whole host does not publish within ten minutes here. Of the xUnit tests the change can reach, all
  36,867 pass, and 452 of 455 acceptance tests, with three skipped.
- 2026-12-24, phase 2, the fuzz target's budgets: its dearest input is a listing of names with one letter and a path that is no text. It took 1,436,792
  bytes of heap, 68,168 of buffers and 33,986 at once; the budgets are 2,097,152, 340,000 and 34,000. The dearest seed took 31,768 bytes of heap.
- 2026-12-24, phase 3, after the wiring: two readers, one for the module and one for CI, made ten findings, one medium and nine low. All ten are real and carried
  out (061fb1048, e407ab233, 60a3483ec); `verify.md` lists them. The medium one: in the upload of a tree the only message that names the files of a
  replacement that stopped half way could be lost. The log has it too now.
- 2026-12-24: `darkraise-core-tests` has 12,000 tests, 10,915 without Timing, Webview and RemoteServer. Its floor in CI stays 8,150; that of the Remote
  suites is 94.
- 2026-12-24: the third push run is green (51454996746 at 27f8b4b91), with all 94 rows against the three servers under the JIT and natively. The two before it
  failed on a test of the SSH part that held every thread of a small machine and on the time limit of a native build; `verify.md` has both.
- Not proved yet: nothing has run on macOS or arm64. Gate 4 waits for its dispatch.
