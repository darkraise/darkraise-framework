# The review of Verify, on 981466756

Six reviewers (`dforge:judge-opus-xhigh`): 1 the SSH code, 2 the rest of the module and its documents, 3 the samples, 4 their tests, 5 the
benchmarks, 6 CI, tools, guards and the unmarking. Together they read the whole diff 108f7fd20..981466756; of the 436 files where nothing
but the attribute and its using went, a script says so. One judge (`dforge:judge-opus`) ruled on 52 findings: 50 confirmed (1 High, 15 Medium,
34 Low), 2 refuted as duplicates (F105 of F201, F601 of F203), none beyond the asks.

- **High, mended:** F701 (the race of `connect-ctrl-c` in `tools/remote/sample.py`). It does not explain push 3's `connect-mode-end`, which stays open.
- **Medium, mended:** F101 (the cause of the lost DISCONNECT, in the test support), F102, F103 (documented; what is stored did not change), F301,
  F302 (in the module: the password that got no answer is an attempt that was refused), F303, F304, F305, F401 (a candidate for phase 18's red run,
  not a proven cause), F402 to F406, F502.
- **Low, listed and not mended:** F104, F106, F201 (the reviewer had Medium), F202 to F207, F306 to F313, F407 to F413, F501 (had Medium),
  F503 to F507, F602 to F606.
- **The mends**, b102c3f77, were read by a fresh judge (`dforge:judge-opus`): 15 of the 16 are gone, F304 was still there in part, and seven new
  findings, N1 to N7. Mended after that: F304 with N3, N1 and N2. Low, listed and not mended: N4, N6 and N7. N5, F201, F202, F309 and F311 were mended after the report, on the owner's word. The judge's words on them are at the end.
- F701, by the judge: the mend repairs the work and does not have the check ask less.

What follows are the reviewers' own words, with the paths made short.

# Reviewer 1

I read part 1 of the review: `1-ssh.diff` in full, both sources and tests. I built nothing and ran no test, so each finding rests on quotes.

F101 [Medium] tests/Darkraise.Remote.Testing/SshServerPeer.cs:49: the scripted server drops the client's last bytes when its own write fails. This is the cause of the open fault, and it is in the test support, not in the module.
- **What happens:**
  - `Answer` puts KEXREPLY and NEWKEYS in as two writes, both made on the server's receiving loop.
  - If the client refuses the key, writes its DISCONNECT and disposes its end between the two, the second write fails.
  - `Cut()` then cancels and disposes the server's reading side, with the DISCONNECT still unread in the pipe.
  - `ReceiveAsync` returns on the cancelled token, and the journal ends without an error. That gives exactly "the client sent no further message 1", with no reason behind it.
- **What goes wrong:** a gate is red now and then with nothing wrong in the module. Every test that awaits `SshMessage.Disconnect` after a refused KEXREPLY can hit it, so `RequireOldKeysAsync` and `LegacyConnectionTests` too.
- **The client is right:** `CloseAsync` waits for `_sending`, which writes the DISCONNECT, before it disposes the stream.
- **Mend:** a failed write should only stop the sender. The reading loop then reads to the end by itself.
- **Not reproduced:** I followed the sequence in the code only.
- Evidence:
  - SshServerPeer.cs:49 `StreamFailed = () => Cut(),`
  - SshServerPeer.cs:173-174 `_ending.Cancel();` `stream.Dispose();`
  - SshServerPeerSender.cs:175-178 `if (!isTaken) { Dispose(); StreamFailed(); }`

F102 [Medium] src/Darkraise/Remote/Ssh/Forwarding/SshForward.cs:327: a forward that had listened is not told when its reconnecting connection gives up for good.
- **What goes wrong:**
  - `OnEnded` acts only where somebody waits for a start.
  - After a loss, and then a reconnect that ends for good (key changed, password refused, `MaxAttempts` reached), the forward raises no `StateChanged`.
  - `Failure` stays the first loss, which is transient, although nobody tries any more. An application that goes by the forward's events shows the wrong reason.
- **Way round:** `Closed` or `StateChanged` of the connection itself.
- **Against:** rule 6 and the XML of `StateChanged`: "This is also how to learn that the forward itself has come to an end".
- **Test:** none covers it. `After_the_end_every_start_throws_the_cause` has a forward that waits and one that never started.
- Evidence: `internal void OnEnded(ForwardEnd end) { if (_start is { } start) { … Enter(SshForwardState.Failed, failure: end.Failure);`, with no other branch.

F103 [Medium] src/Darkraise/Remote/Ssh/KnownHosts/KnownHostsVerifier.cs:93: with `AsksAboutChangedKeys`, a yes that remembers takes only the second of rule 3's two steps, and nothing at the option says so.
- **What goes wrong:**
  - After "the host was installed again", the host's old keys of other types stay trusted.
  - Whoever stole one of them is let in later without a question. Rule 3 names this danger for `AddAsync` alone.
  - The storing is older than this part; the option that leads applications to it is new.
- **What is said:** the XML of the option and README:228 are silent. `HostKeyAnswer` says only "in place of its other keys of the same type".
- Evidence:
  - KnownHostsFileEditor.cs:24 `other => other.KeyType == key.KeyType && !other.Equals(key),`
  - KnownHostsVerifierTests.cs:79, after a yes to a changed key: `Assert.Equal($"{Host} {New}\n{Host} {Rsa}\n", _folder.Read());`

F104 [Low] src/Darkraise/Remote/Ssh/Forwarding/SshForward.cs:418: a start that is given up brings back an old reason.
- **What goes wrong:** a kept forward is `Failed` because its port was refused. Somebody starts it, the connection is lost, and the start is cancelled. `StateChanged` and `Failure` then name the refused port again and not the loss, because the loss is not stored while a start waits.
- Evidence:
  - line 318 `bool isTold = _isKept && _start is null && Enter(SshForwardState.Failed, failure: cause);`
  - line 418 `Enter(SshForwardState.Failed, failure: _failure);`

F105 [Low] src/Darkraise/Remote/README.md:227: the sentence on SHA-1 holds only for questions that are open at the same time.
- **What goes wrong:** a yes that was remembered lets the same key in later with `RsaSha1`, unasked, when `Legacy` is allowed. A reader expects to be asked again.
- Evidence:
  - README `A yes to a host that signs well does not answer for one that signs so.`
  - KnownHostsJudgement.cs:44-46 `else if (finding.IsKnown) { _decision = HostKeyDecision.Accept;`, which does not look at `HostKeyAlgorithm`

F106 [Low] src/Darkraise/Remote/Ssh/KnownHosts/KnownHostsFile.cs:260: three messages of `known_hosts` still show the path unescaped, although the Log of phase 6 says that they are escaped.
- **What goes wrong:** they reach the application through `KnownHostsWriteFailure.Failure`, and the log as the exception of `LogNotStored`. The path is the user's own, not a server's.
- Evidence:
  - `$"line {number} of {Path}"`
  - KnownHostsFileStorage.cs:66 `$"{file.Path} was not changed, …"`
  - KnownHostsFileStorage.cs:156 `$"{path} is the place of a device, …"`

