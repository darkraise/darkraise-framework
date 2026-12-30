# Remote part 9: the Legacy profile for old servers

**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 9 of 12
**Panel:** requirements, design, feasibility, verification, risk by judge-fable; judge judge-opus; 13 confirmed and fixed, 0 refuted; the fixes read by a fresh judge-opus, 2 found and fixed; the owner's change by a judge-opus, 5 found and fixed
**Approved:** 2026-12-26, as recommended, with one change: no time limit is raised, no step's and no job's (D9, phase 2)
**Branch:** feat/remote-legacy
**Closed:** -
**Lands by:** keep

## Asked

14. The `Legacy` profile for old network gear (R20)
24. "Every flow and use case of this part is tested, its good way and each way it can fail, up to logins at a real old server on CI. What is weak stays off unless it is asked for, and a connection that uses it says so."
25. "It can be built by an auto run in fresh sessions at medium effort, phase by phase, each phase small enough for one session, committed and checked on its own." "A check at the end of a phase takes a minute at most on this PC, and nobody waits more than 30 minutes for CI."

## What reading the code found

- The draft, 2d7ec9368, is on `origin/feat/remote-drafts`: 126 files, 8,300 lines more and 562 less, 149 new tests, never compiled. Three readers held it against its contract, today's tree and the sources of the servers: `evidence/draft-wire.md`, `draft-login.md`, `draft-server.md`. They found nothing
  outside the conflicts that does not compile, and no way by which something weak is used without having been asked for. Merged onto phase 10 of part 8 it conflicts in five files (tried with `git merge-tree`).
- As in part 8, what a user would meet stood in the contract and the draft had followed it. The contract is amended in thirteen rules and has one new one, 28. The worst of them:
  - an RSA key spent up to three of the server's six tries where the server shows what it takes, and was offered to servers that take no RSA at all (21);
  - on RHEL and Fedora every host brought a Warning, because the system's own policy names some of these algorithms (7a);
  - a login signed with SHA-1, and a short RSA key, stood in the log alone and not on the connection (6);
  - the refusal did not say what to do: which names an `ssh_config` has to add, or that no profile helps (3); a host key below 1,024 bits looked like a damaged packet (23);
  - on a system that makes no SHA-1 signatures the module advised `Legacy` all the same, and asked for a passphrase for nothing (4, 24).
- 46 clauses have no test: `gaps.md`. The draft's server tests know no login that fails for its algorithm, because Dropbear 2013.60 is refused before the login; rule 28 has that shown by a second `sshd`.
- Left from before: of the CI plan's `deferred.md` item 4, "not done": the queue of the runners alone can make a push run later than 30 minutes, which nothing here can shorten (D10); and item 5, the other half of the native build has no room left, to which this part adds nothing (D9). Its ask 6 stands: that job is
  mended "by shorter steps, not by a longer job", and the owner's answer to this plan says it of every limit (D9). Part 6's and part 8's open items touch nothing here.
- Part 8 is not finished. Its phases 11 and 12 change the server tests, the floors, the README and `offers.json`'s neighbours, all of which this part changes too: phase 1 takes them in first.
- Not tried: whether the draft compiles and what turns red (phase 1, before anything else); whether Dropbear 2013.60 builds in the image, and whether the `sshd` of rule 28 starts as its sources say (`evidence/openssh.md`; phase 3 and push 1, before phase 9 rests on them); how long the
  native build takes with these tests, in its three legs (push 1).

**What turns red or breaks when the draft comes in**, all of it phase 1's and 2's:

| Where | What to do |
|---|---|
| `CLAUDE.md` | today's file whole; the draft's sentences go into the guides, by the table in `evidence/draft-server.md` |
| `src/Darkraise/Remote/README.md`, two places | both halves of the first; of the table today's row `Debug` and the draft's row `Warning` |
| `T/remote-test-servers.acceptance.cs` | neither side's numbers: today's counts, as part 8 left them, and two more on each |
| `D/SshServerPeer.cs` | both sides |
| `D/SshServerPeerExchange.cs` | one count of `Announce`; outside the markers the merge has announced `agent-forward` twice, and the second goes |
| `T/Ssh/SshConnectionTests.cs`, `A_connect_that_fails_leaves_nothing_open`; `T/Behaviour/SshAlgorithmTests.cs`, which only CI runs | both want exactly a `RemoteProtocolException`; it is an `SshAlgorithmException` now, and the second asks for its `Kind` too |
| `T/Ssh/Configuration/SshConfigurationOpenSshTests.cs` | red with an `ssh` of 8.5 to 8.7, which still has `ssh-rsa` in its own lists: skip below 8.8 |
| `T/Ssh/Authentication/SigningAgent.cs` | asks for the only algorithm of a key, and an RSA key has three: with no flag it signs as `ssh-rsa` |

**What is wrong with the draft beyond the amended rules**, and the phase that mends it. All else in it is taken as it stands.

| Fault | Phase |
|---|---|
| `servers.py up` does not say why the old server's proof fails on a system without SHA-1 | 3 |
| The theory of rule 27 makes eight connections in one limit and names none when the time runs out | 3 |
| The floor of the server tests is 169 while 185 run already | 3, 10 |
| The comment about codes in `PacketOpener.cs` is not true for encrypt-and-MAC any more | 4 |
| `LegacyPolicyTests.No_policy_holds_one_of_them_that_did_not_ask_for_it` cannot fail for `Modern` | 5 |
| The README's sample has no answer for a server that no profile reaches, nor for a login that `Legacy` might mend | 8, 10 |
| `tests/assets/verification/fuzz/README.md` does not tell what the second bytes 252 to 255 choose | 10 |

## Design decisions

- D1: `contract.md` binds the build: public signatures, internal seams, 29 numbered rules, 13 of them amended and one new. A phase reads the head, the table of the profile and the rules it names. It cites rules of `contract-transport.md` and `contract-login.md`
  (`docs/dforge/work/2026-12-23-0110-remote-ssh`) by letter and number; those are looked up one at a time.
- D2: **The draft comes in whole, green, as one commit** (phase 2), after a trial branch has shown what it does (phase 1). From then on a phase is what tests and review find. It reads the code that its rules name and not the draft. A test of today that the draft changes comes with that change in the same
  commit; the same holds for a mend that changes what an existing test pins.
- D3: **A test has to be able to fail.** Each mend is written test first. A new test for what the draft does already is seen red once, against a broken clause; several may be broken in one build. For the security rules `evidence/planted.py` proves it again at any time: `evidence/planted.md` lists 47 faults
  with the tests that have to go red, and the phase that has the code open writes the entries, in the form that part 8's script explains, whose machinery this one uses. It refuses to start when a file it changes differs from HEAD and puts the files back however it ends, so it runs after a commit, and nobody edits meanwhile.
  When it is killed while it builds, its switches stay in the files until it is started again; `work_check.py` is red then, for the files and for the last commit, so it runs once more before each second commit and before each push.
