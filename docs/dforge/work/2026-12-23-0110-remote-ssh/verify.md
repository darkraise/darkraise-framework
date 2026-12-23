# Verification: Remote parts 3 and 4: the SSH client

**Plan:** docs/dforge/work/2026-12-23-0110-remote-ssh/plan.md · **Branch:** feat/remote-ssh · **Head:** 440330016, pushed; the one commit after it (5e0624fef) changes only `plan.md` · **Date:** 2026-12-23

The asked items are built and proved on this Windows PC and, by a push run whose 23 jobs are all green, on Linux, under the JIT and natively on both,
and against three foreign SSH servers. The branch does not pass the merge gates yet: gate 14 is red for a reason on `master` that this branch does not
touch, and gate 4 waits for fuzz campaigns that have not run.

## Choices made for the owner

- The owner did not read this plan or its contracts before they were built (the plan's `Approved` line says on what instruction it went ahead).
- **Open for the owner** (plan, D3 to D6): `RemoteException` is an `IOException`; a keystroke waits behind at most one output buffer (four packets,
  132 KiB) and one packet of each other channel, where the spec promised only the latter; system-wide `known_hosts` files are read by default on Unix
  only; the server tests run on pushes of `feat/remote*` alone, so after the merge nothing runs them or the client audit on `master`.
- **Open for the owner:** a server that asks for nothing shows as the method `none` with no attempts. A server that accepts a key without asking for a
  signature, or keyboard-interactive without a question, is not reported as such; the documentation of `SshConnectionInfo.AuthenticationMethod` says so,
  the README only that no method proves the server has checked who the user is.
- **Decided by the owner on 2026-12-23**, after this branch was built; both change the approved spec and are built in part 11, not here: a known host that
  shows another key is refused without a question unless the application asks to be asked, and the host key verifier becomes a required argument of
  `SshConnectionOptions`. On this branch the callback is still asked about a changed key, and a missing verifier is still found at the connect.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 4 | SSH transport | done and checked on win-x64 and linux-x64 | A1 to A3, A5 |
| 5 | Host trust | done and checked on win-x64 and linux-x64 | A1, A3, A5 |
| 6 | Authentication | done and checked on win-x64 and linux-x64 | A1 to A3; the methods no foreign server has seen are under "Not shown" |
| 7 | Channels and the terminal endpoint | done and checked on win-x64 and linux-x64 | A1 to A3; subsystems have met the scripted server only |
| 18 | High performance, their share | done and checked | A4 |

| Acceptance | Result | Evidence |
|---|---|---|
| A1 every rule has a test | holds, with small gaps | 103 rules (52 transport, 51 login): two readers found and read a test for each. Clauses no test shows are under "Not shown". On this PC, Release: 2,421 tests of the module, 2,403 passed, 18 skipped (14 want a server, 3 want Unix, 1 is the client audit's), 0 failed; the same counts natively, in one run of the default build and one of `x86-64-v3`, both of a scratch host that compiles the same sources. On Linux `darkraise-core-tests` as a whole: 9,164 tests, 9,111 passed, 53 skipped, 0 failed, equal under the JIT and natively |
| A2 OpenSSH's client agrees with the scripted server | holds but for one gap | `OpenSshClientTests` with `ssh` 10.6p2: all six key exchanges, five ciphers, two MACs, the host key types, and login by public key, password and keyboard-interactive. **Left out:** login with an ECDSA key, which both know. CI's `ssh` is 9.6p1, which has no ML-KEM, so that exchange is checked this way on this PC only |
| A3 the three CI servers | holds | job `remote`: 40 of 40 tests against OpenSSH 10.6, OpenSSH 8.9 and Dropbear 2026.94, under the JIT and natively; the servers offer what `offers.json` records; the module's client offers exactly `modern.json`, compression `none`, and is not vulnerable to Terrapin. The server OpenSSH 8.9 is, as recorded: it has no strict key exchange |
| A4 no allocation, and the two rows | holds | 0 bytes for a packet each way (GCM and ChaCha20) and for 10,000 keystrokes of a shell, the least of five runs, asserted in native builds only (on this PC and in CI). Bench run 51335449967, ten connects: `remote.connect-ed25519` 338.5 ms against 1,221.1 ms for `ssh`, ratio 0.277, bar 1.25; `remote.connect-mlkem` 343.4 against 1,227.9, ratio 0.280, no bar. `ssh` starts a process for each connect and the module does not, so the ratio says nothing about the protocol work alone |
| A5 fuzz targets | registered and replayed; campaigns not run | eight targets, `remote-*` in `register.json`, 384 committed inputs, all of them replayed and passed in the push run's `test (1/4)`; for the campaigns see gate 4 |
| A6 guards RG1 to RG8, gates 7 and 19 | holds | 56 of 56 on this PC; in CI they are in `test (4/4)`, 0 failed; the gates are below |

## Gates

Script gates were run on this PC at 5e0624fef with `GATES_BASE=origin/master` (`94977d8fe`, which is also `master`).

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | pass | 0.1 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff --strip-trailing-cr - tools/gates/src-projects.txt` | pass | 0.1 s |
| 3 Conformance pending | `python tools/gates/conformance_pending.py` | pass, no format touched | 0.2 s |
| 4 Fuzz floor | `nightly.yml` | **open**: no campaign has run for the eight targets. Every later part voids them, so they run once, on the programme's last branch | - |
| 7 Untrusted input | two readers | pass. Sizes before the allocation: `PacketOpener.cs:113`, `WireReader.cs:54,77`, `SshIdentification.cs:47`, `SshChannelBudget.cs:46`, `SshAgentMessages.cs:75,91`, `KnownHostsFile.cs:237,246`, `SshAuthenticatorKeyFiles.cs:189`, `ProxyAnswer.cs:29`. Tokens: `SshTransportReceiver.cs:105`, `KnownHostsFileLines.cs:23`, `SshAuthenticatorKeyFiles.cs:123`. Deadlines: `SshTransport.cs:540,880,909`, `SshAuthenticator.cs:262`, `ProxyExchange.cs:99`. Two readings: loops inside one message or file that is already capped carry no token, and a `known_hosts` file over its limit throws `RemoteException` itself (contract, K4) | - |
| 8 Documentation | two readers | pass: CS1591 is an error in the folder; nine README samples equal their test bodies (`RemoteReadmeTests`); a section for each entry point | - |
| 11 Start gate | `python tools/gates/start_gate.py` | pass, no spec to judge | 1.9 s |
| 12 Ratchet held | `python tools/gates/ratchet_held.py` | pass | 0.5 s |
| 13 Scene budgets | dispatch `scenes=true`, run 51335456773 at 440330016 | within, against the fallback ceilings, as the runner's processor has none of its own; the push run's scenes job was within its processor's own | 231 s |
| 14 Last sweep green | `python tools/gates/sweep_green.py` | **fail** (at base: yes): nightly 51017440678 of `master` failed in `Framework tests (osx-arm64)` and in the `pnm-decode` fuzz campaign. A newer one, 51291086800, had not finished | 2.2 s |
| 19 Remote review | two readers | pass. The signature, then the verifier, then the keys: `SshTransportReceiver.cs:333,360`, `SshTransportHandshake.cs:53,66`. `FixedTimeEquals` before decrypting: `CtrEtmPacketCipher.cs:46`, `OpenSshChaChaPoly.cs:67`, `OpenSshKeyCipher.cs:158`. Cleared: `KeyExchangeMethod.cs:65`, `KeyDerivation.cs:45,75`, `SecretBuffer.cs:59`. Secrets are `RemoteSecret`. Escaped: `SshIdentification.cs:72`, `KexNegotiation.cs:138`, `SshAuthenticator.cs:204`, `SshChannel.cs:306`. MD5, SHA-1 and CBC only in the reading of files. No kernel and no Win32UI type changed | - |
| 5 Push run green | `tools/ci-wait.sh --event push --run 51318157353 440330016` | pass on the first attempt: 23 jobs green, none run again. The two runs of every data leg have equal counts | over the budget of 900 s, see below |
| 15 Core suite | the push run | pass: 92,021 tests in the four shards, 87,746 passed, 4,275 skipped, 0 failed; `darkraise-core-tests` as in A1 | longest shard 619 s |
| 16 Tool tests | the push run | pass: 1,756 tests in 109 files, 0 failed | 657 s |

The push run took 3 h 34 min, nearly all of it waiting for runners. By itself `aot-framework` took 1,082 s, over gate 5's 900 s, and it grows with every
part: the SFTP part splits it into a JIT job and a native job. `serving-memory`, which does not count, took 1,081 s, and every other job at most 763 s.

## Review

Eleven readers: wire format, concurrency, security, the public API, the strength of the tests, the gates, and the documents with the CI. 74 findings:
1 High (a CI job that would have passed its time limit), 19 Medium, 54 Low. None was refused and all are carried out, some in the smaller form the
finding offered: a tunnel has no half close, for example, which the documentation now says.

223 faults were planted in copies of the sources for these reviews, and tests noticed every one. One of them, a race of a few instructions (729), is
noticed in only 5 of 10 runs, and 24 show as a test that hangs rather than as a failed assertion. Before that, the builder of the key files and the
agent had planted 229, of which 14 went unnoticed; that code was read instead (secrets cleared from memory, a PBKDF2 that cannot be interrupted,
exceptions this Windows never raises, rare cases of the agent).

This record was checked afterwards by six more readers against the logs, the sources and the reports; they ran no test.

**Not shown:**

- macOS and arm64: nothing has run there. Windows has run on this PC only, not in CI.
- Against a foreign server: subsystems, environment variables, break, a password change, a login in several steps, login through an agent or with RSA or
  ECDSA keys, encrypted key files, proxies, and a connection through another connection. Only the scripted servers of the tests have seen these.
- The agent client against Windows' own agent service; it was tested against `ssh-agent` on Unix.
- The platform's ML-KEM on Linux: the runner's .NET reports none, so six tests skip there and the module's own kernel is used.
- Clauses of rules that were read in the source and that no test holds: `Rekeying` and `KeepAlive` are never reported as progress; an `UNIMPLEMENTED` is
  logged; no packet is taken between the close and `OnClosed`; an identification that is not UTF-8 in a whole connect; the flush to disk before the
  rename of `known_hosts`; the clearing of the buffer after a password change and an interactive answer; the cancellation check in the loop over a `.pub` file.
- PBKDF2 and the check of a very large RSA key cannot be interrupted: a cancelled load returns at once, but the work runs on for some seconds.
- A line that another program writes to `known_hosts` between this module's last look and its rename is lost; the documentation says so.
- By a builder's report, two rare IPv6 forms are written otherwise than OpenSSH writes them (ISATAP with a public IPv4 address on Windows, `::ffff:0.0.x.y`
  elsewhere). A line OpenSSH wrote for such an address is not found, so a changed key would look like a first contact.

## Not in scope, noticed

- `portable / data-aot (sqlserver-2025)` took 713 s of its 720 s; `tools`, `data-selection` and `data-jit (sqlserver-2025)` took more than 650 s of the same limit.
  A slightly slower runner cancels them.
- `tests/Darkraise.Core.Tests/Models/ModelPoseTests.cs:228` counts allocated bytes in the way that failed now and then in this module's tests. It was not seen failing.
- `LoggingMiddleware` of the released REST client writes a URL's fragment in clear, which holds the token in OAuth's implicit flow. Part 12 is to repair it.
- `master`'s nightly is red (gate 14). No branch passes the merge gates until a nightly succeeds, on `master` or dispatched on the branch at its head.
