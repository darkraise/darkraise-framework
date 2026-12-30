# Remote parts 3 and 4: the SSH client

**Asked:** 4. SSH transport (R10) 5. Host trust (R11) 6. Authentication (R12) 7. Channels and the terminal endpoint (R13), with their share of 18.
High performance (R7(b), R7(c))
**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · parts 3 and 4 of 12
**Approved:** 2026-12-22, by the owner's instruction of that day to implement the whole programme with workflows. The owner did not read this plan
or its contracts before they were built.
**Branch:** feat/remote-ssh, cut from `feat/remote-kernels` at `c433ccd56`
**Closed:** -

## What binds the builders

`contract-transport.md` (part 3: root types, routes, host keys, transport, host trust) and `contract-login.md` (part 4: key files, agent, login,
channels, the public face, the test doubles, the table of work packages). They hold every public signature, the internal seams between packages and 103
numbered rules, each of which is a test. Four critics (the wire, concurrency, security, the public API and later parts) raised 121 findings against
their first version; a judge accepted 79 texts, merged 42 duplicates into them and refused parts of 18.

## Design decisions

- D1: Both parts are one branch and one landing (design, "Decided").
- D2: The transport hands packets to the layer above through one internal interface and pulls what that layer wants to send. So login and channels are
  tested without cryptography, and a keystroke allocates nothing.
- D3: `RemoteException` derives from `IOException`: the module hands out streams, and who uses a stream catches that. **For the owner.**
- D4: The output buffer holds four packets, because two halved the measured packet rate. So a keystroke waits behind at most one output buffer and one
  packet of each other channel, where the spec's 4.7 promised one packet of each. **For the owner.**
- D5: System-wide `known_hosts` files are read by default on Unix only: on Windows any user can create the folder. **For the owner.**
- D6: The server tests go on running on pushes of `feat/remote*` branches only (old rows 31 and 32). **For the owner.**
- D7: Key files with a passphrase in the traditional PEM form are read, although their key derivation is MD5, because every key `ssh-keygen` made with a
  passphrase before 2018 has it: one type, the first entry of guard RG6's list.
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`, `src/Darkraise/Remote/README.md`; on the dev host one compiler at a time, in a queue (owner, 2026-12-22).

## Phases

### Phase 1: The first eight packages (done)
Root types, routes, host keys, known_hosts, packets, key exchange, key files, the agent. Written side by side without a compiler, then compiled,
repaired and proved by one builder after another, then read by three reviewers with planted faults.

### Phase 2: The other five packages (done)
The scripted server, the transport, channels, login, the public face; in the same way, with four reviewers.

### Phase 3: The wiring (done)
Fuzz lists, guards, the CI's client audit on the module's own client, the behaviour tests against the three servers, the benchmark rows
`remote.connect-ed25519` and `remote.connect-mlkem`, the README and `CLAUDE.md`. It lands in one commit with the types that need it.

## Acceptance

- A1 (asked 4 to 7): every numbered rule of both contracts has a test that passes under the JIT and natively.
- A2 (asked 4, 6, 7): OpenSSH's own client agrees with the scripted server on every algorithm and login method both know, so the tests' peer is right.
- A3 (asked 4 to 7): the behaviour tests pass against the three CI servers on both hosts with equal counts, and the client audit finds the module's
  client offering exactly `Modern`, compression `none`, not vulnerable to Terrapin.
- A4 (asked 18): R7(b) holds natively for the transport and for a shell; the two rows of R7(c) report against their bar.
- A5 (asked 4 to 7): the fuzz targets of the eight parsing namespaces are registered and replay clean.
- A6 (asked 4 to 7): guards RG1 to RG8, gates 7 and 19.

## Gates

1, 2, 3, 12 and 14 by script; 7, 8 and 19 by the reviewers; 4 for the new targets by dispatch; 5, 15 and 16 by the push run; 10 once and 13, by dispatch.

## Log

- 2026-12-23, phase 1: the eight packages were written against the contracts without a compiler (638 files, 180 of them C#).
- 2026-12-23, phase 1: compiled, repaired and proved one builder after another (2e3affb70 and before). Two readers judged packages 1 to 4 (26 findings, all carried out up to 0c5c26ba9; 73 of 73 repairs that were
  switched off again are noticed by a test) and two packages 5 to 8 (one finding of weight: an agent's oversized signature ended the login with an `ArgumentException`; the login passes over that key since 1251d923b,
  the agent client's own bound is still to come).
- 2026-12-23, phase 2: the five packages are committed (28294c0fa to 36ba8d496). In Release 2366 tests of the module pass in ten runs, three are skipped because they need Unix. OpenSSH 10.6p2's client logs in to the
  scripted server with every algorithm both know. Nothing has run on Linux or macOS yet.
- 2026-12-23, amended while building: transport T11 (`Phase` names the login after the key exchange), login C4 (a channel is queued once more at its end), `SshServerPeerOptions.LaterMarkers`.
- 2026-12-23, 13:23: the drive with the worktree dropped out of Windows and came back after a power cycle. Every file and every object of the branch was compared afterwards with a copy made on another drive: no difference.
- 2026-12-23, phase 2: four readers (the wire, concurrency, security, files) judged packages 5 to 13. With phase 1 that makes 74 findings on the SSH client (1 high, 19 medium, 54 low); none was refused, all are
  carried out. The agent client now bounds a signature itself (da7fecefb), which closes the point phase 1 left open.
- 2026-12-23, phase 3: wired in: the fuzz lists and their targets, the guards, the client audit on the module's own client, the behaviour tests, the two benchmark rows, the README and `CLAUDE.md`. Two readers of the
  gates and the documents found six more things (440330016 and the four commits before it): a tunnel is now opened on each server, the floor of the server tests is 40, `aot-framework` has 20 minutes and `test` 15.
- 2026-12-23, phase 3, on this Windows PC in Release: 2,403 tests of the module pass and 18 are skipped (no server announced, or Unix only), under the JIT, natively and natively with x86-64-v3; the guards 56 of 56.
- 2026-12-23, 18:13: pushed at 440330016 for the push run. Everything that needs Linux runs there for the first time: the three servers, the client audit, the OpenSSH rows of the benchmark, the Unix paths of `known_hosts`.
- 2026-12-23, 21:47: the push run 51318157353 is green, all 23 jobs. The report is `verify.md`.
- 2026-12-23, corrected: the 74 findings above include the six of the two last readers (68 before them, with no High), and packages 5 to 13 had seven
  readers, not four. Gate 13 was missing from "Gates".
