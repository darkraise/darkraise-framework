# List D and the rules of the stable API (ask 20, R27)

`R/` = `src/Darkraise/Remote/`, `T/` = `tests/Darkraise.Core.Tests/Remote/`, `G/` = `tests/Darkraise.Tests/Remote/Guards/`. Read in code unless "(paper)"; nothing was run.

## 1. List D: no item is done

| No. | Today -> wanted | Advice | What breaks |
|---|---|---|---|
| 28 | `R/Ssh/SshCommandResult.cs:16` `(TerminalExit exit, ReadOnlyMemory<byte> output, ReadOnlyMemory<byte> error, bool isTruncated = false)`, `Output`, `Error` -> `standardOutput`, `standardError`, members likewise | take: `SshCommand` says so | README:32, :626; 19 uses in 8 files of `T/` |
| 29 | `R/Connections/Socks5Route.cs:74`, `HttpConnectRoute.cs:73` `Func<CancellationToken, ValueTask<ProxyCredentials?>>? Credentials` -> `Func<ProxyCredentialsRequest, CancellationToken, ValueTask<ProxyCredentials?>>?`; new `sealed record ProxyCredentialsRequest(RemoteEndpoint Proxy)` | take: the only question without a request | `ProxyCredentialsPrompt.cs:12,52`, `ProxyExchange.cs:124`; 5 test files; README:47, :105 |
| 30 | `R/RemoteTimeoutException.cs:17` `RemotePhase Phase { get; init; }` -> `RemotePhase?` | take: zero is `Resolving`, which nobody said | nothing |
| 31 | `R/Connections/ProxyAnswer.cs:53` `Refused(string reason, bool isTransient = false)` names `proxy` -> `isTransient ? target : proxy` | take: `SshJumpRoute` does so | `HttpConnectRouteAnswerTests.AssertQuotes` (:224), `Socks5RouteAnswerTests.A_refusal_says_why_and_is_known_at_its_code` (:191); README failure model |
| 32 | `R/RemoteAuthenticationException.cs:16` constructor `internal` -> `public` | take: route authors are told to throw it | README ~:1466 |
| 33 | `R/Ssh/Keys/IHostKeyVerifier.cs:60` `GetKnownKeyTypesAsync` has a default body `[]` -> none; doc :51 | take changed: `AnnouncedHostKeys` returns `[]`, naming its types changes the algorithm of all server tests | 5 types lack it: `SshJumpHostTests:81` (pass on), `HostKeyContractTests:13`, `SshFace.cs:104`, `RemoteServer.cs:55`, `RemoteTransportTarget.cs:247`; `HostKeyContractTests.A_verifier_needs_to_judge_a_key_and_nothing_else` pins the default |
| 34 | `R/Ssh/KnownHosts/KnownHostsWriteFailure.cs:16` `(HostKeyContext Context, Exception Exception)` -> `Exception Failure` | take | `KnownHostsVerifierTests.A_key_that_could_not_be_stored_is_accepted_once_and_reported`, `.What_the_callbacks_are_given_checks_its_values_and_copies_its_list`; `SshHostResolverTrustTests:162` |
| 35 | sample `command` (`RemoteReadmeTests:307-319`) and `SshCommand` docs ignore a command that ends early -> `catch (SshChannelException)` | take | sample and README; new test |

