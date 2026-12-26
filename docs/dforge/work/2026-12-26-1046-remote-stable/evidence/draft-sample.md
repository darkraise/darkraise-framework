# Reader: the sample app of the draft (ask 19, R25)

Read in code unless "(paper)" stands there. `Sc` = draft `samples/Darkraise.Remote.Sample/Scenarios.cs`, `W` = today's `.github/workflows/portable-tests.yml`, RST = draft `RemoteSampleTests`. Rules are those of the old contract, section (b). R25 is spec line 173.

## 1. What it is

Bytes: csproj 782, `Program.cs` 2,285, `SampleArguments.cs` 4,764, `Scenarios.cs` 22,118, README 6,192; RST 11,464; `sample.py` 8,994; its tests 17,868.

`darkraise-remote-sample --host H --user U --key FILE [--port 22] [--known-hosts FILE] [--inner 127.0.0.1:22]`, password in `DARKRAISE_REMOTE_SAMPLE_PASSWORD`. A self-check of eleven scenarios, not a client: nobody is asked anything. Each scenario has 30 s and its own connections, and runs whatever failed before. Lines `ok N`, `skip N: why`, `FAIL N: why`, then `10 scenarios passed, 1 skipped` (exit 0) or `1 scenarios failed` (1). Wrong arguments: reason and usage on stderr, exit 2, no connection.

| Scenario | Does and checks |
|---|---|
| known-host | key file, `--known-hosts`; no question, method `publickey`, no legacy algorithm, `id -un` |
| new-host | empty file, `AcceptAndRemember`, two connects; one question, `Unknown` |
| refused-host-key | own public key stored as the host's, `Reject`; question `Changed`, `RemoteHostKeyException`, never `Authentication` in `Progress` |
| password, keyboard-interactive, agent | one login by that method alone; `Info.AuthenticationMethod`, `id -un` |
| command | `echo out; echo err >&2; exit 7`; 300,000 bytes through `cat` |
| shell | 100x30, resized to 120x40, `stty size`, exit 3 |
| sftp | directory in `/tmp` (0700), 1 MiB from a stream, attributes, rename, list, download, delete |
| forward | local forward from port 0 to `--inner`; `SSH-2.0-` comes; `Stopped` |
| jump | over the open first connection to `--inner`; second `Closed` faults when the first is disposed |

Skips: no password; no agent or key not in it; the server lacks the method.

## 2. Against today's code

**By reading, every call of the module in the three source files fits today's signatures**, RST fits its helpers, and the csproj and slnx hunks still apply. What breaks:

- **S-1 High. The CI job would never run.** It has `if: inputs.remote && inputs.only == ''`; a push to `feat/remote*` passes `only: remote` (`ci.yml:1320`). The run is green without it. Mend: a step in the job `remote` (section 6).
- Its pins are red: "Remove the image's .NET" is `mv` today (W:1434), so `RemoteSampleJobTests.test_its_steps_and_their_bounds` fails; `test_remote_ci_scope.py:18,120,131` and `docs/guides/ci.md:9` ("nine jobs") were not changed.
- **S-2 Medium. Package C3 breaks the sample** (`api-changes.md`, paper; none is in the code yet). Change 28: `Output`/`Error` become `StandardOutput`/`StandardError` (Sc:163, 164, 372). Q1, owner said yes: a `Changed` key is refused without a question, so Sc:100 fails. Q2, owner said yes: the verifier is a constructor argument (Sc:358-364). Mend: write the sample after C3; check `SshHostKeyException.Status`, not the questions.
- The CLAUDE.md hunk has no place now: `docs/guides/commands.md:42-43`, `docs/guides/projects.md:33`, `docs/guides/ci.md:9,11`, `CLAUDE.md:169`.
- Low: `CallSiteCensusTests.cs:144` (run by hand) lists linked files; the three new ones are missing.
- Rule 29 (PAM in the images) is done. `NoWarn DRREMOTE001` goes with C4.

## 3. What nobody should copy

