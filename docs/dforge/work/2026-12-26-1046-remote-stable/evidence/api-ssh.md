# Public API review: `Ssh`, `Ssh.Channels`, `Ssh.Forwarding`, `Ssh.Configuration`

Read in code at 2947c50b7; nothing was built or run. `S/` = `src/Darkraise/Remote/Ssh/`. Costs are `git grep` hits (src / tests / module README), XML comments included. `samples/` uses none of these types.

## 1. Counts

| Folder | Public types | Members | Without XML comment |
|---|---|---|---|
| `S/*.cs` | 18 | 175 | 0 |
| `S/Channels` | 2 | 5 | 0 |
| `S/Forwarding` | 10 | 48 | 0 |
| `S/Configuration` | 7 | 27 | 0 |

Counted by a scratch Python script: each `public`/`protected` line at indent 4 in a top-level `public` type and each enum member (no positional ones), with or without `///` before it. `Darkraise.csproj:13` generates the documentation; nothing there silences CS1591.
`RemoteSurfaceTests` already holds rules S1 to S11 (README, "The public face"); I found no break of them.

## 2. Change, remove, or keep though doubtful

"Now" = a break later. "Additive" = can also come later.

| Id | Today | Should be | Why | Cost | Severity |
|---|---|---|---|---|---|
| AS-1 | `SshConnectionOptions(string host, string userName)`, `IHostKeyVerifier? HostKeyVerifier { get; set; }` | `(string host, string userName, IHostKeyVerifier hostKeyVerifier)`, property not nullable | The one option without which no connect works is missed only at run time | section 5 | High, now |
| AS-2 | `SshForward`: `event EventHandler<SshForwardFailedEventArgs>? Failed`; `Connection` is null when the forward itself failed | `event EventHandler<SshForwardConnectionFailedEventArgs>? ConnectionFailed` (`SshForwardConnection Connection`, `RemoteException Failure`, neither null). The forward's own failure only by `StateChanged`: `SshForwardStateEventArgs` gets `RemoteException? Failure` | One event says "a page was not reachable through `-D`" and "the forward is dead"; a null tells them apart, so an application marks a healthy forward as broken. `StateChanged` with `Failed` gives no reason, and `forward.Failure` may be null again by then | args 7 / 19 / 1, 4 subscribers in tests (one is the README sample). `S/Forwarding/SshForward.cs:325,370,405,648`. Trap: another failure after a reconnect enters no new state (`:652`), so `StateChanged` must be raised for a new reason too | Medium, now |
| AS-3 | `SshChannelException`: `SshChannelOpenFailure? Reason { get; }` | `SshChannelError Reason { get; }`: today's four values and `RequestRefused`, `Closed`, `Other`. `SshChannelOpenFailure` becomes internal, as the wire code | Null means three things: a request was refused (`S/SshSession.cs:105`), the server closed the channel (`S/Channels/SshChannel.cs:890`), a code of the server's own (`:331`). "No sftp here, go another way" needs the text. `SshForwardException`, `SshKeyException`, `SshAgentException`, `SftpException` all have a non-null `Reason` of an `…Error` enum | enum 33 / 30 / 1; 15 of the tests' are in `SshChannelOfferTests` and stay | Medium, now |
| AS-4 | `SshReconnectingConnection.ConnectAsync` copies the target's options; `SshJumpRoute(SshConnectionOptions)` keeps a reference and reads it at each attempt (`S/SshJumpRoute.cs:81`) | `Copy()` (`S/SshConnectionOptions.cs:182`) takes the options of the jump hosts along, also behind the `Via` of the proxy routes. Cheaper: one sentence in the XML | A dialog that reuses the object for its next host makes a reconnect hours later log in elsewhere, or stop for good with an `ArgumentException`. Changing `SshResolvedHost.JumpHosts` before a connect must go on working | internal; a twin of `SshReconnectingConnectionTests.Every_attempt_goes_by_the_options_of_the_first_connect` with a jump host | Medium, now |
| AS-5 | 7 public enums here; only `SshAlgorithms.cs:29` says that its own may grow | README, "The public face": "A later version may add members to an enum, and properties to options, records, results and event arguments. A `switch` over an enum has a default arm." | "Stable" needs its rule. One is foreseeable: `RemoteForward 1080` without a target is reported as not applied today (`S/SshHostResolverForwards.cs`) and would be a fourth `SshForwardKind` | text | Medium, now |
| AS-6 | `SshConfigurationException.Directives`: `IReadOnlyList<SshUnappliedDirective>` | `NotApplied` | `SshHostConfiguration` and `SshResolvedHost` call this list `NotApplied`; `SshHostConfiguration.Directives` holds the opposite, the lines in effect | 3 / 10 / 1 | Low, now |
| AS-7 | `SshResolvedHost.Shell`: `SshShellOptions` | `ShellOptions` | Its sister is `CommandOptions`; `host.Shell` reads as an `SshShell` | about 20 / 2 README lines | Low, now |
| AS-8 | `SshConfigurationQuery.Command`: `string`, default `""`, null throws | `string?`, null for none | `UserName`, `Port`, `Tag`, `SessionType` beside it and `SshShellOptions.Command` say none with null | `ConfigurationMatch.cs:99,101,115`; 5 tests | Low, now |
| AS-9 | `SshConfigurationQuery`: the record's own `ToString` | everything but the text of `Command` | It prints the command, which may hold a secret by the module's own rule (`S/SshSessionStart.cs:11-13`) | one override, one test | Low, additive |
| AS-10 | `bool SshConnectionInfo.StrictKeyExchange` | `UsesStrictKeyExchange` | A noun as a bool beside `UsesLegacy` and the enum `KeyExchange` | 6 / 14 / 0 | Low, now |
| AS-11 | `SshHostResolver.WriteFailed` | `KnownHostsWriteFailed` | On a type that reads `ssh_config` nobody can tell what was written | 5 / 1 README | Low, now |
| AS-12 | `SshCommandOptions.MaxOutputLength` = 16 MiB; the rest is dropped, only `IsTruncated` says so | KEEP; the first paragraph of `RunCommandAsync` names `IsTruncated` | Exit status 0 and half a JSON text. An exception would lose the status | text | Medium doubt; this default is fixed after this part |
| AS-13 | `SshReconnectingConnection.Current` and `WaitForConnectionAsync` lend a disposable | KEEP | `await using var c = await r.WaitForConnectionAsync()` is the habit and ends the reconnecting for good. Said at both members and in the README | – | Medium doubt |
| AS-14 | `Task<Stream> OpenTcpAsync(RemoteEndpoint target, …)` | KEEP | No half close, no `Completion`. A richer type is a break later (`Task<T>` is invariant), a second method is not; no ask wants it | 2 / 17 / 3 | Low |
| AS-15 | `AuthenticationTimeout` is per answer of the server | KEEP | The name promises a bound on the login; the README says what it is | 6 / 6 / 2 | Low |
| AS-16 | The questions of `SshHostResolver` are `init` properties of one object for the whole application | KEEP; README: a resolver for each window loses only the shared question about a jump host's key | With two tabs to one host the callback cannot tell which one asks. Additive | text | Low |
| AS-17 | Internal constructors of `SshConnectionInfo`, `SshResolvedHost`, `SshHostConfiguration` and the three exceptions; sealed connections without an interface | KEEP | All that a callback receives can be made. Opening one is additive | – | Low |