**The rules of my part**
- Rules 1, 2, 3, 4, 5, 7, 10 and 12 are followed as they are worded, and so are the rows of rule 13 in this diff.
- Rule 6 is followed but for F102 and F104.
- The commits that changed older tests ask no less, except where a table row changes the behaviour.

**Gate 19**
- No file of `Darkraise.Remote.Cryptography` changed but for the mark, and no cipher, MAC or hash is named anew.
- The verifier is called at SshTransportHandshake.cs:52. The keys change only after `KeyAccepted` (line 62, and SshTransportReceiver.cs:385).
- A later exchange has to show the same bytes, or it throws before `ChangeKeys`.
- The new log line escapes the certificate's names with `EscapeShort` (`TransportLog.TrustedUnderAnotherName`).
- No new public member carries a secret. `SshConfigurationQuery.ToString` now hides the command.

**Gate 7**
- The only parser changed is the RSA one. `bits > MaxModulusBits` and `MaxExponentSize` are checked before anything is copied (SshPublicKeyRsa.cs). It fails with an `SshKeyException`, which `SshTransportExchange.ReadHostKey` translates for a host key.
- `known_hosts` keeps its caps (`CheckLength`, `CheckLineLength`) and looks at the token once a line.

**Asked items**
18: not in my part; the packet path of `Ssh/Transport` is changed in messages, log lines and the host key context alone
19: not in my part
20: in part, the names and shapes of the SSH half are delivered as the table has them; F102 and F104 lack from rule 6, and F103, F105 and F106 are in what is documented
40: in part, the flows H1 to H7, H9, H10, O1 to O5 and W1 to W3 have the tests they name in this diff or beside it; the final end of a forward (F102) has none, and F101 makes one test unreliable
41: not in my part
42: not in my part
43: in my part rows 1 to 15, 27 to 30 and 39 are in the diff as the table says, and I saw no public change of the SSH code that is in no row

**Counts:** Blocker 0, High 0, Medium 3, Low 3

**Not checked**
- The tests against real servers (H8 at Dropbear 2013.60, W1 and W2 at OpenSSH) and any CI run.
- The Linux-only test of the named pipe.
- The fuzz targets, `planted.py`, `work_check.py` and the two working papers of the public API.
- Code of `Ssh/` that the diff does not touch, such as the channels' windows, the agent's protocol and the rest of the configuration reader. I read it only where a finding led there.
- `README.md` beyond *Host keys*, *When a host has a new key* and the forwarding section, and the spec's §4.3.

# Reviewer 2

Part 2 (SFTP, Telnet, connections, root types, the Windows half, their tests, the surface rules, README and INTERNALS). Files named by a relative path are under ``.

**Findings**

F201 [Medium] src/Darkraise/Remote/README.md:226: the README says that a yes given to a SHA-2 host signature never covers a SHA-1 one, but a remembered yes covers it — after `AcceptAndRemember`, the only yes in the README's samples, the same RSA key signed with SHA-1 is taken without a question or a prompt. An application that relies on this sentence to "tell the person" about `RsaSha1` never gets the chance. It needs `Legacy` or an `+ssh-rsa` line. Contract rule 5 says "a yes to SHA-2 never answers for SHA-1".
— evidence:
- README:226-227: "`RsaSha1`, which only an old server needs (Old servers), is broken: tell the person. A yes to a host that signs well does not answer for one that signs so."
- `src/Darkraise/Remote/Ssh/KnownHosts/KnownHostsJudgement.cs:44-46` settles a stored key without looking at `HostKeyAlgorithm`: `else if (finding.IsKnown) { _decision = HostKeyDecision.Accept; }`
- In `KnownHostsVerifier.VerifyAsync`, `if (judgement.Settle() is { } settled) { return settled; }` comes before the question that holds the algorithm. A connect that waits judges the files again and ends there too.
- The only test, `KnownHostsVerifierTests.Another_way_to_sign_is_a_question_of_its_own` (line 420), answers with `AcceptOnce` alone.

F202 [Low] src/Darkraise/Remote/README.md:1156: the text names a member that row 12 of the table renamed — whoever writes `host.Shell.Command` from this sentence gets a compile error. The sample above it has the right name.
— evidence:
- README:1156: "`Shell.Command` has the `RemoteCommand` when the files ask for a terminal with `RequestTTY`."
- `src/Darkraise/Remote/Ssh/SshResolvedHost.cs:61`: `public SshShellOptions ShellOptions { get; }`. The type has no `Shell`.

F203 [Low] src/Darkraise/Remote/CLAUDE.md:3: the module's guide still sends its reader to the README for the guard rules, the layer table and the rules S1 to S11, which phase 17 moved to `INTERNALS.md` — whoever changes the module loads this guide first and finds none of them there. The guide never names `INTERNALS.md` (a grep has no hit).
— evidence:
- Line 3: "How to use it, its limits and its guard rules are in `src/Darkraise/Remote/README.md`."
- Line 7: "its layer table, the guard rules RG1 to RG8 and the rules S1 to S11 of its public types are in `src/Darkraise/Remote/README.md`"

F204 [Low] src/Darkraise/Remote/INTERNALS.md:46: the page says that `RemoteAuthenticationException` has an internal constructor, which row 20 made public — a maintainer reads the opposite of the API, and of README:178, which tells authors of a route to throw it.
— evidence:
- INTERNALS:44-46 lists four exceptions with public constructors, then: "The other two have internal ones."
- `src/Darkraise/Remote/RemoteAuthenticationException.cs:18`: `public RemoteAuthenticationException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)`. Only `RemoteHostKeyException` has an internal one.

F205 [Low] src/Darkraise/Remote/Sftp/SftpClient.Trees.cs:156: the documentation of `UploadTreeAsync` does not say that the call can throw `SftpReplaceException` with its paths — a caller reads that only the message names the files left behind, and parses or loses what rule 8 made into properties. README:846-849 leaves it out too.
— evidence:
- Lines 156-157: "The session has ended. When that cut off the replacement of a file in several steps, the message names the files that are left."
- `tests/Darkraise.Core.Tests/Remote/Sftp/SftpTreeUploadProblemTests.cs:300`: `SftpReplaceException thrown = await Assert.ThrowsAsync<SftpReplaceException>(() => UploadAsync(pair).WaitAsync(Token));`

F206 [Low] src/Darkraise/Remote/README.md:681: a proxy route does not always return a `NetworkStream` — a route of the application's own that casts the result, or reads it synchronously, fails once the proxy's `Via` is an `SshJumpRoute`. That stream is asynchronous only. `src/Darkraise/Remote/Connections/ConnectionRoute.cs:34-35` makes the same promise.
— evidence:
- README:681-682: "What `DirectRoute` and the proxy routes return to a route of the application's own is the system's `NetworkStream`."
- `src/Darkraise/Remote/Connections/ProxyExchange.cs` returns whatever `via.OpenAsync(request with { Target = proxy }, …)` gave it. `SshJumpRoute.OpenAsync` gives `new SshJumpRouteStream(tunnel, jump)`.
- The combination is supported: `tests/Darkraise.Core.Tests/Remote/Ssh/SshJumpRouteTests.cs:617` has `new Socks5Route(Proxy) { Via = new SshJumpRoute(…) }`.