- D4: a test that runs on CI alone carries its own control: the same connect or login with only the refused property put right goes through in the same test, and the refusal is asserted by its exact kind, hint or reason, never by "it failed". `evidence/controls.md` names the twin of each, and `work_check.py` asks for it.
- D5: `flows.md` has every flow and failure, 54 rows, each with the draft's tests that prove it and the level and phase of what is still to write; `gaps.md` has the 46 single clauses. `evidence/work_check.py --phase <n>`, part of a phase's check, demands that each named test exists at its level, that every
  rule stands in a flow and every amended one beside a gap. That a test proves its row no script can say; the reviewer of Verify does.
- D6: **Nothing weak is ever chosen by the module.** `Modern` stays what it is, to the byte. The profile comes in through `SshConnectionOptions.Algorithms`, or name by name through the user's own `ssh_config`. There is no second attempt with another profile, not at a connect and not at a reconnect; the exception
  says whether the profile would help, and the application asks a person. AES-CBC, 3DES, RC4, DSA, MD5 and the 1,024-bit group stay closed under `Legacy` too.
- D7: **What is weak and in use is said in three places**: a Warning in the log that names it, `Info.LegacyAlgorithms`, and `Info.UsesLegacy`, one yes or no for an application's mark, which counts a short RSA key of the host or of the user too, for which the Warning has the size. A connection under `Legacy` that uses nothing old says nothing.
- D8: **The real old server is Dropbear 2013.60**, the last one without elliptic curves, built from its pinned source. Beside it a second `sshd` inside the OpenSSH containers is set up as an old one (rule 28), for the login that wants SHA-1, for CBC alone and for a short host key. An old OpenSSH is not built:
  it needs an OpenSSL that the image does not have (`deferred.md` 2).
- D9: **Time on CI: no limit is raised, no step's and no job's** (the owner, 2026-12-26). The Remote half of the native build took 228 to 265 s in the last four runs, 7.1 of 8 minutes at 1.6 times its time; four fifths of it is native code of the tests. By its lines the draft adds about 10 s and the tests of `gaps.md` as
  much again: 285 s, 7.6 of 8. The 15 s that leaves are fewer than the 37 s between those four runs, so the half is split before the first push: phase 2 gives the tests of `Remote/Ssh` a leg of their own, `ssh`, beside `remote` and `others`. By lines that is about 180 s for `ssh` and 160 s for `remote`, 4.8 and 4.3 of 8.
  `test-remote` is the tightest job, 517 s of the 562 that its limit holds at 1.6; this part adds about 15 s to it. The job `remote` stays below 14 of 20 minutes with the fourth server. `others` took 300 s once, 8.0 of 8; this part adds nothing to it. **Whoever reads a run** holds it to `job_times.py`
  (`docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence`): a job, or one of the two long steps of `framework-aot`, that 1.6 times its time takes past its limit is made faster or split before the next push, as a commit of its own; where the session has no room for that, it is the next session's first work, and the push waits for it. `work_check.py`, in every phase's check, is red
  when a limit of a workflow is higher than where this branch was cut, is gone, or is new; a job or step that was split under new names is entered in its table `MOVED`, where each new one is held to the old limit.
- D10: **Four pushes**, after phases 3, 7, 9 and 10, and a fifth in reserve. Nobody waits for a run: the phase that comes next does its own work, reads the run once it has ended, at the latest before its own commit, and mends what it shows as a commit of its own. When a run was cancelled at 30 minutes, `ci-wait.sh`
  names what made it slow. A job: that is made faster before the phase goes on. The queue alone: the run counts as unread, and the next push shows the same. When push 1 did not get as far as the step `Remote tests (JIT)`, the repaired image is pushed after phase 4 with the push in reserve, so that nothing of phase 9 rests on a server that was never seen. Only Verify waits, in the background, for the last one. When the fifth push is
  used and a job is still red, the report says which test and why, and the branch does not land.
- D11: what the local check does not see is tried in the background before each push: `bash docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/before_push.sh`, 6 to 7 minutes (the server tests with the files of their native build, the guards, the acceptance tests, the replay of all fuzz stores).
  `tools/test.sh` is not used on this PC. Beside `tools/remote-check.sh` and `planted.py` these are the only `dotnet` runs of a phase.
- D12: a tool test that starts `bash` cannot run on this PC (the small-`CLAUDE.md` plan, `deferred.md` 3). A phase that changes `tools/` or a workflow runs the ones it names, of `test_workflows.py` those that hold what this part changes and start no `bash`, and the push run's job `tools` runs all of them.
- Interfaces: `SshAlgorithms.Legacy`, `SshAlgorithmException`, `SshAlgorithmKind`, `SshAuthenticationException.LegacyMightHelp`, `SshConnectionInfo.LegacyAlgorithms` and `UsesLegacy`, and the new members of three enumerations, as `contract.md` shows them; all `[Experimental("DRREMOTE001")]` until part 11.
- Out of scope: a second attempt by the module itself, a store of old hosts, a switch for the quirks of single servers, a test for safe primes; list D of `api-changes.md`, which is part 11's. Later: `deferred.md`.
- Rules: `CLAUDE.md`, `src/Darkraise/CLAUDE.md`, `src/Darkraise/Remote/CLAUDE.md`, `tests/CLAUDE.md`, `docs/guides/ci.md`, `docs/dforge/gates.md`. `csharpier format` on each changed C# file. The branch is `feat/remote-legacy`.

## Decisions for the owner

All seven were answered on 2026-12-26 as recommended. The owner's one change is about none of them: no time limit is raised, and what would pass its limit is made faster or split (D9).

1. How does the branch land after the report? — recommended: `keep`, because the parts of this programme stand on one another and you land them. The other way is `pull request`; `merge` is not offered, because gates run on CI.
2. May the auto run push `feat/remote-legacy` itself? — recommended: yes, this branch alone, as for part 8.
3. Does gate 19 let SHA-1 through where `Legacy` alone holds it? Its text forbids SHA-1 in anything a connection negotiates, and no connection to such a server can do without. — recommended: yes, in the words of `contract.md`, "Documents"; CBC stays forbidden.
4. Does AES-CBC stay closed under `Legacy` too? Cisco IOS before 15.4(2)T and 15.2(1)SY has nothing else and stays out of reach. — recommended: yes; the spec closes it, and the message then names the ciphers as the reason.
5. A line in the system-wide `ssh_config` allows nothing old, although `ssh` obeys it: the user's own file or the application has to. — recommended: yes, because nobody who uses the application made that exception.
6. A connection to a real old device is not shown by this part, only to the old Dropbear, to an OpenSSH set up as an old one, and to the scripted server. — recommended: accept it; whoever has such a device tries it with part 11's sample app (`deferred.md` 1).
7. Needed before the build: the plan is built in the programme's one worktree, `../darkraise-framework-remote`, once part 8 has its report there, on the branch `feat/remote-legacy` with this folder. The planning copy cannot build it: its `origin` leads nowhere, so nothing can be pushed or fetched there. Tried with
   `git ls-remote origin HEAD` and `git rev-parse feat/remote-certificates`. When part 8 has no report yet, phase 1 takes in what is committed and phase 10 the rest.

