# Remote part 10: the Windows half — serial ports, Pageant and the Windows agent, stored secrets

**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 10 of 12
**Panel:** requirements, design, feasibility, verification, risk by judge-fable; judge judge-opus; 16 confirmed and fixed, 0 refuted; the fixes read once more by a fresh judge-opus, 7 found and fixed
**Approved:** 2026-12-26, as recommended but question 4: no test writes to the Credential Manager of this PC; and with ask 32
**Branch:** feat/remote-windows
**Closed:** -
**Lands by:** keep

## Asked

15. Serial ports, Windows half (R21)
16. Pageant, Windows half (R22)
17. Secret storage (R23)
30. "Every flow and use case of this part is tested, its good way and each way it can fail, on real Windows where that can be: this PC is one, and CI has a Windows runner. What needs a device that is not there (a serial port) is tested against a stand-in, and the plan
    says what stays unproved."
31. "It can be built by an auto run in fresh sessions at medium effort, phase by phase, each phase small enough for one session, committed and checked on its own. The plan names every rule, use case, gap and planted fault a phase has to answer for. A check at the end of a
    phase takes a minute at most on this PC, and nobody waits more than 30 minutes for CI."
32. "no time limit of a step or job is raised anywhere: what does not fit is made faster or split" (said with the approval)

## What reading the code found