F207 [Low] src/Darkraise/Remote/README.md:6: the opening promises macOS, and the last section says that nothing ran there — a reader who stops at the opening takes macOS for a tested platform.
— evidence:
- README:5-6: "runs on Windows, Linux and macOS, and can be published with NativeAOT"
- README:1899: "**Not tested:** nothing ran on macOS or on arm64."
- The plan's own evidence, `docs/dforge/work/2026-12-26-1046-remote-stable/evidence/left-over.md:97`: "nothing ran on macOS or arm64 … README must not promise them"

**Asked items**

18: README, *Performance*. Every number equals `evidence/performance-runs.md`, "The runs that count". The rows themselves are not in my part.
19: not in my part. The README names both samples, and its "thirteen scenarios" is right.
20: in part. The Contents list, *Compatibility*, *What it was tested against*, INTERNALS, `RemoteDocumentationTests` and `RemoteSurfaceTests` deliver it. The documents still have the wrong statements of F201 to F207.
40: for SFTP, Telnet, routes, endpoints and the first program, by the tests of this diff. The rest is not in my part.
41: README, *Performance*, reports both builds, and no row with a bar is missed. The mending is not in my part.
42: not in my part.
43: the table is in `plan.md`. Its rows 16 to 26 are in the code as worded. The other rows are not in my part.

**Rules and gates**

- **Rules:** 8 to 11, 13 to 15 and 31 to 34 are delivered, apart from the findings above.
- **Gate 7:** this part has no new parser.
- **Gate 8:** each new public type is documented.
- **Gate 19:** no kernel is changed, no secret is held as text, and the new messages are escaped.
- **Tests:** none in my part asks less than before.

**Counts:** Blocker 0, High 0, Medium 1, Low 6.

**Not checked**

- I built nothing and ran no test, as told. Every finding comes from reading.
- `CHANGELOG.md` and `tests/Darkraise.AotTests` are missing from the snapshot. I read the changelog's Remote entries with `git show`, and I did not look at the AOT check app.
- In README I checked the changed statements and what a user acts on. I did not check again the unchanged text on PuTTY's versions, the details of `@cert-authority`, or the names that SFTP refuses.
- In INTERNALS, the figures for a channel's window growth and the total window, and the claim that the fuzz target list is complete, were not compared with the code.
- In the README of `Darkraise.Win32UI`, I looked only at the sections on serial ports, Pageant and secret storage, and only in outline.
- I did not open the CI runs behind the performance numbers. I compared the README with the evidence file alone.

# Reviewer 3

Part 3, the samples: no Blocker and no High; 5 Medium and 8 Low. I found no cause for the open fault `connect-mode-end`. "Sample" is `samples/Darkraise.Remote.Sample`, "WindowsSample" is `samples/Darkraise.Remote.WindowsSample`; line numbers are those of the snapshot.

## Findings

F301 [Medium] samples/Darkraise.Remote.Sample/Connect.cs:71: a remembered password that the host has refused is kept when the connect then ends by Ctrl+C or by a "no" to the weak-algorithm question.
- **What goes wrong:** with `connect --remember` and an outdated entry, the program says "That was refused. Password of …". Whoever presses Ctrl+C there leaves the entry in the store, and every later connect sends the refused password again. That counts towards an account lock. `forget` is the way round.
- **Evidence:**
  - `catch (Exception) when (cancel.IsCancellationRequested)` holds only `EndAsync` and `Say("cancelled")`.
  - `DropRefusedAsync` is called only in the other handler, under `failure is SshAuthenticationException refused` (line 81).
  - A "no" at line 206 throws a plain `RemoteException`, so it misses that condition too.
  - WindowsSample/README.md:32 promises "is sent once, then removed, and you are asked".
  - `RememberedPasswordTests` covers an empty line after the refusal, but not Ctrl+C.

F302 [Medium] samples/Darkraise.Remote.WindowsSample/RememberedPassword.cs:148: a stored password is not forgotten when the server hangs up in place of refusing it, and `check` has the same gap.
- **What goes wrong:** the module makes this an `SshAuthenticationException`, but its `Attempts` has no entry for the password. So `isRefused` is false, the entry stays, and the same password goes out at each connect without the person ever being asked. In `check` (Sample/Scenarios.cs:165), `_isPasswordRefused` stays false, so `keyboard-interactive` sends the refused password a second time, against rule 17.
- **Evidence:**
  - `attempts.Any(static attempt => attempt is { Method: Password, Outcome: SshAuthenticationOutcome.Refused })`, and in Scenarios.cs `when (refusal.Attempts.Any(attempt => attempt.Outcome == SshAuthenticationOutcome.Refused))`.
  - SshAuthenticatorWalk.cs:70-75 records only `_refusedSoFar`, which is set for keys alone, under the comment "A server hangs up in place of its last refusal."
  - `A_server_that_hangs_up_after_refusals_ends_the_login_with_its_attempts` pins that the unanswered attempt is missing.
  - The sample's own test uses `PasswordTries = 1` on a peer that still answers with a failure.

F303 [Medium] samples/Darkraise.Remote.Sample/Terminal/SystemTerminal.cs:89: on a Windows console, every non-ASCII character of a question or its echo is shown as U+FFFD.
- **What goes wrong:** `_ = Console.Out;` (line 25) fixes .NET's console encoding to the original code page. Raw mode then calls `SetConsoleOutputCP(Utf8)` (WindowsConsole.cs:40), and the question is shown after that. Affected are `Passphrase of C:\Users\Jürgen\…`, a server's `Contraseña:` and typed `ü`, on every console whose code page is not already 65001.
- **Evidence:** `public void Show(string text) => Console.Error.Write(text);`. I ran the same order in a console of its own (`<scratch>\f3check\cp.ps1`). It started at code page 437 and changed the console to 65001. `Console.Error.Encoding` stayed 437, and `Jürgen` was read back from the screen as `J<U+FFFD>rgen`.

F304 [Medium] samples/Darkraise.Remote.Sample/Connect.cs:196: the weak-algorithm question can be put while the login's password question is still open.
- **What goes wrong:** an old server refuses an RSA key and then hangs up while the person types the password. That is an `SshAuthenticationException` with `LegacyMightHelp`.
  - The program goes straight to a question that echoes, so the rest of the password appears on the screen.
  - The old question also ends on its own flow, and its `Restore()` puts the first mode back whatever the new question has set.
- **Evidence:**
  - Lines 196-204 go from the `catch` to `questions.ConfirmAsync(…)` without `EndAsync`, although Questions.cs:138 says "A connect that was cancelled or lost does not wait for the question that it has put."
  - `ConfirmAsync` asks with echo `true` (Questions.cs:133).
  - `ScriptedTerminal` counts nested modes and the real terminal does not, so no test would see it.

