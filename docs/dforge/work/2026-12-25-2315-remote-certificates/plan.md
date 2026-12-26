# Remote part 8: certificates, PuTTY key files and security keys

**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 8 of 12
**Panel:** requirements, design, feasibility, verification, risk by judge-fable, design, feasibility and verification twice; judge judge-opus; 29 confirmed and fixed, 0 refuted; reworked on 2026-12-26 and compared with the plan before by a fresh judge-opus, 11 found and fixed
**Approved:** 2026-12-26, as recommended
**Branch:** feat/remote-certificates
**Closed:** -
**Lands by:** keep

## Asked

13. Modern authentication: certificates, PuTTY keys, security keys (R19)
22. "Every flow and use case of this part is tested: each kind of certificate, key file and security key, its good way and each way it can fail, up to the logins at real servers on CI."
23. "It can be built by an auto run in fresh sessions, phase by phase, each phase small enough for one session, committed and checked on its own. A check at the end of a phase takes a
    minute at most on this PC. Nobody waits more than 30 minutes for CI."

## What reading the code found

- The draft, 189f0d76d, is one commit on part 6's last one (aba2910e4), kept on `origin/feat/remote-drafts`: 528 files, 359 of them in the fuzz stores, about 330 KB of source changes and 600 KB of tests, never compiled. Three readers held it against
  its contract and the tree: `evidence/draft-keys.md`, `draft-host.md`, `draft-login.md`. They found nothing that does not compile and no way by which a wrong host or user gets in. It merges with `feat/remote-ci-time` as of e3ad7d54d without a conflict (tried).
- `feat/remote-ci-time` brings what this part is built with: `tools/remote-check.sh` compiles the module with its tests as one small program, with the analyzers beside it, and runs them in 37 to 39 s (4,802 tests); a push run of `feat/remote*` takes about 11 minutes without
  the queue. Its replay tests take the inputs of new fuzz stores by themselves. The local check does not see the architecture guards, the native build, the fuzz targets and the xUnit tests.
- 63 clauses have no test in the draft, or one that proves nothing: `gaps.md`. Its server tests knew no PuTTY file, no refusal but an expired certificate and a missing touch, and no real `ssh-agent`.
- Left from before: part 6's report lists Low findings that touch this part. 1: the README promises too much for `AllowUnapplied`; 8: it calls the windows all that is buffered, while `SshAgentForwarderChannel` also holds one
  message of the agent; 4: `ConfigurationCheck.cs:38` quotes a `SendEnv NAME=value`, which may be a secret, in a message; 11: comments in `SshConnection.cs` and `SshReconnectingConnection.cs` promise a wrong exception. All four are mended here (question 5).
  10, a longer wait in `OpenSshClientTests`, stays as part 6 chose it. Two rare IPv6 forms are written otherwise than OpenSSH writes them; they stay (`deferred.md` 4).
- Not tried: whether the draft compiles and what turns red (phase 1 tries it, before anything else); on the servers: `puttygen` of Debian's `putty-tools` 0.78, certificates in its files, OpenSSH's software authenticator `sk-dummy.so`
  (`make regress/misc/sk-dummy/sk-dummy.so`, in the Makefile of both versions), an agent that loads it, `ssh-add -h`, `no-touch-required`, and an `sshd` of the user's own with a host key on a security key (phase 3 tries each by itself, before phases 10 and 11 rest on them);
  how long the native build of the Remote half takes with 600 tests more, whose step may take 8 minutes (push 1 shows it, phase 4 reads it with `job_times.py`).

**What is wrong with the draft, and the phase that mends it.** All else in it is taken as it stands.

| Fault | Phase |
|---|---|
| The scripted server puts the host-bound announcement in the place of `agent-forward` (`SshServerPeerExchange.cs:326,341-345`): four rows of today go red (`SshServerPeerTests.cs:254` twice, `SshAgentForwardingTests.cs:41`, `SshTransportMessageTests.cs:43`) | 2 |
| The native build of the server tests lacks `Remote/Ssh/KnownHosts/KnownHostsFolder.cs` (`Darkraise.Core.Tests.csproj:48-52`) | 2 |
| The fuzz target `remote-ssh-keys-private` now reaches Argon2 with the default limits, 256 MiB and 4 GiB of work (`RemotePrivateKeyTarget.cs`, `Read`) | 2 |
| A NUL in an option's name is accepted (`SshCertificate.cs:313`) | 4 |
| A stored certificate past a limit is `Malformed`, not `TooLarge` (`PuttyKeyFile.cs:221`), and it is read and verified twice (`SshPrivateKey.cs:403`) | 4 |
| The test of a line of 68 characters stays green without the limit (`PuttyKeyFileTests.cs:305`) | 4 |
| A `@revoked` line whose certificate cannot be read is dropped without a word (`KnownHostsFileFinding.cs:112`) | 5 |
| The same host key without its certificate, at a later exchange, is called another key (`SshTransportReceiver.cs:347`) | 5 |
| The tests wait for warnings by a hundred yields and hope (`KnownHostsCertificateTests`, `WaitForWarningsAsync`) | 5 |
| A key that its user declined is asked for up to four times (`SshAuthenticatorWalk.cs:116`, `SshHostResolverLogin.cs:87`) | 7 |
| Three faults of an agent would pass for a no of its user: the test asks only what the server heard (`SshAuthenticatorAgentTests.cs:175-218`) | 7 |
| An old PEM file asks for its passphrase before the server was asked (`SshHostResolverLogin.cs:49`) | 8 |
| The file of a security key is dropped without a word, so nobody hears of `ssh-add` (`SshHostResolverKeyFiles.cs:51`) | 8 |
| A stale `.pub` of a security key makes the resolver drop a good PEM file (`SshHostResolverKeyFiles.cs:45-54`) | 8 |
| A renewed certificate is not found when a connection comes back (`SshHostResolverKeyFiles.cs:42`) | 9 |

- Dropped of the draft: `CertificateBuilderTests.Ssh_keygen_reads_them` (its two rows of its own move to `SshCertificateOpenSshTests`, gap N6) and `CertificateFileTests.A_host_certificate_in_a_PuTTY_file_is_left_out` (`PuttyKeyFileTests.A_stored_certificate_of_a_host_is_left_out` proves the
  same). Of three writers of PuTTY files in the tests one stays, that of `PuttyKeyFileTests`; phases 4 and 6 put it in the place of the others, which stand in files they change anyway.

## Design decisions

- D1: `contract.md` binds the build: public signatures, internal seams, 45 numbered rules, ten of them amended. A phase reads the rules it names. It also cites rules of `contract-transport.md` and `contract-login.md`
  (`docs/dforge/work/2026-12-23-0110-remote-ssh`) by letter and number; those are looked up one at a time.
- D2: **The draft comes in whole, green, as one commit** (phase 2), after a trial branch has shown what it does (phase 1). From then on a phase is what tests and review find. It reads the code that its rules name and not the draft. A test of today that the draft changes comes
  with that change in the same commit; the same holds for a mend that changes what an existing test pins.