REMOVE: nothing.

Seen independently, already in list D: names of `SshCommandResult` (28); `Completion` after a disposal (44); keys under a reconnecting connection, two ways to turn `KeepAliveInterval` off (45). AS-1 is its Q2.

## 3. Fine as they are

- But for the rows above: `SshConnection`, `SshCommand`, `SshShell`, `SshShellOptions`, `SshSubsystem`, `SshTerminalOptions`, `SshTerminalMode`, `SshJumpRoute`, `SshReconnectState`, `SshReconnectEventArgs`, `SshReconnectPolicy`.
- `SshForwardAddress`, `SshForwardRequest` (factories), `SshForwardKind`, `SshForwardState`, `SshForwardError`, `SshForwardException`.
- `SshConfiguration`, `SshHostConfiguration`, `SshSessionType`; `SshDirective` and `SshUnappliedDirective` (positional: what comes later is an `init` property).
- Checked: options are read before the first await. `SshDirective.ToString` prints the list's type, so no `SetEnv` value leaks. The handlers of all three events run on the pool, in order, one at a time; one that throws is logged. No interface or abstract class is declared here.

## 4. Two ways to say one thing

| What | Where | Verdict |
|---|---|---|
| None | null; but `""` in `SshConfigurationQuery.Command`, `SshForwardConnection.Originator`, `SshUnappliedDirective.Host` | AS-8, leave the others |
| No limit | `Timeout.InfiniteTimeSpan`; zero for `KeepAliveInterval` alone; null for `MaxAttempts` | leave |
| When a value is checked | `…Options` at use (no `ParamName`, the message starts with the property); records and `init` types at once | leave, say it once in the README |
| `StateChanged` | `SshForwardStateEventArgs`, `SshReconnectEventArgs`; only the second has `Failure` | AS-2 |
| Host | `RemoteEndpoint.Host` keeps the brackets of an IPv6 literal, `SshForwardAddress.Host` drops them | leave, documented |
| A command in a terminal | `OpenShellAsync` with `Command` (resizable), `StartCommandAsync` with `Terminal` | leave, documented |

