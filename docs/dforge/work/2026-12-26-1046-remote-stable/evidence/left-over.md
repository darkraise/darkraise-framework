# What other parts leave to part 11, and where parts 10 and 12 meet it

`R/` src/Darkraise/Remote. "Today" = 2947c50b7, looked at in code unless "paper". `p10:`, `p12:` = plans/remote-windows, plans/remote-net. API-n = change n of `api-changes.md`.

**State.** Part 9 built its last phase but has no `verify.md`: its findings are not here. Part 10 is a plan alone, reckoned at 10 sessions.

## 1. Left to part 11

| Id | What | From | Today | Recommend |
|---|---|---|---|---|
| L-1 | Four rows `remote.sftp-*` over `DownloadFileAsync`/`UploadFileAsync` with defaults, bar 1.1111 | sftp contract.md:308,326; verify.md "time not measured" | holds: rows.json:1048,1062 has two connect rows alone | take, 18 |
| L-2 | Judge ChaCha20 with 256-bit kernels; README tells NativeAOT's default (128-bit): 1.35 where 1.5 was asked, cipher alone | design.md:131-134 | holds: README:1523 has no ratio | take, 18 |
| L-3 | `KnownHostsVerifier.AsksAboutChangedKeys`, default false; amends spec §4.3 (owner: yes) | design.md:91 | holds: absent | take, 20 |
| L-4 | Verifier a constructor argument of `SshConnectionOptions`; amends §4.3 (owner: yes) | design.md:94 | holds: SshConnectionOptions.cs:49 `(string host, string userName)`, :74 nullable, :204; 19 uses in 10 files | take, 20 |
| L-5 | API-28 to 34: `SshCommandResult.StandardOutput/StandardError`; `ProxyCredentialsRequest`; nullable `RemoteTimeoutException.Phase`; endpoint = target when a proxy could not reach it; public constructor of `RemoteAuthenticationException`; no default body of `GetKnownKeyTypesAsync`; `KnownHostsWriteFailure.Failure` | list D | all hold: SshCommandResult.cs:33,36; Socks5Route.cs:74, HttpConnectRoute.cs:73; RemoteTimeoutException.cs:17; ProxyAnswer.cs:53; RemoteAuthenticationException.cs:16; IHostKeyVerifier.cs:60 | take, 20: most are breaks later |
| L-6 | API-35 (the sorting sample survives an early end), 36 to 45 (documentation) | list D | hold, by a search for their words; `KeepAliveInterval` of 45 is done | take, 20 |
| L-7 | The question about a host does not say that it signed with SHA-1 | legacy deferred.md 3 | holds: HostKeyContext.cs has no algorithm; made at SshTransportReceiver.cs:396 | take, 20: `SshSignatureAlgorithm? SignatureAlgorithm { get; init; }`, null when not known |
| L-8 | `Info` of a jump host cannot be reached; p10's rule 29 guesses around it | legacy deferred.md 4 | holds | later, additive; tell the owner that two parts worked around it |
| L-9 | Whoever has an old device tries it "with part 11's sample app" | legacy deferred.md 1, plan.md:99 | the draft sample cannot: L-14 | take, 19 |
| L-10 | A login with a real security key: the sample "is the easy way to try it" | certificates deferred.md 3 | cannot: L-14 | take, 19 |
| L-11 | Is a login that keeps its password a public type, or the README class `LoginSecrets` (90 lines)? "decided when part 11 builds an application on it" | p10: contract.md:274, deferred.md 2 | needs part 10 | decide in 11; stays a sample unless the app needs more |
| L-12 | What a person looks at: gpg-agent's window, "no" at Pageant's question, a touch in Windows' agent, an entry edited in the Control Panel | p10: deferred.md 3 | the draft sample has no Windows half | take, 19, behind part 10 |
| L-13 | `test-remote` has least room: 10.2 of 15 min at 1.6 times | legacy deferred.md 5 | holds (paper) | a bound for 11's tests; no limit goes up (owner) |

Moot: exemptions of `SftpFileStream` (in RemoteSurfaceRules.cs); room of `framework-aot (others)`; part 8's unpushed mend. Later: rare IPv6 forms, an agent's expired certificates. The landing's: start gate red for two guides, `master` ahead.