F305 [Medium] samples/Darkraise.Remote.Sample/Connect.cs:57: the shell is always told `xterm-256color`, whatever `TERM` says here.
- **What goes wrong:** this program is not the terminal; it runs in the user's. With `TERM=linux`, `screen` or `dumb`, programs on the host send sequences that the terminal does not have. The way round is `SetEnv TERM=…` in the `ssh_config`.
- **Evidence:** `host.ShellOptions.Terminal.Size = terminal.Size;` is all that is set of the terminal. `TerminalType` defaults to `"xterm-256color"` (SshTerminalOptions), and SshHostResolverShell changes it for `SetEnv` alone.

F306 [Low] samples/Darkraise.Remote.Sample/Questions.cs:87: a server can still write a line that looks like this program's own.
- **What goes wrong:** the account stands before the first line only of an instruction, and before no line of a banner (line 124). An instruction such as `x\nPassphrase of /home/me/.ssh/id: ` reads as this program's question. The real prompt below it does carry the account.
- **Evidence:** `Say($"({account}) {RemoteText.Escape(text, keepLineBreaks: true)}");` against the summary at line 73, "so that a server cannot ask in the name of this program".

F307 [Low] samples/Darkraise.Remote.Sample/README.md:167: "`connect` only the key of a host that you have said yes to" is untrue with `StrictHostKeyChecking accept-new` or `no`.
- **What goes wrong:** the key is then stored without a question. Line 43 ("`yes` stores the key") has the same gap.
- **Evidence:** SshHostResolverTrust.cs, `StoreNewAsync`: `{ Status: HostKeyStatus.Unknown, CertificateProblem: null } => ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember)`.

F308 [Low] samples/Darkraise.Remote.Sample/Connect.cs:278: on Windows each path is shown with doubled backslashes, as `C:\\Users\\me\\.ssh\\config line 3`; Questions.cs:62 does the same for the passphrase.
- **What goes wrong:** the path cannot be pasted as shown.
- **Evidence:** `RemoteText.Escape(line.Directive.File)`. The module avoids this for its own messages with the internal `EscapePath`: "the backslashes of one of Windows would double".

F309 [Low] samples/Darkraise.Remote.Sample/TypedLine.cs:26: an arrow key typed at a hidden prompt adds `[A` to the password.
- **What goes wrong:** only the ESC is dropped, so the password is refused and nobody sees why.
- **Evidence:** `if (key < 0x20) { return ""; }` under the comment "such as the start of an arrow key".

F310 [Low] samples/Darkraise.Remote.Sample/Connect.cs:324: a failure to read the local input is swallowed.
- **What goes wrong:** the shell then stays open with a dead keyboard and no word about it, because the other flow never sees this failure.
- **Evidence:** `catch (Exception error) when (IsEndOfShell(error))` takes every `IOException`, also "The console refused: …" of WindowsConsole.cs:110. Its comment says "The flow that reads the shell's output says so."

F311 [Low] samples/Darkraise.Remote.WindowsSample/RememberedPassword.cs:71: Ctrl+C during `forget` ends the program with an unhandled exception and a stack trace.
- **What goes wrong:** the token is cancelled by `Attended`, and nothing above catches the `OperationCanceledException`. `connect` and `serial` both do.
- **Evidence:** `catch (Exception failure) when (failure is RemoteException or ArgumentException)`, and `Program.Main` has no `catch`.

F312 [Low] samples/Darkraise.Remote.WindowsSample/RememberedPassword.cs:138: the typed password stays in memory for as long as the shell is open, although nothing needs it once `KeepAsync` has run.
- **What goes wrong:** people copy this class, and `RemoteSecret` exists to be erased early.
- **Evidence:** `public void Dispose() => _typed?.Dispose();` is the only erasure after a login, and Command.cs:75 holds the object around the whole `RunAsync`.

F313 [Low] samples/Darkraise.Remote.Sample/Connect.cs:214: a jump host with the same address and port as the target is taken for the target.
- **What goes wrong:** the person is asked about weak algorithms, and a yes sets them on the target, which was not the host that failed. The second connect then fails as the first did.
- **Evidence:** `refused.Endpoint == new RemoteEndpoint(options.Host, options.Port)`, under the comment "a yes would weaken the wrong connection". `IsOfTarget` (line 221) rules this case out for passwords with `!host.JumpHosts.Any(IsAt)`.

## The open fault, `connect-mode-end` at Dropbear 2013.60

I found no cause. I read these parts:
- `Connect.RunShellAsync` with its three flows, `Terminal/`, and `SshShell`
- `SshChannel` with its buffers, windows and requests, `SshChannelMultiplexer`, and `AsyncSignal`
- the send, receive and close loops of `SshTransport`, `PacketOpener`, and the CTR cipher with its MAC

I saw no lost wake-up. Closing the connection has two waits of one second each. The only waits without a limit are `shell.ReadAsync` and `shell.Completion.WaitAsync` (Connect.cs:292 and 304), and both end with the server's EOF and CLOSE or with the end of the connection. So the new line of `sample.py` separates the two: "echoes again" means the EOF came and the CLOSE did not, and "is in the raw mode" means that not even the EOF was seen.

## Asked items

18: not in my part.
19: in part. `samples/Darkraise.Remote.Sample` (`check`, `connect`) and `samples/Darkraise.Remote.WindowsSample` deliver it. What lacks is F301 to F305, against "fit to be copied" and rules 17 to 19 and 23.
20: in part. Both samples use the public API alone, with no `NoWarn` and no mark left, and their READMEs are there. What lacks is F307. The API itself is not in my part.
40: in part. `flows.md` C1 to C11 and V1 to V4 name tests for the samples' flows. The ways to fail of F301, F302 and F304 have none, and the Windows console is left to a person.
41: not in my part.
42: not in my part.
43: not in my part.

## Counts

Blocker 0, High 0, Medium 5, Low 8.

## Not checked

- I built nothing and ran no test, so F301, F302 and F304 are shown by reading the code. F303 is shown by the console check above.
- **`WindowsConsole.cs`:** the declarations are right as I read them. From the IL of the SDK's source generator, `Span<char>` with UTF-16 is pinned and not copied, so `ReadConsoleW` fills the caller's buffer. I tried no real console with keys.
- **`UnixConsole.cs`:** the `termios` calls are read, not run. macOS was not looked at beyond the constants.
- I did not read the publish logs, the CI runs or `git log -p` of the tests, nor Dropbear's source.
- I opened the samples' tests only where a finding needed them; they are part 4.

# Reviewer 4

Split 4 of the review: the sample's tests, read against the sample's code in the head snapshot. Nothing was built or run, so each finding rests on a quote or a search. Short paths are used below:
- `T/Sample` = `tests/Darkraise.Core.Tests/Remote/Sample`
- `Win/Sample` = `.../head/tests/Darkraise.Win32UI.Tests/Remote/Sample`
- `S/` = `.../head/samples/Darkraise.Remote.Sample`

## Findings