## Approvals

1. `ALLOW_PUSH=1 git push -u origin feat/remote-legacy`, 5 times: publishes this branch and starts its push run; never with force — approved
2. `tools/ci-wait.sh --event push '@{u}'`, as often as needed: reads this branch's own push run, and cancels it when it is over 30 minutes old — approved
3. `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`, twice: runs the rest of the suite on this branch; free, about 8,500 s of runner time each — approved
4. `gh workflow run ci.yml --ref feat/remote-legacy -f fuzz=remote-ssh-transport-packets -f fuzz_minutes=20`, twice: one runner for 20 minutes — approved
5. `gh workflow run ci.yml --ref feat/remote-legacy -f fuzz=remote-ssh-keys-public -f fuzz_minutes=20`, twice: one runner for 20 minutes — approved

## Phases

**The check of every phase from 2 on:** `tools/remote-check.sh && python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/work_check.py --phase <n>`. The session writes its time into the Log. Over 60 s without the queue's wait, the slowest new tests are made faster in the same phase; none is dropped.
`W/` is this folder, `R/`, `S/` (`R/Ssh`), `T/`, `D/`, `Z/` as in `contract.md`. The rows of `flows.md`, the gaps and the faults of `planted.md` that carry a phase's number are that phase's; it writes their tests and entries. After its commit it runs `python W/evidence/planted.py --phase <n>` and edits nothing until
that has ended; what it finds becomes a second commit. The KB are what a phase reads and writes: its rules and notes, the parts of the code they name, its tests. Of a reader's note a phase reads the entries that name its rules.

### Phase 1: Take in what part 8 has, and try the whole draft once (done)
Delivers: asked 14, 25 · Needs: none · Changes: this folder, the programme's `design.md`; the trial branch · about 25 KB to read
- `git ls-remote origin HEAD` first: a checkout that does not reach GitHub cannot build this plan, and the run stops before it has changed anything
- This folder and `design.md` are on the branch as they were approved. New files of the folder need `git add -f`, because `.gitignore` leaves them out
- Merge part 8 as it stands: `git merge --no-edit feat/remote-certificates`, or, where that branch is not in this repository, `git fetch origin feat/remote-certificates` and `git merge --no-edit FETCH_HEAD`. No conflict is expected, since this branch has nothing but this folder and `design.md`. The Log gets the head that was
  taken and whether part 8 has its report; when its phase 12 is missing, phase 10 merges it again
- `git switch -c trial/remote-legacy`, `git cherry-pick 2d7ec9368`. Solve the conflicts and mend the places by the table above, then what does not compile, with the smallest change, and commit it; mend nothing else. Run `tools/remote-check.sh` once, whole; in the background D11
- Back on `feat/remote-legacy`, write `W/evidence/trial.md`: each compile error with its change, each finding of the analyzers, each red test (`Class.Method`) with its cause in one line and the phase that mends it, the run's time and the slowest ten tests. The trial branch is never pushed; it stays, and the report names it for the owner to delete
- Check: `python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/work_check.py --trial`

### Phase 2: The draft in whole, and green; then a leg of its own for the SSH tests (done)
Delivers: asked 14, 25 · Needs: phase 1 · Changes: all of the draft's files, by the patch; the places of the table above; what `trial.md` gives this phase; for D9 `Darkraise.Core.Tests.csproj`, `portable-tests.yml` (`framework-aot`, `framework-agree`), three new files of helpers, and what pins the parts · about 70 KB to read
- `git merge --squash trial/remote-legacy`, and one commit with all that was red mended in it. A red test that belongs to a later phase is mended here when that takes a few lines, else that phase's mend is brought forward whole; no test is skipped or weakened. A test of the draft that pins what an amended rule has changed stays
  until the phase that has the rule
- Then try `planted.py` with F15 and F20 and with a fault that breaks nothing, on which it has to fail; F15 and F20 stay in it, as a commit of its own. Try the guard of `work_check.py` too: with a `Planted.cs` in the module it is red
- D9, as a commit of its own: `FrameworkTestsPart` gets the part `ssh`. It takes `T/Ssh/**` out of `remote`; what both need is listed in the project and holds no test. From the rest `ssh` takes `AllocatedBytes`, `LateFailure`, `LimitedProgram`, `Behaviour/RecordedOffer` and, of `Connections`, `RecordingLogger`, `RecordingProgress`,
  `RecordingRoute`, `ScriptedStream` and `TestLogin`. From `Ssh` the rest takes `Agent/StubConnector`, `Channels/ChannelServer`, `Configuration/ConfigurationFolder`, `Forwarding/ForwardFace`, `KnownHosts/KnownHostsFolder`, `KnownHosts/KnownHostsKeys`, `ReconnectEvents`, `SessionLog` and three blocks that move, unchanged and unread, each with the comment above it, out of files
  with tests: all from `SshFace` on in `SshConnectionTests.cs` into `SshFace.cs`, all from `TransportRun` on in `Transport/SshTransportTests.cs` into `Transport/TransportRun.cs`, and all from `FiniteFieldServer` on in `Transport/DiffieHellmanExchangeTests.cs` into `Transport/FiniteFieldServer.cs`. Both parts hold `ManualClock`, `PlatformReport` and `RepositoryFiles`, neither publishes the askpass host, and `ssh` gets a `PlatformTests` of its own, because each leg has
  to print the platform's line. The lists were read from the merged sources by a script, not compiled
- The matrix gets `ssh` with the floor 2,300, and `remote` has 2,300 instead of 4,500 (2,534 and 2,530 facts and rows stand in their sources); the limits of 15, 8 and 4 minutes stay. `framework-agree` fetches and compares three native results. What pins it changes in the same commit: `CoreTestsPartsTests`, where a new theory, seen red without `SshFace.cs` in
  the list, compiles `remote` and `ssh` each without the other files, as the server tests are there; `test_workflows.py`, `test_the_native_parts_have_floors_that_hold_the_whole` and `FrameworkAgreeTests`; `test_testing_framework_qa_acceptance.py`, `test_a20_the_workflow_minimum_covers_the_registered_slice_count` and `test_a22_…`; the comments that say
  "two" in the project, the workflow, `PlatformReport.cs` and `test_remote_test_servers_qa_acceptance.py`; `docs/guides/ci.md`, "eight jobs", "the two `framework-aot`" and the paragraph on them. `job_times.py` finds the new leg by its name
- Check: the check of every phase, and beside it, at the same time, `python tools/tool-tests.py test_remote_ci_scope.py test_guides.py`, `python -B tools/tests/test_testing_framework_qa_acceptance.py SliceMove Workflows`, and `python -B tools/tests/test_workflows.py FrameworkTestsStepsTests.test_the_framework_jobs_build_publish_and_run_the_framework_tests FrameworkTestsStepsTests.test_the_native_parts_have_floors_that_hold_the_whole FrameworkAgreeTests.test_the_job_waits_for_both_hosts_and_runs_whatever_their_tests_did FrameworkAgreeTests.test_each_host_uploads_its_report_its_listing_and_its_journal FrameworkAgreeTests.test_the_runs_are_compared_by_counts_uids_and_outcomes`; in the background `before_push.sh guards` (D11), which runs `CoreTestsPartsTests`