## 5. `SshConnectionOptions` in full

A sealed class, no record. 18 public properties, all `{ get; set; }`, none `required`. Nothing is checked at set; `Validate()` checks at connect.

| Member | Type | Default |
|---|---|---|
| `Host`, `UserName` | `string` | constructor, which refuses null |
| `Port` | `int` | 22 |
| `HostKeyVerifier` | `IHostKeyVerifier?` | null: `InvalidOperationException` at connect (`:204`) |
| `Authentication` | `IReadOnlyList<SshAuthenticationMethod>` | `[]` |
| `Algorithms`, `Route`, `Limits` | `SshAlgorithms`, `ConnectionRoute`, `RemoteLimits` | `Modern`, `Direct`, `Default` |
| `ConnectTimeout`, `AuthenticationTimeout`, `RekeyTimeout` | `TimeSpan` | 30 s, 120 s, 60 s |
| `RekeyAfter`, `RekeyAfterBytes` | `TimeSpan`, `long` | 1 h, 1 GiB |
| `KeepAliveInterval`, `KeepAliveMaxUnanswered` | `TimeSpan`, `int` | 30 s, 3 |
| `Logger`, `Progress`, `Banner` | `ISimpleLogger?`, `IProgress<RemoteProgress>?`, `Action<string>?` | null |

What the verifier as third constructor argument does:
- **Copies:** there is no `with`. The internal `Copy()` is `MemberwiseClone`, which calls no constructor: unchanged. An application builds a second object by hand.
- **Setter:** stays. `null!` is caught at connect by `RequireSet` (`:392`) as an `ArgumentException`. The `InvalidOperationException` goes, with its arm in `ValidateJumpHost` (`:317`) and the XML at `SshJumpRoute.cs:70`, `SshConnection.cs:122` and, first half, `SshReconnectingConnection.cs:162`.
- **`SshHostResolver`:** one construction (`:318`). `_trust.Read(…)` moves into the argument; it awaits nothing and already runs first, so failures keep their order. It never gives null.
- **Jump hosts:** each has a verifier of its own and inherits none, which stays right. A forgotten one does not compile.
- **Reconnecting:** one copy, one verifier object for all attempts: unchanged.
- **`required` instead** keeps today's initializers but breaks the README's rule "What an options type cannot do without is an argument of its constructor". Take the argument.
- **To change:** 13 `new SshConnectionOptions(` in 8 test files (2 expect an exception); target-typed `SshFace.cs:25`, `SshJumpRouteTests.cs:704`, `SshConnectionCertificateTests.cs:447`, `RemoteServer.cs:46`, `RemoteRows.cs:71`; 5 README blocks. Null set or expected: `SshConnectionTests.cs:46,190,217`, `SshReconnectingConnectionTests.cs:45,145`, `SshJumpRouteTests.cs:550`.

## Not settled by reading

- AS-2: whether a second `StateChanged` for a new reason upsets what `ForwardFace` and `SshReconnectForwardsTests` expect: their run settles it.
- AS-4: whether the copy ends on options that lead back to themselves (`ValidateJumpHosts`, `:268`, counts today): a test.

## Not read

`SshHostResolver{Login,Algorithms,KeyFiles,Agents,Lines}.cs`, most of `SshChannel.cs` and `SshChannelMultiplexer.cs`, the internals of `Configuration` and `Forwarding`: searched only. Tests: by name and hit. The plans of parts 10 and 12: searched for five of these types, no hit.