- D3: **A test has to be able to fail.** New behaviour and each mend are written test first. A new test for what the draft does already is seen red once, against a broken clause; several may be broken in one build, and nothing is written about it. For the security rules
  `evidence/planted.py` proves it again at any time: `evidence/planted.md` lists 53 faults with the tests that have to go red. An entry is `Fault("F12", "<file>", """<text that stands there once>""", """<its replacement>""", ["Class.Method", …]),`, in which the broken clause hangs on
  `Planted.On("F12")`. The script plants all entries at once and builds once (`tools/remote-check.sh --list`), runs the named tests with no fault switched on, all green, then once for each fault, switched on by an environment variable, each named test red; a test that skips counts as
  a failure. `--phase <n>` or the ids of faults take only those. It refuses to start when one of its files differs from HEAD, and puts them back however it ends; so it runs after a commit, and nobody edits meanwhile. The runs go through `tools/dq/dq` in one command.
- D4: A test that runs on CI alone, at a server or on Linux, cannot be seen to fail here, so it carries its own control: the same login or connect with only the refused property put right goes through, in the same test, and the refusal is asserted by its exact outcome or
  `HostCertificateProblem`, and for a user's certificate by the reason in `sshd`'s log, which phase 3 makes readable. `evidence/controls.md` names the twin of each such test in a line, and `work_check.py` asks for it.
- D5: `flows.md` has every flow and failure, 71 rows, each with the draft's tests that prove it, by name, and the level and phase of what is still to write; `gaps.md` has the 63 single clauses. `evidence/work_check.py --phase <n>`, part of a phase's check, demands that each named test
  exists at its level. That a test proves its row no script can say; the reviewer of Verify does.
- D6: `Key` stays the plain key everywhere and the certificate stands beside it, so a verifier that knows nothing of certificates sees what it saw before. Signing with a security key is the agent's,
  because core cannot reach the device; a callback says which key waits to be touched, for which host.
- D7: a stale or damaged certificate never keeps a good key from being tried. A PuTTY file is bounded in memory, work and lanes; its SHA-1 and AES-CBC stay in the key file readers. A key that an agent declined is not asked for again in the same walk; a key file may still offer it.
- D8: the servers' image gets `puttygen` and OpenSSH's software authenticator, so files and signatures on CI are made by the programs that users have, not only by the tests' own writers. The agent and a second
  `sshd` run inside the container and are reached over a connection of the test's own; no test starts a program on the runner for it. Every program there ends by itself (`timeout 60`).
- D9: what the files of an `ssh_config` host hold is read again at each login, through an internal member of the login methods (rule 41). The other way, resolving the host again at each reconnect, would run `Match` lines and reports again in the middle of a session.
- D10: **Four pushes**, after phases 3, 10, 11 and 12, and a fifth in reserve for Verify. Nobody waits for a run: the phase that comes next does its own work, reads the run once it has ended, at the latest before its own commit, and mends what it shows as a commit of its own, which
  goes out with the next push. A run that was cancelled at 30 minutes counts as unread, and the next push shows the same. When push 1 never reached the step `Remote tests (JIT)`, the repaired image is pushed right after phase 4 with the push in reserve, so that nothing of phases 10 and 11
  rests on a server that was never seen; phase 12's push is then the last. Only Verify waits, in the background, for the last one. When the fifth push is used and a job is still red, the report says which test and why, and the branch does not land.