### Phase 3: The old servers, tried before anything rests on them; push (done)
Delivers: asked 14, 24 · Needs: phase 2 · Changes: `tools/remote/servers.py`, the Dockerfile of Dropbear (a comment), `tools/tests/test_remote_servers.py`; `ServerProgramsTests`, `LegacyServerTests` (its output), the counts in `T/remote-test-servers.acceptance.cs`; `portable-tests.yml` (the floor of the server tests in two places) and what pins it · about 55 KB to read
- Rules 26 to 28, "The old server". The three set-ups of rule 28 start in `ServerProgramsTests`, with the client of the container, which is told to allow what is old: N42. `evidence/openssh.md` has what their sources say. (a) runs at `openssh-10.6`, (b) and (c) at both. N45
- `servers.py up` names the likely cause when the proof of a legacy service fails, and the services that start without it: a tool test in `test_remote_servers.py`, red first
- The floor of the server tests: what part 8's last green run counted, 26 more, and the rows this phase adds, in the five places that
  `evidence/draft-server.md` names
- Check: the check of every phase, and beside it, at the same time, `python tools/tool-tests.py test_remote_servers.py test_remote_ci_scope.py test_remote_offers_record.py test_remote_test_servers_qa_acceptance.py test_guides.py`, and `python -B tools/tests/test_workflows.py RemoteServersTests`
- D11, then push 1, the first run with three native legs

### Phase 4: The wire: finite-field exchanges and encrypt-and-MAC (done)
Delivers: asked 14, 24 · Needs: phases 2, 3 · Changes: `R/Cryptography/DiffieHellmanGroup.cs`, `S/Transport` (the two exchanges, `CtrEncryptAndMacPacketCipher`, `PacketOpener`, `KeyDerivation`) as far as a test finds something; their tests, `LegacyConnectionTests`, `D/SshServerPeerOptions.cs` when N3 needs a list for each direction, `W/evidence/planted.py` · about 75 KB to read
- Rules 8 to 19. Rows K3, K6, P2 to P4; gaps N1 to N7; faults F1 to F13. No group of 8,192 bits is computed in a test but in N5, once
- Read push 1's run: the job `remote` first, the three set-ups of rule 28 in it and what follows from one that did not start, then `job_times.py` by D9: the three legs of `framework-aot`, `test-remote` and the job `remote`, whose times go into the Log

### Phase 5: What is agreed on, what is refused, and what the refusal says (done)
Delivers: asked 14, 24 · Needs: phase 2 · Changes: `S/Transport` (`KexNegotiation`, `KexLists`, `KexAgreement`, `SshAlgorithms`, `SshAlgorithmException`, `SshTransportExchange`, `TransportLog`), `S/SshConnectionInfo.cs`; `LegacyPolicyTests`, `LegacyConnectionTests`, in part · about 75 KB to read
- Rules 1 to 6, 23 and 24 as far as the key exchange goes. The endings of rule 3's table are made in one place, by the function that says what failed; `UsesLegacy` counts what the host shows, and the login's half is phase 7's. Rows C6 to C8, C11, C12, C17, C18; gaps N8 to N18, N44, N46; faults F14 to F26, F46
- `No_policy_holds_one_of_them_that_did_not_ask_for_it` compares with the names written out

### Phase 6: What an RSA key is offered with at a login (done)
Delivers: asked 14, 24 · Needs: phase 5 · Changes: `S/Authentication` (`SshAuthenticatorKeys`, `SshAuthenticatorWalk`, `SshAuthenticator`), `S/Keys/SshSignatureAlgorithms.cs`; `LegacyLoginTests`, `SshAuthenticatorKeyTests` · about 70 KB to read
- Rules 20 and 21, with 23 for a user's key. The table of rule 21 is a theory, a row each, and the rows of the draft that it changes change with it. It is built as it stands: which of the two lists names what decides, and nothing else. Rows L2, L4 to L7, L10, L11 (peer); gaps N19 to N26; faults
  F27 to F33

### Phase 7: Who signs with SHA-1, who cannot, and how the login says it; push (done)
Delivers: asked 14, 24 · Needs: phases 5, 6 · Changes: `S/Authentication` (`SshAuthenticatorAgent`, `SshAuthenticatorKeyFiles`), `S/Keys/RsaSha1Signatures.cs`, `S/SshConnectionInfo.cs`; `LegacyLoginTests`, `RsaSha1Tests`, `SigningAgent` · about 65 KB to read
- Rules 6, 22 and 24 as far as the login goes: the agent, the key file, a system without SHA-1, the Warning, `LegacyAlgorithms` and `UsesLegacy` after the login. Rows L1, L8, L9, L12; gaps N27 to N31; faults F34 to F37, F47
- D11, then push 2: phases 4 to 7

### Phase 8: Who may choose it: the application, the user's file, never the system's (done)
Delivers: asked 14, 24 · Needs: phases 5, 7 · Changes: `S/SshHostResolverAlgorithms.cs`, `S/SshHostResolver.cs`, `S/SshReconnectingConnection.cs` as far as a test finds something; `SshHostResolverLegacyTests`, `SshConfigurationOpenSshTests`, `OldServersSampleTests`, the README's sample · about 70 KB to read
- Rules 1, 5, 7 and 7a. The policies of RHEL 8, 9 and 10 and of Fedora are rows, their text in `evidence/policies.md`. The sample of the README gets its other arms, and its tests run what the README shows. Rows C14 to C16, S3 to S6, S8 (peer and tool); gaps N32 to N41; faults F38 to F45
- Read push 2's run, with `job_times.py` (D9)

### Phase 9: The real servers; push (done)
Delivers: asked 14, 24 · Needs: phases 3, 8 · Changes: `T/Behaviour` (`LegacyServerTests`, `SshSessionTests`, one new class for rule 28), the counts in `T/remote-test-servers.acceptance.cs`, `W/evidence/controls.md` · about 60 KB to read
- Rule 26 as amended, at the old Dropbear: through the user's `ssh_config`, not without one of its lines and not by the system's file; the `known_hosts` file; a certificate over an RSA key; a reconnect; a tunnel, for which the theory of `SshSessionTests` moves to `AllIds`. Rule 28 at its three set-ups. The whole profile at the two OpenSSH servers, where it uses nothing old and says nothing. The draft's two tests are held to their lines in `controls.md`. Rows C3, C8, C10, C15, L3, L11, S6, O1, O3 (server);
  gap N43
- D11, then push 3