**F401 [Medium] T/Sample/ScenariosTests.cs:763: every whole run of `check` in the tests has the real 10 s wall-clock limit for each scenario, so a stalled machine turns a scenario into `FAIL`.**
- What goes wrong: the local check and the push run go red under load with nothing broken. This is a candidate cause of the open fault in `Without_a_password_two_scenarios_are_skipped_and_the_rest_runs`. I can show that load can reach the limit, not that it did that time.
- Evidence:
  - The line is `int code = await Check.RunAsync(scenarios, output, time ?? TimeProvider.System, cancel ?? Token);`. Only `A_scenario_that_takes_too_long…` passes a `ManualClock`.
  - Log, phase 13: "the first read of a private key file that was just written took 10.01 s at times".
  - The mend of phase 13 covers key files alone (`WriteKeyFile` reads the file once).
  - `new-host` and `refused-host-key` (`known_hosts`) and `ssh-config` (`config`) still write a new file and read it inside their own 10 s. `SampleServer.ScenariosAsync` writes a new `known_hosts` that `known-host` is the first to open.
  - Two such stalls plus about 3 s of work make the 23 s and exit code 1.
  - A second limit that load can reach: `KnownHostsFileStorage.TryMoveAsync` gives up after "375 ms". An `AddAsync` then throws, or `new-host` is asked twice.
- `ManualClock.cs` says it exists "so a loaded machine's late timer callbacks never decide a result". Passed by default here, it would leave only the test's own 30 s.

**F402 [Medium] T/Sample/ScenariosTests.cs:161: `A_refused_password_is_sent_by_no_other_method` does not count how often the password itself goes out.**
- What goes wrong: if `MaxAttempts = 1` (`S/Scenarios.cs:158`) is lost, the wrong password is sent three times and every test stays green. The user's account or address is locked. That is S-4's fault, and rule 17 says "no refused key or password is sent twice".
- Evidence:
  - The asserts are only `Assert.StartsWith("FAIL password: SshAuthenticationException: ", lines[3])`, the skip line, the sum and `Assert.Empty(await server.AnswersAsync())`.
  - The module's default is `MaxAttempts … = 3`, and the scripted server "names it for ever".
  - `LoginsAsync` exists and is not used here. The key's twin does count: `Assert.Equal(1, server.RefusedKeys)`.
- The same holds for `keyboard-interactive` alone with a wrong password (`Scenarios.cs:175`). No test has that case. Without its `MaxAttempts = 1` the second round is declined, and the refused password is reported as a `skip`.

**F403 [Medium] S/Connect.cs:147: no test and no job runs `connect --key FILE`.**
- What goes wrong: the option is named in rule 18, and the README says it "takes the place of every key and agent that the files name". It could be ignored, or lose its passphrase question, with nothing red.
- Evidence:
  - The untested branch is `if (arguments.KeyFile is { } key) { named.Add(new SshPublicKeyAuthentication([key], questions.AskPassphraseAsync)); }`.
  - A search for `--key` and `KeyFile` in the connect tests finds only the parsing (`ConnectArgumentsTests.cs:11,18,31`, `CommandTests.cs:12`) and `SampleServer.KeyFile`, which becomes an `IdentityFile` line.
  - `tools/remote/sample.py:363` starts `connect` with `--config`, `--known-hosts` and `--legacy` alone.

**F404 [Medium] T/Sample/ConnectArgumentsTests.cs:19: nothing shows that `--agent <path>` reaches an agent, by a socket or by a pipe.**
- What goes wrong: row C6 says "An agent by socket or pipe". If `ReadAgent` made a socket connector for `\\.\pipe\…`, or the reverse, no login by a named agent would work and all tests would pass.
- Evidence:
  - The only check of the choice is `Assert.NotNull(arguments.Agent);`.
  - `A_security_key_of_an_agent…` replaces the parsed value (`given with { Agent = agent }`). `Without_the_agent_that_was_named…` uses a path where nobody listens. `sample.py` never passes `--agent`.

**F405 [Medium] S/Program.cs:33: Ctrl+C at `check` is held by no test; the tests cancel a token of their own in its place.**
- What goes wrong: rule 19 wants "Ctrl+C cancels a token and cleans up", and rows K9 and N41 name it. If this handler is wrong, the program dies at the key and leaves its directory on the server and its folder here. That is S-6, the fault it was built for.
- Evidence:
  - The handler is `Console.CancelKeyPress += (_, pressed) => { pressed.Cancel = !cancel.IsCancellationRequested; cancel.Cancel(); };` in `Program.cs`, which the test projects exclude.
  - A search for `SIGINT|CancelKeyPress` in `tools/remote`, `test_remote_sample.py` and `RemoteSampleTests.cs` finds nothing. `sample.py` sends Ctrl+C and SIGTERM to `connect` alone.
  - `by-hand.md` has no step for it.

**F406 [Medium] Win/Sample/RememberedPasswordTests.cs:200: `No_two_hosts_users_or_ports_share_a_password…` reads the private keys in the `~/.ssh` of whoever runs it.**
- What goes wrong: rule 18 says "none reads or writes the `~/.ssh` of the machine it runs on". On the owner's PC each run of the Windows half opens and parses the owner's own keys, 13 times.
- Evidence:
  - The test's `ssh_config` has `Host *`, `User bob` and `IdentityAgent none`, and no `IdentityFile`. It is resolved by `new SshHostResolver(new SshConfiguration(config))`.
  - Without such a line `SshHostResolverKeyFiles.ListFiles` gives `DefaultNames.Select(name => (lines.Machine.Join(directory, name), …))` for `id_rsa` to `id_ed25519_sk` in the user's folder. `LookAtAsync` reads each "as the host is resolved".
- `IdentityFile none` in that file ends it, as `RemoteSampleTests.cs:133` has it.

**F407 [Low] S/Connect.cs:115: four things that `connect` says have no test.**
- What goes wrong: a person is not told that forwards were not opened, that a command was not run, that a key was not stored, or that the host signed weakly, and nothing turns red.
- Evidence: a search of `tests` and `tools` finds none of these texts, and no config of these tests has a forward or a `RemoteCommand` line:
  - `This program opens none.`
  - `The files ask for a command without a terminal.` (`Connect.cs:122`)
  - `, which is weak` (`Questions.cs:48`)
  - `The key could not be stored:` (`Questions.cs:128`)

**F408 [Low] T/Sample/ConnectTests.cs:359: the row for a server that hangs up at a question cannot fail on its words.**
- What goes wrong: row C9 wants the words of the loss. If the person saw `cancelled`, or nothing, the row would stay green. That is close by, because `EndAsync` cancels the same source before the failure is described.
- Evidence: the row is `[InlineData("the server hangs up at a question", "127.0.0.1")]`. The hang-up fires only once `PasswordCue = "Password of user@127.0.0.1"` is on the screen, so `Assert.Contains(words, terminal.Shown)` is already true.

**F409 [Low] T/Sample/ScenariosTests.cs:318: the check that a bad key file is named cannot fail.**
- What goes wrong: for K10, a line that does not say which file is missing, damaged or locked would pass.
- Evidence: the check is `Assert.Contains("key", lines[0]);`. The message always has `The server accepts {…}`, and the server's default methods are `["publickey", "password", "keyboard-interactive"]`.