**L-14 High (19).** Parts 8, 9 and 10 lean on the sample for what a person tries, and the owner accepted the gaps of 8 and 9 on that. The draft is a self-check for CI: `--host --user --key` required, a key file without a passphrase, the host already in `known_hosts`, a POSIX shell, no profile, nobody asked (draft SampleArguments.cs, sample README.md). Mend: a second mode, `connect`, that asks (host key, passphrase, password, prompts), takes `--legacy` and `--agent`, prints `Info`, opens a shell. The self-check stays for CI.

**L-15 Medium (20).** Owner questions of the reports that freeze with the promise, no answer found: `Overwrite = true` (SftpTransferOptions.cs:21; API Q3: keep); an upload changes the file's owner; `SftpClient` has no interface; `RemoteException` is an `IOException`; system `known_hosts` read on Unix alone; a forwarded agent only lists and signs; an unknown keyword stops `ssh_config`; `StrictHostKeyChecking no` = `accept-new`; a loss in place of a password's answer ends reconnecting; Telnet without opt-in. Mend: ONE question, "all as built?", recommended yes, before the unmarking.

## 2. The old plan

1. Nine rows (four SFTP, keystroke, channels, three rekeying), the sample, its runner and job `remote-sample`.
2. Five readers over the public surface, one fixer; "only when parts 5 to 10 are built".
3. The marking goes in one commit (core, Windows half, tests, gate 19, README); then documents, *Compatibility*, CHANGELOG.
4. The kept benchmark run, fuzz campaigns, Windows suite.

For the owner:
- D2 "R7(a) for ChaCha20 is judged with 256-bit kernels. … the README says so." **Yes**, and measure both builds: users, and the sample, publish with the defaults.
- D4 "`[Experimental]` goes, although no application has used the API yet. Until the next minor release a rename costs nothing." **Yes**, behind sample and review. The true limit is the tag 2.0.0: VersionPrefix is 2.0.0, the last tag v1.0.1, so no release has held the module.
- D5 "`Modern` may change in a patch release." **Yes**, but only a broken algorithm leaves, the changelog names it and a list of one's own still reaches it.

**L-16 Medium.** Phase 4 dispatches `nightly.yml` on the branch, 61 minutes a target. Parts 8, 9, 10 and 12 put gates 4, 6 and 13 once on the programme's LAST branch, part 12's, and that nightly is the owner's alone (p12: deferred.md 16). Mend: none in part 11; its report says that the unmarking voids the ledgers of all 14 Remote stores.
**L-17 Low.** The words the marking table edits in the root `CLAUDE.md` stand in `R/CLAUDE.md:7` now.

## 3. Part 10

Public types (paper; `ct` = `CancellationToken cancellationToken = default`; the first in `Darkraise.Remote`, the others in `Darkraise.Win32UI.Remote`):

```csharp
public interface IRemoteSecretStore
{ ValueTask<RemoteSecret?> GetAsync(string name, ct);  ValueTask SetAsync(string name, RemoteSecret secret, ct);
  ValueTask<bool> RemoveAsync(string name, ct);  ValueTask<IReadOnlyList<string>> GetNamesAsync(ct); }
public sealed class WindowsSecretStore : IRemoteSecretStore
{ WindowsSecretStore(string application); string Application; static int MaxSecretLength; }  // 2,560
public sealed class PageantConnector : SshAgentConnector { PageantConnector(); }
public enum SerialParity { None, Odd, Even, Mark, Space }
public enum SerialStopBits { One, OnePointFive, Two }
public enum SerialFlowControl { None, RtsCts, XonXoff, DsrDtr }
public sealed class SerialTerminalOptions  // all settable
{ SerialTerminalOptions(string portName); string PortName; int BaudRate = 9600; int DataBits = 8; SerialParity Parity;
  SerialStopBits StopBits; SerialFlowControl FlowControl; bool DtrActive = true; bool RtsActive = true; ISimpleLogger? Logger; }
public sealed class SerialTerminal : ITerminalChannel
{ static IReadOnlyList<string> GetPortNames(); static Task<SerialTerminal> OpenAsync(SerialTerminalOptions options, ct);
  string PortName; ValueTask SetDtrAsync(bool active, ct); ValueTask SetRtsAsync(bool active, ct); }
```