### Phase 10: What the runs show, and the documents; push (done)
Delivers: asked 14, 24, 25 · Needs: phase 9 · Changes: what the runs show; the floor; the README, the guides, the spec's sentence on `Legacy`, gate 19's text where the draft has not brought it, `tests/assets/verification/fuzz/README.md` · about 70 KB to read, the README by its diff
- What part 8 has committed since phase 1 comes in first, by a merge
- `contract.md`, "Documents". A public member that is for old servers says in its own documentation what is weak about it. Every log line of rules 6, 7, 7a and 22 stands in the README's list, and part 8's test of that list has them
- Then push 3's run, with `job_times.py` (D9): mend it, and set the floor to what a green run counted, or, when none was green, to the number that ran; push 4 proves it. No server row may be skipped but those that `flows.md` names
- Check: the check of every phase, and beside it, at the same time, `python tools/tool-tests.py test_remote_offers_record.py test_remote_test_servers_qa_acceptance.py test_remote_gates_acceptance.py test_remote_vectors.py test_guides.py`, and `python -B tools/tests/test_workflows.py RemoteServersTests`
- D11, then push 4 and the two fuzz campaigns (Approvals 4 and 5), their links into the Log. Nobody waits; Verify reads them

## Sessions

Session 1: phases 1-2 · Session 2: phase 3 · Session 3: phase 4 · Session 4: phase 5 · Session 5: phase 6 · Session 6: phase 7 · Session 7: phase 8 · Session 8: phase 9 · Session 9: phase 10 · Session 10: Verify — each ends with a handoff note

## Acceptance

- A1 (asked 24): each of the 54 flows has an existing test at every level it names, each of the 46 gaps has one, and every rule stands in a flow — `python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/work_check.py --phase 10`; that the tests prove what the row says is the reviewer's reading, who breaks ten clauses of their
  own choice, of rules that no fault of `planted.md` stands for first
- A2 (asked 24): each of the 47 faults in the security rules turns its tests red, and without a fault they are green — `python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py`
- A3 (asked 14): all tests of the module pass on this PC, and on Linux under the JIT and natively with the same outcome test by test — `tools/remote-check.sh`; the steps `Framework runs agree` and `Framework outcomes agree by test ID` of the last push run
- A4 (asked 14, 24): at Dropbear 2013.60, a real server of 2013, a connect with `Modern` is refused and says that `Legacy` would help; with `Legacy` a login by password and one by key work, and a wrong password is refused; commands, a shell, signals, many channels, a transfer of 64 MiB each way under new keys, files over SFTP and a tunnel work — the
  theories of rows C1, K1, P1, L1 and O1 in the steps `Remote tests (JIT)`, `Remote tests (linux-x64)` and `Remote runs agree` of the last push run, none skipped but those that `flows.md` says a version cannot do
- A5 (asked 24): what is weak is off unless it is asked for: `Modern` offers to the byte what it offered before this part — the step `Remote client audit` of that run, against the unchanged `tools/remote/modern.json`, and `LegacyPolicyTests.What_modern_sends_is_not_changed_by_a_byte`
- A6 (asked 24): a connection that uses it says so: at the old server and at set-ups (a) and (c) of rule 28 the test asserts the Warning, `LegacyAlgorithms` and `UsesLegacy`, each by what it names (rows C1, L3, C10); and the whole profile at both OpenSSH servers uses nothing old and says nothing (row C3, server)
- A7 (asked 14): every algorithm of the profile works at a server of CI that is not ours, before and after new keys — `LegacyServerTests.Each_legacy_algorithm_that_a_server_has_works`, whose output names each of them, and `LegacyOffersTests` against `offers.json`, which the step `Remote offers` holds to the servers
- A8 (asked 24): the stores of the fuzz targets replay clean, the four new seeds among them, and the two targets ran 20 minutes each without a finding — `FuzzReplayTests` in `test-remote` of the last push run; the runs of Approvals 4 and 5
- A9 (asked 14): every fault of the tables above is mended, and every line of `evidence/trial.md` has its commit — the reviewer's reading, line by line
- A10 (asked 25): every phase's check took at most 60 s without the queue's wait, at most five pushes were made, and no run was waited for longer than 30 minutes; one that the queue alone made late is named as such; no time limit was raised, and at 1.6 times its time every job of the last run and the two long steps of each `framework-aot` stay within their own — the Log's times; `python docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/job_times.py <the last push run>`; the guard of the limits in A1's command

## Gates

- Scripts 2, 3 and 12: `bash -c 'git ls-files "src/*.csproj" | LC_ALL=C sort | diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` — budget 10 s
- Local check: `tools/remote-check.sh` — budget 60 s
- Tables: `python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/work_check.py --phase 10` — budget 10 s
- Planted faults: `python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py` — budget 600 s, `heavy`
- Start gate: `python tools/gates/start_gate.py` — budget 10 s
  phase 10 changes a file of `docs/dforge/specs`; the gate needs a local `master`
- Push run: `tools/ci-wait.sh --event push '@{u}'` — budget 1800 s
- Rest of the suite: `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true` — budget 1800 s
- Untrusted input, Documentation and Remote review (7, 8, 19): the review of Verify, with the lens `risk`; its diff begins at the head of part 8 that phase 1 took in
- On CI: gates 5, 15 and 16 by the push run, gate 20 by the rest of the suite, both on the last pushed head
- Known: gate 7 stays open in one clause, the fuzz target "which gate 4 covered", because 20 minutes a target are no gate 4; gate 1 fails while `master` is ahead of the programme's branches, and gate 14 while `master`'s nightly is red; gates 4 (an hour a target, for all Remote targets, because each reads `RemoteProtocolException`), 6 and 13 are run once, on the
  programme's last branch before it lands. Part 8's push 2 had four red server tests, two theories at two servers (`A_host_is_refused_when_its_key_or_its_authority_is_revoked`, `Each_file_that_puttygen_writes_logs_in`); its phase 11 mends them, and they are not this part's when they come in red

## Log

- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 1 · GitHub is reached (`origin` HEAD 657774c09). Part 8 is in at its head 68842e8a2, with its report: this branch was cut there, so the merge had nothing to do and phase 10 has nothing to merge again
- 2026-12-26 · phase 1 · The draft met eight conflicts in place of five, because part 8's phases 11 and 12 came after they were counted; the three more are its floor of 203. The counts of `remote-test-servers.acceptance.cs` are 78 and 79. `evidence/trial.md` has it all
- 2026-12-26 · phase 1 · The trial is green: `remote-check.sh` 5,748 passed in 48 s, `before_push.sh` whole, seven files of tool tests. The branch `trial/remote-legacy` (4f24ae579) stays for the owner to delete
- 2026-12-26 · phase 2 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 2 · The draft came in by the squash without a conflict and with nothing red, so its commit mends nothing: `remote-check.sh` 5,748 passed in 46 s
- 2026-12-26 · phase 2 · `planted.py`: F15 and F20 are found; a third fault that broke nothing, planted by a script outside the repository, was reported as "stays green" with exit 1. F15 stands in `Modern` itself and not in the list `ModernMacs`: `Legacy` is made of that list too and would hold the algorithm twice, which turns every test red for another reason. F20 has its test of today; phase 5 adds N13's. With a `Planted.cs` in the module `work_check.py` is red
- 2026-12-26 · phase 2 · D9: the parts hold 179 files (`ssh`), 172 (`remote`) and 525 (`others`). On this PC 2,990 tests of `ssh` and 2,759 of `remote` pass, above the floor of 2,300 each. `framework-agree` downloads four artifacts, the run under the JIT and three native ones. The phase's check took 44 s with it, 5,749 passed, and its tool tests at most 17 s beside it
- 2026-12-26 · phase 2 · The guards were red once, in the new theory of `CoreTestsPartsTests` alone: it compiled without the source generator, and three lines of `remote` read the registry that the generator writes. The theory runs the generator now, as the build does; nothing it asks is less. Both parts compile, and without `SshFace.cs` in the list `remote` is red. After it `Darkraise.Tests` was run again whole; the acceptance tests (102) and `darkraise-core-tests` (5,879) had passed
- 2026-12-26 · phase 3 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 3 · No Docker runs on this PC, so push 1 is the first time that the set-ups start. `serve` alone was run in Git Bash with a stand-in for `sshd`: it said only "no end of waiting" when a server did not start, and gives that server's own words now, at once
- 2026-12-26 · phase 3 · The three set-ups are functions of `HostScripts.ServeOld`, for phase 9 to start as they are; set-up (a) has rows of its own, `AnnouncedServers.SettledOpenSshIds`, so that nothing is skipped at `openssh-8.9`. A fourth theory holds N42's "ends by itself" and "says why"
- 2026-12-26 · phase 3 · The floor is 236: part 8's 203, 26 of the draft and 7 of this phase. The test program lists as many for an announcement of the four servers
- 2026-12-26 · phase 3 · The check took 48 s, 5,749 passed; its tool tests 7 s beside it. D11 was green before push 1
- 2026-12-26 · phase 3 · Push 1 is out, 6aca02d29, by Approval 1: https://github.com/darkraise/darkraise-framework/actions/runs/51880025954, started 01:51 UTC. Phase 4 reads it. `planted.py` found both faults before it
- 2026-12-26 · phase 4 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 4 · Push 1's run, 51880025954, has its job `remote` green: Dropbear 2013.60 was built and started, the three set-ups of rule 28 start and end as they should, and 236 server tests ran under the JIT and as many natively, none skipped. So the push in reserve is not used (D10)
- 2026-12-26 · phase 4 · By `job_times.py` every job is within its limit at 1.6 times its time (D9): `framework-aot` 2.6 min (`ssh`), 3.1 (`remote`) and 5.1 (`others`); their long steps 3.3, 4.1 and 4.7 of 8 at 1.6; `test-remote` 6.3 min, 10.2 of 15; `remote` 8.2, 13.2 of 20. The last job ended 27.9 min after the start, 19.7 of them in the queue
- 2026-12-26 · phase 4 · The run was red in one test, natively, in `framework-aot (remote)`, and `framework-agree` with it: `TerminalAllocationTests.A_keystroke_and_its_echo_allocate_nothing`, both rows. The cause is phase 2's split: the test counts the whole process and has to run alone, and the definition of its collection stood in `SshShellTests.cs`, which only the leg `ssh` holds. It has a file of its own now, in both legs. `CoreTestsPartsTests.Each_part_defines_the_collections_that_its_tests_name` was red before it, for this collection alone, and is green. That the leg is green natively is seen in push 2
- 2026-12-26 · phase 4 · N1 to N7 are shown and found no fault in the module; its one change is the comment in `PacketOpener.cs`. F1 to F13 are found by `planted.py`, and N6 and N7 were seen red with two faults planted once, outside the repository. A power with a full exponent took 52 ms at 3,072 bits and 592 ms at 8,192 on this PC; push 2 shows the native times (N5)
- 2026-12-26 · phase 4 · The peer of the tests has lists of its own for the direction to the client (`CiphersToClient`, `MacsToClient`), for N3. Both ends derive their keys with one function, so N3 reads from the size of each packet which MAC it has
- 2026-12-26 · phase 4 · The check took 47 s, 5,768 passed, 116 skipped, and 65 s when it was run again after the mend: 47 of these were the compiler's, which took 32 before, and the tests took 18 s
- 2026-12-26 · phase 5 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 5 · The endings of rule 3 are made by `KexNegotiation.Judge`, which `Refuse` and `RefuseKey` share. The refusal of a key below 1,024 bits, the hints of rule 24, `UsesLegacy` for what the host shows and the Warning of a later exchange are new; 25 rows were red before them. The clauses N8, N9 (but for its message), N10 and N44 held already
- 2026-12-26 · phase 5 · A short key of a certificate's authority would have been told as the host's own, by this phase's change; `SshCertificateTests.The_size_of_a_short_authority_is_not_taken_for_that_of_the_key` was red without its mend
- 2026-12-26 · phase 5 · Whether a server has `ssh-rsa` alone is judged by what `Legacy` would agree on: a host with `ssh-rsa` and an RSA certificate is not sent to `Legacy` on a system without SHA-1 either, because the key stands in front of the certificate there and would be taken
- 2026-12-26 · phase 5 · `KexNegotiationTests.Nothing_in_common_is_refused_with_the_kind_the_direction_and_both_lists` pinned the whole message and has the new ending; nothing it asks is less. `planted.md` names `Judge` where F20, F21 and F46 stand now
- 2026-12-26 · phase 5 · The check took 47 s, 5,787 passed, 116 skipped
- 2026-12-26 · phase 6 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 6 · The table of rule 21 stands in `SshAuthenticatorKeys.AlgorithmsFor` as it is written; 38 rows were red before it. Its row 1 is taken by its words too: a policy with `ssh-rsa` and without the one SHA-2 name that the list has offers `ssh-rsa`, as a row of today's `SshAuthenticatorKeyTests` had it already
- 2026-12-26 · phase 6 · By clause (a) a refused signature after a yes is the end of the key, for the other SHA-2 name too. `SshAuthenticatorKeyTests.A_refused_signature_leaves_the_next_algorithm_of_the_key` (part 3) pinned the opposite and is `A_refused_signature_is_the_end_of_the_key` now; three rows of the theory in the same file follow rows 2 and 5 of the table
- 2026-12-26 · phase 6 · Four tests of the draft in `LegacyLoginTests` moved from a host with `ssh-rsa` alone to `ssh-ed25519`, because row 6 has one try and no certificate, so they could no longer fail there. `With_the_default_policy_a_login_says_the_same_to_every_server` lost that host, whose one try with `Modern` the table has, and says so in its name
- 2026-12-26 · phase 6 · N21, "the exception has all six": an attempt stands for a key and not for a name, and the public API gets no new member here. So the message says "at try 6", and both keys are among the attempts, the one that was cut off too
- 2026-12-26 · phase 6 · An agent with no usable key stays one attempt, as a test of part 3 wants it, and its reason goes on with why for up to three keys, both sizes among them (N26)
- 2026-12-26 · phase 6 · `SshAuthenticationOptions.SystemSignsSha1`, internal, is the seam for a system without SHA-1 at a login; `ScriptedLogin` has it too. F48 is new: the hint without the question to the system
- 2026-12-26 · phase 6 · The check took 43 s when it compiled, and the last one, over the same sources, 17 s: 5,817 passed, 116 skipped
- 2026-12-26 · phase 7 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 7 · N27, N28 and N31 were red before the change, ten rows in all; N29 and N30 held already, and F34 and F49 show that their tests can fail. F49 to F52 are new: the name in an agent's signature, and what the walk remembers of refused names
- 2026-12-26 · phase 7 · `LegacyConnectionTests.A_login_that_is_signed_with_SHA_1_is_a_warning_of_its_own` pinned the draft's empty `LegacyAlgorithms` for a login that alone used SHA-1. It asks for `ssh-rsa` now, by the amended rule 6
- 2026-12-26 · phase 7 · A key file on a system without SHA-1 is looked at before the server is asked for `ssh-rsa`, so it costs no try either. A loaded key is passed over at the signature, as rule 24 has it, and an agent is always asked, because it may run on another system
- 2026-12-26 · phase 7 · `LegacyAlgorithms` and `UsesLegacy` count each signature that the server accepted, also as one step of several; a key that a server accepts without a signature counts for nothing. `ssh-rsa` of the login stands last in the list when the host did not use it
- 2026-12-26 · phase 7 · A short RSA key that signs with `ssh-rsa` is one Warning, that of SHA-1; the one with the size is for SHA-2
- 2026-12-26 · phase 7 · `SshJumpRouteTests.Jump_hosts_nest_and_each_reports_to_the_progress_of_its_own_options` was red once, in a run whose only change was comments. The cause is older than this branch: a peer behind a tunnel may send while its connection closes, and the closed `PeerOutputStream` threw an `InvalidOperationException`, which the peer takes for a fault. It throws an `ObjectDisposedException` now, as a stream does; `SshServerPeerTests.An_output_that_was_closed_says_so_to_a_late_write` was red before it. A commit of its own
- 2026-12-26 · phase 7 · The check took 47 s, 5,836 passed, 116 skipped
- 2026-12-26 · phase 7 · F34 to F37, F47 and F49 to F52 are found by `planted.py`. D11 was green before push 2: `Darkraise.Tests` 36,735, the acceptance tests 101 and one skipped, `darkraise-core-tests` 5,854 and 116 skipped
- 2026-12-26 · phase 7 · Push 2 is out, ed2275db5, by Approval 1; its run: 51888048059, started 03:06 UTC. Phase 8 reads it
- 2026-12-26 · phase 8 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 8 · The one change of the module is rule 7a's: a plain list of the system's file with something else to offer is no Warning any more, and a Warning advises one name, or the size, under a `Host` block. 8 rows were red before it. The rest of N32 to N41 held already; F38 to F45 and the new F53 to F56 show that their tests can fail
- 2026-12-26 · phase 8 · `SshHostResolverLegacyTests.The_cryptographic_policy_of_a_system_keeps_its_good_algorithms_in_their_order` pinned two Warnings for the policy of RHEL, against the amended rule 7a. It is `The_policy_that_RHEL_and_Fedora_ship_keeps_its_order_and_is_no_warning` now, with the four policies as rows. The row `HostKeyAlgorithms *,ssh-rsa` of the system's lines moved to a test of plain lists, which wants the report and no Warning, and the text of the Warning is the new one
- 2026-12-26 · phase 8 · N36 leaves out of the lists of `ssh` the old names that it has among its own and the line does not write out, because rule 7 takes only written names; and of this side's lists what `ssh -Q` does not know yet. The order is compared where the line gives one
- 2026-12-26 · phase 8 · N40: "What to tell the user" has three new arms. For a login the README allows the one name in `UserKeys`, and says that `Legacy` replaces what an `ssh_config` had narrowed (fault 14 of `draft-login.md`); `OldServersSampleTests` shows the first. The README's words on the system's file changed with the Warning; its block of an old device stays phase 10's
- 2026-12-26 · phase 8 · N5's native times, from push 2: a power with a full exponent takes 95 ms at 3,072 bits and 2,428 ms at 8,192. The leg `framework-aot (remote)` is green with phase 4's mend
- 2026-12-26 · phase 8 · The check took 44 s, 5,851 passed, 116 skipped
- 2026-12-26 · phase 8 · Push 2's run, 51888048059, is green in all nine jobs, `framework-agree` too, and ended 12.5 minutes after its start. By `job_times.py` at 1.6 times (D9): `test-remote` 9.8 of 15, `remote` 11.7 of 20, `framework-aot` 4.8 (`ssh`), 4.9 (`remote`) and 9.6 (`others`) of 15; the longest step 6.5 of 8. Nothing has to be made faster before push 3
- 2026-12-26 · phase 8 · F38 to F45 and F53 to F56 are found by `planted.py`, after the commit
- 2026-12-26 · phase 9 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 9 · Eight theories are new: five in `LegacyServerTests` (C3, C15, L11, S6, O3) and three in `LegacySetUpTests`, a class of its own for rule 28 (C8, C10, L3); the theory of the tunnel runs at `AllIds` (O1). They are 12 more server tests with the four servers (6 at the two OpenSSH servers, 1 at `openssh-10.6`, 5 at Dropbear 2013.60, the tunnel among them), so 248 by count; the floor stays 236 until phase 10
- 2026-12-26 · phase 9 · The module needed no change, and the draft's two tests hold to their lines in `controls.md`
- 2026-12-26 · phase 9 · The new tests were tried before the push at a scripted server on a loopback port that posed as Dropbear 2013.60 and as the three set-ups, by a file that was never committed and is deleted: the eight passed. Two old rows were red there for the stand-in's own sake: its list of MACs was short, and its tunnel led to a host with a shorter greeting. That shows the code of the tests and says nothing of the real servers, whose scripts and settings push 3 shows first
- 2026-12-26 · phase 9 · The phase's check took 43 s, 5,851 passed, 124 skipped, 8 of them the new theories
- 2026-12-26 · phase 9 · `planted.py`, whole, did not start at first: since phase 7 the text of F30 stood twice in `SshAuthenticatorKeys.cs`, and phases 7 and 8 ran their own faults alone. F30 names the lines behind it now, the fault is the same, and all 56 are found in 31 s of tests
- 2026-12-26 · phase 9 · D11 was green before push 3: `Darkraise.Tests` 36,735, the acceptance tests 101 and one skipped, `darkraise-core-tests` 5,869 and 124 skipped
- 2026-12-26 · phase 9 · Push 3 is out, 00c108152, by Approval 1; its run: 51891301684, started 03:36 UTC. Phase 10 reads it
- 2026-12-26 · phase 10 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 10 · Part 8 has committed nothing since phase 1 (68842e8a2, which this branch holds), so nothing is merged
- 2026-12-26 · phase 10 · Push 3's run, 51891301684, is green in all nine jobs, the last of them 8.2 minutes after the start, and shows nothing to mend: 248 server tests under the JIT and as many natively, none skipped, `Remote runs agree` among the steps. So the tests of phase 9 hold at the real servers. By `job_times.py` at 1.6 times (D9): `test-remote` 10.2 of 15, `remote` 11.7 of 20, `aot-app` 13.0 of 15, `framework-aot` 3.7 (`remote`), 4.3 (`ssh`) and 7.9 (`others`) of 15; the longest step 4.6 of 8
- 2026-12-26 · phase 10 · The floor of the server tests is 248 now, in five places: the count of that green run
- 2026-12-26 · phase 10 · Gate 19's text, the public members' own documentation and the two guides on the four servers were there already. The README's block of an old device is read out of it by the new `SshLegacyLogTests`: with it the scripted Dropbear 2013.60 is reached, and with any one of its lines in the system's file instead it is not. The lines of rules 6, 7, 7a and 22 in the README's list are held beside what a connect writes, by the helper of `SshCertificateLogTests`, which has a file of its own now, `ReadmeLogLines`
- 2026-12-26 · phase 10 · The check took 46 s when it compiled and 17 s over the same sources, 5,854 passed, 124 skipped; its tool tests 7 s beside it
- 2026-12-26 · phase 10 · `start_gate.py` is red with the two findings that part 8's report has, the guides of `Data` and `Imaging` of the plan `small-claude-md`; none is this branch's
- 2026-12-26 · phase 10 · `planted.py`, whole, after the commit: all 56 faults are found, in 33 s of tests
- 2026-12-26 · phase 10 · D11 was green before push 4: `Darkraise.Tests` 36,735, the acceptance tests 101 and one skipped, `darkraise-core-tests` 5,872 and 124 skipped
- 2026-12-26 · phase 10 · Push 4 is out, 2947c50b7, by Approval 1; its run: https://github.com/darkraise/darkraise-framework/actions/runs/51893258443, created 03:55 UTC
- 2026-12-26 · phase 10 · The two fuzz campaigns are started on the same head, by Approvals 4 and 5, once each: `remote-ssh-transport-packets` https://github.com/darkraise/darkraise-framework/actions/runs/51893264910, `remote-ssh-keys-public` https://github.com/darkraise/darkraise-framework/actions/runs/51893270288. Verify reads all three
- 2026-12-26 · Verify · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · Verify · On 6844955cc: the scripts, the tables, the local check (5,854 passed) and `planted.py` (56 of 56) pass; the start gate has its two known findings. Five reviewers and a judge: 4 Medium confirmed (B-F1, B-F2, C-F1, C-F2), 24 Low, none refuted (`evidence/verify/findings.md`). Ten more clauses, nine of the reviewers' and one of this session's, turned their tests red (`evidence/verify/clauses.py`, `clauses-run.txt`)
- 2026-12-26 · Verify · Owner choice 1 (an authority's short key counts): does a certificate authority's RSA key under 2,048 bits, which `Legacy` alone lets count, make `UsesLegacy` true and stand in the Warning? — because asked 24 says that a connection that uses it says so, and rule 6 had not thought of it; not leaving it to the documentation; affects asked 24, rule 6, `SshConnectionInfo`, `TransportLog`, the README
- 2026-12-26 · Verify · B-F2: the ending of a refusal names only what the policy did not offer, by rule 3's "what a user's `ssh_config` has to add". `SshHostResolverLegacyTests.A_file_that_is_enough_for_ssh_is_told_the_name_that_it_lacks_and_connects_with_it` pinned all three names and wants the one that the file lacks now, as its title has it
- 2026-12-26 · Verify · C-F1: the Warning of a login with SHA-1 has the size of a short key too (D7). C-F2: a loaded key is not offered with `ssh-rsa` on a system without SHA-1, by rule 24's "What cannot work is not asked for"; phase 7 had read it more narrowly. The test of a key that refuses by itself stays. With it C-F4 (`NotTried` after SHA-2 was refused) holds for loaded keys as for files; it stays a listed Low
- 2026-12-26 · Verify · E-F3, a Low, is mended because no test may ask less: the comparison of the native parts has its case of a test that is only missing again. `contract.md` has the three changes marked "(Verify)", and F57 to F61 of `planted.md` stand for them
- 2026-12-26 · Verify · A fresh judge read 45119279d: the four Mediums and E-F3 are gone, one new Low (G-F1) is listed and left. The start gate has the same two findings at 68842e8a2 (`evidence/verify/start-base.txt`)
- 2026-12-26 · Verify · D11 was green before push 5: `Darkraise.Tests` 36,735, the acceptance tests 101 and one skipped, `darkraise-core-tests` 5,882 and 124 skipped
- 2026-12-26 · Verify · Push 5, the last, is out, 45119279d, by Approval 1; its run: https://github.com/darkraise/darkraise-framework/actions/runs/51896380737. The rest of the suite is started on it by Approval 3, once
- 2026-12-26 · Verify · The mends changed `KexNegotiation.cs`, which the target `remote-ssh-transport-packets` reaches, so its campaign runs again on 45119279d by Approval 4: https://github.com/darkraise/darkraise-framework/actions/runs/51896383209. What `remote-ssh-keys-public` reads has not changed since 2947c50b7
- 2026-12-26 · Verify · On 45119279d the scripts and the tables pass, `planted.py` finds 61 of 61 in 30 s, and the start gate has its two known findings
- 2026-12-26 · Verify · The three fuzz campaigns ran 1,201 s each without a finding: 5.5 million inputs of `remote-ssh-transport-packets` on 2947c50b7 and 6.2 million on 45119279d, 11.8 million of `remote-ssh-keys-public` on 2947c50b7 (`evidence/verify/fuzz.txt`)
- 2026-12-26 · Verify · Push 4's run was cancelled by push 5, with `test-remote` and `framework-aot (ssh)` green and the rest never started. Push 5's run was cancelled by `ci-wait.sh` after 30.2 minutes, by the queue alone: no job had started. No approval names a rerun, so it is item 6 of `deferred.md`. The rest of the suite, run 51896405457, was still queued after 31 minutes; its watch here was stopped, the run goes on
- 2026-12-26 · Verify · The five reviewers' findings are 24, 4 Medium and 20 Low; the 24 Low of the line above was a wrong count
- 2026-12-26 · Verify · At the owner's word, after the report: the Lows that a user reads, G-F1, B-F5, D-F1, D-F4 and D-F5, are mended in d49b4b051, G-F1 and D-F5 with tests that were red first. `contract.md` has both changes marked "Verify". The owner pushes the commit and starts its run
- 2026-12-26 · Verify · `OldServersSampleTests.A_login_that_wants_SHA1_needs_no_more_than_the_list_of_the_users_keys` pinned the README's old line, which brought back what `UserKeys` had been narrowed by. It starts from a narrowed list now and wants that list and `ssh-rsa` alone, so it asks more
- 2026-12-26 · Verify · On d49b4b051: 5,866 passed, 124 skipped in 48 s; `work_check.py --phase 11` passes; `planted.py` finds 61 of 61; the scripts pass and the start gate has its two known findings