**F410 [Low] T/Sample/QuestionsTests.cs:76: `A_line_that_is_too_long_takes_no_more_and_rings` shows that nothing rings.**
- What goes wrong: the test's name and the comment at `TypedLine.cs:12` ("the terminal rings") mislead a reader. At a password or passphrase, what goes beyond 1,024 bytes is dropped without a sign and the cut one is sent. The `"\a"` of an answer that is shown has no test.
- Evidence: the test asks by `AskPassphraseAsync` (`echo: false`) and asserts `Assert.Equal("Passphrase of key: \r\n", terminal.Shown);`. The code shows it only `if (echo && shown.Length > 0)`.

**F411 [Low] S/Scenarios.cs:510: the 10 s for cleaning up are held as a number and not as a limit.**
- What goes wrong: rule 17 gives "10 s for cleaning up". A server that hangs during the clean-up could hold the program for ever after Ctrl+C with nothing red. K12's tests have only a server that refuses.
- Evidence: `CleanUpTime` stands in `Scenarios.cs:35,510`. The only test that names it is `test_remote_sample.py:337`, which reads the number out of the source with a regular expression.

**F412 [Low] Win/Sample/SerialSessionTests.cs:18: on a computer without a port the list of ports is never shown.**
- What goes wrong: V3's "the list" is then only the sentence that there is none, and wrong lines for real ports would pass.
- Evidence: the test compares with the machine's own `SerialTerminal.GetPortNames()`. On this PC `reg query HKLM\HARDWARE\DEVICEMAP\SERIALCOMM` answers "unable to find the specified registry key". `ListAsync` has no way in for names of a test.

**F413 [Low] head/tests/Darkraise.Tests/Remote/RemoteSampleTests.cs:107: the check that no temporary folder stays cannot fail any more.**
- What goes wrong: only a reader is misled. The folders are held elsewhere, in `Every_scenario_goes_through` and the two cancel tests.
- Evidence: the check is `Assert.Empty(Directory.GetFileSystemEntries(folder.FullName, "darkraise-remote-sample-*"));`. `known-host` fails there and makes no folder, and since phase 12 every other scenario is skipped before it starts.

## The asked items

- 18: not in my part.
- 19: delivered as far as my part goes. `T/Sample` and `Win/Sample` run `check`, `connect`, `forget` and `serial` against the scripted server, agent, Pageant, vault and serial device, and `RemoteSampleTests` runs the program. The native builds and the public-API rule at publish are parts 3 and 6.
- 20: not in my part.
- 40: in part. No test holds `connect --key` (F403), a login by `--agent <path>` (F404), Ctrl+C at `check` (F405), or that a refused password goes out once (F402). F407 to F412 are weaker proofs of rows C3, C7, C9, K10, K12 and V3 and of rule 17. The other rows of sections K, C and V, and N39 to N41, N43 to N45, N47 to N51 and N53, name tests that can fail and prove what the row says.
- 41: not in my part.
- 42: not in my part, but F401 makes the check of each phase red under load.
- 43: not in my part.

**Counts:** Blocker 0, High 0, Medium 6, Low 7.

## Not checked

- No test was run and no fault was planted. That F402 to F412 would stay green is by reading.
- The cause of the red run in phase 18 is not proven. The Log keeps no scenario name.
- `connect-mode-end` at Dropbear 2013.60, the job runs of push 3 and push 4, and the pseudo terminal of `sample.py`.
- `Terminal/*` (the raw mode of Unix and Windows) and `by-hand.md`. No test of this part reaches them.
- The real Credential Manager and Pageant tests were read only. They skip on this PC.
- N42, N46 and N52 belong to the tools part. I read their tests only where a finding needed it.

# Reviewer 5

I read everything from the snapshot of the head. The numbers in the documents are the ones that were measured. What is missing is mostly what stands beside them.

**What holds**
- Every wide-build figure in `evidence/performance-runs.md` ("The runs that count") and in the README's *Performance* equals the two new lines of `results.jsonl`, after rounding.
- The measured commit c7d2a95c7 has the same tree as 04a44c462 (`2945897da2e6…` both). After it, only marks, usings, comments and package metadata changed under `src/Darkraise`.

**Findings**

F501 [Medium] src/Darkraise/Remote/README.md:1858: the README prints the 32-commands row (0.54) and the keystroke row (0.82) without saying what the reference's time holds
— Every timed pass of the reference starts 32 `ssh` programs under `timeout`, on one CPU. The keystroke reference is a Python loop with two pipes around `ssh`. The README's only caveat covers the connect and `sftp`, so a reader takes 0.54 as the speed of the protocol code. Rule 26 wants the meaning of a number beside it, and `draft-bench.md` B-7 says "Never quote it as a win". Only the benchmark README has the caveat, and *Performance* does not link to it.
— evidence:
  - README:1858 `| 32 commands at once that write 4 MiB each | 159 ms | 295 ms | 0.54 |`, and the only caveat, line 1871: "`ssh` starts a process for each connect and the module does not"
  - `tools/benchmarks/openssh_bench.py:592`, inside `one_pass`: `running.append(start(command, PROGRAM_LIMIT, stdout=output, stderr=subprocess.PIPE))`
  - Same ledger line (run 51983592469): the reference spends 0.231 CPU s on `channels`. It spends 0.139 on `rekey-nistp256`, which moves the same 128 MiB and makes at least 128 key exchanges as well.

F502 [Medium] tools/tests/test_bench_report.py:269: the test needs one single commit in the ledger that holds every `remote.*` row of `rows.json`
— Whoever adds a remote row gets a red `tools` job. The row has to be pushed before it can be dispatched, and its ledger line can only come in a later commit. All the other remote rows must then be measured again at that same commit. The file is not in `REST_FILES`, so push runs run it.
— evidence: `self.assertIn(expected, [set(rows) for rows in kept.values()], "no commit has a kept number of every remote row")`. The same comparison over today's two files gives True, and False with one more id in `expected`.

F503 [Low] src/Darkraise/Remote/README.md:1839: the README names the server as the limit, which no run measured, and leaves out the CPU cost, which every run measured
— Both sides' CPU is taken on the client only (`RUSAGE_CHILDREN`, `Environment.CpuUsage`); nothing measures `sshd`. A reader sees 0.97 and 0.98 for downloads and not that the module spent about a third more CPU on them. That is the thing B-3 calls invisible in the ratio.
— evidence: "In most rows of files the server is the limit of both sides." The ledger's `cpuSecondsPerPass`:

| Row | Module | OpenSSH | Module over OpenSSH |
|---|---|---|---|
| GCM download | 3.582 | 2.677 | 1.34 |
| ChaCha20 download | 4.636 | 3.593 | 1.29 |
| keystroke | 0.069 | 0.031 | 2.23 |

F504 [Low] tests/Darkraise.Benchmarks/README.md:505: the module's lead in a connect is put down to the start of `ssh`, and the run's own CPU column rules that out
— The lead is 87 ms a connect in run 51983592469 and 88 ms in run 51983649349. The whole client program, its start and `timeout` included, used 7.8 and 9.5 ms of CPU. So about 80 ms of the lead is waiting; B-1 suspects that `ssh` sets TCP_NODELAY late. Whoever reads the connect ratio, or `c` in the ratio without the connect, takes it for process start. The plan's Log says that nobody has measured how large that part is, but this column bounds it.
— evidence: "A pass of an SFTP row begins with a connect, in which the module is faster by the start of `ssh`."; `remote.connect-ed25519` for ten connects: `managedMs` 287.66, `nativeMs` 1160.80, native `cpuSecondsPerPass` 0.0783.