- The draft, ca8fc1c61, is one commit on part 9's draft, kept on `feat/remote-drafts`: 61 files, 115 KB of sources and 210 KB of tests, 188 test methods of the half and 9 of core, never compiled. The patch of that one commit brings nothing of part 9. Held against the tree of
  today it conflicts in five files (`CLAUDE.md`, `gates.md`, core's README, two tool tests) and applies clean in all others (tried with `git apply --check --3way`).
- Three readers held it against its contract, the tree and a user: `evidence/draft-serial.md`, `draft-pageant.md`, `draft-store.md`. They found no line that surely does not compile, 3 High and 14 Medium faults; the High ones and most of the Medium ones stand in the old
  contract, and the draft had followed it. `contract.md` is that contract mended: rules marked **(amended)** or **(new)**.
- **Nothing runs this half today**: a push to `feat/remote*` neither compiles nor tests anything of `Darkraise.Win32UI`; only the `windows=true` dispatch does, in 55 minutes. `tools/remote-check.sh` knows core alone. The old plan's quick program was never committed.
- `SshAgentConnector.Default` is the Windows agent already, and `IdentityAgent` with a pipe's path reaches Pageant's pipe; both without a test against the real thing. A resolved host's options can be changed by the application, so Pageant beside `ssh_config` needs no new API.
- **The native build of the Remote half** is at 228 s to 265 s of its 480 s, 6.1 to 7.1 minutes at 1.6 times. This part adds one interface and one test class of about 20 tests to it, among 5,400: a second or two. All else of the part stays out of it, in a job of its own on Windows. Phase 3
  splits that build in two when part 8 has left it no room (D7).
- Left from before: the SSH part's report (`2026-12-23-0110-remote-ssh/verify.md`) lists the agent client against Windows' own agent service as never shown; flows G47 and G50 show it. The design's open question, where Windows keeps secrets, is question 3. Part 7's README sentence on a serial port as a
  terminal comes with phase 2.
- Not tried: whether the draft compiles and what turns red, and whether a program on `Darkraise.Testing` can refer to `darkraise-core-tests.dll` (phase 1 tries both, before anything else); on GitHub's Windows runner: `tools/remote-check.sh` and `tools/dq/dq`, which no workflow calls yet; the native
  publish of the quick program; a real Pageant and its pinned hash, which agrees with PuTTY's own list of 0.85; the service `ssh-agent`, which was there and `Disabled` on the image of 2022; a kept credential; whether there is a COM port. Phase 3 tries each before phase 9 rests on it.

**What is wrong with the draft, and the phase that mends it.** Low faults stand in the readers' notes under the same ids.

| Fault | Phase |
|---|---|
| K1 High: the login sample keeps the jump host's password under the target's entry and sends it there | 11 |
| K2 High: the sample sends a refused stored password again at each login and each reconnect, which locks accounts | 11 |
| P1 High: over Pageant's window each given-up exchange keeps a thread and 256 KiB for ten minutes, without a bound; a server with a forwarded agent can cause thousands | 8 |
| P2: a login cancelled at Pageant's question makes each later one wait 120 s in silence | 8 |
| P3: the README makes a new connector for each use; the second forwarded session then throws | 9 |
| P8: `..` in the pipe path of an `IdentityAgent` line leads to another computer (core, `SshAgentPipeConnector.cs`) | 9 |
| P4, P9, P10, P11: no number in Pageant's refusals; a stale window after its restart; a walk cut short; no way to play a stranger in a test | 7, 8 |
| S1: "no such port" is final, so an application stops trying just when the adapter comes back | 4 |
| M1: each error of a port that comes or goes reads as "no serial port" or "refuses these settings" | 4 |
| S2: the README's advice, `DtrActive = false` alone, holds an ESP32 in reset | 4 |
| S3: received bytes go back to the shared pool uncleared | 5 |
| S5 to S8: a cancelled write as a loss; what a disposal cuts; a hanging probe; a NUL in a port's name | 4, 5, 6 |
| K3 to K9: what is typed at a reconnect, an expired password, a second factor, a proxy's password, a passphrase, keyboard-interactive, the Control Panel's editor | 10, 11 |
| M2: no test gets past `GetCommState` in a good open | 4 |

- Dropped of the draft: `PageantHardwareTests` (the runner has a real Pageant); its lines for the root `CLAUDE.md`, which go into the guides of the folders.

**Where this part meets part 9**, which is planned at the same time. In no source file of the module: part 9 changes `Ssh/Transport`, `Ssh/Keys`, `Ssh/Authentication`, `Cryptography` and, for its algorithms, the resolver (`SshHostResolverAlgorithms.cs`); this part `Ssh/Agent/SshAgentPipeConnector.cs`,
`SshHostResolverAgents.cs` and the root's new interface. They meet
in texts: gate 19 in `gates.md` with the two tool tests that pin it, core's README, `src/Darkraise/Remote/CLAUDE.md`, `CHANGELOG.md`, the programme's `design.md`; in `portable-tests.yml` with `test_remote_ci_scope.py` (part 9 adds servers to the job `remote`, this part a job); and in what this
part only uses, `SshPasswordRequest`, `AuthenticationAttempts`, `SshAgentAuthentication` and `SshServerPeer`. So all shared text but the section "Keeping secrets" waits for phase 12, which merges part 9's branch first when that is closed; the one that ends second mends the few lines. Old servers
that want `ssh-rsa` signatures from an agent are part 9's to try.

## Design decisions

- D1: `contract.md` binds the build: public signatures, internal seams, 37 numbered rules. A phase reads the rules it names and not the old contract.
- D2: **The draft comes in whole, green, as one commit** (phase 2), after a trial branch has shown what it does (phase 1). From then on a phase is what tests and review find. A test of today that the draft or a mend changes comes with that change in the same commit.
- D3: **A quick program for the half**, `tests/Darkraise.Win32UI.Remote.Dev` (`net10.0-windows`, on `Darkraise.Testing`, not in the solution): `U/`, `P/`, the files of `C/` they need, `V/`, `PumpedTestWindow.cs`, `RemoteSurfaceRules.cs`, and the package of `FakeTimeProvider`; the list is in `evidence/draft-store.md`. It refers to
  `darkraise-core-tests.dll` of `Darkraise.Remote.Dev`, which has the module and the scripted servers and grants it its internals, so a login over Pageant runs without the real build. Beside it the analyzers compile the product's half alone, under a name that is nobody's friend: a use of
  core's internals, a missing mark or a missing document is an error there. Both programs have the generated `DarkraiseTestRegistry` and `DarkraiseTestProgram`, internal and of one name: that is CS0436, by which the program's own are taken, and the new project alone puts CS0436 into `NoWarn`. Only when something else clashes (phase 1) does it refer to
  the real `Darkraise.dll` and `Darkraise.Remote.Testing.dll` in their place, which costs a build of core, about 96 s, after each change of it.
  The real project gets a reference to `Darkraise.Remote.Testing`, which grants `Darkraise.Win32UI.Tests` its internals.
- D4: **A test has to be able to fail.** New behaviour and each mend are written test first. A new test for what the draft does already is seen red once against a broken clause. For the rules that keep a user safe `evidence/planted.py` proves it at any time: `planted.md` lists 46 faults with the
  tests that have to go red. The script is part 8's, with both quick programs: it plants all entries at once behind `Planted.On("F12")`, builds once, runs the named tests with none switched on, all green, then once for each fault. It refuses to start when one of its files differs from HEAD and puts
  them back however it ends, so it runs after a commit.
- D5: `flows.md` has every flow and failure, 145 rows with 71 tests to write, and `gaps.md` 38 single clauses. `evidence/work_check.py --phase <n>`, part of a phase's check, demands that each named test exists at its level. It was tried on today's tests and the draft's. Classes of the levels `runner` and
  `port` begin with `Runner`; the level `vault` is the class `CredentialManagerTests`.
- D6: A test that runs on the runner alone, at the levels `runner`, `port` and `vault`, cannot be seen to fail here, so it carries its own control in the same test, such as the same login with a key that Pageant does not hold, and `evidence/controls.md` says in a line what would turn it red.
- D7: **A job for the half in the push run**, `remote-windows` on `windows-latest`, beside the others, two legs from the start, each without LFS, limit 15 minutes, aim 9. It sets `DARKRAISE_CREDENTIAL_TESTS=1` (D12). A leg that does not fit gets faster or becomes two (D13). `check`: `tools/remote-check.sh`, both halves, so that the module's 5,400 tests run on Windows too, then the `runner` tests, first those that need Windows' agent off, which run
  whenever the quick program was built, whatever turned red before them. `native`: the quick program published for `win-x64` and run, without `RemoteMarkingTests` and `RemoteSurfaceTests`, which read the types by reflection. The native build of the Remote half on Linux is judged by part 8's last push
  run with `job_times.py`: when its publish step took over 290 s, phase 3 splits its matrix row in two by namespace in the same change, each half under the limits of today (item 5 of the CI plan's `deferred.md`; `FrameworkTestsPart` in `Darkraise.Core.Tests.csproj` and the pins in `test_workflows.py` and `test_remote_ci_scope.py` go with it).
- D8: No computer of ours has a serial port. The stand-ins are three: `FakeSerialDevice` below the terminal, a pipe pair for the overlapped reads and writes of a real handle, and `ISerialCalls` for the calls that only a port answers. A driver of virtual ports is not used: it needs a signed driver on
  each computer, and the free one fails under Secure Boot.
- D9: What the local check does not see is tried here in the background before each push by `evidence/before_push.sh` (phase 2 writes it after part 8's): the real `Darkraise.Win32UI.Tests` built and run with the namespace `Remote`, the architecture guards, `InteropDeclarationTests` and
  `WindowsImagingAssemblyTests`, and the guards of core that phase 9 can turn red. Beside the check, `planted.py` and this one there is no `dotnet` run.
- D10: **Four pushes**, after phases 3, 9, 11 and 12, and a fifth in reserve. No phase waits for a CI run (the owner's rule of 2026-12-26): when a phase's work is done and the run has not ended, it commits, notes in the Log that the run is unread, and hands off; the first phase that finds the run ended reads it and mends what it shows, as a commit of its own. Phase 9 needs push 1's results on the real programs: if they are still unread when it starts, it reads them first. A run cancelled at 30 minutes counts as unread. When push 1
  never reached the `runner` tests, the mended job is pushed right after phase 4 with the push in reserve, and phases 11 and 12 then share one; the phase that reads that push then writes what Windows did in V8, V10 and N30 into rules 22 and 23, phase 10 at the latest, before it changes the store. So the `runner` tests are seen by three pushes before Verify. Only Verify waits, in the background, for the last one. The `windows=true` dispatch, 55 minutes, is started
  with the pushes of phases 9 and 12 and left alone; the next session reads it with `tools/ci-wait.sh --run <id>` once `gh run view <id>` says that it has ended.
- D11: every session works at medium effort. What a phase answers for stands in the tables under its number; nothing else is asked of it. A row that cannot be done as written is not dropped: the phase says so in the Log, with what it did in its place.
- D12: **No test touches the Credential Manager of this PC**, until the owner says yes. Those that do run only where `DARKRAISE_CREDENTIAL_TESTS` is `1`, which the job `remote-windows` sets; here they skip and their reason names the variable. `work_check.py` fails when the variable is set here, when one of
  them is not in the log as skipped, or when another test reaches the Credential Manager; and it prints each under `NOT RUN HERE, so not passed`, which the phase copies into its Log. What these tests say is known from a push run alone, so the three that decide a rule (V8, V10 and N30) are written in phase 3.
- D13: **No time limit goes up**: not of a step, a job or a script, not for one run either, and none is taken away. What does not fit is made faster or split into parts that each keep the limit. No step or job gets another name to get more time: the native build is split by its matrix, so its steps keep their names, which tool tests and `job_times.py` know, and their 8 and 4 minutes. The Log gives the reason for each `new limit` that the check prints. `work_check.py` compares each limit with the commits of `evidence/bases.txt` in every phase; a new job or step has
  15 minutes at most.
- **What stays unproved**, and is said so in the README or `deferred.md`: a real serial adapter, unless the runner has a port (open, both ways, a break, the lines, a pull-out: ten minutes of a person, `SerialHardwareTests`); gpg-agent's window; a no at Pageant's question by its button; the touch of a security key
  in Windows' agent; an elevated program beside a Pageant that is not; on this PC, all that Windows' Credential Manager does, which the push run shows; an entry edited in the Control Panel; a logon over SSH, which has no store.
- Interfaces: the public types `SerialTerminal`, `SerialTerminalOptions`, `SerialParity`, `SerialStopBits`, `SerialFlowControl`, `PageantConnector`, `WindowsSecretStore` and core's `IRemoteSecretStore`, all `[Experimental("DRREMOTE001")]` until part 11.
- Out of scope: what "Left out" in `contract.md` lists. Later: `deferred.md`.
- Rules: `CLAUDE.md`, `tests/CLAUDE.md`, `src/Darkraise.Win32UI/CLAUDE.md`, `docs/dforge/gates.md`, `src/Darkraise/Remote/README.md`. `csharpier format` on each changed C# file. Built in the Remote worktree, `../darkraise-framework-remote`, once part 8 is closed there.

## Decisions for the owner

All nine are answered, on 2026-12-26: as recommended, but question 4.

1. How does the branch land after the report? — recommended: `keep`, because the parts of this programme stand on one another and you land them together.
2. May the auto run push `feat/remote-windows` itself, five times at most? — recommended: yes, this branch alone, because the Windows runner is the only place where a real Pageant is tried.
3. Where are secrets kept? — recommended: in the user's Credential Manager, because the user sees and deletes the entries there and nothing of ours has to be kept up. The price is 2,560 bytes an entry, so a private key stays an encrypted file and its passphrase goes here. DPAPI files have no such limit and
   protect no better.
4. May tests write into the Credential Manager of the PC they run on? — recommended was yes, for entries of the session alone. **Answered: not until the owner says yes.** They run only where an environment variable switches them on, which the CI job sets; on this PC they skip with that reason, and the check of a phase
   names them as skipped (D12).
5. May the push run fetch `pageant.exe` 0.85 from PuTTY's site, pinned by its SHA-256, and start it and Windows' agent service on GitHub's runner? — recommended: yes, never on this PC.
6. Does each push to a `feat/remote*` branch get the new Windows job? — recommended: yes, about 9 minutes beside the others, free for a public repository, because otherwise nothing holds this half until it reaches `master`.
7. Does the login that keeps its password stay a sample of the README, or become a type of the module? — recommended: a sample now, because part 11 builds the application that shows whether a type is worth its public surface.
8. A real serial adapter is tried by a person or not at all. — recommended: accepted; the check is one test and takes ten minutes, whenever you have an adapter at hand, and nothing waits for it.
9. May a hidden window of a test answer as Pageant does? — recommended: no, because the project's rule lets tests make no window but for named exceptions, and the real Pageant on GitHub's runner proves the message better.

## Approvals

1. `ALLOW_PUSH=1 git push -u origin feat/remote-windows`, 5 times: publishes this branch and starts its push run; never with force — approved
2. `tools/ci-wait.sh --event push '@{u}'`, as often as needed: reads this branch's own push run, and cancels it when it is over 30 minutes old — approved
3. `gh workflow run ci.yml --ref feat/remote-windows -f windows=true`, twice: runs the Windows suite on this branch, read later and never waited for; free, about an hour of one runner each — approved
4. `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`, twice: runs the rest of the suite on this branch; free, about 8,500 s of runner time each — approved

## Phases

**The check of every phase from 2 on:** `tools/remote-check.sh && python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/work_check.py --phase <n>`; phases 4 to 8 and 10, which change the half alone, may give `remote-check.sh` its `--windows`. The session writes its time into the Log, and the number of tests that the check names as not run here: they count as open until a push run has shown them. Over 60 s
without the queue's wait, the slowest new tests are made faster in the same phase; none is dropped. `W/` is this folder, `U/`, `P/`, `C/`, `V/`, `T/` as in `contract.md`. The rows of `flows.md`, `gaps.md` and `planted.md` that carry a phase's number are that phase's; it writes their tests, names and
entries. Of a reader's note it reads the entries that it names. Tool tests run through
`python docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/gitbash_tests.py <module>...` from the root, written `gitbash_tests.py` from here on: without it Python starts WSL's `bash` there and they are red. After its commit it runs `python W/evidence/planted.py --phase <n>` and edits nothing until that has ended; what it finds becomes a second commit. The KB are what a phase reads: its rules and its reader's note, the code they name, its tests.

### Phase 1: The trial: compile the whole draft and run it once (done)
Delivers: asked 15, 16, 17, 31 · Needs: none · Changes: this folder, the programme's `design.md`; the trial branch · about 40 KB to read
- When part 8 is closed, `git merge` its branch into `feat/remote-windows`; part 9's too when that is closed; in `design.md` the lines of both sides stay. The last commit of each goes into `evidence/bases.txt`. This folder and `design.md` were committed at the approval
- `git switch -c trial/remote-windows`, `git cherry-pick -n ca8fc1c61`. Of the five conflicts: `CLAUDE.md`, `gates.md` and the two tool tests stay as they are at HEAD; core's README gets the section "Keeping secrets" and the row of the interface, no more
- Write the quick program (D3) by hand and build it with `tools/dq/dq dotnet build`; mend what does not compile with the smallest change. Try the reference to `darkraise-core-tests.dll` first, with one test that logs in at an `SshServerPeer`; when it clashes, D3's other way. Before that first run the three draft tests that reach the Credential Manager (phase 2 names them) get
  the switch of D12. Run it once, whole, and
  `tools/remote-check.sh` once. Their output goes to `artifacts/remote-check/{windows-tests,tests}.log`. Commit
- Back on `feat/remote-windows`, write `W/evidence/trial.md`: each compile error with its change, each finding of the analyzers, each red test (`Class.Method`) with its cause in one line and the phase that mends it, which way of D3 holds, the times and the slowest ten tests.
  The trial branch is never pushed; it stays, and the report names it for the owner to delete
- Check: `python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/work_check.py --trial`

### Phase 2: The draft in whole, and green; the half in the quick check (done)
Delivers: asked 15, 16, 17, 31 · Needs: phase 1 · Changes: all of the draft's files but the four that stay; `tests/Darkraise.Win32UI.Remote.Dev/`, `Darkraise.Remote.Dev.csproj`, `Darkraise.Remote.Testing.csproj`, `Darkraise.Win32UI.Tests.csproj`, `tools/remote-check.sh`, `tools/tests/test_remote_check.py`,
`W/evidence/{planted.py,before_push.sh,controls.md}` · about 55 KB to read
- `git merge --squash trial/remote-windows`; one commit, with all that was red mended in it. A red test that belongs to a later phase is mended here when that takes a few lines, else that phase's mend is brought forward; no test is weakened, and none is skipped but under the switch of D12
- `tools/remote-check.sh` on Windows builds and runs the half after the module's program, beside its tests and the analyzers; `--windows [text]...` runs the half alone and builds the module's program only when a source of it is newer; on Linux the option is refused. The whole stays under 60 s.
  `test_remote_check.py` holds it, `docs/guides/commands.md`, `projects.md` and the list of projects in `CLAUDE.md` say it
- Three draft tests reach the Credential Manager: `CredentialVaultTests.The_store_keeps_its_secrets_in_the_credential_manager` and `.Windows_keeps_a_generic_credential_without_a_user_name`, which write, and `NativeStructTests.Each_import_that_reads_credentials_reaches_Windows`, which reads and has no condition at
  all in the draft. They go into the new class `CredentialManagerTests`, under the switch (D12) and no longer content with 1312, and get their lines in `W/evidence/controls.md`. After its result `remote-check.sh` prints the tests that skipped for want of the
  switch; `commands.md` names the variable and says that it is not set on a PC whose owner has not said yes
- Then `planted.py` as D4 says and `before_push.sh` as D9 says, a commit of their own; `planted.py` is tried with F5 and F36, and with a fault that breaks nothing, on which it has to fail
- Check: the check of every phase, and `gitbash_tests.py test_remote_check test_guides`

### Phase 3: The Windows job, and the real programs on it; push 1 (done)
Delivers: asked 15, 16, 17, 30, 31, 32 · Needs: phase 2 · Changes: `.github/workflows/portable-tests.yml`, `tools/tests/{test_remote_ci_scope,test_workflows}.py`, `tools/remote/windows.json` (new), `V/Runner*Tests.cs` and `V/RunningPageant.cs` (new), `V/CredentialManagerTests.cs`, `W/evidence/controls.md`,
`docs/guides/ci.md`, `Darkraise.Core.Tests.csproj` when the native build is split · about 60 KB to read
- The job `remote-windows` (D7), under the condition of the job `remote`. The `runner` tests have a step of their own, which runs `CredentialManagerTests` once more; it fails when one skips but a `port` one, and prints the names of the ports, the Windows build and whether the user is elevated. It is two steps: the class `RunnerAgentOffTests` first, while Windows' agent is off, then a step that starts the
  service `ssh-agent`, the other `Runner` classes, and a step that stops it, always. `windows.json` pins the URL, version and SHA-256 that `evidence/draft-pageant.md` gives; a wrong hash fails the step. The logs are an artifact
- The rows `runner 3` and `port 3`, which need no mend: E1, G1, G2, G47, G50, V16 and V17. With the agent off a login goes on with its next method within 250 ms and `WhyNotTried` says why. Pageant starts with a key of `ppk.json`; Windows' agent takes one from `ssh-add` by its full path, lists it and signs; an entry is kept with `CRED_PERSIST_LOCAL_MACHINE`, read back and deleted (`RunnerCredentialTests`, under the switch too); a port, where `GetPortNames` names one,
  is opened, its settings read back, and closed. Two trials more: `--encrypted` leaves a question open that a second client meets, and `--openssh-config` writes its file. Each has its control (D6) and ends what it started, by its PID, within a limit
- The rows `vault 3`, V8 and V10, and gap N30: what Windows makes of spaces at the ends, of `:` and `=`, and of a name in another case. The tests ask `CredentialVault.Session` itself, not the store, and a failure prints what came back
- Check: the check of every phase, and `gitbash_tests.py test_remote_ci_scope test_guides`; `test_workflows` is run the same way before the phase's first change and after its last, and only what is red after and not before counts here, for some of it needs Linux or a module of Python that this PC lacks; the job `tools` holds the rest
- D9, then push 1: the draft on Linux, natively and on GitHub's Windows, with the real programs

### Phase 4: Serial: names, settings and the open (done)
Delivers: asked 15, 30 · Needs: phases 2, 3 · Changes: `P/SerialDevice.cs`, `P/ISerialCalls.cs`, `P/SerialCalls.cs`, `U/{SerialTerminal,SerialTerminalOptions,SerialPortNames}.cs`, their tests, the README's **Serial ports**, and after the run rules 22 and 23 in `contract.md` with `V/CredentialManagerTests.cs` · about 72 KB to read
- Rules 1 to 6 and 14, the notes S1, S2, S8 and M1; flows E1 to E13 and E48, gaps N1 to N3 and N6, faults F1 to F6
- Reads push 1. What does not work on the runner is written down with its reason, and the `runner 9` rows that rest on it are changed in `flows.md`. What Windows did in the tests of V8, V10 and N30 goes into rules 22 and 23, and a test that expected something else is set right; the store follows in phase 10

### Phase 5: Serial: what is received, and how a loss shows (done)
Delivers: asked 15, 30 · Needs: phase 4 · Changes: `U/SerialTerminal.cs`, `V/{SerialTerminalReadTests,FakeSerialDevice}.cs`, the README's **Serial ports** · about 74 KB to read
- Rules 7 to 9, the notes S3 and S7; flows E14 to E20, E35 and E37 to E39, gaps N4, N5, N7 and N8, faults F7 to F11

### Phase 6: Serial: writes, breaks, lines and the end (done)
Delivers: asked 15, 30 · Needs: phase 5 · Changes: `U/{SerialTerminal,SerialTerminalCall,SerialTerminalQueue,SerialTerminalLog}.cs`, `P/SerialDevice.cs`, their tests, `V/SerialHardwareTests.cs`, the README's **Serial ports** · about 70 KB to read on top of phase 5, in the same session
- Rules 10 to 13 and 15, the notes S5 and S6; flows E21 to E34, E36, E40 to E47, E49 to E53, gaps N9 to N14, faults F12 to F17
- E52 is a schedule from a seed, as the class `TerminalSchedule` in `T/Telnet/TerminalChannelRulesTests.cs`, of which it reads that class alone: writers, cancels, breaks, a reader, a loss and a disposal; a failure prints the seed

### Phase 7: Pageant: finding it, and who may answer (done)
Delivers: asked 16, 30 · Needs: phase 2 · Changes: `P/{PageantPipes,PageantWindow}.cs`, `U/PageantConnector.cs`, their tests · about 75 KB to read
- Rules 16 to 19, the notes P10 and P11; flows G5, G6, G9, G10, G12 to G21, G26, G29, G30 and G45, gaps N15 to N19, faults F18 to F24
- A test plays the stranger by giving the connector or `IsOwnedBy` another user's SID; none makes another account or needs to be elevated

### Phase 8: Pageant: the exchange over its window (done)
Delivers: asked 16, 30 · Needs: phase 7 · Changes: `U/{PageantConnector,PageantStream}.cs`, `U/PageantTurn.cs` (new), `P/PageantWindow.cs`, their tests · about 55 KB to read on top of phase 7, in the same session
- Rules 20 and 21, the notes P1, P2, P4 and P9; flows G22, G25, G27, G31 to G35 and G40, gaps N20 to N26, faults F25 to F29

### Phase 9: Both agents in a login, in forwarding and from `ssh_config`, also the real ones; push 2 (done)
Delivers: asked 16, 30 · Needs: phases 3, 4, 8 · Changes: `src/Darkraise/Remote/Ssh/Agent/SshAgentPipeConnector.cs`, `SshHostResolverAgents.cs`, `T/Ssh/` tests of both, `V/PageantLoginTests.cs` (new), `V/Runner*Tests.cs`, `W/evidence/controls.md`, the README's **Pageant** · about 65 KB to read
- Rules 35 to 37, the notes P3, P5 to P8 and P12; flows G3, G4, G7, G8, G11, G23, G24, G28, G32 on the runner, G36 to G39, G41 to G44, G46, G48, G49, G52 and G53, gaps N27 and N28, fault F30
- The logins run against `SshServerPeer`, over a real pipe with `ScriptedAgent` behind it and over a `send` that answers from the mapping; the rows `runner 9` do the same with the real Pageant and Windows' agent, and compile and skip here. G7, the first agent off, goes into `RunnerAgentOffTests`. One test may prove several rows
- D9, then push 2 and the first `windows=true` dispatch

### Phase 10: The secret store on Windows itself (done)
Delivers: asked 17, 30 · Needs: phases 2, 4, 9 · Changes: `U/WindowsSecretStore.cs`, `P/CredentialVault.cs`, their tests, `W/evidence/controls.md`, the README's **Secret storage** · about 60 KB to read
- Rules 22 to 26, the notes K9 to K14; flows V1 to V25 but V8, V10, V16 and V17, gaps N29 and N31 to N34, faults F31 to F42
- The rows `vault 10` and the gaps N29, N31 and N32 go into `CredentialManagerTests`: here they compile and skip, and push 3 runs them for the first time. So each carries its control (D6), and a clause that a stand-in can show has a `fake` test beside it that is seen red here. A name that Windows changes, as push 1
  showed, is refused by the store, as rules 22 and 23 say since phase 4
- Reads push 2 and the dispatch

### Phase 11: A login that keeps its password; push 3 (done)
Delivers: asked 17, 30 · Needs: phase 10 · Changes: `T/{SecretStoreSampleTests,RemoteReadmeTests}.cs`, "Keeping secrets" in core's README, the documents of `R/IRemoteSecretStore.cs` · about 60 KB to read
- Rules 27 to 34, the notes K1 to K8, K14 and K15; flows V26 to V39, gaps N35 to N38, faults F43 to F46
- The sample is `LoginSecrets`, 90 lines at most. When it needs more, the README says in words what is left out and the test holds it
- D9, then push 3

### Phase 12: Documents, gate 19, and what the runs show; push 4 (done)
Delivers: asked 15, 16, 17, 31, 32 · Needs: phases 4 to 11 · Changes: both READMEs, `src/Darkraise.Win32UI/CLAUDE.md`, `src/Darkraise/Remote/CLAUDE.md`, `docs/guides/{ci,commands,projects}.md`, `CHANGELOG.md`, `docs/dforge/gates.md`, `tools/tests/{test_remote_gates_acceptance,test_remote_test_servers_qa_acceptance}.py`,
§4.2 of `docs/dforge/specs/2026-12-07-remote-module-design.md`, the programme's `design.md` · about 70 KB to read
- First, part 9's branch is merged when it is closed. "Documents" in `contract.md`, point by point; every sentence that promises something is held against the code. Gate 19 keeps every word on SHA-1 and CBC
- Reads push 3, the first run of the tests `vault 10`, and mends what it shows; push 4 proves the mends
- Check: the check of every phase, and `gitbash_tests.py test_guides test_remote_gates_acceptance test_remote_test_servers_qa_acceptance`
- D9, then push 4 and the second `windows=true` dispatch

## Sessions

Session 1: phases 1-2 · Session 2: phase 3 · Session 3: phase 4 · Session 4: phase 5 · Session 5: phase 6 · Session 6: phase 7 · Session 7: phase 8 · Session 8: phase 9 · Session 9: phase 10 · Session 10: phase 11 · Session 11: phase 12 · Session 12: Verify — each ends with a handoff note

## Acceptance

- A1 (asked 30): each of the 145 flows has an existing test at every level it names, but those that the plan says stay unproved, each of the 38 gaps has one, and every rule stands in a flow — `python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/work_check.py --phase 12`; that the tests prove what the
  row says is the reviewer's reading, who breaks ten clauses of their own choice, of rules that no fault of `planted.md` stands for first
- A2 (asked 30): each of the 46 planted faults turns its tests red, and without a fault they are green — `python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/planted.py`
- A3 (asked 15, 16, 17): all tests of the module and of this half pass on GitHub's Windows, and on this PC all but those that D12 switches off here, and this half natively there too — `tools/remote-check.sh`; both legs of `remote-windows` in the last push run
- A4 (asked 16, 30): on the runner a real Pageant 0.85 lists and signs through its pipe and through its window alone, a login goes through with it and with Windows' own agent, and each `runner` and each `vault` test ran and none skipped — the step of the `runner` tests in that run, and `controls.md`
- A5 (asked 15, 30): the good open of a port is proved call by call against the stand-in, and the report says whether the runner had a port and what stays unproved — gap N1; the line that the job prints; "What stays unproved" held against the README and `deferred.md`
- A6 (asked 17, 30): no test wrote to the Credential Manager of this PC, and the report lists each that did not run here with the push run that shows it green — the lines `NOT RUN HERE` of A1's command; a refused stored password is sent once in three reconnects, and no host gets another's — flows V33 and V34
- A7 (asked 15, 16, 17): the real projects build and pass with the half — `bash docs/dforge/work/2026-12-26-0550-remote-windows/evidence/before_push.sh`; the step `Win32UI tests` of the last `windows=true` dispatch
- A8 (asked 15, 16, 17): every fault of the table above is mended, and every line of `evidence/trial.md` has its commit — the reviewer's reading, line by line
- A9 (asked 31, 32): no time limit is above that of the commits in `evidence/bases.txt` — A1's command; every phase's check took at most 60 s without the queue's wait, at most five pushes were made, no run was waited for longer than 30 minutes, and every job is within its limit at 1.6 times — the Log's times; `python docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/job_times.py <the last push run>`

## Gates

- Scripts 2, 3 and 12: `bash -c 'git ls-files "src/*.csproj" | LC_ALL=C sort | diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` — budget 10 s
- Local check: `tools/remote-check.sh` — budget 60 s
- Tables: `python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/work_check.py --phase 12` — budget 10 s
- Planted faults: `python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/planted.py` — budget 600 s, `heavy`
- Start gate: `python tools/gates/start_gate.py` — budget 10 s
- Push run: `tools/ci-wait.sh --event push '@{u}'` — budget 1800 s
- Rest of the suite: `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true` — budget 1800 s
- Untrusted input, Documentation and Remote review (7, 8, 19): the review of Verify, with the lens `risk`; its diff begins at the last commit of part 8, or of part 9 when that was merged
- On CI: gates 5, 15 and 16 by the push run, gate 20 by the rest of the suite, on the last pushed head; the Windows suite by the dispatch that phase 12 started, read when it has ended and not waited for beyond 30 minutes: then the report gives its id as open
- Known: gate 1 fails while `master` is ahead of the programme's branches, and gate 14 while `master`'s nightly is red; gates 4, 6 and 13 are run once, on the programme's last branch before it lands, as part 8's plan says: this part registers no fuzz target, and of `Darkraise.Win32UI` it adds types that no scene names. Gate 18 has nothing to look at: no control, page or view changes. The Windows suite was red in a dispatch of 2026-12-19 and green in one of 2026-12-25 (run 51815375816), so whatever is red in it here is this branch's until a run of its base shows the same

## Log

- 2026-12-26 · Built from dad7387
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 1 · Parts 8 and 9 are in this branch already: it was cut from part 9's last commit b126880bf, which holds part 8's 68842e8a2. Both stand in `bases.txt`; there was nothing to merge
- 2026-12-26 · phase 1 · The draft compiles as it is and nothing in it is red (292 passed, 5 skipped; core 5,878 passed). So no line of `trial.md` waits for a mend; the faults of the table above are all still open, because the draft's tests hold the old contract. D3's first way holds
- 2026-12-26 · phase 1 · `CredentialManagerTests` was made on the trial branch already, a step of phase 2, since the switch had to go into the three tests before the first run. The programme's `design.md` needed no change: it names this part, its asks and its folder
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 2 · A text without `--windows` checks the module alone, so that a focused run of core stays as quick as it was; the check that ends a phase has no text and does both
- 2026-12-26 · phase 2 · `new limit: tools/remote-check.sh / dotnet "$host"`, 300 s: the same limit as before, now in one function that runs either program, so its name in the script changed; nothing was raised
- 2026-12-26 · phase 2 · `SerialTerminalReadTests.The_last_bytes_of_a_lost_port_are_read_before_the_loss` was red once in the whole check: the helper `LoseAsync` let the terminal's limit of a second run out on the test's clock while a busy pool still held the last bytes (seen each time with a read slowed by 50 ms). Now the clock stands at a loss, which asks more of the terminal; only `What_comes_after_the_end_is_dropped`, whose driver hangs, uses `LoseHangingAsync`. After it 20 runs of the half, four at a time, were green
- 2026-12-26 · phase 2 · The check: 48 s with the module compiled, 15 s without, and 3 s for the half alone; NOT RUN HERE: 3 tests of the Credential Manager. `planted.py`: F5 and F36 found, half alone in 6 s; F99, which broke nothing and is not kept, made it fail, with the module in 28 s
- 2026-12-26 · phase 2 · `before_push.sh` built the real `Darkraise.Win32UI.Tests` with the half for the first time: 37 errors xUnit1069, a test with a `Timeout` has to name `TestContext.Current.CancellationToken` in its own body and not through a property. The three classes of Pageant do now. The quick program cannot see that rule, so each later phase writes it so
- 2026-12-26 · phase 2 · `before_push.sh` at the end: the core guards 136 passed; the real Win32UI project 298 passed, 5 skipped as here, 1 failed, `InteropDeclarationTests.EachNativeEntryPointHasOneDeclaringType`. Noticed: that one is red without this part, on `master` too, by `Window.Driven.cs`; item 5 of `deferred.md`. It is not filtered out, so the script exits 1 until it is mended: any other red is this branch's
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 3 · The native build of the Remote half on Linux is not split: part 9 has done that already (`ssh`, `remote`, `others`), and in run 51891301684 its longest publish took 172 s of its 480 s. `Darkraise.Core.Tests.csproj` is unchanged
- 2026-12-26 · phase 3 · The native leg compiles the module's sources in, under the name `Darkraise.Remote.Testing`, to which core grants its internals. By D3's reference to `darkraise-core-tests.dll` all 5,400 core tests were compiled natively too: 358 s here and an object file of 235 MB, against 222 s now. Its log tells what the runner needs
- 2026-12-26 · phase 3 · Three files beside those of the plan's table: `V/RunnerMachine.cs` (the three conditions, and a program run under a limit), `V/RunnerLogin.cs`, and `test_nightly_sweep.py`, which counts the jobs of a dispatch on a Remote ref. In `test_workflows.py` three pins of "every job" know the new one: it runs on Windows, needs no LFS, and reads `tools/remote/windows.json` alone of that folder
- 2026-12-26 · phase 3 · What the tests of V8 and V10 expect is a guess, that Windows keeps such names as they are; push 1 says, and phase 4 sets them right
- 2026-12-26 · phase 3 · `new limit` of `remote-windows`, all new: the job 15 minutes, `Remote check` 10, so that the runner tests still get their turn, `Real programs` 2; the three runs of the test programs have 2 and 4 minutes by `timeout`
- 2026-12-26 · phase 3 · The check: 47 s with the module compiled; NOT RUN HERE: 7 tests of the Credential Manager, 14 cases, and the 6 of the other `Runner` classes. `test_workflows` has the same 25 red lines before and after, all of this PC
- 2026-12-26 · phase 3 · `before_push.sh`: the core guards 136 passed; the real Win32UI project first did not build (CA1826 in `RunnerPortTests`, which the quick program does not see), then 298 passed, 24 skipped and the known red of item 5 alone. `planted.py --phase 3` has no fault to plant
- 2026-12-26 · phase 3 · Push 1 of 5: edd63437a, run 51907541593, queued behind other runs when the session ended; GitHub took the workflow and lists both legs of `remote-windows`. What the runner says is unread, so none of the runner, port and vault tests has passed anywhere yet: phase 4 reads it
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 4 · The serial half is 1efead346: S1, S2, S8, M1 and M2. First the seam `ISerialCalls` with the old behaviour and the tests over it: 22 cases red for the old table and the NUL, then green with the mends. What was green at once was seen red against a broken clause: the share mode, a refused `SetupComm` as a failure, and a late open that nobody looks at. `planted.py --phase 4`: F1 to F6 found in 38 s
- 2026-12-26 · phase 4 · `SerialCalls` is not quite without logic: a call that fails and leaves error 0 gives 31, for 0 means "it worked" at this seam, and a driver that names no error would pass for a good one
- 2026-12-26 · phase 4 · F3 in `planted.md` names the test of N2 that is about the close, `A_call_that_fails_ends_the_open_and_closes_the_port`, in place of `N2`: that gap has a second test, on a refused `SetupComm`, which rightly stays green when a refused handle is left open
- 2026-12-26 · phase 4 · The check: the half alone 6 s, `work_check.py --phase 4` green; NOT RUN HERE: 7 tests of the Credential Manager
- 2026-12-26 · phase 4 · `before_push.sh win32ui` on 1efead346: the real Win32UI project builds; 330 passed, 24 skipped, and the known red of item 5 alone
- 2026-12-26 · phase 4 · Push 1, run 51907541593, read: cancelled at 30.5 minutes, of which 20.8 were the queue behind the runs of other branches; our longest job, `test-remote`, took 9.7. The slow part is thus not ours to make faster. Never ended: `remote` (the server tests on Linux), `framework-aot (others)` and `framework-agree`, so those are unread; all other Linux jobs are green. `remote-windows` ran 5.2 (check) and 4.1 minutes (native) of 15. `test-remote` comes to 15.5 of 15 at 1.6 times: noticed, not of this part's making
- 2026-12-26 · phase 4 · The run did reach the runner tests, so the push in reserve stays unused. Green there: the real Pageant by its pipe, by its window and at its question, Windows' own agent on and off, the kept credential. No `runner 9` row has to change
- 2026-12-26 · phase 4 · V8, V10 and N30, into rules 22 and 23: Windows keeps spaces at the ends of a name, keeps `:` and `=`, and takes two cases for one also outside ASCII. But an entry `LegacyGeneric:target=a…` is found as `a…` too. So the store shall refuse an application with `:target=` in it, in any case; phase 10 builds that (V9). That case left the theory of V10 for a test of its own, `Windows_finds_an_entry_without_the_LegacyGeneric_at_its_start`, which expects what the run showed: the old expectation was the guess that phase 3 had logged as one
- 2026-12-26 · phase 4 · The runner has a serial port, COM2, elevated user. Its test opened it, was refused a second open, and read all settings back but `fParity`, which Windows gives back as 0 and cannot hand to a driver, since the line control of the driver has no such field. `RunnerPortTests` leaves that one bit out of the comparison; the parity itself is still compared. Both changes of tests are unproved until push 2
- 2026-12-26 · phase 4 · `SftpTreeDownloadProblemTests.A_folder_that_may_not_be_listed_takes_new_files_and_loses_none` was red on the runner, 4 files and no problem: the folder could be listed after all. Believed, not proved: the elevated user's `SeBackupPrivilege`, which Git's bash switches on for what it starts, passes over the rule of the folder. The helper now gives that privilege up and demands that the folder refuses to be listed before the test goes on, so push 2 says whether that was it. The test asks no less than before
- 2026-12-26 · phase 4 · The whole check after these: 45 s with the module compiled, 5,878 and 324 passed; NOT RUN HERE: 8 tests of the Credential Manager and the 6 of the other `Runner` classes
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 5 · The owner's rule for the rest of this plan, in place of D10's "at the latest before its own commit", in their words: "no phase waits for a CI run. When a phase's work is done and the run has not ended, it commits, notes in the Log that the run is unread, and hands off; the first phase that finds the run ended reads it and mends what it shows. Phase 9 needs push 1's results on the real programs: if they are still unread when it starts, it reads them first. Only Verify waits." Push 1 was read in phase 4, so phase 9 has them
- 2026-12-26 · phase 5 · N4 was red first (nothing cleared what was read), then green with `Take`'s mend. What was green at once was seen red against a broken clause: E15 (a cancellation that throws after the bytes were taken; its first version, a race alone, missed that and got memory that cancels in the copy), N7 (no flag at the end), N8 (a second loss), and the pipe's reader completed at the end, which gives unread bytes back
- 2026-12-26 · phase 5 · `SerialTerminal`'s internal constructor takes the pool of its pipe, shared unless a test gives its own: no other way shows what goes back. N7 counts on the thread that brings the late bytes, so it sees an exception that somebody catches
- 2026-12-26 · phase 5 · Two of the bare waits of 20 ms in `SerialTerminalReadTests` gave way to a clock and to a read that ends on the test's thread; one stays, "still nobody reads after nearly half", which no clock shows
- 2026-12-26 · phase 5 · The check: the half alone 6 s, 330 passed; `work_check.py --phase 5` green; NOT RUN HERE: 8 tests of the Credential Manager and the other `Runner` classes. No run of this branch is open or unread
- 2026-12-26 · phase 5 · `planted.py --phase 5` on b15ac73e6: F7 to F11 found in 67 s, of which 60 are F10's two tests that wait 30 s for an end that never comes. Handed off before phase 6, for the context is near its budget: phase 6 gets a session of its own
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 6 · E53 was red first (loss 31 for a healthy port, and 31 where the port was gone with 22), then green with the mend of S5 in `SendAsync`. What was green at once was seen red against a broken clause: N10 (each of its two observations), N11 (lines, breaks), N12, N13, E27, E43, E44; E24, E42 and the breaks by the planted faults
- 2026-12-26 · phase 6 · E52 is `SerialTerminalScheduleTests`, 60 seeds in 0.4 s. It was held against seven broken clauses and missed three at first. Writes in the wrong order and the last bytes of a cancelled read are red now, since writers send up to three at a time and the driver may give its last bytes with the cancellation. A second `DisposeAsync` that returns too early it does not see; the test of E43 does
- 2026-12-26 · phase 6 · Two faults of the stand-in, not of the terminal: it asked twice within a break whether the port is gone, so that a loss between the two looked like a close beside a break (seed 5; after the mend 12,000 schedules green)
- 2026-12-26 · phase 6 · Noticed, not explained: one schedule, seed 1129 in one run of 4,000, hung until its limit of 10 s, before that mend. It did not come back in 82,000 schedules after the mend, nor in 65,000 with the old fault put back. Neither the terminal nor the stand-in is cleared of it. A schedule that hangs now says where it stands, in its message; when that is ever seen, the message is the lead
- 2026-12-26 · phase 6 · The clock of the tests lets nobody else pass time while a thread hangs in one of its timers, so `SerialTestClock.FiresOnPool` lets the pool run them, for N9 alone. `FillAsync` moved from `SerialTerminalReadTests` to `SerialTestPort`
- 2026-12-26 · phase 6 · N14: `SerialHardwareTests` finds out by itself whether TX is tied to RX, by a line that comes back, and says so; it compiles and skips here, so none of it has run
- 2026-12-26 · phase 6 · S6 is mended in the README of Win32UI. Its other half is in core's README, shared text that waits for phase 12: "Reading a terminal channel" says that a serial port reads without an allocation, which is not true, and does not say that a serial port, unlike the others, gives what was written no second to leave
- 2026-12-26 · phase 6 · The check: the half alone 9 s with `work_check.py --phase 6`, 341 passed; NOT RUN HERE: 8 tests of the Credential Manager and the other `Runner` classes. `planted.py --phase 6` on d62f47590: F12 to F17 found in 129 s, of which 120 are F13's four cases that wait 30 s each for an end that never comes
- 2026-12-26 · phase 6 · `before_push.sh win32ui` did not build at first: CA2012 in a test of phase 5 (a `ValueTask` whose `IsFaulted` is asked) and CA1001 in the new schedule, neither seen by the quick program. Mended, with no rule switched off; then 347 passed, 24 skipped, and the known red of item 5 alone
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 7 · N18 was red first (0 for our window), then green with a second walk; `A_walk_without_an_end_is_left` now expects 256 windows and not 128, because rule 18 asks for two walks, and its delegate throws after 300 and not 200 for the same reason
- 2026-12-26 · phase 7 · The 2 seconds of the pipes are asked of the clock before each try, in place of a cancellation by a timer: a try takes a millisecond, so nothing has to be cut off, and a clock of the test now sees each try. By that the two bare waits of 50 ms are gone. `User` of the connector may be null, which is the user at the time of the connect: rule 16 asks that a search that fails, this one too, leads on to the window
- 2026-12-26 · phase 7 · What was green at once was seen red against a broken clause: N15 (the suffix ignored), N16 (a wait of 0, over pipes whose maker lets a client wait a minute; no second try), G10 (the window kept), G14 (4 s in place of 2; the time begun anew with each pipe). The rest by the planted faults. The mutant of G14 that never gives up spun for two minutes and was ended by its PID
- 2026-12-26 · phase 7 · The check: the half alone 8 s with `work_check.py --phase 7`, 349 passed; NOT RUN HERE: 8 tests of the Credential Manager and the other `Runner` classes
- 2026-12-26 · phase 7 · `planted.py --phase 7` on bbeb746fa: F18 to F24 found in 16 s. F18 names the new test alone, for the draft's `A_pipe_of_another_owner_is_passed_over` skips unless elevated
- 2026-12-26 · phase 7 · `before_push.sh win32ui` did not build at first: CA1001, the test clock owns a semaphore. Mended by making it disposable; then 355 passed, 24 skipped, and the known red of item 5 alone. Handed off before phase 8, for the context is near its budget: phase 8 gets a session of its own
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 8 · With the old behaviour behind the new signatures 12 cases were red: N20 to N22, N26, G22, G40 and what belongs to them. G32 was red then for a fault of the test alone (a scripted server takes one connection); with two servers it is seen red by F27. What was green at once was seen red against a broken clause: N23 (a thread of the pool), N25 (the mapping, the token of a connect, the token of a window's owner), and an exchange that fails and keeps its turn
- 2026-12-26 · phase 8 · N24 has two rows, the exchange over the turn too, and its control runs in the same test. `PageantTurn` returns the task of the thread itself, so the stream's `ObserveLater` sees what a late exchange throws
- 2026-12-26 · phase 8 · Not held by a test: that a caller who cancels in the moment after its exchange has ended does not mark the next one's as left behind (`_holder != turn` in `LeaveBehind`). The moment lies between two statements; `The_turn_survives_callers_that_leave_at_any_moment` lets a refusal pass, so it would not see it. A reviewer who breaks clauses may begin there
- 2026-12-26 · phase 8 · `RunnerPageantTests.A_question_left_open_holds_up_the_window_and_not_the_pipe` asks the real window with a turn of its own: over the shared one it would wait for the login's turn and prove nothing of the window. Unproved until push 2, like every runner test that this phase touched
- 2026-12-26 · phase 8 · The check: the half alone 8 s, 367 passed, `work_check.py --phase 8` green; NOT RUN HERE: 8 tests of the Credential Manager and the other `Runner` classes. Then 16 runs of the half, four at a time, all green
- 2026-12-26 · phase 8 · F25 to F29 found on a8f92af8d, in one build with five trial faults that are not kept: 78 s together
- 2026-12-26 · phase 8 · `before_push.sh win32ui` on a8f92af8d: the real Win32UI project builds at once, 373 passed, 24 skipped, and the known red of item 5 alone. Its build took 235 s this time. Handed off here, as `## Sessions` says
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 9 · P8 was red first in 16 cases (constructor, `SSH_AUTH_SOCK`, `IdentityAgent`, `ForwardAgent`), then green: a part of a pipe's name that is just `.` or `..` is refused. That exact parts are enough was tried on 19,530 names of up to six characters of `.`, space, both slashes and a letter, each through Windows' own path resolution twice: none without such a part leaves the pipes
- 2026-12-26 · phase 9 · Pageant's file is as its source of 0.85 writes it: one line, quoted, with forward slashes, and it is emptied when Pageant ends. The core tests of G46 and G48 have that text
- 2026-12-26 · phase 9 · All tests of the half were green at once and were seen red against a broken clause: a window kept from the connect (both of G11), a request without an answer that is no `IOException` (G24, N28), a connector that serves one connect (G32, G39, G44, G49)
- 2026-12-26 · phase 9 · New shared helpers: `V/ScriptedPageant.cs` with `PeerLogin`, and `PeerTunnel` in `Darkraise.Remote.Testing`, which was a private class of `SshJumpRouteTests`. A README section may have two samples now, each held to its test
- 2026-12-26 · phase 9 · Six runner tests are new, seven cases, and none has run anywhere yet; the floors of the two steps rose to 2 and 27. F30 in `planted.md` names the tests of G52 and not those of N27, one of which, on names that only hold dots, rightly stays green
- 2026-12-26 · phase 9 · Core's README does not yet say what rule 36 asks of both READMEs, that nobody checks the owner of an `IdentityAgent` pipe and that `PageantConnector` does: shared text, phase 12
- 2026-12-26 · phase 9 · Noticed, not explained: `LimitedProgramTests.A_program_that_hangs_is_ended_by_its_limit` was red in two of three whole checks, 10.2 s, then green in the third with nothing changed. It is core's, of an earlier part, and this phase does not touch it or its helper. Green alone, green in a run of all core tests without the half beside them, and 176 runs of its command `timeout -k 2 0.2 sleep …` outside the tests ended within 0.3 s, up to 12 at once. The test stays as it is
- 2026-12-26 · phase 9 · The check: 59, 48 and then about 50 s, the third green, 5,904 and 375 passed, `work_check.py --phase 9` green; NOT RUN HERE: 8 tests of the Credential Manager and the other `Runner` classes
- 2026-12-26 · phase 9 · `before_push.sh` on b4d9ca931: the real Win32UI project 381 passed, 31 skipped, and the known red of item 5 alone. Core's guards had one red of this branch's, `CoreTestsPartsTests` for the part `remote`: the helper of phase 4 used `LibraryImport`, whose generator that guard does not run. It uses `DllImport` now, the guard is unchanged; then 136 of 136 passed, and the 42 tests of `SftpTreeDownloadProblemTests` too
- 2026-12-26 · phase 9 · Push 2 of 5: 3cd15b2f7, run 51922391618, in progress when the session ended. The first `windows=true` dispatch, run 51922390670, on the same commit. Both are unread: the first phase that finds them ended reads them
- 2026-12-26 · phase 9 · `## Sessions` names each session by its number now, as they were in fact: phases 6, 7 and 8 had one each
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 10 · V9 was red first, then green: an application with `:target=` in it, in any case, is refused. It has a test of its own, since `work_check.py` takes no draft test for a new one. What was green at once was seen red against a broken clause: N32 (a list that compares the case of the application), N33 (`set` and `remove` with the name as it is), N34 (no `finally` around the clearing). For N34 `CredentialVault.TakeSecret` takes the way to make the secret as an argument in the test alone
- 2026-12-26 · phase 10 · Nine tests in `CredentialManagerTests` answer for the rows `vault 10` and N29, N31 and N32, each with its control. None has run anywhere: push 3 runs them first. Two rest on a guess: that Windows takes a password of a server (type 2) under `application/domain`, as `cmdkey` does with `TERMSRV/host`, and a name with `:target=` in it behind the slash. No stand-in shows V14, V25 and N31, what Windows itself keeps, so those have no `fake` test beside them. The floor of the runner step rose from 27 to 36
- 2026-12-26 · phase 10 · K9 and K10 are in the README: delete it there and change it in the application, and `Escape(name, 512)`; K11 was there. K14, a sentence in `IRemoteSecretStore`, is phase 11's
- 2026-12-26 · phase 10 · The check: the half alone 9 s, later 31 and 29 s beside other work, 380 passed, `work_check.py --phase 10` green; NOT RUN HERE: 17 tests of the Credential Manager and the other `Runner` classes. `planted.py --phase 10` on c991c0889: F31 to F42 found in 21 s
- 2026-12-26 · phase 10 · Push 2, run 51922391618, read: ended after 9.8 minutes, no queue, all green but one test in `remote-windows (check)`. Shown by it for the first time: `remote`, `framework-aot (others)` and `framework-agree`; the seven new cases of phase 9 but one; `A_question_left_open_…`; `Windows_finds_an_entry_without_the_LegacyGeneric_…`; `RunnerPortTests` without `fParity`; and `A_folder_that_may_not_be_listed_…`, so its cause was `SeBackupPrivilege`. `LimitedProgramTests` was green in both runs
- 2026-12-26 · phase 10 · The red one is `RunnerPageantTests.A_login_behind_a_question_of_Pageant_goes_on_with_its_next_method`, in the push run and in the dispatch alike, at its second start: the pipe of the Pageant that had just ended was still listed. It is the one place where a start follows an end at once; the start of the next test, some milliseconds later, found none both times. Not reproduced here in 51 trials with a pipe of our own, whose name was gone with its process, also while a client had it open, so no handle of ours holds it. Believed, not proved: Windows takes a moment longer with a Pageant that is ended at its question. `RunningPageant.StartAsync` now waits up to 5 s for the name to go, in place of failing at once, and then fails with the pipes and the processes: a Pageant that stays fails it as before, and no assertion of a test and no limit changed. Unproved until push 3
- 2026-12-26 · phase 10 · Noticed: `framework-aot (others)` took 401 s of its 480 s to publish, which is 10.7 of 8 minutes at 1.6 times; its job comes to 14.9 of 15. It is not the Remote half's native build, which took 158 s at most, but A9 asks for every job, so Verify looks at it again
- 2026-12-26 · phase 10 · Noticed: `remote-check.sh` leaves a case with `:` in its arguments out of the names it prints as not run; `work_check.py` counts right
- 2026-12-26 · phase 10 · The `windows=true` dispatch, run 51922390670, had not ended: its job `windows` is unread. Its `remote-windows (check)` has the same one red
- 2026-12-26 · phase 10 · `before_push.sh win32ui`: the real Win32UI project did not build at first (CA2201, a test that threw an `OutOfMemoryException`; another type now), then 386 passed, 40 skipped, and the known red of item 5 alone. Handed off here, as `## Sessions` says
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 11 · `LoginSecrets` is 89 lines and leaves out nothing of rules 27 to 31. It fits because `KeepAsync` lets out what the store throws and the sample `secret-login-use` catches it, and because the three questions to the user stand in a class of the application, `LoginDialogs`, which the README describes. The section has three blocks now, two with a heading of their own; the passphrase is the third
- 2026-12-26 · phase 11 · A refused stored password leaves the store as soon as another is known to be right and the user has answered, also when they want the new one kept: a write that fails then leaves nothing refused behind (K2). `KeepAsync` takes the connect's options beside `Info`, for a connection names neither its host nor its user in public
- 2026-12-26 · phase 11 · One clause more than rule 28: what was typed at the last of `MaxAttempts` and was never found right counts as refused at the next first question, so a login that failed does not send it once more. It shows only when one object serves another connect
- 2026-12-26 · phase 11 · Changed tests of the draft: `SecretStoreSampleTests` no longer demands that the password is cleared when the session begins, because rule 30 keeps it as long as the object; it demands that all are cleared once the object is gone, and `Every_password_is_cleared_with_the_object_that_holds_it` that they are held until then
- 2026-12-26 · phase 11 · `SshServerPeer` got two options, `NewPassword` (the password has expired) and `Code` (a second prompt), both off unless set. V37's advice and V39's way with a proxy are code of the tests alone, as the README has them in words
- 2026-12-26 · phase 11 · The new tests were green at once with the new sample and were not run against the old one, whose shape they do not fit. Each clause was then broken: F43 to F46 and eight trial faults that are not kept (the last attempt of a jump host, the clearing by `Dispose` and of a late answer, the passphrase's first attempt and its escaped name, a typed password after a failed login, a second factor, the removal from the store), all found in 93 s. Not broken: V37 and V39, whose clauses are the tests' own code, and the catches around the store (V31, N38, a path that is too long)
- 2026-12-26 · phase 11 · The check: 59 s, all of the module's tests and 380 of the half passed, 40 skipped, `work_check.py --phase 11` green; NOT RUN HERE: 17 tests of the Credential Manager and the other `Runner` classes
- 2026-12-26 · phase 11 · The `windows=true` dispatch, run 51922390670, had not ended: its job `windows` was at its core tests and is unread
- 2026-12-26 · phase 11 · `before_push.sh` on the first commit of the phase: the real Win32UI project 386 passed, 40 skipped, and the known red of item 5 alone. Core's guards had one red of this phase's, `CoreTestsPartsTests` for the part `remote`, which has no test class of `Remote/Ssh`: `ReconnectHost` stands in a file of its own now, which the part lists, and the sample's tests write their own encrypted key file. The guard is unchanged. It reads the sources from the disk, so the program that was built already showed it green, 6 of 6, and the other guards after it; the real core test project was not built again after the mend, the quick one was: 5,935 and 380 passed in 50 s
- 2026-12-26 · phase 11 · Push 3 of 5: 2fd552fb1, run 51927569376, in progress when the session ended and unread, as the dispatch 51922390670 is: phase 12 reads both. Handed off here, as `## Sessions` says
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 12 · Part 9 is in this branch since it was cut (b126880bf, the head of `feat/remote-legacy`): nothing to merge, and `bases.txt` has it
- 2026-12-26 · phase 12 · "Documents" point by point: the README of Win32UI, `CHANGELOG.md`, `commands.md`, `ci.md`, the row of the interface, "Keeping secrets" and the sentence of K14 were there since phases 2 to 11. New: core's README ("On Windows", the owner of a pipe, S6, the serial port in the failure model), both guides of the folders, a line of `projects.md`, gate 19 with its two tool tests, §4.2 of the spec. Every word of gate 19 on SHA-1 and CBC stands. The programme's `design.md` had its row already and is unchanged
- 2026-12-26 · phase 12 · Of the sentences of the Win32UI README only some were held against the code once more (limits, the names of an application, the empty list of ports, the text of Pageant's refusal); the others rest on the tests of phases 4 to 11
- 2026-12-26 · phase 12 · The check: green, 5,935 and 380 passed, `work_check.py --phase 12` green, but 75 s, with 8 s of the queue's wait in it, and 99 s when it was run once more for its time alone, with 2 s. Over the 60 s of A9. The module's own compile took its usual 32 s and nothing that is compiled had changed since phase 11 (50 to 59 s); builds of other sessions and a long Python job ran beside it. Believed, not proved: that load. Verify measures it on a quieter PC. NOT RUN HERE: 17 tests of the Credential Manager and the other `Runner` classes
- 2026-12-26 · phase 12 · `gitbash_tests.py test_guides test_remote_gates_acceptance test_remote_test_servers_qa_acceptance`: 85 run, 4 skipped, green. `planted.md` gives phase 12 no fault
- 2026-12-26 · phase 12 · `before_push.sh` on 59dac3d81, both real projects built: Win32UI 386 passed, 40 skipped and the known red of item 5 alone; core's guards 136 of 136
- 2026-12-26 · phase 12 · The first `windows=true` dispatch, run 51922390670 on 3cd15b2f7, read: in its job `windows` 3 tests of core and 12 of Win32UI are red, none of them of Remote. This part changes neither these tests nor what they test (`git diff b126880bf 3cd15b2f7`). Four TIFF metadata and three `ClipTimeline` tests are red on this PC too; four look for the repository by the path of the source, which a CI build replaces; one is the known red of item 5; the locked folder of `AnimCorpusIndexTests` could be listed, as in phase 4; why the two AVIF licence tests are red there is not known, for they are green here. The green run 51815375816 was on an imaging branch, not a base of this one, that has `0d4de5727` (TIFF), `bf1ff3f4d` (the path) and the sweep's rows for `ClipTimeline`. No run of this branch's base shows the same, so by the Gates' own words the proof is by reading alone: item 6 of `deferred.md`
- 2026-12-26 · phase 12 · Push 3, run 51927569376, waited 15 minutes in GitHub's queue and had begun with two of its jobs: unread, so the nine tests of phase 10 have not been seen anywhere. Push 4 takes its place, holds the same tests, and cancels it
- 2026-12-26 · phase 12 · Push 4 of 5: 9660c5a1e, run 51929437972, pending when the session ended, for GitHub's queue is long today; run 51927569376 of push 3 is cancelled by it. The second and last `windows=true` dispatch: run 51929442124, same commit, queued. Both unread. The approved `windows=true` dispatches are used up. All phases are built: Verify is next
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · Verify · Five reviewers and a judge: no Blocker or High, 6 Medium mended in e334e7daf, 17 Low found, of which S-F4 went with the mend of S-F2; the list is `evidence/verify-findings.md`, by the ids that the report uses
- 2026-12-26 · Verify · `KeepAsync` still removes a refused password before it writes the new one, against the judge's first mend, for the reason of phase 11: a write that fails leaves nothing refused behind. The judge agreed
- 2026-12-26 · Verify · `new limit` of `Runner tests (agent off)` and `Runner tests`: 5 minutes each, where there was only the job's 15. A Pageant that outlives the test program holds the pipe of `tee`, so the step would have waited for the job's end and lost its logs. Nothing was raised
- 2026-12-26 · Verify · F45 names a new test: a typed password that was refused is dropped now before the clause that F45 breaks, so the old test, which is unchanged and green, no longer reaches it. The judge: it asks no less
- 2026-12-26 · Verify · `SshServerPeer` got `PasswordTries`, behind which the server names the method `password` no more. `SerialHardwareTests` sends its 20,000 bytes only with `DARKRAISE_SERIAL_LOOP=1`, for a console that echoes looks like TX tied to RX
- 2026-12-26 · Verify · Items 1 and 3 of `deferred.md` are of the kind `your check` now, by the judge: nothing is left to build
- 2026-12-26 · Verify · The ten clauses of A1, `evidence/verify_clauses.py`, on e334e7daf: rules 5, 14 (two), 15, 16, 28, 29, 30, 33 and 35, each found, 44 s. `planted.py` on the same commit: 46 of 46 found in 190 s
- 2026-12-26 · Verify · The nine tests of phase 10 have run for the first time, in `remote-windows (native)` of the dispatch 51929442124 on 9660c5a1e: seven green, and red just the two that the Log of phase 10 calls a guess. Windows takes a name `a:target=b` and does not list it, so the store now refuses `:target=` in the name of a secret as in that of an application, by phase 10's own rule for a name that Windows changes; rule 23, the README and the documents say so, and the name left the vault test for a `fake` one of its own, seen red first. Windows refuses a password of a server under `application/domain` (error 87), so a test cannot put one beside the entries of its own store: that half of the test asks the vault now, over the name of a server alone, and is a test of its own; the floor of `Runner tests` rose from 36 to 37. Unproved until push 5
- 2026-12-26 · Verify · S-F5 went with that change of the README's sentence
- 2026-12-26 · Verify · `before_push.sh` on 67c84cb9c, both real projects built: Win32UI 387 passed, 41 skipped and the known red of item 5 alone; core's guards 136 of 136
- 2026-12-26 · Verify · Push 5 of 5: a02598756. Push 4 (run 51929437972) had waited 65 minutes in GitHub's queue and none of its jobs had begun; it is cancelled by this one. The leg `check` of the dispatch 51929442124 was waited for beside other work for 30 minutes and had not begun either, so the mend of `RunningPageant.StartAsync` was still unseen when the last push went out. Use 1 of 2 of the `rest=true` dispatch, on the same commit
- 2026-12-26 · Verify · Push 5, run 51936452950 on a02598756: both legs of `remote-windows` green after 3.1 and 3.9 minutes, the runner tests 2 and 37 passed, none skipped; so the mend of `RunningPageant.StartAsync`, the nine vault tests and the new one of a server's password are proved. The nine Linux jobs waited 30.2 minutes for a runner, none began, and `ci-wait.sh` cancelled the run by the owner's rule: item 7 of `deferred.md`
- 2026-12-26 · Verify · The second `windows=true` dispatch, run 51929442124 on 9660c5a1e, read: its job `windows` has the 15 reds of items 5 and 6 and no other; its `remote-windows` the two vault tests that 67c84cb9c mends. It ended as cancelled at 18:15, by no command of this run
- 2026-12-26 · Verify · F31 to F42 again on a02598756, 42 s, all found; the whole local check there 55 s
- 2026-12-26 · Verify · The report is `verify.md`. The `rest=true` dispatch, run 51936460258 on a02598756, was still queued after 33 minutes and is left to be read later