- **S-3 High. The prompt accepts blindly** (Sc:446-457): `AcceptAndRemember` for any status, `Changed` and a `CertificateProblem` too. The contract asked for it. Mend, as `KnownHostsVerifier.cs:62-66` documents: accept only `{ Status: HostKeyStatus.Unknown, CertificateProblem: null }`.
- **S-4 Medium. A key that the server refuses is sent 8 times in a row** (7 scenarios, the clean-up at Sc:212; 9 with the agent), a wrong password twice (password, keyboard-interactive). Servers count these against the address. Cause: rule 21. Mend: when `known-host` fails to log in, the others are `skip N: known-host failed`; no second method sends a refused password.
- **S-5 Medium. The password answers every prompt of the server** (Sc:127-134), echoing ones and a second factor too; only a comment warns. Mend: answer one prompt without `Echo`, else null.
- **S-6 Medium. Ctrl+C is not handled** (`Program.cs:22-41`): the directory stays on the server and the temporary folder here. Mend: `Console.CancelKeyPress` cancels a token.
- S-7 Low. `cat` (Sc:167-174): if it ends early, `WriteAsync` throws, `echo` is never awaited and the status is lost. Mend: catch `SshChannelException` there (`api-changes.md` 35).
- S-8 Low. A new verifier for each connect (Sc:354); the module's README: "Make one verifier for all connections". `ReadOnlyFiles = []` (Sc:67, 90) drops the administrator's `@revoked` lines.
- S-9 Low. `RemoveAsync` swallows its failure (Sc:391): print the directory that stayed.
- S-10 Low. Agent: the comment "does not say so" (Sc:324) is untrue now (`WhyNotTried`); `Refused` and `Malformed` are reported as "no agent answers" (Sc:333): skip for `Reason: Unavailable` alone. The limit of 30 s equals the default `ConnectTimeout`, so the message is a race: set 10 s. The `LegacyAlgorithms` check is empty without `Legacy`.

Good: tokens in every call, `await using`, no password on the command line, `RemoteText.Escape` for server text.

## 4. Public features it does not show

The contract leaves out Telnet and is silent on the rest.

**S-11 High for the plan. Three papers count on an app that this is not.** Part 9 `deferred.md` 1: whoever has a real old device connects "with part 11's sample app"; the sample has no `Legacy` and needs a POSIX shell. Part 10 `deferred.md` 2: part 11 "builds an application that uses" its login class; 3: the sample is "the easy way to look" at Pageant and security keys. And whoever has a key with a passphrase, or only an agent or a password, cannot use it (`--key` is required; Sc:349, 356 have no passphrase callback). Mend: the scenarios become the command `check`, beside a small `connect <host>`.

| Feature | Advice |
|---|---|
| `connect`: `SshHostResolver` (ssh_config, jump hosts), console questions for host key, passphrase, password, prompts; `Legacy` after a yes (`LegacyWouldHelp`); one shell | **add**: what an application is, and S-11 |
| Legacy, ssh_config in `check` | **add** `--legacy` (then `dropbear-2013.60` runs too) and a temporary file with one `Host` |
| Reconnect | **add** a scenario: own `ConnectionRoute` over `ConnectionRoute.Direct` whose stream it cuts |
| Jump host | **change**: the README's first way is `new SshJumpRoute(SshConnectionOptions)` |
| Certificates, PuTTY files | a README line: `--key` takes a `.ppk`, and `<key>-cert.pub` is found |
| Security keys | `SecurityKeyWait` prints a line in `connect`; no check |
| Remote and dynamic forwards, agent forwarding, trees, resume, proxies | leave out: README samples and behaviour tests |
| Telnet, raw TCP | leave out: no such server on CI |
| Serial, Pageant, secret store | leave out: Win32UI is Windows only, its reference ends the Linux build. Part 10's `deferred.md` 2 and 3 then need another answer: **planner or owner** |

## 5. Flows and their tests

"CI" = only `sample.py` at real servers, never run yet. "Program" = the JIT build as a process.