F505 [Low] tools/benchmarks/openssh_bench.py:461: the CPU time of the reference leaves out the Python loop, and no document says so
— On `keystroke` and the `rekey-*` rows, Python itself writes and reads the pipes, 128 MiB a pass on the rekey rows. Its CPU is not in `RUSAGE_CHILDREN`, while the module's number holds its own reading. The CPU columns therefore hurt the module there (0.252 against 0.139 on `rekey-nistp256`). `performance-runs.md` calls the column only "seconds a pass, module / OpenSSH".
— evidence: `usage = resource.getrusage(resource.RUSAGE_CHILDREN)`; the loop in `rekey` is `source.read(memoryview(arrived))`, in the parent process.

F506 [Low] tests/Darkraise.Tests/Benchmarks/RemoteRowsRunTests.cs:57: the only check on the managed CPU time cannot fail when it is never measured
— If `TimeAsync` stopped adding up `CpuUsage`, the value would be 0 and every test would stay green. `run.py` does not validate the field either, and `ledger` keeps a null. Rule 26 wants this number for every row. The reference's twin does ask for more than 0 (`test_bench_openssh.py:235`).
— evidence: `Assert.InRange(result.GetProperty("cpuSecondsPerPass").GetDouble(), 0, 60);`; no other test names `CpuTime` or the managed value.

F507 [Low] tests/Darkraise.Tests/Benchmarks/RemoteRowServer.cs:25: rule 28 asks for a run "in memory", and the test runs over a loopback socket and files on the disk
— Nothing breaks, and the Log gives a sound reason. It is still a departure that is neither the owner's word nor an `Owner choice` line, and `flows.md` B2 still says "runs in memory".
— evidence: `private readonly TcpListener _listener = new(IPAddress.Loopback, 0);`

**Asked items**

18: `Rows/RemoteRows.cs`, `openssh_bench.py`, `run.py`, the two lines of `results.jsonl`, `performance-runs.md` and the README's *Performance*. Every row of R7 has its number in the wide build, and the connect and ChaCha20 rows also in the default build (A6). F501 and F503 concern what stands beside the numbers.
19: not in my part
20: not in my part
40: for the benchmark rows, `RemoteRowsRunTests`, `RemoteRowsTests`, `test_bench_report.py` and `test_bench_openssh.py`, with F506 and F507; the rest is not in my part
41: `bar` with `gated: false` in `rows.json`; `ci.yml`, job `bench`, `if: github.event_name != 'push' && inputs.bench`. By the ledger, and by `performance-runs.md` for the default build, every row with a bar holds by both ratios and no spread straddles a bar, so no mend was due (A7).
42: not in my part
43: not in my part

**Counts:** Blocker 0, High 0, Medium 2, Low 5.

**Not checked**
- The raw `bench-report.json` files and the runs at GitHub. The default build's numbers, the first runs of phase 3 and the counters run have no ledger line. I could only see that the README and `performance-runs.md` agree on the default build.
- Whether both sides make the same number of key exchanges. The code fails a side below 128, but it neither reports nor compares a higher count.
- What causes the wait in `ssh`'s connect, and whether `sshd` really is the limit of the SFTP rows.
- OpenSSH's sources, the spike's numbers that the README quotes (741 and 1,108 MiB/s), and the list of processors that lack x86-64-v3.
- No test was run and nothing was built. `test_bench_run.py`, `test_bench_openssh.py` and the acceptance files I read only in the diff and in parts. The workflow I read only in the `bench` job and the concurrency group.

# Reviewer 6

**Review of part 6: CI, tools, guards, unmarking**

I found no limit raised, no floor lowered without its tests having moved, and no guard loosened. `remote-sample` cannot be green when a scenario did not run.

F601 [Low] src/Darkraise/Remote/CLAUDE.md:7 (also lines 3-4): the guide still sends the reader to the module's README for the layer table, RG1 to RG8 and S1 to S11, and to the wrong folder for S1 to S11 — phase 17 moved those texts to `INTERNALS.md` and phase 4 moved the S rules to `tests/Darkraise.Core.Tests/Remote/Surface`. The unmarking commit rewrote this very line and left it. The guide loads in every session that touches the module and never names `INTERNALS.md` — evidence: "its layer table, the guard rules RG1 to RG8 and the rules S1 to S11 of its public types are in `src/Darkraise/Remote/README.md`; `tests/Darkraise.Tests/Remote/Guards` enforces the rules"; `grep -c "RG1\|S1 to S11\|layer table" src/Darkraise/Remote/README.md` gives 0

F602 [Low] docs/guides/projects.md:35: words are missing in the sample's entry — it now reads as if `sample.py` ran the sample against the scripted server, although it runs against the real ones — evidence: "both in the `remote-sample` job through `tools/remote/sample.py` against the scripted server by `Darkraise.Tests.Remote.Sample` of `Darkraise.Core.Tests`"

F603 [Low] .github/workflows/portable-tests.yml:1651 and docs/guides/ci.md:11: both say the sample runs once a server — since phase 14 it starts four times at each: `check`, then `connect` with redirected input and twice on a pseudo terminal. Whoever sizes the 4-minute step from this text counts too few — evidence: "runs the sample once a server, side by side"; "runs it once a server through `tools/remote/sample.py`"; against `for drive in (drive_shell, drive_signal):` at sample.py:381, behind the redirected start at :375

F604 [Low] tools/tests/test_remote_sample.py:3: the promised bound on started programs is wrong — phase 16 added a fourth server to one test and left the head as it was — evidence: "The file starts at most 50 programs, one agent and six others at a time". Counted from the servers of its six runs (agent, `ssh-add`, `check` and three `connect` each): 14 + 18 + 14 + 10 + 2 + 1 = 59, plus `ps` and `ss`; beside the agent eight run at a time (four `check`, four `connect`). Each still has its own `timeout`, so nothing can hang

F605 [Low] tools/remote/sample.py:226 and :246: `connect-mode-end` and `connect-mode-signal` cannot go red when the sample itself fails to give the terminal back — they compare the mode only after the program has ended, and by then .NET has restored it. No other test touches `UnixConsole.Restore()`, so rule 18's "put back in a `finally`, on a signal too" is unproved for the real terminal. The user's terminal is right after the end either way — evidence: `if terminal.mode() != before:` stands behind `status = terminal.finish()`; SystemTerminal.cs:23 says ".NET notes the mode of the terminal at the first use of its console, and puts that one back at the end of the program."; `grep -rn "UnixConsole\|SystemTerminal" tests --include=*.cs` finds nothing

