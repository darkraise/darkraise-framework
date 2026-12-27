# Verification: Remote part 6: forwarding, jump hosts, reconnect and ssh_config

**Plan:** docs/dforge/work/2026-12-23-1930-remote-forwarding/plan.md · **Branch:** feat/remote-forwarding · **Head:** 41dfb3aaa, not pushed · **Date:** 2026-12-25
**Took:** 2 days · 3 sessions · the longest wait was for a session that had died between two commits

The part is built, reviewed and committed, and its tests pass on this Windows PC under the JIT. It has not met a server, Linux or macOS, and the repaired code has
not run natively. That is the push run's work, which waits by the owner's word: **gates 5, 15 and 16 are open until the branch `feat/remote-ci-time` has made
the run fast. Its first push run then proves part 6 too.** Until then the branch does not pass the merge gates.

## Choices made for the owner

The owner did not read this plan or its contract before they were built. Open for the owner:

- D3: a forwarded agent lists keys and signs, and nothing on the server can add or remove one.
- D5: a keyword that `ssh` does not know, and one that bears on security and is not applied, stops the reading of `ssh_config`.
- D6: `StrictHostKeyChecking no` acts as `accept-new`.
- D7: a connection lost in place of the answer to a password ends the reconnecting. The review carried that to a proxy that hangs up on its login, and to a server
  that has refused something and then goes silent. The price: a link that really breaks in that moment ends the reconnecting too.
- D8: on Windows the end of a Unix socket may go unnoticed until the channel closes or the forward stops.
- `OpenSshClientTests` lets `ssh` wait 30 s for the scripted server, not 10, because on four processors the server once got no thread in time. No check asks less.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 9 | Forwarding (R15) | not verified | local, remote and dynamic forwards pass against the scripted server (`Ssh/Forwarding`, `SshForwardTests`); missing: the rows against the three real servers and on Unix, which the push run brings |
| 10 | Reaching the host (R16) | not verified | jump hosts, forwarded agent and reconnecting pass against the scripted server (`SshReconnectingConnectionTests`); missing: the same rows of the push run |
| 11 | The `~/.ssh/config` parser (R17) | not verified | the committed files evaluate as `ssh -G` of OpenSSH 10.6 does on this PC (`SshConfigurationOpenSshTests`); missing: the same on Linux, where the checks of a file's owner and mode run for the first time |

| Acceptance | Result | Evidence |
|---|---|---|
| A1 every rule has a test, under the JIT and natively | in part | the module's tests in Release under the JIT: 4,876, of which 4,802 passed, 74 were skipped (they want a server or Unix) and 0 failed. Natively they last ran on 2026-12-24, before the review's repairs. Nobody has gone through the rules one by one; the review names two without a test (Low, below) |
| A2 against the CI servers | not run | 33 new rows; the push run's job `remote` |
| A3 agreement with `ssh -G` | holds on this PC | `SshConfigurationOpenSshTests` |
| A4 a link that breaks at any step | holds against the scripted server | `SshReconnectingConnectionTests` |
| A5 fuzz targets, guards, gates 7 and 19 | holds; no campaign has run | both targets replay clean; the guards of the module, of portability and of the fuzz targets: 95 of 95 pass |

Also on this PC: 313 xUnit tests of the namespaces Aot, Testing and the root passed. Of 560 acceptance tests that the change can reach 553 passed, five were skipped
and two failed, both because they start `python3`, which this PC does not have; they failed so for part 5 too. Those two runs were at 657489ec1, before the repairs.

## Gates

