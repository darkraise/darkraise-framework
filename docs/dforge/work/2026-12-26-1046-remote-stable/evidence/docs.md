# Evidence: the documentation of the public API

README = `src/Darkraise/Remote/README.md`, `:n` its line; `R/` = `src/Darkraise/Remote/`; "contract" = part 11's old one. Read in
code unless "paper" is said; nothing was run.

## Faults

- **T-1 High.** A user of the package never learns that the module exists: 0 hits in root `README.md`, `src/Darkraise/README.md`
  (the package's page), `Darkraise.csproj` Description/PackageTags, `CHANGELOG.md`, `docs/guides/samples.md`. The module's README is
  not in the package. *Mend:* a line in each, with a full link.
- **T-2 High.** :209 lets the application dispose a key or secret "once the connect has returned"; so do
  `R/Ssh/SshConnectionOptions.cs:28`, `R/Ssh/Authentication/SshAuthenticationMethod.cs:16-17` and the constructors of
  `SshPasswordAuthentication` and `SshPublicKeyAuthentication`. With `SshReconnectingConnection` the next attempt then uses a
  disposed key; only :694-695 says so. *Mend:* "when reconnecting, only once `Closed` has ended", in all five.
- **T-3 High.** The owner said yes on 2026-12-23 (paper, `api-changes.md`) to Q1 (a changed key is refused without a question unless
  `KnownHostsVerifier.AsksAboutChangedKeys`) and Q2 (verifier as third constructor argument). Neither is in the code. README and the
  draft sample's scenario `refused-host-key` show the old way. *Mend:* code and documents in one commit; places in part 2.
- **T-4 Medium.** No versioning promise, no speed figure; tested servers only in the developer's part (:1715-1717). *Mend:* sections
  *Compatibility* and *Performance*.
- **T-5 Medium.** 135,213 bytes without contents or links, 28.8 KB of them for developers. *Mend:* shape B.
- **T-6 Medium.** :1346-1347: `InvalidOperationException` comes "before anything is sent". It also comes in mid-login when a
  keyboard-interactive callback gives a wrong number of answers (`R/Ssh/Authentication/SshAuthenticatorInteractive.cs:96`), and for a
  second agent connector (`R/Ssh/SshAgentForwarder.cs:72`). *Mend:* name both.
- **T-7 Medium.** :1322: a proxy's refusal is transient "only when the proxy could not reach the host". Also SOCKS5 reply 1
  (`R/Connections/Socks5RouteAnswer.cs:144-149`) and every HTTP 5xx (`HttpConnectRouteAnswer.cs:89`) are; an impossible name
  (`DirectRoute.cs:118`) and a wrong address family (`:141`) are not. `Phase` null can also mean that only the SFTP session ended
  (`R/Sftp/Protocol/SftpSession.cs:101`). *Mend:* rewrite the row and the XML of `Phase`.
- **T-8 Medium.** Sample *Commands* (:270): a command that ends before it reads its input makes `CopyToAsync` throw
  `SshChannelException`; exit status and error text are lost. *Mend:* catch it around the copy, then read `Completion`.
- **T-9 Medium.** Others implement `ITerminalChannel` (part 10's serial port), but its comments lack the contract (part 4, 3-6).
  *Mend:* write it before the freeze.
- **T-10 Medium.** The contract's document rules are stale. 40 writes into root `CLAUDE.md`, now held to 25,000 bytes by
  `tools/tests/test_guides.py`: use `docs/guides/*`, `src/Darkraise/CLAUDE.md`, `R/CLAUDE.md`. 38's order lacks *Tunnels*, *Security
  keys*, *PuTTY key files*, *The public face*. 36's list for the marking lacks `Darkraise.Remote.Dev.csproj:22`,
  `CoreTestsPartsTests.cs:131`, `RemoteSurfaceRules.cs:1-2`, `RemoteGuardRules.cs:29`, `RemoteModuleGuardTests.cs:33`, about 50 files of
  `tests/Darkraise.Remote.Testing`, two tool tests: take it from a fresh `git grep DRREMOTE001`.
- **T-11 Low.** :1415, warnings, lacks throwing handlers of a forward (`R/Ssh/Forwarding/ForwardLog.cs:72-78`) and of
  `SshReconnectingConnection.StateChanged` (`:454`), and local names an upload cannot send (`R/Sftp/Transfers/SftpTreeUpload.cs:126-139`).
  *Mend:* add them.
- **T-12 Low.** :320 and :1315 speak of all the module's streams; `DirectRoute` gives a plain `NetworkStream` (`:160`). :79 is untrue
  inside an own `ConnectionRoute`, where they count. *Mend:* a sentence on own routes.
- **T-13 Low.** :1725 "only on a push": a dispatch runs the servers too (`ci.yml:1317-1322`). Root `README.md:29` says
  `1.0.0-preview.<run>`; `VersionPrefix` is 2.0.0. *Mend:* correct both.

## 1. Outline and shape

For users, 103 KB (line, KB; lacks: part 5): Getting started (1, 2.0), Namespaces (42, 3.0), Connecting and
proxy (60, 4.2), Host keys (120, 3.2), Logging in (169, 3.2), terminal channel, Shells, Commands, Tunnels (212, 5.2), SFTP (323, 13.9),
forwarding, jump host, agent, Reconnecting (507, 12.3), Reading ssh_config (712, 11.5), Telnet and TCP (867, 5.7), Certificates,
Security keys, PuTTY (965, 9.5), algorithms and Old servers (1110, 10.2), Bounded input (1245, 6.2), Failure model (1312, 6.8),
Lifetimes, untrusted text and log (1380, 6.2). For developers: *Inside the module* (1426 to the end, 28.8).

- **A. One page with a contents list** (+1.5 KB): no test changes.
- **B. Recommended: A, and *Inside the module* to `R/INTERNALS.md`.** README about 106 KB. No C# test reads those headings. Cost:
  `docs/dforge/gates.md:104` ("RG1 to RG8 of" README), pinned by `tools/tests/test_remote_gates_acceptance.py:126` and
  `test_remote_test_servers_qa_acceptance.py:1696`; `R/CLAUDE.md`; :14-15.
- **C. The user's part in pages too** (README 34 KB; SFTP 14, forwarding 12, ssh_config 12, algorithms 10, keys 10, limits 6, Telnet
  6). Cost: most readers below, gate 8's pinned sentence (`gates.md:159`), conflicts with part 10. Not worth it now.

What reads README by path or heading:

- `RemoteReadmeTests.Readme_sample_equals_the_test_body`, `.Every_sample_of_the_readme_has_a_test_body` (all their headings, in
  order, one block each)
- `RemoteDocumentationTests.Readme_sample_equals_the_test_body` (`## Reading a terminal channel`)
- `remote-module.acceptance.cs:820,848`, two `a15_` tests: the **first** block with `ReadAsync(` (no earlier one may hold it)
- `ReadmeOptionsTests`, three tests (`## Reading ssh_config`, its bullet heads); `ReadmeLogLines.AssertListedAndWritten`
  (`| Level | Lines |`); `SshLegacyLogTests.Block()` (the only `sshconfig` fence)

## 2. Samples

All 22 C# blocks and the `sshconfig` one are held word for word and run. No class named: `RemoteReadmeTests`.

- Getting started 19 **V** `A_command_on_a_host_that_is_new`; proxy 100 **V** `A_host_behind_a_proxy`
- Host keys 125 **Q** `A_new_host_is_asked_about_and_a_changed_one_is_refused`; Logging in 174 `A_login_with_whatever_the_server_takes`
- Terminal channel 228 `TerminalChannelSample.ReadToEndAsync`; Shells 242 `A_shell_in_a_window_that_grows`
- Commands 270 `A_command_that_reads_its_input`; Tunnels 301 `A_page_that_only_the_host_can_reach`
- Browsing 344 `A_directory_of_the_host`; Transfers 384 `A_download_that_goes_on_where_it_was_cut_off`; Trees 459
  `A_tree_that_is_brought_up_to_date`
- Forwarding ports 512 `SshForwardingSampleTests.Ports_in_both_directions`
- Jump host 580 **V** `SshJumpRouteTests.The_sample_of_the_readme_reaches_a_host_behind_another_one`
- Agent 621 `SshAgentForwardingTests.The_sample_of_the_readme_forwards_the_agent_to_one_command`
- Reconnecting 647 **V** `SshReconnectSampleTests.A_terminal_that_comes_back`
- ssh_config 717 **Q** `SshHostResolverSampleTests.A_host_of_the_file_is_reached_by_its_name`
- Telnet 895, TCP 932 `TelnetSampleTests.A_Telnet_session`, `.A_raw_TCP_session`
- Certificates 972 **Q**, Security keys 1062 `SshConnectionCertificateTests.The_sample_of_the_readme_trusts_an_authority_and_shows_a_certificate`,
  `.The_sample_of_the_readme_asks_for_the_touch_of_a_security_key`
- Old servers 1164 `OldServersSampleTests` (its `ConnectAsync`), 1230 `SshLegacyLogTests`; What to tell the user 1356
  `Failures_in_words_for_the_user`

**V** breaks with a required verifier: `HostKeyVerifier = verifier` at :26, 103, 586, 591, 652. :976 sets the property and still
compiles. Prose: :38-40, 1346-1347. C#: 14 `new SshConnectionOptions(` in 9 files.

**Q** is today's question about a changed key: :130 and :987 (dead once Q1 holds), :721 (`ConfirmHostKey`),
prose :122-123, 144-147, 150, XML of `SshHostResolver.ConfirmHostKey` and `KnownHostsVerifier`.

No test holds code inside prose. `result.Output` (:32, 626) changes with item 28 of list D.

## 3. Statements

More than 50 checked, in all sections; wrong: T-2, T-6, T-7, T-11, T-12, T-13. Right: option defaults, limits, algorithm lists, the
Namespaces table (exactly the 124 public types), layers, SFTP and forwarding figures.
Experimental: :11-12, 1460, 1605; `R/CLAUDE.md:7`. For later: :215 a serial port (part 10), :1481 X25519 in .NET 11.

## 4. XML comments

CS1591 is an **error** here (`R/.editorconfig`; `Darkraise.csproj:13-15`), unset for the rest of core. By a script over the source: 124
types, 765 public or protected members, **0 without a comment**.

Only the name again: `ConnectionRoute()`, `SshAgentConnector()`, `Proxy` of both proxy routes, `ProxyCredentials.UserName`/`.Password`,
`SshConnectionInfo.KeyExchange`, `SshPrivateKey.PublicKey`, `SshForward.Request`, `Reason` of `SshAgentException`,
`SshForwardException`, `SshKeyException`.

The worst 15, with what is not said:

1. `SshConnection.ConnectAsync`: T-6; what a disposed key throws
2. `SshConnectionOptions`: T-2
3. `ITerminalChannel`: which calls may run at once
4. `ITerminalChannel.WriteAsync`: `data` stays unchanged until it ends (`SshShell` says it)
5. `ITerminalChannel.Completion`: its result after disposal
6. `ITerminalChannel.SendBreakAsync`: what `TimeSpan.Zero` means
7. `RemoteConnectionException.Phase`: T-7
8. `RemoteTimeoutException.Phase`: not nullable, unset reads `Resolving`
9. `RemoteException.IsTransient`: after a loss it means a new connect
10. `RemoteException`: message may be shown, wording may change; the derived types
11. `IHostKeyVerifier.GetKnownKeyTypesAsync`: a wrapper that forgets this default body can make a known host look changed
12. `Credentials` of `Socks5Route`/`HttpConnectRoute`: asked at each connect, by which proxy
13. `ConnectionRoute.OpenAsync`: its time counts; an own route cannot make a `RemoteAuthenticationException`
14. `SshCommand.StandardInput`: T-8
15. `SshAgentAuthentication.OnlyKeys`: empty allows no key, null every key

List D of `api-changes.md` (paper) has texts for most, T-2 and T-7 too; items 28-45 are not in the code (one probe each).

## 5. What a user finds nowhere

- **First program:** 13 lines, two callbacks from elsewhere, no `using`; nothing in `samples/`. Give a whole one, with a test.
- **What to catch:** good table; no short rule (`RemoteException` and `OperationCanceledException`).
- **Threads:** good (:1380-1397); what cancelling leaves behind only in the XML of `SshConnection`.
- **Versioning:** nothing. Contract rule 41 fits; `publish.yml:125-134` does check a patch tag against 2.n.0.
- **Limits, log, platforms:** there. **Servers:** T-4.
- **Speed:** only the bar 1.25 (:1712). ChaCha20's 1.35 of 1.5 is promised to README (paper, `design.md:134`).

## 6. Cheap tests

Today: the readers of part 1, CS1591, `RemoteSurfaceTests`. Nothing holds the tables of namespaces and limits. Add, in this order:

1. `RemoteDocumentationTests.Readme_names_every_public_type` (contract rule 39): table against
   `RemoteSurfaceRules.Types(assembly, "Darkraise.Remote")`, both ways, about 25 lines; by my script it passes today.
2. *Bounded input*'s table against the defaults of `RemoteLimits`; the contents list against the `## ` headings.
3. Over `Darkraise.xml` (pattern: Win32UI's `DiagnosticsDocumentationTests`): each async member with a token documents
   `OperationCanceledException`; today only `IHostKeyVerifier`'s two fail.

## Not settled by reading

- Prose without a sample: behaviour tests.
- README after part 10: its built branch; B comes after it.
- Q3 (`Overwrite = true` stays), no answer recorded: the owner.
- Speed: a `remote.*` bench run.

## Not read

Full XML of `TelnetTerminalOptions`, `SshPublicKey`, `SshCertificate`, `SshTerminalMode`; lists A to C of `api-changes.md`.