F606 [Low] docs/dforge/work/2026-12-26-1046-remote-stable/plan.md:457: A10 is not met as written ("every check took at most 60 s without the queue's wait") — phase 18 logs 77 s and no shorter run, phase 3 logs 66 s, phase 5's second run 68 s with 6 s of queue. The plan's remedy, making the slowest new tests faster in the same phase, is not logged for any of them. It breaks nothing now, but the report must not call A10 met — evidence: "Check: 77 s for `tools/remote-check.sh`, 40 of them the build of the changed sources beside another session's"

**The questions you put**
- **Limits:** the time limits and floors of all four workflows, base against head, differ only in the new jobs, the two moved floors and the runner floor, which rose from 37 to 39.
- **Floors:** `remote` went from 2300 to 4480 and `others` from 6000 to 3820. The sum is still 10600, and the Log gives 2,186 moved tests.
- **Guards:**
  - RG5 now reports any mark on a type (nested or internal too), a member, a parameter, the assembly or its module, with counterexamples.
  - S1 to S11 only got stricter when they moved. In a native build they return at once, as rule 15 says.
  - `Each_part_defines_the_collections_…` no longer needs a name in `others`. That is right, because no file outside `Remote/` and `Git/` names a collection.
- **`remote-sample` green without a scenario:** no.
  - The names must equal the list in order, and only Dropbear may skip `keyboard-interactive`.
  - All five `connect` results start as "it was not run".
  - `servers.py up` announces every service of `compose.yml` or fails.
- **Programs that end by themselves:** yes. Every program `sample.py` starts, `ps` and `ss` included, is under `timeout`. `windows_sample.py` has only its own 30 s limit from outside, within a 3-minute step.
- **The mark:** `git grep -l DRREMOTE001` on the head finds only the three guards.

**The open fault (`connect-mode-end` at Dropbear 2013.60)**

I see no cause in the pseudo terminal of `sample.py`:
- One thread alone reads the master side, without a gap from `after-2` until the program ends.
- The script keeps the slave side open, so no output is lost to a closed terminal.
- `exit 5\r` is one write, made after the raw mode was seen. Its echo shows that at least its text reached the server's terminal.
- Dropping typed input happens only when a mode is entered with `dropsInput`, and the shell's is entered without it.

One doubt about the new diagnosis, which I could not try without Linux: `ps` runs unprivileged (sample.py:257), and the container's processes belong to other users. Their `wchan` will probably show as `-`, so the listing may not say what Dropbear or bash waits for. `sudo`, which the job already uses, would show it.

**Asked items**

18: in part, only the CI side is mine: `bench_build` in both input blocks, checked and passed to publish and `run.py`; a bench run has its own concurrency number
19: the jobs `remote-sample` and `remote-sample-windows`, `sample.py`, `windows_sample.py` and their pins; not confirmed for the last head, because push 4 is unread and push 3 was red by the open fault
20: the mark is gone from both halves, every `NoWarn` and gate 19's three places; guards forbid its return; the rest is not in my part
40: in part, `connect-mode-end` at Dropbear 2013.60 was red in the last run that was read, cause unknown; F605
41: no push run has a benchmark, and `bench` stays dispatch only; the numbers are not in my part
42: in part, F606; four pushes of five used, no limit raised
43: not in my part, but for row 31 (the mark), which is delivered

**Counts:** Blocker 0, High 0, Medium 0, Low 6.

**Not checked**
- Nothing was built, and no test or workflow was run. I ran only greps, a count, and `drive_shell` and `drive_signal` against a stand-in.
- No CI run was read: push 4, the Windows dispatch, and the claimed job times and test counts.
- The 450 or so files where only the attribute and its `using` went were checked by grep, not read.
- `measure.sh`, `planted.py` and the benchmark tool tests were not read; `work_check.py`, `unmark.py` and `before_push.sh` only in part.
- What Dropbear 2013.60 does at the end of a shell was not looked at in its source.

# From the session that runs the gates

F701 [High] tools/remote/sample.py:221: `connect-ctrl-c` is red now and then for a race in the script. Push run 51992173469 (OpenSSH 10.6) and run 51992173615 (Dropbear 2013.60), both on 981466756: "'after-2' did not come: in 10 s", and `connect-mode-end` "not reached". The transcripts end in both with `run-2\r\n^Cecho after-$((1+1))\r\n` and no prompt: the server's terminal took the Ctrl+C (it echoed ^C), but `sleep 25` ran on. `terminal.send("\x03")` follows as soon as `run-2` is read. That line is printed by the builtin `echo` of bash, before bash has forked `sleep` and has given it the terminal, so the signal can go to bash alone, which then waits for `sleep` to its end. Mend meant: `sh -c 'echo run-$((1+1)); exec sleep 25'`, so that the program that has to be ended says itself that it runs in the foreground; nothing is asked less. Not reproduced: there is no Linux here. Logs: sample-51992173469.log line 361 and sample-51992173615.log line 427, in <scratch>/.

# The judge on the mends, b102c3f77

N1 [High] tests/Darkraise.Tests/Remote/RemoteSampleTests.cs, `Run_CheckThatGetsCtrlC_EndsItsScenarioAndSaysSo`: it takes `timeout` for the parent of the
sample. Where `LimitedProgram` falls back to perl, perl becomes the sample, `pkill -P` finds nothing, and the test is red: on macOS, on which a
release waits (`publish.yml`).

N2 [Medium] src/Darkraise/Remote/Ssh/Authentication/SshAuthenticatorWalk.cs:77: a password that got no answer in time, after an earlier refusal, is
recorded as `Refused`, although nobody hung up. The server may wait for an approval on another device; the Windows sample then forgets a right password.

N3 [Medium] samples/Darkraise.Remote.Sample/Questions.cs:161 (what is left of F304): what a person goes on typing for the password that was given up is
still echoed as the answer to the next question.

N4 [Low] src/Darkraise/Remote/Ssh/Forwarding/SshForward.cs:333: disposing an `SshReconnectingConnection` raises `Failed` twice for each forward that
listened: "This side has closed the connection." and then the wrapped `ObjectDisposedException`, whose message differs.

N5 [Low] samples/Darkraise.Remote.Sample/Connect.cs:63: Ctrl+C at the question of another method keeps a refused stored password when it was asked for
only once (`NumberOfPasswordPrompts 1`, or a server that drops the method). It goes out again at the next connect; `forget` is the way round.

N6 [Low] tools/tests/test_bench_report.py:269: the test's name says "that the readme shows", but it goes by the constant `SHOWN` and never reads the
README; the check of the count compares a constant.

N7 [Low] .github/workflows/portable-tests.yml:626: the comment over the job still has the old split of the test parts (the SFTP tests are in `ssh` now).

# The judge on the mends of five Lows, a2a454d80

F201, F202, F309, F311 and N5 are gone, and nothing is broken by them. Found beside them:

P1 [Medium] samples/Darkraise.Remote.WindowsSample/RememberedPassword.cs, `KeepAsync`: it stores the right password in place of a refused one and leaves
the flags of the refused one set, so a cancel or a loss in the shell removes the right one. Mended in 08caab6e5; the judge: gone.

P2 [Low] the same method: when the store cannot write the new password and the shell then ends well, the refused one stays and goes out once more at the
next connect. The person is told that the new one could not be remembered. Not mended; a `DropAsync` in that `catch` would close it.
