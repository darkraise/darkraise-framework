# Remote module — programme design

**Status:** planned — 12 of 12 parts

The Remote programme's one live tracker since 2026-12-22 (dforge 6). It replaces the epic register
`docs/dforge/registers/2026-12-07-remote.md`, which stays as history. The architecture is not repeated here:
`docs/dforge/specs/2026-12-07-remote-module-design.md` ("the spec") stays the reference for the requirements R1 to R28,
the layer table, the contracts and the rules. Where it says "row n", read the part named under "Old rows".

## Asked

The owner, 2026-12-07: "I want to build and polish the Remote module in framework, which will build the remote client,
network polishment in framework constraints: native, high performance, public API for consumer apps"; then "proceed" on
the scope list, whose items these are:

1. The module's architecture, shared contracts and guard rules (R1 to R5, R8)
2. Real SSH servers in CI, the shape of the behaviour suite and the Remote gates (R6, R26)
3. The cryptography .NET 10 lacks (R9)
4. SSH transport (R10)
5. Host trust (R11)
6. Authentication (R12)
7. Channels and the terminal endpoint (R13)
8. SFTP (R14)
9. Forwarding (R15)
10. Reaching the host: jump hosts, proxies, agent forwarding, reconnect (R16)
11. The `~/.ssh/config` parser (R17)
12. Telnet and raw TCP (R18)
13. Modern authentication: certificates, PuTTY keys, security keys (R19)
14. The `Legacy` profile for old network gear (R20)
15. Serial ports, Windows half (R21)
16. Pageant, Windows half (R22)
17. Secret storage (R23)
18. High performance, measured against OpenSSH's own client (R7, R24)
19. A NativeAOT sample app on the public API (R25)
20. A stable, documented public API (R27)
21. "Network polishment": a review of the existing `src/Darkraise/Net` (R28)

Asked for part 8, 2026-12-25:

22. "Every flow and use case of this part is tested: each kind of certificate, key file and security key, its good way and each way it can fail, up to the
    logins at real servers on CI."
23. "It can be built by an auto run in fresh sessions, phase by phase, each phase small enough for one session, committed and checked on its own. A check at
    the end of a phase takes a minute at most on this PC. Nobody waits more than 30 minutes for CI."

Asked for part 9, 2026-12-26:

24. "Every flow and use case of this part is tested, its good way and each way it can fail, up to logins at a real old server on CI. What is weak stays off
    unless it is asked for, and a connection that uses it says so."
25. "It can be built by an auto run in fresh sessions at medium effort, phase by phase, each phase small enough for one session, committed and checked on its
    own." "A check at the end of a phase takes a minute at most on this PC, and nobody waits more than 30 minutes for CI."

Asked for part 10, 2026-12-26 (26 to 29 are not used):

30. "Every flow and use case of this part is tested, its good way and each way it can fail, on real Windows where that can be: this PC is one, and CI has a Windows runner. What
    needs a device that is not there (a serial port) is tested against a stand-in, and the plan says what stays unproved."
31. "It can be built by an auto run in fresh sessions at medium effort, phase by phase, each phase small enough for one session, committed and checked on its own. The plan names
    every rule, use case, gap and planted fault a phase has to answer for. A check at the end of a phase takes a minute at most on this PC, and nobody waits more than 30 minutes
    for CI."