36 to 45 are documentation: take all, no test breaks. Open: 36, 37 (the README has the text), 38, 42 and 43 ("Keeping secrets" and `IRemoteSecretStore` are part 10's), 45 (the message on `KeepAliveInterval`, too, names only zero). Half: 39 (names no SSH exception), 41 (`MaxSftpMessageLength` missing in the second paragraph). Wrong today: 40 (D-4), 44 (D-3). New tests: `Completion` after disposal; a disposed secret in the options; an empty `OnlyKeys`.

## 2. Lists A to C: what differs

- 12: `KexNegotiation.NeedsLegacy` (:42) also says no where the system allows no `ssh-rsa`.
- 18: `SftpProgress.BytesTransferred` (:71) counts failed files too, `SftpTreeResult.BytesTransferred` (:47) not. Say so in both docs.
- 13 also refuses included files that others can write to; 22: a disk that ignores case loses nothing now (`SftpProblemKind.NameCollision`).
- 14 to 16, `SerialTerminal` in 26 (README:214): part 10's. 17: the sample's.

## 3. The owner's answers

### Q1 (yes): a changed key is refused unasked

- `R/Ssh/KnownHosts/KnownHostsVerifier.cs`: new `public bool AsksAboutChangedKeys { get; init; }`, default false. `VerifyAsync` :153 refuses when `_prompt is null`, or when the status is `Changed` and the flag is off. The loop of `AskUntilItHoldsAsync` (:257) stops on the same condition and returns `(default, judgement)`, for a host that became known meanwhile.
- `R/Ssh/SshHostResolverTrust.cs`: `Answers.Ask` (:20, :128) goes, `null => Answers.AskAboutNew` (:109). The resolver then never asks about changed keys: say so at `ConfirmHostKey`.
- Docs: verifier :8-9, :17-21, :60-66; README :130-136, :144-150, :987-990; name the way out, `KnownHostsFile.RemoveAsync`. "As OpenSSH does" holds for a key of another type too (its `hostfile.c`).
- These set the flag. `KnownHostsVerifierTests`: `The_prompt_is_told_whether_the_host_is_new_or_shows_another_key`, `A_key_that_is_to_be_remembered_is_trusted_from_then_on`, `A_first_contact_is_asked_about_again_when_the_host_is_known_by_the_time_of_the_answer`, `Of_two_keys_accepted_at_once_for_a_new_host_one_is_asked_about_again`, `An_answer_that_accepts_holds_as_long_as_the_files_say_what_was_shown`. `KnownHostsCertificateTests`: `A_certificate_that_does_not_count_leaves_the_key_and_the_prompt_is_told_why`, `A_line_without_a_marker_names_no_authority`. `ConfiguredHostKeyVerifierTests.The_alias_is_what_a_person_is_asked_about_and_what_is_stored`.
- These change: `SshHostResolverTrustTests.What_becomes_of_a_key_that_is_not_trusted` (first row), `RemoteReadmeTests.A_new_host_is_asked_about_and_a_changed_one_is_refused`, the sample at `SshConnectionCertificateTests:67`. Fuzz `RemoteKnownHostsTarget` (paper) never calls the verifier.

### Q2 (yes): the verifier is a constructor argument

- `R/Ssh/SshConnectionOptions.cs:49` `(string host, string userName)` -> `(string host, string userName, IHostKeyVerifier hostKeyVerifier)`; :74 `IHostKeyVerifier? HostKeyVerifier { get; set; }` -> not nullable, setter stays; :204 `InvalidOperationException` -> `RequireSet(...)` (`ArgumentException`); :317-320 goes; `SshConnection.cs:406` loses `!`. Docs: `SshConnection.cs:122`, `SshJumpRoute.cs:70`, `SshReconnectingConnection.cs:162`, README:39-40.
- 24 constructor calls: README 5; `SshHostResolver.cs:318`; 13 in 8 test files; `new(...)` 5 that a grep misses (`RemoteRows.cs:71`, `SshConnectionCertificateTests:447`, `SshFace.cs:25`, `SshJumpRouteTests:704`, `RemoteServer.cs:46`). 19 initialisers set it: README 5, src 1, tests 13. Samples 0.
- Pinned by `SshConnectionTests.Options_begin_with_their_defaults`, `.A_connect_without_options_or_a_verifier_is_refused`, `SshJumpRouteTests.The_options_of_every_jump_host_are_checked_first`, `SshReconnectingConnectionTests:45`. Only `null!`: `SshConnectionTests:217`, `SshReconnectingConnectionTests:145`.

### Spec 4.3 (`2026-12-07-remote-module-design.md`)

- :350 "is a plain options class: host, port, user name, `HostKeyVerifier`, an ordered list" -> "is an options class, whose constructor takes what has no default: host, user name, `HostKeyVerifier`. The rest are properties: port, an ordered list".
- :367 block: add `GetKnownKeyTypesAsync`, without a body (33).
- :378 "rejects a revoked key without asking, and for an unknown or a changed key asks the application through a prompt callback of its own" -> "rejects without asking a revoked key and, unless the application sets `AsksAboutChangedKeys`, the changed key of a known host; about an unknown key, and with that option a changed one, it asks the application through a prompt callback of its own".
- :390 "`ConnectAsync` with no verifier throws `InvalidOperationException` before any I/O." -> "Options cannot be made without a verifier (`ArgumentNullException`); one set to null later is an `ArgumentException` before any I/O."

### Q3: no answer on paper

`R/Sftp/SftpTransferOptions.cs:21` `Overwrite` is true; false gives `SftpError.FileAlreadyExists`, in a tree `SftpProblemKind.Exists` (README:402, :476). Keep, with the owner's word.

## 4. Rules of the surface

Built: `RemoteSurfaceTests.Faults_OfTheModule_AreNone` (`G/RemoteSurfaceRules.cs`) holds S1 to S11 (README ~:1632), no analyzer. S1 classes sealed, static or abstract, but six root exceptions; S2 `Async` on tasks alone, token last with a default; S3 secrets are `RemoteSecret` or `SshPrivateKey`; S4 read-only collections and bytes; S5 every exception a `RemoteException`, below the root sealed with a telling property; S6 options settable, all else fixed; S7 an answer's or state's zero is harmless; S8 no field, no nested type, `EventHandler<T>`; S9 one kind of disposal; S10 question `Func<..., CancellationToken, ValueTask<T>>`, notice `Action<T>`; S11 name prefixes, `...Route`. I doubt none; S10 should demand a request once 29 is in.

Review only, broken today: a needed option is a constructor argument (Q2), one word for one thing (28, 34). Missing: `OptionsValidationTests` (rule 34), `RemoteDocumentationTests.Readme_names_every_public_type` (rule 39; nothing holds README:42-58).

**Unmarking.** `DRREMOTE001` is in 438 files: `R/` 357 (355 `.cs`), `tests/Darkraise.Remote.Testing` 52, `tests/Darkraise.Tests` 10, six more csproj, `tools/tests` 2, `docs/dforge/gates.md`, 10 history documents.

- `NoWarn` lines: Acceptance.Tests 13, AotTests 16, Benchmarks 13, Core.Tests 15, Imaging.Testing 11, Remote.Dev 22, Remote.Testing 12, Darkraise.Tests 13.
- `RemoteGuardRules.cs:29`, `RemoteModuleGuardTests.cs:33`: `ExperimentalId = ""`; by `GuardScanner.Marking` (:209) RG5 then refuses the attribute. `Fixture`, `remote-module.acceptance.cs:26` and seven fixture types get `FIXTURE001`.
- Same words three times: `gates.md:335`, `test_remote_gates_acceptance.py:63`, `test_remote_test_servers_qa_acceptance.py:1633`. README:11-12, :1460, :1605.
- `using System.Diagnostics.CodeAnalysis;` is then unused in 389 of 406 files. Unmarking voids the fuzz ledger's `remote-` lines: do it last. Else unfinished: D-5.

## 5. Holding the surface

Today nothing: no `PublicAPI.*.txt`, no snapshot; `ModuleGuard` asks only for AOT checks. `publish.yml:128-134` validates the package at patch tags alone; no v2 tag exists. The contract says that the owner wants no list.

Smallest test: `G/remote-public-api.txt`, one sorted line for each type (kind, base, interfaces) and public or protected member (types, parameter names, defaults, `get/set/init`, enum values), by reflection over `RemoteSurfaceRules.Types(assembly, "Darkraise.Remote")`, compared in one `Fact`; no package. Ask the owner.

## 6. Refused

- Can come later: `SocketErrorCode` (R4), `Limit` of a failure (R5, SFTP-20), endpoint in `Info` (face-12), `Input` of `RunCommandAsync` (P-18), `TryParse` (P-20), `IsTransferred` (P-26), `CertificateProblem`, `File`, `Line` of exceptions (trust-9, 22), public constructors (trust-11, SFTP-19), equality of `SshCertificate` (trust-16), type for a failed replacement (SFTP-3), `FlushedToDisk` of a tree (SFTP-5), permissions of a new file (SFTP-10).
- Taste, ruled or needless: `SshBanner` (P-5), `WhyNotApplied` (P-14), `SshPseudoTerminalOptions` (P-16), repeating the first connect (P-19), sample beyond `MaxSessions` (P-25), `None` last (trust-3), value equality of records (trust-21), SFTP-6, 7, 8, 13 as code.

## Faults

- **D-1 High.** A public member that is renamed together with its tests turns nothing red. Mend: section 5.
- **D-2 Medium.** The contract's unmark table misses `Remote.Dev.csproj`, `CoreTestsPartsTests.cs:131`, `RemoteSurfaceRules.cs:1-2`, part 10's `Win32UI.Remote.Dev`. Mend: use `git grep -l`.
- **D-3 Medium.** `SshConnection.cs:26-36` promises `RemoteConnectionException` after disposal; its members throw `ObjectDisposedException`. Mend: 44.
- **D-4 Medium.** `RemotePhase`, `RemoteProgress` promise a jump host's phases; they go to its own options' `Progress`. Mend: 40.
- **D-5 Medium.** Core's README, the root README, `CHANGELOG.md` and the package description (`Darkraise.csproj:11`) do not name the module. Mend: C5.
- **D-6 Low.** Old in the papers: edit scripts, line numbers, "adds no public type" (29 does), rule 38's README order. Mend: edit the README itself.

## Not settled by reading

- Is `RemoteSurfaceTests` green? Run it.
- Part 10's call sites: `git grep` once it is built.

## Not read

Part 10's contract (searched only); bodies in `R/Sftp`, `R/Telnet`.