- **L-18 Medium** `IRemoteSecretStore`: one implementation, no caller in the module, and it can grow only by members with a body. Rule on it with L-11; keep it if the sample uses it.
- **L-19 Low** names ignore case (rule 22): `Bob` and `bob` of one host share an entry, so one's password goes to the other (p10 documents it). Mend: the sample escapes capitals.
- **L-20 Low** two sessions of a connection that forward two `new PageantConnector()` at once throw (`ReferenceEquals`, SshAgentForwarder.cs:70); so do two `SshAgentConnector.NamedPipe("x")`. Mend: compare by value; additive.
- **L-21 Low** no time limit for an open, which a Bluetooth port can hold for seconds; Telnet and TCP have `ConnectTimeout`. Say so.

**Files both change:** core README (*Keeping secrets*, *On Windows*), `R/CLAUDE.md`, README and CLAUDE.md of Win32UI, gate 19 with `test_remote_gates_acceptance.py` and `test_remote_test_servers_qa_acceptance.py` (same words), the spec (§4.2; part 11 §4.3), design.md, CHANGELOG, `docs/guides/{ci,commands,projects}.md`, `portable-tests.yml` (job `remote-windows`) with `test_workflows.py` and `test_remote_ci_scope.py`.

**Only after part 10:**
- Unmark the half: 18 .cs in its draft, about three more to come, `IRemoteSecretStore.cs`, the Win32UI README, `NoWarn` of `Darkraise.Win32UI.Tests` and the new `Darkraise.Win32UI.Remote.Dev`; `RemoteMarkingTests.Each_type_is_marked_experimental_with_the_modules_id` turns round. Core today: 355 marked .cs, `NoWarn` in 8 test projects.
- Review the half's API; carry L-4 into its samples and tests. L-5's request, which names the proxy, is what p10's rule 34 (a proxy's stored password) lacks.
- The sample's Windows half: needs `net10.0-windows` and `Darkraise.Win32UI`; the draft is `net10.0` on core alone. Mend: a second target, run in job `remote-windows`.
- **L-22 Medium:** that half writes to the Credential Manager, which the owner allows no test on this PC (p10: D12, `DARKRAISE_CREDENTIAL_TESTS`). Mend: behind an option of its own; no test here uses it.

**If part 10 is not finished:** there is one worktree, so the two are never built side by side. Only part 9 is needed by: the rows, the sample's core half, list D, the review of core. Put these first; the review of the half, its sample, the marking and the documents come last with `Needs: part 10 closed`. Unmarking core alone would leave part 10's "Marks" rule, its test and gate 19 asking for a mark that core has lost: the unmarking waits.

## 4. Part 12 (paper)

- **Public names:** one new, `RestClientOptions.UseCookies`; none goes; many **Breaking** lines. No source file of `R/`.
- **Expects:** part 11's last commit, merged before its phase 1; part 11's last push run, read with `job_times.py`: it splits `others` unless its publish took under 240 s.
- **Meets in:** `portable-tests.yml` (`framework-*`, floors) and its tests, the fuzz register, CHANGELOG, `docs/guides/{commands,projects,samples}.md`, `src/Darkraise/CLAUDE.md`, `Darkraise.csproj` (`WithoutNet`; old part 11: `Description`, `PackageTags`), root `CLAUDE.md`, design.md.
- **Leave alone:** `tools/remote-check.sh` and `test_remote_check.py` (it makes `tools/module-check.sh` of them), `tests/Darkraise.Core.Tests/Remote/LateFailure.cs` (it moves it), all of `src/Darkraise/{Net,Telegram,Crawling}`.

## 5. Low findings of the reports

| Finding | Ask | Today |
|---|---|---|
| certificates F11: README says `AuthoritySignatures` is `HostKeys` "as well"; with an empty list all count | 20 | open: README:1134 against SshAlgorithms.cs:223; mend a clause |
| F16: a host that showed no certificate is said to have shown "another host certificate" | 20 | open: SshTransportReceiver.cs:352 |
| telnet: 32,000 bytes of variables, one read, 87 MB of answers | 18 | documented; leave |
| all reports: nothing ran on macOS or arm64 | 19, 20 | open: README must not promise them |

Forwarding 1, 4, 8, 11 are mended; 2, 3, 6, 7 and certificates F9, F10, F19 (paper): leave.

## Not settled by reading

- Whether `Darkraise.Win32UI` publishes natively in a console sample in time: one trial.
- Part 9's findings: its `verify.md`.

## Not read

The draft's sources but the sample's arguments, project and README; lists A to C of `api-changes.md`; the readers' notes and flows of p10 and p12 but for a search.