32. "no time limit of a step or job is raised anywhere: what does not fit is made faster or split" (said with the approval of part 10's plan)

Asked for part 11, 2026-12-26 (26 to 39 are left to the plans of parts 10 and 12):

40. "Every flow and use case of this part is tested, its good way and each way it can fail, against real servers in the test where that can be; the sample is
    run as a native program against them. The plan says what stays unproved."
41. "Performance is measured and reported, never a gate on a shared runner. Where a row misses its bar the plan has a phase that looks for the cause and mends
    it, with an end to it."
42. "It can be built by an auto run in fresh sessions at medium effort, phase by phase, each phase small enough for one session, committed and checked on its
    own." "A check at the end of a phase takes a minute at most on this PC, and nobody waits more than 30 minutes for CI."
43. "The plan has a table of every public type and member that changes, goes or stays though it is doubtful, each with its reason, so that I can rule on it in
    one reading."

Asked for part 12, 2026-12-26:

44. "Every flow and use case of this part is tested, its good way and each way it can fail, against real servers in the test where that can be, and the
    plan says what stays unproved."
45. "It can be built by an auto run in fresh sessions at medium effort, phase by phase, each phase small enough for one session, committed and checked on
    its own. The plan names every rule, use case, gap and planted fault a phase has to answer for. A check at the end of a phase takes a minute at most on
    this PC, and nobody waits more than 30 minutes for CI."
46. "`src/Darkraise/Net` is released and in use: a change of behaviour that a caller can notice has to be worth it, stands in the changelog, and has its
    own decision in the plan. Where the draft changes more than ask 21 needs, leave it out."

## Ways

- One plan holding every remaining epic as a phase, as the data and media programmes did under dforge 6.3: works, but
  dforge 6.16 has a form made for it.
- One plan per old register row (19 more): each with its own review, approval and landing. Several rows are useless
  alone, for example a transport that cannot log in.
- **Picked:** this design with a roadmap of 12 parts. A part groups the rows that are useful only together or that
  change the same code; each part has its own plan, report and landing.

## Decided

- The spec, the three old plans, the notes and the reviews stay where they are — source comments, tests and `gates.md`
  name their paths, and dforge 6 moves nothing of the old layout.
- Every part is planned and built in this worktree, `../darkraise-framework-remote`, on a branch `feat/remote-<slug>` —
  the owner's rule in `CLAUDE.md` wins over dforge's `.claude/worktrees` and `dforge/<piece>` branches, and CI starts
  the SSH servers only for branches named `feat/remote*`.
- One part at a time, in the roadmap's order, each cut from `master` after the one before it has landed; no stacked
  parts — there is one worktree, every part touches the `remote` CI job, the README and the fuzz register, and the
  owner's rule is to merge finished work before a new branch. **Changed 2026-12-22** by the owner's instruction to
  implement the whole programme: landing stays the owner's, so each part's branch is cut from the branch of the part
  before it, and the owner lands them in that order or all at once with the last.
- Built in the order 7, 5, 6 and then 8 to 12, not in the roadmap's — parts 5 to 10 may change places on the owner's
  word (below the roadmap), and that word is the instruction of 2026-12-22 to implement the whole programme, which names
  no order.
- Parts 3 and 4 share one branch and one landing — a transport that cannot log in is of no use alone, the packet seam lets
  both be built at the same time, and the first push that holds a file under `Ssh` must already audit the module's client.
- Each part's first push builds the servers and downloads the audit tools anew, about 100 seconds and several
  outside hosts — a new branch cannot read another's CI cache, and `master` never runs the `remote` job. Part 3 decides whether
  the images go into a registry (old row 32).
- A part may be built as an auto run, which never pushes or merges. Its CI runs and its landing are attended.
  **Changed 2026-12-26** by the owner, for part 8: its auto run pushes its own branch, `feat/remote-certificates`, and no other,
  as often as its plan's Approvals say. Its landing stays the owner's. The same day for part 10 and its branch, `feat/remote-windows`.
- Part 10's tests reach the Credential Manager only where `DARKRAISE_CREDENTIAL_TESTS` is `1`, which its CI job sets, and on no PC until its owner says yes — the owner, 2026-12-26.
- Every part's panel takes the `risk` lens — the module handles keys, passwords and bytes from strangers.
- The finished RM0 work is replayed onto the new `master` history, never merged from the old one (see Found).
- ML-KEM-768's fallback brings a hand-written Keccak (SHA-3, SHAKE) with it, inside ask 3 — the spike found that macOS
  has neither, and the owner chose "a managed ML-KEM-768 fallback from the start".
- Not carried from the register: row 25 (closed), rows 29 and 30 (settled by ruling), row 27 (the full core suite
  runs on CI by today's rules, not on this host), and row 28's mutation check (dforge 6 has none; A2 to A8 are themselves tests that
  must report a planted fault).
- A known host that shows another key is refused without a question, unless the application asks to be asked
  (`KnownHostsVerifier.AsksAboutChangedKeys`, false by default) — the owner, 2026-12-23. It changes the spec's §4.3, which has the
  application asked about a changed key as about an unknown one. Part 11 builds it and amends the spec.
- The host key verifier is a required argument of `SshConnectionOptions` — the owner, 2026-12-23. It changes the spec's §4.3, where a
  connect without one throws `InvalidOperationException`. Part 11 builds it and amends the spec.
- **Nobody waits more than 30 minutes for CI** — the owner's standing rule since 2026-12-25: a run that takes longer is cancelled, and what makes it slow
  is fixed first. A push run took 49 minutes and more that day. So part 6 is not pushed; the first push run of `feat/remote-ci-time`, the branch that makes
  the run fast, proves it too.

## Not doing

- The spec's non-goals (§3.3): an X server, RDP, VNC, Mosh, SCP, FTP, an SSH server, any user interface, dependency
  injection registration.
- A remote persistence helper (old row 23) — a second programme, by the owner's 2026-12-07 answer.
- darkminal's adoption (old row 24) — darkminal's own roadmap.

## Found

- **State on 2026-12-22.** Three epics are built: the architecture (merged into `feat/remote`), the cryptography spike
  (kept on `feat/remote-spike`), and the test servers (`auto/remote-test-servers` at `babac2599`, 12 of 12 tasks, final
  review clean, 19 acceptance statements passed and 3 left as demos). None of it is on `master`; gates 1, 5 and 6 were
  deferred to the landing.
- **`master`'s history was rewritten** after this branch was cut: the `Claude-Session:` lines left the commit messages
  from 2026-07-24 on, and the files did not change. The branch's base `5e166392d` has a twin with the same tree,
  `38788a539`. A plain merge would bring some 5,700 old commits back beside their rewritten copies.
- **`master` moved on.** Against `origin/master` (`db408f9eb`, 2026-12-21, its nightly green) 11 files conflict. Gates 11
  to 18 are taken, so "Remote review" cannot stay gate 11. The one Linux job is now some twenty parallel jobs, most of
  them bounded at 12 minutes, so the Remote steps have no job to sit in; `aot-framework` took up to 882 of its 900
  seconds in green runs. Acceptance files moved to `tests/Darkraise.Acceptance.Tests`.
- **The spike's verdicts** (`docs/dforge/notes/2026-12-08-remote-crypto-spike.md`): X25519 and
  ML-KEM-768 pass for vectors and emitted code, and X25519 and Ed25519 together pass the cost bar. Ed25519's vectors
  pass too, but its emitted code was not read, nor that of ChaCha20 and Poly1305: part 2 reads them.
  ChaCha20-Poly1305 misses its bar in the default NativeAOT build (1.354 against 1.5) and passes under the JIT and with
  `x86-64-v3`.
- **The servers' offers** (`docs/dforge/notes/2026-12-09-remote-test-servers.md`): Dropbear is reachable under `Modern`
  only with ChaCha20-Poly1305 and strict key exchange. Of the hosted runners only Windows has a platform `MLKem`.

## Open

All six are settled, each by the plan or the contract of the part named, which comes with that part's branch.

- R7(a) for ChaCha20 in the default NativeAOT build (part 2). **Settled:** the bar stays as it is, reported and not
  gated. Part 11 judges it with the 256-bit kernels. With NativeAOT's default, the 128-bit ones, the cipher alone
  reached 1.35 against 1.5. Part 11 measures the SFTP rows in both builds and writes those numbers into the README instead: 1.35 is one processor and the
  spike's code. For the owner.
- `RemoteEndpoint` has get-only `Host` and `Port` where spec §4.3 shows a positional record (old row 26, part 3).
  **Settled:** accepted. `with` cannot bypass the validation, and adding `init` later breaks nobody.
- Whether `publish.yml` and the Windows and macOS jobs run the server tests (old rows 31 and 32, part 3). **Settled:**
  no, only pushes of `feat/remote*` branches do (D6 of the SSH plan). For the owner.
- What a peer's data beyond its window does, and an open when the sum of windows is at its cap (part 4). **Settled:**
  the data ends the connection with a `RemoteProtocolException` (C5 of part 4's contract). The cap never refuses an
  open, because every channel that may still come keeps room for one packet; only `MaxChannels` does (C7).
- The remote file-system abstraction, and whether Win32UI's file dialogs can browse it (part 5). **Settled:** it is a
  shape, `SftpClient`, and no interface, which can come later without a change for callers. The dialogs cannot browse
  it, because they call `System.IO` on the UI thread. For the owner.
- Windows credential storage was never researched (part 10 starts with it). **Settled:** part 10's contract holds the
  research. Secrets go into the user's Credential Manager, at most 2,560 bytes each. For the owner.

## Put off

Part 12's review of `src/Darkraise/Net` leaves these five out. No part of this programme takes them up. They stand, with
what else that review puts off, in `docs/dforge/work/2026-12-26-0713-remote-net/deferred.md`, in this order as its items 8, 7,
10, 3 and 15.

| What | When it is due, or done |
|---|---|
| XML documentation of the public members of `Net/Http` that part 12 does not touch (133 of 147 have none) | Done when CS1591 is an error in `src/Darkraise/Net/Http/.editorconfig` and `ModuleGuard`'s folders below it have their NativeAOT checks |
| `RestClient` with a handler or a certificate callback of the caller's | Due when a consumer needs one |
| `JsonRpcConnection`: a bound on the requests that run at the same time, and on the bytes of the messages that wait (up to `maxMessageBytes` each, any number since part 12) | Due with a server that faces peers it does not trust; today's are local tools |
| `src/Darkraise/Crawling/Policy/CrawlPolicy.cs:158-189`, a second copy of the reserved-address check without the names part 12 adds | Done when the copy is gone and `CrawlPolicy` still refuses every literal it refuses today; it is the stricter one for 192.0/16, 192.2/16 and 198.51/16 |
| Whether the seven free proxy sources still answer, and in the format the providers read | Done by a run by hand against the live sites; no test reaches them |

## Roadmap

| Part | Asks | Areas it changes | Depends on | Folder |
|---|---|---|---|---|
| 1 Land the finished foundation | 1, 2 | the branch's history, `gates.md`, the workflows and their tests, `CLAUDE.md` | - | `docs/dforge/work/2026-12-22-0434-remote-land-foundation` |
| 2 Cryptography kernels | 3 | `Remote/Cryptography`, `Core.Tests/Remote`, `AotTests`, `SimdGuard`'s list, Wycheproof assets | 1 | `docs/dforge/work/2026-12-22-1920-remote-kernels` |
| 3 SSH transport and host trust | 4, 5 | `Remote` root, `Connections`, `Ssh/Transport`, `Ssh/Keys`, `Ssh/KnownHosts`, `Darkraise.Remote.Testing`, fuzz targets, the `remote` CI job | 2 | `docs/dforge/work/2026-12-23-0110-remote-ssh` |
| 4 Login, channels and the terminal | 6, 7, 18 | `Ssh/Agent`, `Ssh/Authentication`, `Ssh/Channels`, `Ssh`, benchmark rows | 3 | `docs/dforge/work/2026-12-23-0110-remote-ssh` |
| 5 SFTP | 8, 18 | `Sftp`, `RemoteLimits`, `tools/remote` | 4 | `docs/dforge/work/2026-12-23-1930-remote-sftp` |
| 6 Forwarding, jump hosts and ssh_config | 9, 10, 11 | `Ssh/Forwarding`, `Ssh/Configuration`, `Connections`, `Ssh`, `Ssh/Agent`, `Ssh/Channels`, `Ssh/Transport`, `RemoteLimits` | 4 | `docs/dforge/work/2026-12-23-1930-remote-forwarding` |
| 7 Telnet and raw TCP | 12 | `Telnet`, `RemoteLimits` | 3 | `docs/dforge/work/2026-12-23-1930-remote-telnet` |
| 8 Modern authentication | 13, 22, 23 | `Ssh/Keys`, `Ssh/KnownHosts`, `Ssh/Agent`, `Ssh/Authentication`, `Ssh/Transport`, `Ssh/Configuration`, `Ssh`, `RemoteLimits`, `tools/remote` | 4, 6 | `docs/dforge/work/2026-12-25-2315-remote-certificates` |
| 9 Legacy profile | 14, 24, 25 | `Ssh/Transport`, `Ssh/Keys`, `Ssh/Authentication`, `Cryptography`, the resolver in `Ssh`, `tools/remote` servers, the workflow, gate 19 | 4, 6, 8 | `docs/dforge/work/2026-12-26-0547-remote-legacy` |
| 10 Windows half | 15, 16, 17, 30, 31, 32 | `Darkraise.Win32UI/Remote`, `Darkraise.Win32UI/Platform/Windows/Remote`, `Core/NativeMethods`, the secret store's interface in core, `Ssh/Agent`'s pipe connector, the job `remote-windows`, gate 19 | 4, 8 | `docs/dforge/work/2026-12-26-0550-remote-windows` |
| 11 Performance, sample and stable API | 18, 19, 20, 40, 41, 42, 43 | benchmark rows, `tools/benchmarks`, `samples`, `tools/remote`, the workflow, the public API, the README, gate 19 | 5, 6, 7, 8, 9, 10 | `docs/dforge/work/2026-12-26-1046-remote-stable` |
| 12 Review of `src/Darkraise/Net` | 21, 44, 45, 46 | `src/Darkraise/Net`, `Darkraise.Core.Tests`, `tools/net-check.sh`, two fuzz targets, the native build's parts in the workflow | 11 | `docs/dforge/work/2026-12-26-0713-remote-net` |

After part 4 the module is a usable SSH client; parts 5 to 10 may then change places on the owner's word.

## What each part starts from

**Part 2, kernels.** The spike's section 5: the 26-bit field for a default NativeAOT build (its Ed25519 cost is not
measured yet); Poly1305 on 26-bit limbs, two blocks at a time in 128-bit vectors; `BigMul` as the form of a wide
product. Each kernel is proved as spec §4.5 says, by every one of the four proofs that exists for it and at least two.
The ML-KEM cross-check against `MLKem` runs on the Windows legs only. The vector Poly1305 has no AEAD vector and no
rejection case yet; arm64 was never run. The spike's code is on `feat/remote-spike`: keep that branch until this part is
built, and read from it, since it is throwaway code on the old history. The new tests must not add to `aot-framework`'s
time: it is at its bound.

**Part 3, transport and host trust.** Adds `RemoteLimits`, the direct route, host key parsing and signatures, the packet
seam and both scripted peers, the transport's zero-allocation test (R7(b)) and what the connection and timeout
exceptions carry. Handed on by the test servers: put the module's client in place of OpenSSH's in the client audit and
in gate 5's clause, compared exactly with `Modern`, compression list included, before the first push
(`test_remote_client_swap.py` is red from the first file under `Ssh`); delete the identification probe and its test;
grant `Darkraise.Remote.Testing` the internals; raise the Remote suites' minimum of 4. Give `RemoteFuzzRule.Unclassified`
its list for child namespaces that parse nothing (old row 28).

**Part 4, login, channels and the terminal.** The secret type, the password and keyboard-interactive callbacks, OpenSSH
and PEM key files with bcrypt-pbkdf, the OpenSSH agent. R7(b) as a gating test, R7(c) as a reported row. Leaves room for
a persistence helper (R13).

**Part 5, SFTP.** The client, its transfers and its scripted server. The four rows of R7(a) come with part 11: download
and upload with both ciphers, client and reference timed in one job, because the hosted runner's processor changes
between runs.

**Part 6, forwarding, jump hosts and ssh_config.** One SOCKS5 listener and one SOCKS5 client; the resolver from
`ssh_config` data needs the jump and proxy routes, so it comes last. Fixes the security-relevant set of directives.

**Part 9, legacy.** Its algorithm list comes from servers it actually tests, which it adds to `tools/remote`.

**Part 10, Windows half.** Review holds its rules, since the guards scan `Darkraise.dll` only.

**Part 11.** Removes `[Experimental("DRREMOTE001")]`; the sample checks itself against a server in CI.

## Old rows

Register row to part: 1, 2 and 3 → 1 (built, landing) · 4 → 2 · 5, 6, 26, 28, 31, 32 → 3 · 7, 8 → 4 · 9 → 5 · 10, 11,
12 → 6 · 13 → 7 · 14 → 8 · 15 → 9 · 16, 17, 18 → 10 · 19, 20, 21 → 11 · 22 → 12 · 23, 24 → Not doing · 25, 27, 29, 30 →
Decided.