| Flow | Test (level) |
|---|---|
| Arguments: all; defaults; 26 wrong lines | RST.`Parse_EveryOption_IsKept`, `Parse_TheRequiredOptions_TakesTheDefaults`, `Parse_AWrongCommandLine_SaysWhyAndRepeatsNoArgument` (unit) |
| Usage error, exit 2 | RST.`Run_WithAUsageError_ConnectsToNothing` (program) |
| Server not reached: exit 1, 11 lines, no password, temporary folders gone | RST.`Run_AgainstAClosedPort_ReportsEveryScenario` (program) |
| No password: two skips | RST.`Scenario_WithoutAPassword_IsSkippedBeforeItConnects` (unit) |
| Server text forges no line | RST.`ScenarioFailure_ShowsOneLineOfWhatWasRead` (unit) |
| Project settings | RST.`Project_IsAPlainNativeAotHost` (unit) |
| Eleven scenarios `ok`, exit 0; method not offered | CI (real server) |
| Method named but nothing asked (Sc:142); password not offered | no test |
| Key not in the agent; agent refuses or talks nonsense | no test |
| Longer than 30 s; Ctrl+C | no test |
| Key file missing, damaged, with passphrase; no home directory | no test |
| `--known-hosts` lacks the host or has another key | no test |
| Login refused (key, password) | no test |
| sftp fails half way; directory of another; clean-up fails | no test |
| Forward or jump refused; `--inner` wrong | no test |
| Output over 1 MiB; wrong status or bytes | no test |

**S-12 Medium.** No scenario meets a scripted peer, so no failure after the connect is shown and the first real run is on CI. Mend: link `Scenarios.cs` and `SampleArguments.cs` into `tests/Darkraise.Core.Tests/Remote` and `Darkraise.Remote.Dev` (so `tools/remote-check.sh` has them), and run them over loopback with `SshServerPeer.ServeAsync` (`SshServerPeer.cs:100`) and `SftpServerPeer`; both are internal and open to `darkraise-core-tests` only.

`test_remote_sample.py` (16 tests with stubs, 4 need Linux) holds the runner alone.

## 6. `sample.py` and CI

`sample.py --servers FILE --sample BINARY [--summary FILE]` starts `ssh-agent` and `ssh-add`, then the binary once a server, one after another (180 s each), each with its own `known_hosts`; not at profile `legacy`. Red: exit not 0, a name missing or out of order, a `FAIL`, a skip but Dropbear's keyboard-interactive, the password or a stack trace in the output.

Proves: the native linux-x64 binary does the eleven flows at OpenSSH 10.6, 8.9 and Dropbear 2026.94, on the public API alone, trimmed. Cannot prove: a failure way, Windows, macOS, the old server, a clean `/tmp`. `Remote/Behaviour/*` shows nearly all flows already.

**S-13 Medium. The limits do not fit:** 11 × 30 s and 10 s clean-up are 340 s against 180 a server; 3 × 180 s are 540 against the step's 5 minutes. One hanging server hides the others. Mend: 10 s a scenario, and S-4's early end.

**Place: a step of the job `remote`.** Rule 30's reason (567 of 900 s) is old: the job is at 11.7 of 20 minutes at 1.6 times its time (paper, part 9, push 3), with the library built and the servers up. Estimates: publish about 45 s (the server tests take 43, paper), runs 10 to 30 s; about 14 of 20 at 1.6. A job of its own costs a runner in a queue of up to 20 minutes (paper), a second build and server start.
It needs a publish step behind `Publish the Remote tests` (before the servers start) and a run step behind `Remote tests (linux-x64)`; pins: `RemoteServersTests.ORDER` in `test_workflows.py`, and `test_remote_ci_scope.py:139-170` if the publish sets `DOTNET_TieredPGO` or `RunAnalyzers`. `test-remote` (10.2 of 15 at 1.6) builds the sample too, by the reference in `Darkraise.Tests.csproj`.

By hand on Linux: `dotnet publish samples/Darkraise.Remote.Sample -c Release -r linux-x64 -o DIR` (clang, zlib), `servers.py up` (Docker), `sample.py`. Not from Windows.

## 7. Beside the other samples

`samples/Darkraise.Data.Sample` is the model; the csproj is its copy (`PublishAot`, `IsAotCompatible`, `TreatWarningsAsErrors`, `latest-recommended`). `tests/Darkraise.AotTests` adds `TrimmerRootAssembly` and `InternalsVisibleTo`. All samples are in the slnx, folder `/samples/`.
Departures: arguments in their own file; scenarios go on after a failure; `skip`; a Python runner, not bash in the workflow (W:1337); no Windows run (data sample: `ci.yml:206, 338`); no `strace` check that a usage error connects nowhere.

## Not settled by reading

- That it compiles without an analyzer warning and publishes without an IL warning: one build and one publish on CI.
- Its times, and whether all eleven pass: the first push.

## Not read

Sections (a) and (c) of the contract but for head, packages and decisions; the benchmark half of the draft; bodies of the module's transfers, forwarding and resolver.