| Gate | Command | Result | Time of budget |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | fail | 0.1 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt` | pass | 0.1 s |
| 3 Conformance pending | `python3 tools/gates/conformance_pending.py` | pass | 0.2 s |
| 4 Fuzz floor | `python3 tools/gates/fuzz_floor.py` | not run: needs fuzz campaigns by dispatch, once, on the programme's last branch | - |
| 5 Push run green | `tools/ci-wait.sh --event push` | not run: open until the first push run of `feat/remote-ci-time` | - |
| 6 Full corpus | `tools/ci-dispatch.sh corpus=true` | not run: not dispatched | - |
| 7 Untrusted input | `the reviewers` | pass | - |
| 8 Documentation | `the reviewers` | pass | - |
| 11 Start gate | `python3 tools/gates/start_gate.py` | pass | 4 s |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass | 1 s |
| 13 Scene budgets | `tools/ci-dispatch.sh scenes=true` | not run: not dispatched | - |
| 14 Last sweep green | `python3 tools/gates/sweep_green.py` | fail | 2 s |
| 15 Core suite | `tools/test.sh --project core --exclude-trait Category=Corpus` | not run: open until the first push run of `feat/remote-ci-time` | - |
| 16 Tool tests | `python3 tools/tool-tests.py` | not run: open until the first push run of `feat/remote-ci-time` | - |
| 19 Remote review | `the reviewers` | pass | - |

- Gate 1: `master` is 77 commits ahead (657774c09). It was not merged: this branch does not land now, and the parts stand on one another. The one that lands takes it.
- Gate 14: `master`'s own nightly run 51760306811 is red. This branch has no part in it.
- Gate 7, sizes before the allocation: `Ssh/Forwarding/Socks5Handshake.cs:46` (a fixed buffer), `Ssh/Forwarding/AgentRequests.cs:51` before the rents of
  `Ssh/SshAgentForwarderChannel.cs:188,213`, `Ssh/Configuration/ConfigurationReader.cs:100,287,321`, `ConfigurationTokens.cs:291,296`. Deadlines:
  `Ssh/Forwarding/LocalForwardRun.cs:204` (30 s), `RemoteForwardRun.cs:113,253`, `Ssh/SshJumpRoute.cs:102-122`. Its gaps are Low: 2, 3, 7 and 8 below.
- Gate 19: no kernel is touched and no secret is a string (`Ssh/SshHostResolver.cs:84-102` give a `RemoteSecret`). The host key is checked before the keys are used
  (`Ssh/Transport/SshTransportHandshake.cs:53,66`). Text of a peer or a file is escaped: `Ssh/Channels/SshChannel.cs:347`, `Ssh/Forwarding/ForwardMessages.cs:21`,
  `ForwardOffers.cs`, `ForwardLog.cs:15`, `Ssh/Configuration/ConfigurationText.cs:14`. No payload is logged.
- Of gate 16, on this PC: the tool tests that the change can reach pass, but for four checks of `test_workflows`, `test_fuzz_floor` (Windows has no `SIGKILL`),
  one that wants Linux and one of `test_acceptance_assembly`. All of these fail at the base too.

## Review

**Reviewed:** 41dfb3aaa by dforge:judge-opus (five readers, one judge who also read the repairs); 18 confirmed, 2 refuted
**Confirmed and not fixed:** none of Blocker, High or Medium
**Not confirmed by the review:** asked items 9 to 11 against real servers and on Unix; the push run shows them

Repaired in 41dfb3aaa, each with a test that failed on the old code:

- Medium: a connection meant for a stopped remote forward was led to the target of another forward on its port, so the network could reach a service meant for the
  server's own programs.
- Medium: a proxy that hangs up on a wrong password was asked again with it at every attempt to reconnect.
- Medium: a server that had refused a password and then went silent was sent that password again.
- Medium: the empty answer with which every login through PAM ends counted as a password, so a link that broke there ended the reconnecting.

One earlier test changed its meaning with it: in `SshAuthenticatorTimeTests` a time limit after a refused password is a refused login now. `contract-login.md` A11 and
`contract-transport.md` N3 of the SSH part say so.

Refuted: `Match !final` agrees with `ssh` 10.6 (tried); no rule asks for a path in a message to be cut.

**Low, listed and not fixed:** paths under `src/Darkraise/Remote` unless they say otherwise

1. `README.md`, *Reading ssh_config*: `AllowUnapplied` does not get past `RefuseConnection`; `SessionType none` and `RefuseConnection no` are reported all the same.
2. `Ssh/Configuration/ConfigurationReader.cs:166`, `ConfigurationMatch.cs:94-103`: `Host` patterns and six criteria do not count against the 2^28 steps.
3. `Ssh/Configuration/ConfigurationMachine.cs:152`: a directory that an `Include` pattern searches is read whole, without a cap or a look at the token.
4. `Ssh/Configuration/ConfigurationCheck.cs:38`: a malformed `SendEnv NAME=value` is quoted in the message, and the value may be a secret.
5. `Ssh/Authentication/SshAuthenticatorPassword.cs:116` had no test for a changed password; it has one now.
6. No test holds `NoDelay` on the sockets a forward accepts, nor the ten tries for a port that is free on all addresses (`Ssh/Forwarding/ForwardBinder.cs:79`).
7. `Ssh/Channels/SshChannelMultiplexer.cs:613`: no fuzz target reaches a channel that a handler takes.
8. `Ssh/SshAgentForwarderChannel.cs:188`: a message of the agent, 256 KiB at most, is held beside the windows, which the README calls all that is buffered.
9. `.github/workflows/portable-tests.yml`, `framework-aot`: its steps may take 17 minutes and the job 15, so a hang after a slow build loses the journal. For
   `feat/remote-ci-time`.
10. `tests/Darkraise.Core.Tests/Remote/Peers/OpenSshClientTests.cs:181`: the longer wait, see the choices above.
11. `Ssh/SshConnection.cs:130`, `Ssh/SshReconnectingConnection.cs:170`: after a refusal the end of `AuthenticationTimeout` is an `SshAuthenticationException` since
    41dfb3aaa, and these two comments still promise a `RemoteTimeoutException`. `SshAuthenticationException` and the README say it right.

**Not shown:** Dropbear's and OpenSSH's own handling of the new forwards; the native halves of the framework tests in CI; Linux, macOS and arm64.

## For the project's rules

- Nobody waits more than 30 minutes for CI. A run that takes longer is cancelled, and what makes it slow is fixed first. (The owner, 2026-12-25; in the
  programme's design under *Decided*.)

## Next

1. **Recommended:** Make the push run fast on `feat/remote-ci-time`, cut from this branch — its first push run proves part 6 and closes gates 5, 15 and 16
2. Mend Low 4 and 1 before the part lands — a secret in a message, and a README that promises too much
3. Settle D3, D5, D6, D7 and D8 — the plan stays open until then