- D11: what the local check does not see is tried here in the background before each push, so that a push is not spent on it: `tools/dq/dq --builds --limit 900 dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -p:RemoteServerTestsOnly=true` (the server
  tests with just the files of their native build) and `tools/test.sh --project core 'Remote|Imaging.Tests.Fuzzing|FuzzHarnessAcceptance'` (the guards, the acceptance tests, the fuzz targets' own tests and the replay of all their stores; it takes minutes). Phase 4, which changes parsers, runs the second one too. Beside `tools/remote-check.sh` and `planted.py` these are the only `dotnet` runs of a phase.
- Interfaces: the public types `SshCertificate`, `SshCertificateRole`, `HostCertificateProblem`, `SshSecurityKeyWait` and the members that `contract.md` shows, all `[Experimental("DRREMOTE001")]` until part 11.
- Out of scope: making certificates, writing PuTTY files, revocation lists (KRL), SSHFP, keys of DSA and Ed448, adding keys to an agent; list D of `api-changes.md`, which is part 11's. Later: `deferred.md`.
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`, `src/Darkraise/Remote/README.md`. `csharpier format` on each changed C# file. The branch is `feat/remote-certificates`, cut in `../darkraise-framework-remote` from `feat/remote-ci-time` once that has its report.

## Decisions for the owner

All six are answered, on 2026-12-26: as recommended.

1. How does the branch land after the report? — `keep`, because the parts of this programme stand on one another and you land them.
2. May the auto run push `feat/remote-certificates` itself? — yes, this branch alone.
3. A host that an authority covers and whose certificate fails or is missing: is the person asked about its key? — yes, with the reason in the question, and refused where nobody can be asked, under `StrictHostKeyChecking accept-new` too, where OpenSSH stores the key unasked.
4. Is `ssh-mldsa44-ed25519` left out? — yes (`deferred.md` 1).
5. Shall this part mend part 6's Low findings 1, 4, 8 and 11? — yes, in phases 8 and 12.
6. A login with a real security key is not shown by this part, only with keys made in software, OpenSSH's own among them. — accepted; a device is tried with part 11's sample app (`deferred.md` 3).

## Approvals

1. `ALLOW_PUSH=1 git push -u origin feat/remote-certificates`, 5 times: publishes this branch and starts its push run; never with force — approved
2. `tools/ci-wait.sh --event push '@{u}'`, as often as needed: reads this branch's own push run, and cancels it when it is over 30 minutes old — approved
3. `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`, twice: runs the rest of the suite on this branch; free, about 8,500 s of runner time each — approved
4. `gh workflow run ci.yml --ref feat/remote-certificates -f fuzz=remote-ssh-keys-certificate -f fuzz_minutes=20`, twice: one runner for 20 minutes — approved
5. `gh workflow run ci.yml --ref feat/remote-certificates -f fuzz=remote-ssh-keys-putty -f fuzz_minutes=20`, twice: one runner for 20 minutes — approved
6. `gh workflow run ci.yml --ref feat/remote-certificates -f fuzz=remote-ssh-keys-private -f fuzz_minutes=20`, twice: one runner for 20 minutes — approved

## Phases

**The check of every phase from 2 on:** `tools/remote-check.sh && python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/work_check.py --phase <n>`. The session writes its time into the Log. Over 60 s without the queue's wait, the slowest new tests are made faster in the
same phase; none is dropped. `W/` is this folder, `R/`, `T/`, `D/`, `Z/` as in `contract.md`. The rows of `flows.md`, the gaps and the faults of `planted.md` that carry a phase's number are that phase's; it writes their tests and entries. After its commit it runs
`python W/evidence/planted.py --phase <n>` and edits nothing until that has ended; what it finds becomes a second commit. The KB are what a phase reads and writes: its rules and notes, the parts of the code they name, its tests.

### Phase 1: The trial: compile the whole draft and run it once (done)
Delivers: asked 13, 23 · Needs: none · Changes: this folder, the programme's `design.md`; the trial branch · about 20 KB to read
- Commit this folder as it was approved, with `git add -f`. In the programme's `design.md` write asks 22 and 23, this folder and the asks `13, 22, 23` into the row of part 8, `partly planned — 8 of 12 parts`, and under Decided that this
  part's auto run pushes its own branch, where they are not there yet
- `git switch -c trial/remote-certificates`, `git cherry-pick 189f0d76d`. Mend there what does not compile, with the smallest change, and commit it; mend nothing else. Run `tools/remote-check.sh` once, whole; in the background the two commands of D11
- Back on `feat/remote-certificates`, write `W/evidence/trial.md`: each compile error with its change, each finding of the analyzers, each red test (`Class.Method`) with its cause in one line and the phase that mends it, the run's time and the slowest ten tests. Every later phase starts from this list.
  What does not belong to a later phase by the table above is phase 2's. The trial branch is never pushed; it stays, and the report names it for the owner to delete
- Check: `python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/work_check.py --trial`

### Phase 2: The draft in whole, and green (done)
Delivers: asked 13, 22 · Needs: phase 1 · Changes: all of the draft's files, by the patch; `D/SshServerPeerExchange.cs`, the list in `Darkraise.Core.Tests.csproj`, `Z/RemotePrivateKeyTarget.cs` with a seed, what `trial.md` gives this phase, `W/evidence/planted.py` · about 45 KB to read
- `git merge --squash trial/remote-certificates`; mend its three rows of the table. All three announcements of the scripted server stand together (N23 proves it in phase 5). The target for private keys gets the three limits of `RemotePuttyKeyTarget.cs:77-79`, `Argon2` and `Blake2b` among its sources, and
  two seeds: a small PuTTY file that opens within them, and one that asks for more
- One commit, with all that was red mended in it. A red test that belongs to a later phase is mended here when that takes a few lines, else that phase's mend is brought forward whole; no test is skipped or weakened
- Then `planted.py` as D3 says, as a commit of its own, tried with F1 and F15, and with a fault that breaks nothing, on which it has to fail

### Phase 3: What the real servers need, tried before anything rests on it; push (done)
Delivers: asked 22 · Needs: phase 2 · Changes: `tools/remote/images/openssh/{Dockerfile,entrypoint.sh}`, `tools/remote/offers.json`, `T/Behaviour/ServerProgramsTests.cs` (new), the count in `T/remote-test-servers.acceptance.cs`, tool tests · about 45 KB to read
- The image gets `putty-tools`, and `sk-dummy.so` under a folder that `ssh-agent` allows (`-P` names it). The server's log goes to a file as well, which the tests' user can read, and stays on the container's output
- `ServerProgramsTests` tries, one test each, over a plain connection and `RunCommandAsync`, with the container's own `ssh` as the client where a login is needed: `puttygen` writes a file, and one with a certificate; `ssh-keygen -s` signs;
  `ssh-keygen -t ed25519-sk` and `ecdsa-sk` make keys over the library; an `ssh-agent` signs with such a key; a key added with `ssh-add -h` signs for that host alone, and through a forwarded agent for the next host it names; an `sshd` of the user's own answers on a port, with a host key on
  a security key; the log says why a certificate was refused
- Check: the check of every phase, and `python tools/tool-tests.py test_remote_offers_record.py test_remote_test_servers_qa_acceptance.py`
- D11, then push 1: the draft on Linux, natively and at the servers, and these trials

### Phase 4: Keys, certificates and PuTTY's files (done)
Delivers: asked 13, 22 · Needs: phase 2 · Changes: `R/Ssh/Keys/{SshCertificate,SshPrivateKey}.cs`, `Parsers/PuttyKeyFile.cs`, `SshCertificateTests`, `CertificateFileTests`, `SshCertificateOpenSshTests`, `PuttyKeyFileTests`, `SshPrivateKeyTests` · about 70 KB to read
- Rules 1 to 18; `W/evidence/draft-keys.md`. The mends of the table: a NUL in an option's name, `TooLarge` for a stored certificate, read once, the row of 68 characters. Every way of `LoadAsync` with a callback for an encrypted PuTTY file
- Rows U3, U10 to U12, P5 to P9; gaps N1 to N15; faults F1 to F19
- Read push 1's run (D10); what a server cannot do goes into `flows.md`, and what the image cannot do is repaired here. `python docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/job_times.py <push 1's run>`: a job or step that 1.6 times its time takes past its limit is made
  faster or split before the next push
- Stop: build phase 5 three times from this commit, at three efforts, and keep the best; then go on with phase 6

### Phase 5: Hosts: known_hosts and the key exchange (done)
Delivers: asked 13, 22 · Needs: phase 4 · Changes: `KnownHostsFileFinding.cs`, `SshTransportReceiver.cs`, `KnownHostsCertificateTests`, `SshTransportCertificateTests`, `SshServerPeerCertificateTests` · about 75 KB to read
- Rules 19 to 29; `W/evidence/draft-host.md`. The mends of the table: a warning for a revoked line that cannot be read, the text for a host that shows no certificate any more, warnings waited for by a signal
- Rows H4, H7, H8, H10 to H12, K1, K12; gaps N16 to N31, first N19, the valid certificate of a host that is known by another key; faults F20 to F32, F51, F52

### Phase 6: The login: loaded keys, key files, and what the agent lists (done)
Delivers: asked 13, 22 · Needs: phase 4 · Changes: `SshAgentCertificateTests`, `SshAgentBindingTests`, `SshAgentOpenSshTests`, `SshAuthenticatorCertificateTests`, `SshAuthenticatorCertificateFileTests`; sources only where a test finds a fault · about 65 KB to read
- Rules 30 to 34a, 38, 39; `W/evidence/draft-login.md`. On Linux OpenSSH's own agent gets a key added with `ssh-add -h`: it signs over the bound connection, and refuses over an unbound one and for another host
- Rows U5, U10, U13, U16, P4, P5, A1 to A4; gaps N33 to N42; faults F33 to F40

### Phase 7: The login with an agent, and the touch (done)
Delivers: asked 13, 22 · Needs: phase 6 · Changes: `SshAuthenticatorWalk`, `SshAuthenticatorAgent`, `OfferFileAsync` of `SshAuthenticatorKeyFiles`, `SshAuthenticatorAgentTests`, `SshAuthenticatorAgentCertificateTests`, `SshAuthenticatorSecurityKeyTests` · about 65 KB to read
- Rules 10, 32, 35 to 37 as amended, 41 for the file of a key that an agent has offered, 42 for the wait. The mends of the table: a declined key is asked for once in a walk; the attempts are asserted, not only what the server heard
- Rows U16, K5, K6, K9; gaps N43 to N52, N64; faults F41 to F45

### Phase 8: The connection and `ssh_config` (done)
Delivers: asked 13, 22 · Needs: phases 5, 7 · Changes: `SshHostResolverKeyFiles`, `SshHostResolverLogin`, `ConfigurationCheck.cs`, two comments, `SshConnectionCertificateTests`, `SshHostResolverCertificateTests`, `SshHostResolverTrustTests`, `SshConfigurationOpenSshTests` · about 75 KB to read
- Rules 40, 41 without what is read again, 41a, 41b. The mends of the table: files of security keys stay among the key files, a stale `.pub` keeps nothing out, an old PEM file asks for nothing before the server has judged
- Rows H4, H9, H13 to H15, K6, K10, C2 to C5; gaps N53 to N62; faults F46 to F48, F53
- Part 6's Low 4, the message names the variable and not its value, and Low 11

### Phase 9: What the files hold is read again at each login (done)
Delivers: asked 13, 22 · Needs: phase 8 · Changes: `ReadFiles` in `SshAgentAuthentication`, `SshPublicKeyAuthentication`, `SshAuthenticatorAgent` and `SshAuthenticatorKeyFiles`; `SshHostResolverKeyFiles`, `SshHostResolverLogin`, their tests · about 45 KB to read
- Rule 41 as amended, test first, over an `SshReconnectingConnection`, a host behind a jump host among them. Rows U7, U19; gap N63; faults F49, F50

### Phase 10: The real servers: PuTTY's files, `ssh-keygen`'s certificates, each refusal; push (done)
Delivers: asked 13, 22 · Needs: phases 3, 9 · Changes: `T/Behaviour` (three new classes), `SshResolvedHostTests`, `T/Servers/AnnouncedServersTests.cs` when it needs a new kind of row, the count in `T/remote-test-servers.acceptance.cs` · about 70 KB to read
- Each kind of file that `puttygen` writes; certificates that `ssh-keygen -s` signs on the server; what the server refuses, by the reason in its log, and what goes on after it; Dropbear, which knows no certificates; `@revoked`; `verify-required`; `no-touch-required`, in
  `authorized_keys` and in a certificate; a whole `ssh_config`. The draft's own server tests get their controls (D4). Rows U3, U6, U8, U9, U17, H6, H7, P3, P4, K8, K13, C6
- D11, then push 2: phases 4 to 10

### Phase 11: The real servers: OpenSSH's own agent, and hosts that fail; push (done)
Delivers: asked 13, 22 · Needs: phase 10 · Changes: `T/Behaviour` (an agent and an `sshd` in the container, two new classes), `SshForwardedAgentTests`, the count in `T/remote-test-servers.acceptance.cs` · about 65 KB to read
- The agent in the container, reached over a forward to its socket: a certificate, also from a program on the server; a key held to one host; a key held to this host and the next, used there through the forwarded agent, which signs for no third; a security key of the software authenticator.
  The second `sshd`: an expired certificate, one not yet valid, one of another authority, a user's certificate, a host key on a security key, a later key exchange, a jump by certificates. Rows H2, H5, H8, H12, H14, K4, A3, A5, A6
- Read push 2's run and mend it first of all when it is there; D11, then push 3

### Phase 12: What the runs show, and the documents; push (done)
Delivers: asked 13, 22, 23 · Needs: phase 11 · Changes: what the runs show; the floors of the Remote tests in `portable-tests.yml` and the two tool tests that pin one; the README, the two specs, `CLAUDE.md` (the module's entry, the tests' count) · about 70 KB to read, the README by its diff
- The documents first: what the amended rules ask of the README (20, 23, 38, 41, an empty list of principals); part 6's Lows 1 and 8; the public types in the table of namespaces; a test that each log line the README lists is written (rule 42). Row G2
- Then push 3's run: mend it, and set the floors to what a green run counted, or, when none was green, to the number that push 3's run executed; push 4 then proves them. No server row may be skipped but those that `flows.md` names
- Check: the check of every phase, and `python tools/tool-tests.py test_remote_offers_record.py test_remote_test_servers_qa_acceptance.py test_remote_vectors.py`. `test_workflows.py`, which pins the floor too, needs a `bash` that Python can start and runs in the push run's `tools` job
- D11, then push 4, and the three fuzz campaigns (Approvals 4 to 6), their links into the Log. Nobody waits; Verify reads them

## Sessions

Session 1: phases 1-3 · Session 2: phase 4 · Session 3: phase 5 · Session 4: phase 6 · Session 5: phase 7 · Session 6: phase 8 · Session 7: phases 9-10 · Session 8: phase 11 · Session 9: phase 12 · Session 10: Verify — each ends with a handoff note

## Acceptance

- A1 (asked 22): each of the 71 flows has an existing test at every level it names, each of the 63 gaps has one, and every rule stands in a flow — `python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/work_check.py --phase 12`; that the tests prove what the row says is the reviewer's reading, who breaks ten clauses of their own choice, of rules that no fault of `planted.md` stands for first
- A2 (asked 22): each of the 53 faults in the security rules turns its tests red, and without a fault they are green — `python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/planted.py`
- A3 (asked 13): all tests of the module pass on this PC, and on Linux under the JIT and natively with the same outcome test by test — `tools/remote-check.sh`; the steps `Framework runs agree` and `Framework outcomes agree by test ID` of the last push run
- A4 (asked 13, 22): on the OpenSSH 10.6, OpenSSH 8.9 and Dropbear servers every `server` row passes under the JIT and natively with equal counts, none skipped but those that `flows.md` says a version cannot do, and the reviewer names for each refusal at a server its twin and the reason it is held to — the steps `Remote tests (JIT)`, `Remote tests (linux-x64)` and `Remote runs agree` of the last push run
- A5 (asked 13): the client offers exactly `modern.json` and the servers exactly `offers.json` — the steps `Remote client audit` and `Remote offers` of that run
- A6 (asked 22): the tests against OpenSSH's own programs ran on this PC, and the `linux` ones in the push run — no `skip` line of `SshCertificateOpenSshTests`, `KnownHostsOpenSshTests` or `OpenSshClientTests` in `artifacts/remote-check/tests.log`; `SshAgentOpenSshTests` passed in the report of `framework-jit`
- A7 (asked 22): the stores of the fuzz targets replay clean, none of a Remote target being skipped as empty, and the two new ones and the one for private keys ran 20 minutes each without a finding — `FuzzReplayTests` in `test-remote` of the last push run; the three runs of Approvals 4 to 6
- A8 (asked 13): every fault of the table above is mended, and every line of `evidence/trial.md` has its commit — the reviewer's reading, line by line
- A9 (asked 23): every phase's check took at most 60 s without the queue's wait, at most five pushes were made, and no run was waited for longer than 30 minutes — the Log's times; `python docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/job_times.py <the last push run>`

## Gates

- Scripts 2, 3 and 12: `bash -c 'git ls-files "src/*.csproj" | LC_ALL=C sort | diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` — budget 10 s
- Local check: `tools/remote-check.sh` — budget 60 s
- Tables: `python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/work_check.py --phase 12` — budget 10 s
- Planted faults: `python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/planted.py` — budget 600 s, `heavy`
- Start gate: `python tools/gates/start_gate.py` — budget 10 s
  phase 12 changes two files of `docs/dforge/specs`; the gate needs a local `master`, which the worktree has and this planning copy has not
- Push run: `tools/ci-wait.sh --event push '@{u}'` — budget 1800 s
- Rest of the suite: `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true` — budget 1800 s
- Untrusted input, Documentation and Remote review (7, 8, 19): the review of Verify, with the lens `risk`; its diff begins at the commit this branch was made from
- On CI: gates 5, 15 and 16 by the push run, gate 20 by the rest of the suite, both on the last pushed head
- Known: gate 7 stays open in one clause, the fuzz target "which gate 4 covered", because 20 minutes a target are no gate 4; gate 1 fails while `master` is ahead of the programme's branches, and gate 14 while `master`'s nightly is red; gates 4 (an hour a target, for all Remote targets, because each reads `RemoteLimits`), 6 and 13 are run once, on the programme's last branch before it lands

## Log

- 2026-12-26 · Built from 56a2390e0
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 1 · The draft compiles in the local check without a change; 7 tests are red, 4 rows of them foretold by the plan and 3 by faults of the draft's own tests; all go to phase 2 (`evidence/trial.md`). The run: 125 s, with the two libraries built first
- 2026-12-26 · phase 1 · The cherry-pick met one conflict, in `CLAUDE.md`, whose entry of the module has moved to `src/Darkraise/Remote/CLAUDE.md` since; the draft's text went there. So phase 12's "`CLAUDE.md` (the module's entry)" means that file
- 2026-12-26 · phases 1, 3, 4, 10 to 12 · `tools/test.sh` of D11 is not run, because `CLAUDE.md` forbids it on this PC (owner rule 2026-12-25): `evidence/before_push.sh` builds the same projects and runs the same three programs with the same filter through `tools/dq/dq`, in Release, and both commands of D11 are in it. It leaves `Category=Timing` out, as the push run does: such a test measures the PC when it runs beside others, and in the Debug build of D11 the one that was red skips itself
- 2026-12-26 · phase 1 · `evidence/planted.py` is written and compiles as Python, but has not run: phase 2 tries it. It puts the sources back as soon as the program with the faults is built, before the runs
- 2026-12-26 · phase 1 · Drafts for phase 3 are in `evidence/phase3`, written while the trial ran
- 2026-12-26 · phase 2 · Three tests of the draft were wrong and are changed, none of them asks less: `What_ssh_keygen_signs_is_read_as_it_prints_it` writes the authority's file with the line end that OpenSSH demands; `A_certificate_that_the_system_does_not_open_is_as_good_as_none` refuses the two files it is about, and not those beside the four other default names; the certificate row of `What_the_answer_about_a_certificate_means_…` names `AuthoritySignatures`, because without it the contract lets an authority sign only with the algorithms of `HostKeys`
- 2026-12-26 · phase 2 · The two seeds of `remote-ssh-keys-private` are PuTTY files made by the format, by a script that first opened a seed of the other target; `RemoteFuzzTargetTests.The_target_for_private_keys_does_little_work_for_a_PuTTY_file` pins that one opens and the other is refused, and was red without the limits
- 2026-12-26 · phase 2 · The check took 38 s: 5,292 passed, 0 failed, 81 skipped. The server tests build with the files of their native build
- 2026-12-26 · phase 2 · `evidence/planted.py` was tried and needed no change: 3 faults in one build after 22 s; F1 and F15 are found, and with a fault that breaks nothing it ends with 1 and names the test that stayed green
- 2026-12-26 · phase 3 · The drafts hold six theories, not seven, so `BehaviourTests` is 55. `offers.json` and the tool tests need no change: the image offers what it did
- 2026-12-26 · phase 3 · What the drafts left open was read in the sources before the push: `puttygen` 0.78 takes `--certificate` for an SSH-2 private key from a file, and `--new-passphrase` without `-P`; both `sshd` versions give `Certificate invalid: expired` and `… name is not a listed principal`. The pipe of `entrypoint.sh` was tried with a program in the place of `sshd`; the image itself is first built on CI, as Docker does not run on this PC
- 2026-12-26 · phase 3 · The check took 39 s: 5,292 passed, 0 failed, 87 skipped, the six new ones for want of a server
- 2026-12-26 · phase 3 · D11 before push 1: `before_push.sh` exits 0, both parts
- 2026-12-26 · phase 3 · Push 1 of 5 is 40316e6e1, its push run https://github.com/darkraise/darkraise-framework/actions/runs/51843612215, created 2026-12-25T20:28:43Z; phase 4 reads it
- 2026-12-26 · phase 4 · Push 1's run is green after 7.6 minutes: 155 server tests under the JIT and as many natively, none skipped, so the image and all of `ServerProgramsTests` hold on OpenSSH 10.6 and 8.9; nothing goes into `flows.md` and nothing in the image is repaired. At 1.6 times its time every job and step stays within its limit; the closest is the native build of the Remote half, 7.1 of 8 minutes
- 2026-12-26 · phase 4 · Gap N8 was a fault of the draft: padding in the middle of the base64 lines was taken. Now the last line alone may be padded, as the gap demands; PuTTY's own reader is not asked about it, and PuTTYgen writes no other file
- 2026-12-26 · phase 4 · The row of 68 characters with its count set to 1 would still pass without the limit, because the buffer has room for 48 bytes a line; `A_line_has_at_most_64_characters_and_only_the_last_is_padded` has a P-256 file in which only the limit refuses the long line, and the row stays with the right count
- 2026-12-26 · phase 4 · The row "one name too many" left `A_stored_certificate_that_does_not_load_spoils_the_file`, which pins `Malformed`, for a test of its own that pins `TooLarge`, as rule 17 was amended
- 2026-12-26 · phase 4 · `Argon2.AllocatedForTests` is new, a hook like those of `SecretBuffer`: without it no test sees whether a cancelled derivation clears its memory (N9)
- 2026-12-26 · phase 4 · F54 is added to `planted.md`, a NUL in the name of an option: 54 faults now
- 2026-12-26 · phase 4 · The check took 43 s: 5,311 passed, 0 failed, 87 skipped. D11's guards: `before_push.sh guards` exits 0
- 2026-12-26 · phase 4 · `planted.py --phase 4` found all 20 faults in 23 s, on 1df8f3258. The new tests that no fault of `planted.md` stands for were each seen red once the same way, against ten more broken clauses
- 2026-12-26 · phase 5 · Built on the branch `effort/1` from df156676d and not on the plan's: one of the three tries that phase 4's stop asks for
- 2026-12-26 · phase 5 · The warning about a line that should revoke covers every `@revoked` line for the host that cannot be read, not only one with a damaged certificate: a cut plain key, a wrong type and a line without a key are lost in the same way. The line still revokes nothing, and the host is judged by the rest; `ssh-keygen -l -F` of OpenSSH 10.6 passes over such lines too, without a word (`ssh` itself was not tried). `KnownHostsFile.LookupAsync` has no logger, so who calls it directly hears nothing. Each line is named once for each host key that is judged, by file and line
- 2026-12-26 · phase 5 · Waiting for the warnings themselves (N18) would not have been enough: a connect logs its warning before it joins the question of another one, so the answer could still come first. `KnownHostsVerifier` now says at Debug that a connect waits for another one's answer, and the tests wait for that line, by a signal in `RecordingLogger`. Both new lines stand in the README and in rule 42, so phase 12's test of the log lines has to have them
- 2026-12-26 · phase 5 · `Anything_else_than_what_was_accepted_ends_the_connection_at_new_keys` pinned "another host key" for a key that lost its certificate; it pins the text of amended rule 24 now. It also asks first whether the exchange broke off, so that a fault ends it at once and not after 30 s
- 2026-12-26 · phase 5 · F55 to F57 are added to `planted.md`: the unread line that revokes, the policy for authorities that does not reach the check, and a yes to one connect that counts for the certificate of another. F20 has the test of N21 too. 57 faults now
- 2026-12-26 · phase 5 · The check took 39 s: 5,336 passed, 0 failed, 87 skipped
- 2026-12-26 · phase 5 · `planted.py --phase 5` found all 18 faults in 22 s, on 44658575b. The new tests that no fault of `planted.md` stands for were seen red once the same way, against ten more broken clauses, and the row of N31 against the source before its mend
- 2026-12-26 · phase 5 · D11, both parts: `before_push.sh` exits 0 on 44658575b. Nothing was pushed
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 5 · Taken over from `effort/2` and `effort/3` before phase 6, tests alone: a host with an RSA certificate that proves itself with the algorithm that was not agreed on, by a right signature over the exchange; the key alone and an unsigned certificate at new keys; controls for the lines that revoke for other hosts; an authority on a security key that was not touched, or whose algorithm is not allowed. The sentence about unread lines stands in rule 26 too, so eleven rules are amended. The check: 38 s, 5,340 passed, 0 failed, 87 skipped
- 2026-12-26 · phase 5 · `planted.py --phase 5` found all 18 faults in 23 s on daa8cbfc2, F27 with the test that was taken over
- 2026-12-26 · phase 6 · A fault of the draft that no reader had found: a key file that shows its key by nothing but the certificate beside it was opened, passphrase and all, although the server had accepted that key already from elsewhere. Rule 32 opens the file only when neither the certificate nor its key was accepted, so it stays closed now. What that costs: when such a certificate is left over from an older key which logged in from elsewhere, and the server wants a second key, the newer key in the file is not found
- 2026-12-26 · phase 6 · A certificate of a type that is not known here is one `NotTried` attempt of the agent, as each of its keys is that cannot be used; the server is not asked. A damaged certificate of a known type is no attempt (rule 32)
- 2026-12-26 · phase 6 · Two of the new login tests stand in `SshAuthenticatorAgentCertificateTests`, beside those of the agent's time limit, which the plan names under phase 7 alone. The fixture's own writer of PuTTY files is gone, and that of `PuttyKeyFileTests` serves the login tests
- 2026-12-26 · phase 6 · `SshAgentOpenSshTests.A_key_that_was_added_for_one_host_signs_for_that_host_alone` runs on Linux alone. It was tried here once against the `ssh-agent` 10.6 of Git Bash, over a connector for Cygwin's sockets that is not in the tree, and passed
- 2026-12-26 · phase 6 · The check took 40 s: 5,372 passed, 0 failed, 88 skipped, the new one among them the test for Linux
- 2026-12-26 · phase 6 · `planted.py --phase 6` found all 8 faults in 22 s, on bf025c79d. The new tests that no fault of `planted.md` stands for were seen red the same way against eleven more broken clauses. Two of these stayed green at first, the ones about what a security key left beside a file, because a second clause makes up for them; the test now looks at the attempt of a file that does not open too, and both are found
- 2026-12-26 · phase 6 · Nothing was pushed, and D11 was not run: phase 10 runs it before push 2
- 2026-12-26 · phase 7 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 7 · The walk remembers by key what an agent did not sign with, for all agents, and forgets it behind a partial success. A key that is passed over for that is no attempt of its own. `An_agent_that_says_no_is_asked_for_the_next` pinned two attempts, for the certificate and for its key; amended rule 37 makes that one, and the test pins one now
- 2026-12-26 · phase 7 · The file of a security key adds no attempt either when the server has refused only a certificate over that key: an agent has it then, and the advice to use `ssh-add` would be wrong. When the agent failed in another way (`NotTried`) the advice still comes, as rule 41 names only judged and declined keys
- 2026-12-26 · phase 7 · N49 needed no new test: `An_agent_that_does_not_answer_in_time_is_passed_over` was one already, and now asserts the attempts, the reason and that the connection is closed. The README and the documentation of `NotSigned` say that no agent is asked again
- 2026-12-26 · phase 7 · The check took 39 s: 5,388 passed, 0 failed, 88 skipped
- 2026-12-26 · phase 7 · `planted.py --phase 7` found all 5 faults in 51 s, on b715c7f13, and F35 with the test of N43 that U16 names now; F43 takes 30 s, because its test waits until its own limit. The new tests that no fault of `planted.md` stands for were seen red the same way against eleven more broken clauses
- 2026-12-26 · phase 7 · Nothing was pushed, and D11 was not run: phase 10 runs it before push 2
- 2026-12-26 · phase 8 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 8 · The key-file method gets a list of certificates only when the host has a `CertificateFile` line, `none` included; else it looks beside each file at its turn. So five expectations of `SshHostResolverCertificateTests` changed with the mend, as `evidence/draft-login.md` foretold: its `Describe` names such files `own files`
- 2026-12-26 · phase 8 · The `.pub` of a security key beside a file that was read and shows no public half is left out in the resolver, as the login does already, so it hides neither the file nor the certificate over the key in it. Beside a file that could not be read it still picks the key of the agent, because the file may be that key's
- 2026-12-26 · phase 8 · Part 6's Low 4: a `SendEnv` with a value names the variable, and `one of them` when there is no name. Low 11: both comments say that the time that runs out behind a refusal is an `SshAuthenticationException`. The README's sentence about the files of security keys follows the mend
- 2026-12-26 · phase 8 · `Ssh_makes_the_same_lists_of_algorithms_with_certificates` compares names and not their order with `ssh -G`, because the two sides order their own lists otherwise; the order is held by `Each_list_works_on_the_one_of_the_module`
- 2026-12-26 · phase 8 · The check took 41 s at most, with its build: 5,416 passed, 0 failed, 88 skipped; the last run found the program built (28 s before) and took 13 s
- 2026-12-26 · phase 8 · `planted.py --phase 8` found all 4 faults in 22 s, on 1d21bdcc8. The new tests that were green from the start were seen red the same way against eleven more broken clauses. A plant in `VerifyAsync` alone stays green, because the verifier judges once more before it asks: such a clause is broken in `JudgeAsync`
- 2026-12-26 · phase 8 · Nothing was pushed, and D11 was not run: phase 10 runs it before push 2
- 2026-12-26 · phase 9 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 9 · The resolver's methods have no fixed `Certificates` any more, only `ReadFiles`, as rule 41 says; so `SshHostResolverCertificateTests` describes what each method reads, and looks at the log before it does. An agent's files are read once the agent has answered, so that a machine without one reads nothing; each of the methods of a login reads for itself, so a file that is of no use has a line at Debug for each
- 2026-12-26 · phase 9 · The two rows with a key file and no `CertificateFile` line were green before the change, because the login looks beside each file itself; all other tests of `SshHostResolverRenewalTests` were red
- 2026-12-26 · phase 9 · The check took 38 s: 5,435 passed, 0 failed, 88 skipped. `planted.py` found F48 with its new text, F49 and F50 in 24 s, and six more broken clauses of the new code the same way
- 2026-12-26 · phase 10 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 10 · 13 new server theories, so `BehaviourTests` is 68; `Servers/AnnouncedServersTests.cs` needed no new kind of row. One new class and not three, `SshKeyFileTests` for the files of PuTTY and `ssh-keygen`; the others stand beside the draft's in `SshUserCertificateTests`, `SshHostCertificateTests`, `SshSecurityKeyTests` and `SshResolvedHostTests`. `ServerLogins` and `ServerLog` are their helpers, and each of the draft's server tests has its twin now
- 2026-12-26 · phase 10 · The reasons in `sshd`'s log and what the servers answer were read in the sources of the pinned releases (hashes as in `compose.yml`), and `puttygen`'s options in those of PuTTY 0.78; the scripts for `ssh-keygen` were tried here with 10.6p2, those for `puttygen` first run on CI. OpenSSH 8.9 takes a certificate without principals for every user and 10.6 does not; the test asserts both, and `flows.md` says it
- 2026-12-26 · phase 10 · The check: 5,435 passed, 0 failed, 101 skipped, the 13 new ones for want of a server; the tool counts 41 s, 49 s on the clock with its start
- 2026-12-26 · phase 10 · D11 before push 2, on 8b6a287cc: `before_push.sh` exits 0, both parts, 6.5 minutes; it covers phases 6 to 10. No fault of `planted.md` carries this phase's number
- 2026-12-26 · phase 10 · Push 2 of 5 is 8b6a287cc, its push run https://github.com/darkraise/darkraise-framework/actions/runs/51859231235, created 2026-12-25T22:43:33Z; phase 11 reads it. The new server tests and those of the draft with their twins have not run anywhere before
- 2026-12-26 · phase 11 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 11 · Push 2's run, 8.7 minutes, is red in `remote` alone: 181 of 185 server tests passed, under the JIT and natively, and two tests failed on both OpenSSH servers. All other jobs are green, and at 1.6 times its time every job and step stays within its limit; the closest are `test-remote`, 13.8 of 15 minutes, and the native build of the Remote half, 6.1 of 8
- 2026-12-26 · phase 11 · Both tests were wrong, and neither asks less now. `Each_file_that_puttygen_writes_logs_in`: PuTTYgen 0.78 does not write a file again when nothing but its format changes; the script says `--reencrypt` (read in `cmdgen.c`). `A_host_is_refused_when_its_key_or_its_authority_is_revoked`: when the only authority is revoked no certificate is called for (rules 20, 26, 29), so the host shows its bare key and a person hears that a certificate is missing. The test asserts that now, and beside it that all three lines end in `Revoked` under a policy that takes certificates alone
- 2026-12-26 · phase 11 · 9 new server theories, so `BehaviourTests` is 77; one of them stands for H5 and H8. The new classes are `SshHostAgentTests` and `SshOtherHostTests`; `HostAgent`, `HostPrograms`, `HostScripts` and `HostTrust` are their helpers. A script of `HostFolder` waits at its end for what it has started, so that the next test finds the port free
- 2026-12-26 · phase 11 · How `sshd` loads host certificates was read in the sources of both releases: it looks at neither role, time, names nor options, so it shows each failing one. The `ssh-keygen` commands for them were tried here with 10.6p2
- 2026-12-26 · phase 11 · The check: 5,435 passed, 0 failed, 110 skipped, the 9 new ones for want of a server; 40 s. No fault of `planted.md` carries this phase's number
- 2026-12-26 · phase 11 · D11 before push 3, on 097a757cd: `before_push.sh` exits 0, both parts
- 2026-12-26 · phase 11 · Push 3 of 5 is 097a757cd, its push run https://github.com/darkraise/darkraise-framework/actions/runs/51861185303, created 2026-12-25T23:01:08Z; phase 12 reads it. The nine new server tests, their scripts and the two mended ones have not run anywhere before
- 2026-12-26 · phase 12 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 12 · The test of the log lines, `SshCertificateLogTests`, holds each line of rule 42 to the README's words and to what a whole connect writes. The lines of the earlier parts, which the README lists too, are not in it: they have the tests of their own parts, and nobody compared these with the list one by one
- 2026-12-26 · phase 12 · The new assertions were seen red the same way as faults of `planted.py`, against twelve broken log lines. The count of the tests stands in no guide any more (`tests/CLAUDE.md` says so), so `CLAUDE.md` needed no change, and the module's entry has what it needs since phase 2
- 2026-12-26 · phase 12 · Push 3's run, 9.0 minutes, is red: 199 of 203 server tests passed, under the JIT and natively, and two tests failed on both OpenSSH servers; one framework test failed natively alone, and with it `framework-agree`. At 1.6 times its time every job and step stays within its limit; the closest are `test-remote`, 14.3 of 15 minutes, and the native build of the Remote half, 7.0 of 8
- 2026-12-26 · phase 12 · `Each_file_that_puttygen_writes_logs_in` was wrong again: phase 11 mended one line of its script, and the line before it is the one that stops. In PuTTYgen 0.78 (`cmdgen.c:832`, read in the release's tarball) `--new-passphrase` is no change of a PuTTY file, only `-P`, a comment, a certificate or `--reencrypt` is. So every `save` says `--reencrypt`; the files and what is asked of them are the same
- 2026-12-26 · phase 12 · `A_host_proves_itself_with_a_security_key` was wrong: it narrows `HostKeys` to the security key's algorithm, and `AuthoritySignatures` follows `HostKeys` (rule 19), so its Ed25519 authority was not allowed to sign. The policy names the authority's algorithm now; nothing that is asserted changed
- 2026-12-26 · phase 12 · `ForwardSetTests.A_port_is_free_as_soon_as_the_connection_is_lost`, a test of part 6, found its port in use, in the native run alone. The forward closes its listener before `Detach` returns (read in the code), so somebody else had the port: a program that another test was starting, which on Linux holds copies of all open sockets until it runs, or a test that was given the port. Which one the run does not show, and there is no Linux here to try it. The test stands in `ForwardPortTests` now, which runs alone, and asks the same as before
- 2026-12-26 · phase 12 · The floor of both server steps is 203, the number that push 3's run executed, in `portable-tests.yml` and the two tool tests; no server test was added since
- 2026-12-26 · phase 12 · The check: 39 s, 5,439 passed, 0 failed, 110 skipped; the three tool tests pass. No fault of `planted.md` carries this phase's number
- 2026-12-26 · phase 12 · D11 before push 4, on 1cb8447b0: `before_push.sh` exits 0, both parts
- 2026-12-26 · phase 12 · Push 4 of 5 is 1cb8447b0, its push run https://github.com/darkraise/darkraise-framework/actions/runs/51863335903, created 2026-12-25T23:19:58Z; Verify reads it. The scripts of the two mended server tests run there to their end for the first time
- 2026-12-26 · phase 12 · The three fuzz campaigns, 20 minutes each, on 1cb8447b0, the first use of each Approval: `remote-ssh-keys-certificate` https://github.com/darkraise/darkraise-framework/actions/runs/51863345412, `remote-ssh-keys-putty` https://github.com/darkraise/darkraise-framework/actions/runs/51863350138, `remote-ssh-keys-private` https://github.com/darkraise/darkraise-framework/actions/runs/51863355193; Verify reads them
- 2026-12-26 · Verify · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · Verify · Push 4's run on 1cb8447b0 is green after 8.2 minutes: 203 server tests under the JIT and as many natively, none skipped; 12,230 outcomes agree; both mended server tests ran to their end. The three fuzz campaigns ended without a finding: 19.8 million inputs for certificates, 18.6 for PuTTY's files, 6.3 for private keys, 1,200 s each
- 2026-12-26 · Verify · Seven reviewers (judge-fable) read the diff 56a2390e0..0872ffcc8, one judge-opus ruled on 20 findings: 1 Medium and 16 Low confirmed, 1 refuted, 2 beyond the asks. The ten clauses of A1 (`evidence/verify/clauses.txt`, T1 to T10) each turned their tests red
- 2026-12-26 · Verify · The Medium, F1: phase 12 moved one test that needs a freed port again to where it runs alone, and ten more tests had the same weakness. Five moved to `ForwardPortTests` with their bodies unchanged (278284b99), and the classes of the other five are in its collection (3e5dcbd0d). The server test of the same kind stays: nothing runs beside the collection `RemoteServers` in CI. The cause of push 3's red test is still read from the code and not reproduced
- 2026-12-26 · Verify · F8, a Low, is mended too, for the owner's rule that no test is loosened: phase 6 (bf025c79d) had `The_certificate_in_a_PuTTY_file_is_offered_first` ask less without a line here. `The_key_of_a_PuTTY_file_logs_in_when_its_certificates_are_refused` asks it again, over an encrypted file, and turned red against a broken clause (T11). The other Lows go into the report and stay
- 2026-12-26 · Verify · A focused run of five classes once took 135 s: about 10 s for its slowest tests, and then the program stayed for more than a minute behind its last test. All tests passed, and it did not come back in two more runs (36 s with the build). The cause is not known; three downloads ran beside it
- 2026-12-26 · Verify · The start gate is red here and at 56a2390e0 with the same two findings, the guides `src/Darkraise/Data/CLAUDE.md` and `src/Darkraise/Imaging/CLAUDE.md`, which 9a4ec0cf1 of the plan `small-claude-md` added (`deferred.md` 5)
- 2026-12-26 · Verify · The rest of the suite (Approval 3) can only be dispatched when the pushed head is HEAD, so it runs behind push 5
- 2026-12-26 · Verify · D11 before push 5, on 3e5dcbd0d: `before_push.sh` exits 0, both parts. Push 5 of 5 is the commit of this line; its run and the rest of the suite are read next
- 2026-12-26 · Verify · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · Verify · Push 5 of 5 is babccf70e, its push run https://github.com/darkraise/darkraise-framework/actions/runs/51867696816. `ci-wait.sh` cancelled it at 30 minutes, for the queue alone: `framework-aot (others)` waited 25.1 minutes for its runner. The six jobs that ended are green, 203 server tests under the JIT and natively among them. The owner has rerun the two that were cut off (`gh run rerun 51867696816 --failed`)
- 2026-12-26 · Verify · The rest of the suite, first use of Approval 3, is https://github.com/darkraise/darkraise-framework/actions/runs/51867786917 on babccf70e. One test is red in `test (1/4)`: `RemoteFuzzTargetTests.The_dearest_input_passes_within_the_budgets` for `LinesOfControlCharacters`, 4,227,776 of 3,244,032 bytes of heap
- 2026-12-26 · Verify · Its cause, measured (`evidence/verify/heap-ceiling.txt`): `RemoteText` wrote each escaped character through the formatter of an interpolated text, and the JIT's instrumented code of that formatter, in use for a while once a process has called it often, boxes each number. It is neither the pool nor an exception. With `DOTNET_ReadyToRun=0` the test is red here alone too, the only one of its class's 60
- 2026-12-26 · Verify · Mended in 95bce7d3d: the text is measured first and written into itself. No budget changed. `Escaping_allocates_nothing_but_the_text_it_returns` was red without it, 2,344 bytes for 784, in any mode of the JIT. A fresh judge-opus read the commit: gone, nothing new. The check: 40 s, 5,441 passed, 0 failed, 110 skipped; `before_push.sh` exits 0, both parts
- 2026-12-26 · Verify · The owner approved one more push for this mend, in the session. It waits until both runs above are read, because it would cancel the rerun, and the runners are busy with another branch
- 2026-12-26 · Verify · The owner changed the order in the session: push and start the runs without waiting, write the report at once with what only the new runs can show as `on CI`; the owner reads the runs and mends what they show, and the next part takes this checkout meanwhile
- 2026-12-26 · Verify · The one more push did not go out: the plugin's guard counts line 1 of the Approvals as used up, 5 of 5, and refuses it. It was not tried in another way (`deferred.md` 7). So the pushed head is still babccf70e, and neither the rest of the suite nor a fuzz campaign was started again: the one refuses a head that is not pushed, the other would test the code before the mend
- 2026-12-26 · Verify · The local gates again, with 95bce7d3d in: scripts 2, 3 and 12 and the tables pass, 57 of 57 planted faults found in 58 s, the start gate red with the same two findings as at the base
