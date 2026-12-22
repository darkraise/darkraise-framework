# Net, mailing and API defects Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the audited defects D20 to D27 of `Darkraise.Net`, `Darkraise.Mailing`, `Darkraise.RateLimitation`, `Darkraise.Telegram` and `Darkraise.Api`, with the five defects found beside them (register rows 9 to 13), each with a regression test seen failing first.

**Architecture:** `RetryPolicy` decides from the request and the attempt's outcome: idempotent methods and requests marked `SafeToRetry` replay as today, anything else only on an outcome that proves nothing was sent. `RestClient.ExecuteAsync` reads the response head, buffers the body itself up to `MaxResponseBytes`, and reports a missing response as status 0; its handler is a `SocketsHttpHandler` with a pooled connection lifetime. `PingWatcher.Dispose` waits for its loop, the proxy fetch lets cancellation through, the SMTP client reads replies through a bounded reader and refuses data after `STARTTLS`, `RateLimiter` checks its count, `UpdatePoller` skips every failed update, and Swagger is mapped only in Development unless asked for.

**Tech Stack:** .NET 10 (BCL only in `Darkraise`: `System.Net.Http`, `System.Net.Sockets`, `System.Net.NetworkInformation`), ASP.NET Core with Swashbuckle 7.2.0 (`Darkraise.Api`), `Darkraise.Testing` (`tests/Darkraise.Core.Tests`, JIT and NativeAOT), xUnit v3 (`tests/Darkraise.Tests/Api`), GitHub Actions (`ubuntu-24.04`, `windows-latest`, `macos-latest`).

**Spec:** docs/dforge/specs/2026-12-07-net-mailing-api-defects-design.md

**Execution:** inline — `claude --model opus --effort high` — three tasks score 7, and Tasks 5 and 8 carry risk 3 (the watcher's concurrent disposal; the `STARTTLS` and header injection fixes)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-improvement`

**Plan review:** 2026-12-08 — dforge:judge-opus — executability 15 / coherence 16 / coverage 18 / assumptions 16 (round 1)

## Global Constraints

- Nothing changes under `src/Darkraise/{Jobs,Data,Imaging,Settings,DependencyInjection,Text,Documents}`, `src/Darkraise.Jobs.EFCore`, `src/Darkraise.DataProvider.EFCore*`, `src/Darkraise.WpfEx` or `src/Darkraise.Win32UI` (spec §2). Their tests are not edited either; a failure there is reported, not fixed. `NotionApiClient`, `OpenResponseAsync`'s and `DownloadStreamAsync`'s behaviour (uncapped, still throwing) and `Darkraise.Crawling` are not changed.
- Out of scope and not fixed here (spec §2): `ConfigureAwait` use (P37), one SMTP connection per message (P38), the triple body copy of a typed REST call (P43), mail attachments, redelivery of failed Telegram updates and persisting the poller's offset.
- Public surface is exactly spec §3.10. Added: `RestRequest.SafeToRetry`, `RestRequestBuilder.WithSafeToRetry`, `RestClientOptions.MaxResponseBytes`, `RestClientOptions.PooledConnectionLifetime`. Changed: `RetryPolicy.ExecuteAsync` takes the request first (the overload without it is removed); `DarkraiseApiOptions.EnableSwagger` is `bool?`. No public type is added; every helper this plan adds to `src` is `internal` or `private`.
- Each regression test is run and seen to fail on the code before its fix (spec §4): A2 (D20); A7 and A9 (D21); A12 (D22); A14 (D23, watcher); A17 (D23, fetch, and row 10); A19 and A21 (D24); A23 (row 11); A24 and A25 (D25); A29 (row 9); A31 (D27); A16 (row 12); A38 (row 13). Where a test needs a new option or seam to compile (A9, A12, A14, A23), the task adds that member first, unused, and then runs the test against the old behaviour. A test that cannot fail before the fix is reported in the task's ledger line, not kept silently. Tests this plan calls a guard pass before and after.
- An existing test that fails after a change is corrected only when it asserts a behaviour a numbered item of spec §3.10 changes. The ones known from reading: the six `ExecuteAsync` calls of `Net/Http/Retry/RetryPolicyTests.cs` gain a GET request argument (item 2), and the four `ReadResponse_*` tests of `Mailing/SmtpClientTests.cs` change reader. Both keep their names and expectations, because `tests/Darkraise.Core.Tests/migration-baseline.txt` lists tests by name. Any other is added to the task's ledger line as `corrected: <test> — §3.10 item <n>`; an existing test that fails for any other reason means the code is wrong.
- `Darkraise` stays BCL-only with no native import, `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: a change adds no warning (`tools/warnings.sh core`). Every added or changed public member has XML documentation that says what it now does.
- Core tests live in `tests/Darkraise.Core.Tests` on `Darkraise.Testing` (the usings the neighbouring files have, never `using Xunit;`), in the namespace `Darkraise.Tests.<folders>`, so each runs under the JIT and in the NativeAOT host. Only the Swagger tests go to `tests/Darkraise.Tests/Api` (xUnit, `using Xunit;`). No test resolves a host name or reaches a network beyond `127.0.0.1`. No test added here carries `Category=Timing`; a wait that only guards against a hang is written as `.WaitAsync(TimeSpan.FromSeconds(3))` (or the bound the task names), as the neighbouring tests do.
- `Assert.Throws<T>` and `Assert.ThrowsAsync<T>` match the exact type; `Assert.ThrowsAnyAsync<OperationCanceledException>` is used for a cancellation, which arrives as `TaskCanceledException` from some paths.
- Builds and test runs on this host run under the memory cap with an explicit timeout. A filtered run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"` (it builds, runs the xUnit host and `darkraise-core-tests`, and shuts the build server down; alternatives are joined with `|`, each starting `FullyQualifiedName~`). After any other `dotnet` command run `dotnet build-server shutdown`. Never run two core suites at once (earlyoom ends both, exit 143).
- The Integration check exits non-zero today for failures foreign to this epic: Git A7 and A12, the imaging `a27` tests, the tooling acceptance tests a1, a7, a10 and a14 that rerun the core host, and (on Windows and macOS only) the Settings test `a9`. They are expected, reported in the ledger line and not fixed; a failure in a class this plan added or changed is this plan's.
- This session is worktree-isolated: the guard refuses `bash -c '... git ...'` and any line that chains a git command with another command. Run every git command as its own plain call from `/root/repositories/darkraise-framework-improvement`, and run long scripted edits from a script file, not a heredoc. `fd` is not installed: use `rg --files`.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Comments: none by default; one only where the reason is not obvious from the code. Existing comments stay unless their code goes or they become wrong.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution line. `docs/dforge` is git-ignored: its files are staged with `git add -f`.
- Pushes: none before Task 12. Task 12 pushes once with `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/net-mailing-api-defects` (an explicit refspec, no force) and dispatches `ci.yml` once with `windows=true macos=true` (spec §5 and decision 7, consented 2026-12-08). A fix for a red run in this plan's files is pushed the same way. Never `master`, never a tag, no merge (`Finish: keep`), no other worktree (`Worktree: in-place`).
- The run is unattended: nothing is asked of the owner. A choice the spec does not settle goes up the ruling ladder and is recorded with `scripts/auto-run ruling add`; kill only processes this session started.
- Socket errors differ by system: `HttpRequestError` values come from each system's socket errors, a closed loopback port can be refused at once or after a delay, and a reset can surface as a different exception. Tests that read them keep the client's default timeout of 30 seconds (spec §4) and assert only what Contracts C5 and the acceptance statements name.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n, acceptance statements as A<n>. Test paths are under `tests/Darkraise.Core.Tests` unless they start with `tests/`. "The test policy" is `new RetryOptions { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(1) }`.

- **C1 Request mark** (Task 2). `public bool? SafeToRetry { get; init; }` on `RestRequest`; `public RestRequestBuilder WithSafeToRetry(bool safe = true)` on `RestRequestBuilder`, returning the builder; `Build()` copies the value. `null` means "decide by method".
- **C2 Retry policy signature** (Task 2). `public Task<HttpResponseMessage> ExecuteAsync(RestRequest request, Func<Task<HttpResponseMessage>> action, CancellationToken cancellationToken = default)`; the overload without the request is removed.
- **C3 `ScriptedHandler`** (Task 2; `Net/Http/ScriptedHandler.cs`, namespace `Darkraise.Tests.Net.Http`). `internal sealed class ScriptedHandler : HttpMessageHandler`, constructed from `params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] steps`. Step `i` answers call `i`; a call past the last step throws `InvalidOperationException` with the message `ScriptedHandler: no step for call <n>`, `<n>` counting calls from 1. `int Calls` counts the calls and `IReadOnlyList<HttpMethod> Methods` records each call's method. A response whose `RequestMessage` is null gets the request. Static step factories: `Respond(HttpStatusCode status, HttpContent? content = null)` (a new response each call; no content means an empty `ByteArrayContent`), `Fail(HttpRequestError error)` (throws `new HttpRequestException(error, "scripted failure")`), `Stall()` (waits on the token and throws its `OperationCanceledException`). `static RestClient Client(ScriptedHandler handler, Action<RestClientOptions>? configure = null)` returns `new RestClient(options, TimeProvider.System, handler)` with `BaseUrl` `http://stub.test/`.
- **C4 `LoopbackServer`** (Task 1; `Net/LoopbackServer.cs`, namespace `Darkraise.Tests.Net`). `internal sealed class LoopbackServer : IAsyncDisposable`, constructed from `Func<LoopbackConnection, Task> serve`, which runs once per accepted connection on the thread pool; an exception from it closes that connection and is not rethrown. It listens on `127.0.0.1` port 0. Members: `int Port`; `string Url` (`http://127.0.0.1:<port>/`); `int Connections` (accepted so far); `int RequestHeads` (heads read so far); `static int UnusedPort()` (binds `127.0.0.1:0`, reads the port, stops the listener); `static string Response(int status, string body = "", params string[] headers)` (returns `HTTP/1.1 <status> X`, `Content-Length`, `Connection: close`, the given header lines, an empty line and the body, with CRLF line ends); `static byte[] Response(int status, byte[] body, params string[] headers)` (the same head followed by the bytes unchanged, for a compressed body); `DisposeAsync` stops listening, closes every open connection and waits at most 5 seconds for the `serve` calls. `internal sealed class LoopbackConnection`: `int Index` (order of acceptance, from 0); `NetworkStream Stream`; `Task<string?> ReadRequestHeadAsync()` (reads through the first empty line and returns the head's text, or null when the stream ended first; counts into `RequestHeads`); `Task<byte[]> ReadBodyAsync(string head)` (reads the `Content-Length` bytes the head names, none when it names none); `Task<string?> ReadLineAsync()` (the next line without its line end, Latin-1, or null at the end of the stream); `Task SendAsync(string text)` and `Task SendAsync(byte[] bytes)` (one `Socket.Send` each, text as Latin-1); `void Close()` (an orderly close); `void Reset()` (linger on with zero seconds, then close, so the peer sees a reset).
- **C5 Transport failure response** (Task 1). The `RestResponse` `ExecuteAsync` returns when no complete response was received: `StatusCode` is `(HttpStatusCode)0`, `IsSuccessful` is false, `Content` and `RawBytes` are null, `ErrorMessage` is the exception's message and `ErrorException` is the `HttpRequestException` or the `OperationCanceledException`. A cancellation of the caller's token is never such a response: it throws.
- **C6 `SmtpReplyReader`** (Task 7; `src/Darkraise/Mailing/SmtpReplyReader.cs`). `internal sealed class SmtpReplyReader(Stream stream)`; `internal const int MaxLineBytes = 4096`; `internal ValueTask<string> ReadLineAsync(CancellationToken cancellationToken)` returns the next line without its line end, decoded as UTF-8; `internal bool HasBufferedData` is true when the reader holds bytes beyond the last line it returned. A line ends at LF, and one CR directly before that LF belongs to the line end; a CR anywhere else is part of the line. It never returns a partial line.
- **C7 Messages.** Exact strings, each the whole message: M1 `SMTP host contains invalid characters` (the `RawResponse` of the failed `SendResult`, and the message of the `ArgumentException` from `BuildMimeMessage`); M2 `STARTTLS failed: the server sent data after its reply`; M3 `SMTP reply line exceeded 4096 bytes.`; M4 `Connection closed unexpectedly.` (unchanged); M5 `Rate limit exceeded` (unchanged). A refused `STARTTLS` keeps today's form `STARTTLS failed: <reply text>`.
- **C8 `ScriptedSmtpServer`** (Task 8; `Mailing/ScriptedSmtpServer.cs`, namespace `Darkraise.Tests.Mailing`). `internal sealed class ScriptedSmtpServer : IAsyncDisposable`, built on C4 from `Func<LoopbackConnection, Task> script`, serving one connection. `int Port`; `Task<string> Transcript` completes when that connection has ended and holds every byte the client sent, as Latin-1 text: after the script returns, the server keeps reading until the client closes. `static Task AcceptMessageAsync(LoopbackConnection connection, Func<string, string?>? reply = null, Func<string, bool>? closeAfter = null)` plays a server that accepts one message: it sends `220 test ESMTP`, then answers each line it reads until the stream ends: `EHLO` with `250 test`, `MAIL FROM` and `RCPT TO` with `250 OK`, `DATA` with `354 go`, then reads lines up to the line `.` and answers `250 queued`, and answers `QUIT` with `221 bye`. When `reply` returns a non-null text for a line, that text is sent in place of the default (each reply ends with CRLF). When `closeAfter` returns true for a line, the server sends that line's reply, calls `Close()` on the connection and answers nothing more.

## Assumptions (evidence)

- Riskiest assumption (spec): `HttpRequestError` separates a request that was never sent from one that may have been carried out. The spec's probes of 2026-12-07 covered Linux; Windows and macOS are unverified — Task 1 verifies it on this host against real connections (`A_request_the_server_received_is_never_reported_as_unsent`, `A_closed_port_is_reported_as_a_connection_error`), and Task 12's CI run verifies it on Windows and macOS. If a system reports `ConnectionError` for a request the listener received, Task 2's rule is narrowed as its Step 3 item 5 says and the run records the ruling.
- Planning decision: the spec says the plan's first task "writes A2, A3, A7 and A35, sees A2 fail before the fix". That is met in two tasks, because one task that changed the retry policy, the request, the failure response and added both test helpers scores 6 on the split gate (files 2, spec 2, coupling 2) and a reviewer can reject either half alone. Task 1 verifies the assumption itself (what a real connection reports, without a retry policy) and writes A7; Task 2 writes A2, A3 and A35 with the policy and sees A2 fail.
- No existing test asserts status 500 for a transport failure: `RestClientTests.cs::ExecuteAsync_InvalidUrl_ReturnsErrorResponse` asserts only `IsSuccessful` false and a non-null `ErrorException`, and `ResponseBody_StallObservesDefaultOrExplicitDeadline` asserts an `OperationCanceledException` (both read 2026-12-08; `rg -n "InternalServerError" tests/Darkraise.Core.Tests/Net` finds only the stubbed statuses of `RetryPolicyTests.cs`).
- `Net/Http/RestClientStreamTests.cs::ExecuteAsync_ReadFailureSurvivesCleanupFailure` (read 2026-12-08) replaces the response content through a response middleware and expects the content's own `InvalidOperationException` to leave `ExecuteAsync` unchanged, with the content disposed once. Task 3 keeps reading the body in `BuildResponseAsync` after the middleware, so that test keeps passing; it and the 678 lines of `RestClientBodyTimeoutTests.cs` are Task 3's guard.
- `HttpContent.LoadIntoBufferAsync(long, CancellationToken)` exists in .NET 10 and throws an `HttpRequestException` with `HttpRequestError.ConfigurationLimitExceeded`, by `Content-Length` or as the buffer passes the limit, while the response's status and headers stay readable (spec, probe of 2026-12-07; https://learn.microsoft.com/dotnet/api/system.net.http.httpcontent.loadintobufferasync).
- `SocketsHttpHandler` has `Proxy`, `AllowAutoRedirect`, `MaxAutomaticRedirections`, `AutomaticDecompression`, `UseProxy` and `PooledConnectionLifetime` (https://learn.microsoft.com/dotnet/api/system.net.http.socketshttphandler); `HttpClientHandler` wraps it on every system core runs on (spec §3.3). A13 is the guard that nothing else changed.
- `RestClient` has an internal constructor taking an `HttpMessageHandler` (`src/Darkraise/Net/Http/RestClient.cs`, read 2026-12-08), and `InternalsVisibleTo` names `darkraise-core-tests` (`src/Darkraise/Darkraise.csproj`), so C3 needs no new seam.
- `CancellationTokenSource.Token` throws `ObjectDisposedException` once the source is disposed (https://learn.microsoft.com/dotnet/api/system.threading.cancellationtokensource.token), which is how A16 observes a disposed source.
- `HttpClient.GetAsync` with an already cancelled token throws before any name is resolved or connection opened. Unverified — Task 6 verifies it: A17 runs against the providers' real shared client, and a provider that reached the network would fail the "no network" rule of Global Constraints by its duration; if it does, the task stops at Step 2 and the choice of a seam that runs the provider against a stub client goes up the ruling ladder. A17 is not moved to the internal fetch overload, which would skip the provider's own `catch`.
- None of `PingWatcher`, the proxy providers, `RateLimiter`, `UpdatePoller` or `TelegramBotClient` has a test today (`rg --files tests/Darkraise.Core.Tests/Net tests/Darkraise.Core.Tests/Telegram`, 2026-12-08: only `Net/Http/*`, `Net/ProxyModelParsingTests.cs` and `Telegram/{Commands,Keyboards,Models}`), so their test files are new.
- The seven providers have no explicit constructor (`rg "public \w+Provider\(" src/Darkraise/Net/ProxyProviders` finds nothing, 2026-12-08), so A17 builds each with `new`.
- `BuildMimeMessage` writes the text body as base64 (`src/Darkraise/Mailing/DefaultSmtpClient.cs`, read 2026-12-08), so no body line can start with `.` and dot-stuffing cannot be observed through `SendAsync`. A20's "the body is dot-stuffed" is pinned by the existing `DotStuff_*` tests of `Mailing/SmtpClientTests.cs`; A20 itself asserts the command order, the terminating `.` line and the decoded body.
- The scripted server's `STARTTLS` reply and the injected line, written in one `Socket.Send` on loopback, arrive in one read of the client (spec §4).
- A hand-written `ITelegramBotClient` must implement the interface's 16 methods (`src/Darkraise/Telegram/ITelegramBotClient.cs`, counted 2026-12-08); all but `GetUpdatesAsync` throw `NotSupportedException` in Task 10's fake.
- After `WebApplication.StartAsync` with the URL `http://127.0.0.1:0`, `app.Urls` holds the bound address with its real port. Unverified — Task 11 verifies it; if it does not, the test reads `IServerAddressesFeature` from `app.Services.GetRequiredService<IServer>().Features`.
- Whether Swashbuckle 7.2.0 serves `swagger.json` on .NET 10 is not known, since no existing test builds the application (spec §4). Unverified — Task 11 verifies it by running A32's Development case on today's code first.
- `<state>/suites.tsv` (`.dforge/suites.tsv`, read 2026-12-08) holds no passing row for the Integration check: every run exited 1 (the foreign failures), so the Task check line is rule 4.
- The Python tooling tests (`python3 -m unittest discover -s tools/tests -v`, the CI line's second local command) exit 1 today for failures of other epics: the Text epic's final review of 2026-12-07 saw them in the data ledger (A18) and the JPEG corpus hash (a1) tests (`.dforge/sdd/2026-12-07-text-document-defects/final-rereview-report.md`, finding 14). This plan changes nothing under `tools/`, so Task 1 records the failing tests before any edit and Task 12 compares against that list.
- `tools/test.sh` in this worktree does not cap itself (`rg -n "systemd-run" tools/test.sh` finds nothing, 2026-12-08), so every run is wrapped by hand.
- `tools/ci-dispatch.sh` dispatches the checked-out branch unless `CI_DISPATCH_BRANCH` is set (spec §5), and the run works on `feat/framework-improvement`, so Task 12 sets it to `feat/net-mailing-api-defects`.
- A CI job's log names a failed test of `darkraise-core-tests` on a line starting `failed ` that carries the test's class name (`tools/test.sh` prints such lines; the form `dotnet test --project` prints on the hosted runners was relied on by the Text epic's Task 12 on 2026-12-07). Task 12 falls back to the `Summary` step's failed lists when a search finds nothing.

## Task index

1. Transport failures report status 0
2. Request-aware retries
3. The response cap
4. Pooled connection lifetime
5. PingWatcher disposal
6. The proxy-list fetch
7. The SMTP reply reader
8. SMTP session rules
9. RateLimiter counts
10. The Telegram poller and read-only calls
11. Swagger only in Development
12. Documentation, checks and CI

---

### Task 1: Transport failures report status 0

**Files:**
- Modify: `src/Darkraise/Net/Http/RestClient.cs` (the two `catch` clauses at the end of the untyped `ExecuteAsync`)
- Modify: `src/Darkraise/Net/Http/RestResponse.cs` (XML comment of `StatusCode`)
- Create: `tests/Darkraise.Core.Tests/Net/LoopbackServer.cs` (C4)
- Test: `tests/Darkraise.Core.Tests/Net/Http/RestClientTransportFailureTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C4, C5.

**Items:** 2

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Before any edit, record the warning baseline Task 12 compares against: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/warnings.sh core Net/ Mailing/ RateLimitation/ Telegram/ > <ledger dir>/warnings-before.txt` (the script exits 1 when warnings exist; that is not a failure here), then `dotnet build-server shutdown`. Record the tooling tests' baseline the same way: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 python3 -m unittest discover -s tools/tests -v > <ledger dir>/tools-tests-before.txt 2>&1` (it exits 1 today; Assumptions), then `dotnet build-server shutdown`. `<ledger dir>` is what `scripts/dforge-path ledger docs/dforge/plans/2026-12-08-net-mailing-api-defects.md` prints.

Create C4 first. Every client here has default options and no retry policy unless a contract says otherwise.

- `RestClientTransportFailureTests.cs::A_closed_port_is_reported_as_a_connection_error` (integration, A7, riskiest assumption): given a POST with a 10-byte body to `http://127.0.0.1:<LoopbackServer.UnusedPort()>/`, asserts the response is C5 with `ErrorException` an `HttpRequestException` whose `HttpRequestError` is `ConnectionError`; fails today because `StatusCode` is 500.
- `RestClientTransportFailureTests.cs::A_request_the_server_received_is_never_reported_as_unsent` (integration, riskiest assumption; three rows): a POST to a `LoopbackServer` whose `serve` (row `close`) reads the head and the body, then `Close()`; (row `reset`) reads the head and the body, then `Reset()`; (row `reset-mid-body`, the request body is 16 MiB) reads the head only, then `Reset()`. Asserts for each: the response is C5, `ErrorException` is an `HttpRequestException` whose `HttpRequestError` is neither `ConnectionError` nor `NameResolutionError`, and `server.Connections` is 1; fails today because `StatusCode` is 500.
- `RestClientTransportFailureTests.cs::A_timeout_is_reported_with_status_0` (integration, A7; two rows): a GET built with `WithTimeout(TimeSpan.FromMilliseconds(250))` to a server that (row `no-head`) reads the head and never answers; (row `stalled-body`) sends `HTTP/1.1 200 OK`, `Content-Length: 10`, an empty line and one body byte, then waits. Asserts the response is C5 with `ErrorException` assignable to `OperationCanceledException`; fails today because `StatusCode` is 500.
- `RestClientTransportFailureTests.cs::The_typed_overload_copies_a_transport_failure` (integration, A7): `ExecuteAsync<string>` for a GET to an unused port returns `StatusCode` 0, `IsSuccessful` false, a non-null `ErrorException` and `Data` null; fails today because `StatusCode` is 500.
- `RestClientTransportFailureTests.cs::A_server_answer_of_500_keeps_its_status` (integration, A7, guard): a GET to a server that answers `LoopbackServer.Response(500, "boom")` returns `StatusCode` 500, `Content` `boom`, `ErrorException` null and `IsSuccessful` false.
- `RestClientTransportFailureTests.cs::A_cancelled_caller_token_still_throws` (integration, A8, guard; two rows): the caller's token is cancelled (row `before-head`) once the server has read the head and not answered; (row `during-body`) once the server has sent a head with `Content-Length: 10` and one body byte. Asserts `Assert.ThrowsAnyAsync<OperationCanceledException>` from `ExecuteAsync`, awaited with `.WaitAsync(TimeSpan.FromSeconds(3))`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RestClientTransportFailureTests"`
Expected: the first four tests FAIL on the status assertion only (500, not 0); the two guards PASS. Record in the ledger line the `HttpRequestError` each row of the second test printed on this host. If a row of the second test fails because the error is `ConnectionError`, stop: record the ruling of Assumptions' first bullet with `scripts/auto-run ruling add` before Task 2 starts.

- [ ] **Step 3: Implement**

1. In `RestClient.ExecuteAsync(RestRequest, CancellationToken)`, the first `catch` becomes `catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)` and rethrows; the second catches `HttpRequestException` or `OperationCanceledException` and returns C5: `StatusCode` is left at its default (0), `ErrorMessage` and `ErrorException` are set as today. Nothing else in the method changes.
2. `RestResponse.StatusCode` gets an XML comment: 0 means no complete response was received (the failure or timeout came before the head or while the body was being read), and it says nothing about whether the server carried the request out.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Net.Http"`
Expected: PASS, the six new tests and every existing test of the namespace.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Net/Http/RestClient.cs src/Darkraise/Net/Http/RestResponse.cs tests/Darkraise.Core.Tests/Net/LoopbackServer.cs tests/Darkraise.Core.Tests/Net/Http/RestClientTransportFailureTests.cs
git commit -m "fix(net): report a transport failure as status 0"
```

### Task 2: Request-aware retries

**Files:**
- Modify: `src/Darkraise/Net/Http/Retry/RetryPolicy.cs` (C2 and the decision)
- Modify: `src/Darkraise/Net/Http/RestRequest.cs`, `src/Darkraise/Net/Http/RestRequestBuilder.cs` (C1), `src/Darkraise/Net/Http/RestClient.cs` (the two `_retryPolicy.ExecuteAsync` calls pass the request)
- Create: `tests/Darkraise.Core.Tests/Net/Http/ScriptedHandler.cs` (C3)
- Test: `tests/Darkraise.Core.Tests/Net/Http/RestClientRetryTests.cs`
- Test: `tests/Darkraise.Core.Tests/Net/Http/Retry/RetryPolicyTests.cs` (six calls gain the request)

**Interfaces:**
- Consumes: C4, C5.
- Produces: C1, C2, C3.

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Add C1 first, unused by the policy, so the tests compile; create C3. Every client is `ScriptedHandler.Client(handler, o => o.Retry = <the test policy>)` unless a contract says otherwise. "Sent n times" is `handler.Calls == n`.

- `RestClientRetryTests.cs::Idempotent_requests_are_replayed` (integration, A1, guard; rows GET, HEAD, PUT, DELETE, OPTIONS, TRACE × three scripts): the script is two failing steps then `Respond(OK)`, the failing step being `Respond(ServiceUnavailable)`, `Fail(HttpRequestError.ResponseEnded)` or `Stall()` (the request then has `Timeout` 50 ms). Asserts the request is sent 3 times and the response has status 200. One more case: a GET through `OpenResponseAsync` with `503, 503, 200` is sent 3 times and returns 200.
- `RestClientRetryTests.cs::Unsafe_requests_are_sent_once_after_a_possible_send` (integration, A2; rows POST, PATCH × five first steps): the script is one first step followed by `Respond(OK)`: `Respond(ServiceUnavailable)`, `Respond(RequestTimeout)`, `Fail(ResponseEnded)`, `Fail(Unknown)` or `Stall()` (request `Timeout` 50 ms). Asserts the request is sent once, and the result is that response (status 503 or 408) or C5 whose `ErrorException` is an `HttpRequestException` with that `HttpRequestError`, or assignable to `OperationCanceledException` for the stall. One more case: a POST through `OpenResponseAsync` with `503, 200` is sent once and returns 503. Fails today because every one of them is sent twice.
- `RestClientRetryTests.cs::Unsafe_requests_are_replayed_when_nothing_was_sent` (integration, A3, guard; three rows): a POST with the script `429, 429, 200`; `Fail(ConnectionError)` twice then `Respond(OK)`; `Fail(NameResolutionError)` twice then `Respond(OK)`. Asserts sent 3 times, status 200.
- `RestClientRetryTests.cs::A_post_to_a_closed_port_is_tried_until_the_attempts_run_out` (integration, A3, guard): a real client (`new RestClient(options)`, default timeout, the test policy) with a request middleware that counts calls, POST to `LoopbackServer.UnusedPort()`. Asserts the middleware saw 4 requests and the response is C5 with `HttpRequestError.ConnectionError`.
- `RestClientRetryTests.cs::The_mark_overrides_the_method` (integration, A4; three rows): a POST built with `WithSafeToRetry()` and the script `503, 503, 200` is sent 3 times and returns 200; a GET built with `WithSafeToRetry(false)` and `503, 200` is sent once and returns 503; a GET built with `WithSafeToRetry(false)` and `429, 200` is sent twice and returns 200. Fails today on the second row (sent twice).
- `RestClientRetryTests.cs::A_custom_predicate_narrows_what_is_replayed` (integration, A5; four rows), the policy with `ShouldRetry = r => r.StatusCode == HttpStatusCode.BadGateway`: GET `502, 200` sent twice; GET `503, 200` sent once; POST `502, 200` sent once; POST `429, 200` sent once. Fails today on the third row (sent twice).
- `RestClientRetryTests.cs::A_post_the_server_received_is_not_replayed` (integration, A35; three rows): a real client with the test policy and the default timeout, POST to a `LoopbackServer` whose `serve` (row `close`) reads the head and the body, then `Close()`; (row `reset`) reads the head and the body, then `Reset()`; (row `reset-mid-body`, the request body is 16 MiB) reads the head only, then `Reset()`. Asserts the response is C5, `server.Connections` is 1 and `server.RequestHeads` is 1. Each row builds its own client. Fails today because the listener reads 4 requests.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RestClientRetryTests"`
Expected: `Unsafe_requests_are_sent_once_after_a_possible_send`, `The_mark_overrides_the_method`, `A_custom_predicate_narrows_what_is_replayed` and `A_post_the_server_received_is_not_replayed` FAIL for the reasons named (a wrong call count, or the status of the replayed answer); the three guards PASS.

- [ ] **Step 3: Implement**

1. `RetryPolicy.ExecuteAsync` takes C2's signature. Inside it, the request is **safe to replay** when `request.SafeToRetry` is true, or it is null and the method is GET, HEAD, OPTIONS, TRACE, PUT or DELETE.
2. A response is replayed when attempts remain, `ShouldRetry(response)` is true (the options' predicate, else status 500 or above, 408 or 429), and the request is safe to replay or the status is 429. Otherwise it is returned at once. The `Retry-After` handling and every delay stay as they are.
3. An `HttpRequestException` is replayed when attempts remain and the request is safe to replay or the exception's `HttpRequestError` is `NameResolutionError` or `ConnectionError`. The timeout clause catches `OperationCanceledException` (today `TaskCanceledException`) while the caller's token is not cancelled, and replays it only for a request that is safe to replay. Anything not replayed is thrown at once.
4. `RestClient.ExecuteAsync` and `OpenResponseCoreAsync` pass their request to the policy; `DownloadStreamAsync` still does not retry. `SafeToRetry`'s XML comment says: true and false override the method; a request marked false is still replayed on an outcome that proves it did nothing (429, a failed name lookup, a refused connection); and the rule is the retry policy's alone, since the .NET handler may itself resend a request on a pooled connection that died before any response byte arrived.
5. Only if Task 1 or this task showed `ConnectionError` for a request a listener received: item 3's `ConnectionError` case is narrowed to an inner `SocketException` whose `SocketErrorCode` is `ConnectionRefused`, `HostUnreachable` or `NetworkUnreachable`, and the ruling is recorded with `scripts/auto-run ruling add`.
6. In `RetryPolicyTests.cs`, each of the six `policy.ExecuteAsync(` calls gains `new RestRequest(HttpMethod.Get, "/")` as its first argument. Names and expectations stay.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Net.Http"`
Expected: PASS, including `RestClientBodyTimeoutTests.ExecuteAsync_BodyTimeoutRetriesWithoutExposingTheIncompleteBuffer` and the six `RetryPolicyTests`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Net/Http/Retry/RetryPolicy.cs src/Darkraise/Net/Http/RestRequest.cs src/Darkraise/Net/Http/RestRequestBuilder.cs src/Darkraise/Net/Http/RestClient.cs tests/Darkraise.Core.Tests/Net/Http/ScriptedHandler.cs tests/Darkraise.Core.Tests/Net/Http/RestClientRetryTests.cs tests/Darkraise.Core.Tests/Net/Http/Retry/RetryPolicyTests.cs
git commit -m "fix(net): replay only requests safe to replay"
```

### Task 3: The response cap

**Files:**
- Modify: `src/Darkraise/Net/Http/RestClientOptions.cs` (`MaxResponseBytes`)
- Modify: `src/Darkraise/Net/Http/RestClient.cs` (the constructor's check, `SendBufferedAsync`, `SendAsync`, `BuildResponseAsync`)
- Test: `tests/Darkraise.Core.Tests/Net/Http/RestClientResponseCapTests.cs`

**Interfaces:**
- Consumes: C3, C4, C5.
- Produces: nothing a later task consumes.

**Items:** 2

**Depends on:** Task 1, Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Add `public long MaxResponseBytes { get; set; } = 67_108_864;` to `RestClientOptions` first, unused, so the tests compile. "Refused" means: `Content` and `RawBytes` are null, `IsSuccessful` is false and `ErrorException` is an `HttpRequestException` whose `HttpRequestError` is `ConfigurationLimitExceeded`. Stub responses carry the header `X-Test: 1`.

- `RestClientResponseCapTests.cs::A_body_over_the_cap_is_refused_and_keeps_its_status_and_headers` (integration, A9; two rows), a `ScriptedHandler` client with `MaxResponseBytes` 1,024 and a 200 response of 4,096 bytes as (row `length`) a `ByteArrayContent`, (row `no-length`) a `StreamContent` over a stream whose `CanSeek` is false: asserts `StatusCode` 200, `Headers` holds `X-Test`, `ResponseUri` is `http://stub.test/`, and the response is refused. Fails today because the body is returned whole.
- `RestClientResponseCapTests.cs::A_refused_response_is_not_replayed` (integration, A9): the same `length` response with the test policy and a second step `Respond(OK)`: asserts the request is sent once and the response is refused with `StatusCode` 200. Fails today because the body is returned whole; after the fix it catches a load failure that reaches the retry policy.
- `RestClientResponseCapTests.cs::A_body_at_the_cap_is_returned_whole` (integration, A9, guard): with the cap 1,024, a 200 response of 1,024 bytes has `RawBytes.Length` 1,024, `IsSuccessful` true and no `ErrorException`.
- `RestClientResponseCapTests.cs::A_response_without_a_body_is_exempt` (integration, A9; three rows), cap 1,024: a HEAD request answered 200 with an empty content whose `Content-Length` header is set to 4,096; a GET answered 204 the same way; a GET answered 304 the same way. Asserts the stub's status, `IsSuccessful` true for 200 and 204, no `ErrorException`, and `RawBytes` empty. Guard today; it fails once the cap exists and the exemption is missing.
- `RestClientResponseCapTests.cs::Decompressed_bytes_count_against_the_cap` (integration, A10): a `LoopbackServer` answers every request with a gzip body of 1 MiB of zero bytes (`Content-Encoding: gzip`, `Content-Length` the compressed size, about 1 KiB); a real client with `MaxResponseBytes` 65,536. Asserts `ExecuteAsync` returns status 200 refused; `OpenResponseAsync` and `DownloadStreamAsync` each deliver 1,048,576 bytes. Fails today because `ExecuteAsync` returns the body.
- `RestClientResponseCapTests.cs::A_refused_503_is_replayed_for_a_safe_request` (integration, A10): cap 65,536, the test policy, a GET with the script 503 with a 100,000-byte body, then 200 with the body `ok`: sent twice, returns 200 with `Content` `ok`. Guard.
- `RestClientResponseCapTests.cs::The_cap_defaults_to_64_MiB_and_is_validated` (unit, A11): `new RestClientOptions().MaxResponseBytes` is 67,108,864; constructing a `RestClient` with 0, with -1 and with `(long)int.MaxValue + 1` throws `ArgumentOutOfRangeException`; `int.MaxValue` and 1 construct. Fails today because nothing throws.
- `RestClientResponseCapTests.cs::Response_middleware_runs_after_the_body_is_buffered` (integration, §3.2; two rows), a response middleware that records `response.Content.ReadAsStream().Length` and `response.Content.Headers.ContentType?.MediaType`: for a 200 response of 10 bytes with `text/plain` it records 10 and `text/plain`; for the refused `length` response above (also `text/plain`) it records 0 and `text/plain`. Fails today on the second row (4,096).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RestClientResponseCapTests"`
Expected: the tests marked "fails today" FAIL for the reasons named; the guards PASS.

- [ ] **Step 3: Implement**

1. `RestClientOptions.MaxResponseBytes` gets its XML comment: the most bytes `ExecuteAsync` buffers for one response body, counted after decompression; `OpenResponseAsync` and `DownloadStreamAsync` are not capped. The innermost `RestClient` constructor throws `ArgumentOutOfRangeException` (parameter name `options`) for a value below 1 or above `int.MaxValue`, and keeps the value in a field read once, as it reads `Timeout` and `Retry`.
2. `SendBufferedAsync` sends with `HttpCompletionOption.ResponseHeadersRead` and has `SendAsync` buffer the body under the same deadline token. `SendAsync` gains a parameter that says whether to buffer. When it buffers, between `_httpClient.SendAsync` and `Middleware.ProcessResponseAsync` it calls `httpResponse.Content.LoadIntoBufferAsync(<the cap>, cancellationToken)`, unless the request's method is HEAD or the status is 204 or 304: such a response is not loaded.
3. When that load throws an `HttpRequestException` whose `HttpRequestError` is `ConfigurationLimitExceeded`, the response's content is replaced by an empty `ByteArrayContent` that carries every header of the old content except `Content-Length`, the old content is disposed, and the exception is remembered for that response in a private static `ConditionalWeakTable<HttpResponseMessage, HttpRequestException>`. Any other exception from the load disposes the response (swallowing a failure of that disposal) and propagates, so the retry policy sees it inside the attempt.
4. `BuildResponseAsync` returns, for a response the table knows, a `RestResponse` with `StatusCode`, `Headers`, `ContentType` and `ResponseUri` set as for any response, `Content` and `RawBytes` null, and `ErrorMessage` and `ErrorException` from the remembered exception. Every other response is built as today.
5. `OpenResponseCoreAsync` calls `SendAsync` without buffering and is otherwise unchanged. The retry policy receives a refused response like any other and decides on its status.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Net.Http|FullyQualifiedName~Darkraise.Tests.Crawling"`
Expected: PASS, including every test of `RestClientBodyTimeoutTests`, `RestClientStreamTests` (among them `ExecuteAsync_ReadFailureSurvivesCleanupFailure` and `MiddlewareFailure_ReleasesResponseAndPreservesOriginal`) and Tasks 1 and 2's tests.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Net/Http/RestClientOptions.cs src/Darkraise/Net/Http/RestClient.cs tests/Darkraise.Core.Tests/Net/Http/RestClientResponseCapTests.cs
git commit -m "fix(net): cap a buffered response body"
```

### Task 4: Pooled connection lifetime

**Files:**
- Modify: `src/Darkraise/Net/NetConstants.cs` (one internal constant)
- Modify: `src/Darkraise/Net/Http/RestClientOptions.cs` (`PooledConnectionLifetime`), `src/Darkraise/Net/Http/RestClient.cs` (`CreateHandler`)
- Modify: `src/Darkraise/Net/ProxyProviders/HttpProxyProviderBase.cs` (the static constructor)
- Test: `tests/Darkraise.Core.Tests/Net/Http/RestClientHandlerTests.cs`

**Interfaces:**
- Consumes: C4.
- Produces: nothing a later task consumes.

**Items:** 3, 10

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Add the seams first, with the old behaviour: `internal static readonly TimeSpan DefaultPooledConnectionLifetime = TimeSpan.FromMinutes(2);` in `NetConstants`; `public TimeSpan PooledConnectionLifetime { get; set; } = NetConstants.DefaultPooledConnectionLifetime;` in `RestClientOptions`, unused; `RestClient.CreateHandler` made `internal static` with the return type `HttpMessageHandler`; `internal static HttpMessageHandler SharedHandler { get; }` on `HttpProxyProviderBase` returning the handler its static constructor builds. Each test disposes the handlers it creates.

- `RestClientHandlerTests.cs::The_handler_has_the_configured_connection_lifetime` (unit, A12): `Assert.IsType<SocketsHttpHandler>(RestClient.CreateHandler(new RestClientOptions()))` has `PooledConnectionLifetime` of two minutes; with `PooledConnectionLifetime = TimeSpan.FromSeconds(30)` it is 30 seconds; with `Timeout.InfiniteTimeSpan` it is `Timeout.InfiniteTimeSpan`. Fails today because the handler is an `HttpClientHandler`.
- `RestClientHandlerTests.cs::The_other_options_reach_the_handler` (unit, A12): with `Proxy` a `WebProxy`, `FollowRedirects` false and `AutoDecompress` false, the `SocketsHttpHandler` has that same `Proxy` instance, `AllowAutoRedirect` false and `AutomaticDecompression` `None`; with default options and `MaxRedirects` 3 it has `AllowAutoRedirect` true, `MaxAutomaticRedirections` 3 and `AutomaticDecompression` `All`. Fails today for the same reason.
- `RestClientHandlerTests.cs::The_proxy_providers_client_has_a_lifetime_and_no_proxy` (unit, A12): `Assert.IsType<SocketsHttpHandler>(HttpProxyProviderBase.SharedHandler)` has `PooledConnectionLifetime` of two minutes and `UseProxy` false. Fails today for the same reason.
- `RestClientHandlerTests.cs::A_default_client_still_talks_http` (integration, A13, guard), `new RestClient()` against a `LoopbackServer`: a GET returns the body `hello`; a POST with the body `ping` returns status 200 and the server read a 4-byte body; a GET answered `302` with `Location: /final` returns the body the server gives for `/final`; a GET answered with a gzip body of `hello` and `Content-Encoding: gzip` returns `Content` `hello`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RestClientHandlerTests"`
Expected: the three A12 tests FAIL at `Assert.IsType<SocketsHttpHandler>`; the A13 guard PASSES.

- [ ] **Step 3: Implement**

1. `RestClient.CreateHandler` returns a `SocketsHttpHandler` (declared return type too) with `PooledConnectionLifetime` from the options and the settings it sets today: `Proxy` when one is given, `AllowAutoRedirect` false or `MaxAutomaticRedirections`, `AutomaticDecompression = DecompressionMethods.All` when `AutoDecompress` is on.
2. `RestClientOptions.PooledConnectionLifetime` gets its XML comment: how long a pooled connection is kept before it is closed when the request on it ends, so a long-lived client follows DNS changes; `Timeout.InfiniteTimeSpan` keeps connections as long as the server allows.
3. `HttpProxyProviderBase`'s static constructor builds a `SocketsHttpHandler` with `UseProxy = false` and `PooledConnectionLifetime = NetConstants.DefaultPooledConnectionLifetime`; `SharedHandler`'s type becomes `SocketsHttpHandler`. The client's timeout and user agent stay.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Net"`
Expected: PASS, every test of the namespace.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Net/NetConstants.cs src/Darkraise/Net/Http/RestClientOptions.cs src/Darkraise/Net/Http/RestClient.cs src/Darkraise/Net/ProxyProviders/HttpProxyProviderBase.cs tests/Darkraise.Core.Tests/Net/Http/RestClientHandlerTests.cs
git commit -m "fix(net): give pooled connections a lifetime"
```

### Task 5: PingWatcher disposal

**Files:**
- Modify: `src/Darkraise/Net/Watching/PingWatcher.cs`
- Test: `tests/Darkraise.Core.Tests/Net/Watching/PingWatcherTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing a later task consumes.

**Items:** 4, 12

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

- [ ] **Step 1: Write the failing test**

Add the seam first, with the old behaviour kept: `internal readonly record struct PingProbe(IPStatus Status, IPAddress? Address, long RoundtripTime)`; an internal constructor `PingWatcher(PingWatcherOptions options, Func<string, CancellationToken, Task<PingProbe>> send)` whose loop calls `send(destination, token)` in place of `_ping.SendPingAsync` (the public constructors pass a function over their own `Ping`); `internal Task? WatchTask` and `internal CancellationTokenSource? RunTokenSource` returning the two fields. "Disposed" for a token source captured from `RunTokenSource` means `Assert.Throws<ObjectDisposedException>(() => source.Token)`. Options use `IntervalMs` 1 unless stated. `Slow` is a send function that waits on its token and, once cancelled, waits 200 ms more before it throws the cancellation. `Instant` returns `new PingProbe(IPStatus.Success, IPAddress.Loopback, 1)`.

- `PingWatcherTests.cs::Dispose_returns_after_the_loop_has_ended` (integration, A14): a watcher over `Slow`, started; once `Slow` has been entered, capture `WatchTask` and call `Dispose`. Asserts, directly after `Dispose` returns: the task `IsCompleted`, its `Status` is `RanToCompletion` or `Canceled`, `IsRunning` is false; a second `Dispose` returns without throwing. Fails today because the task is still running when `Dispose` returns.
- `PingWatcherTests.cs::A_stopped_watcher_starts_again` (integration, A15, guard): a watcher over `Instant`; start, wait until `CurrentResult.PacketsReceived > 0`, `StopAsync`, start again, wait until the new `CurrentResult.PacketsReceived > 0`; then `Dispose`, and `StartAsync` throws `ObjectDisposedException`.
- `PingWatcherTests.cs::The_token_source_of_a_finished_run_is_disposed` (integration, A16; two ways to finish × three ways to follow): the run finishes because `ContinuousMode` is off and `Instant` answered once, or because the token passed to `StartAsync` was cancelled; the source is captured before the run finishes and `WatchTask` awaited (ignoring cancellation). Then one of: a second `StartAsync`; `StopAsync`; `Dispose`. Asserts the captured source is disposed. Fails today for `StartAsync` and `StopAsync`; the `Dispose` rows pass today.
- `PingWatcherTests.cs::A_failed_loop_is_not_rethrown_by_Dispose_or_StopAsync` (integration, A36 and §3.4; two rows): a watcher started with `new PingTarget()` (neither host nor address), `RunTokenSource` captured, `WatchTask` awaited through `Record.ExceptionAsync` (it faulted with `InvalidOperationException`). Row `Dispose`: `Dispose` does not throw (guard, passes today). Row `StopAsync`: `StopAsync` completes without an exception and the captured source is disposed; fails today because `StopAsync` returns early for a run that has ended and leaves the source undisposed.
- `PingWatcherTests.cs::Dispose_is_bounded_when_the_ping_ignores_cancellation` (integration, A36): `TimeoutMs` 50 and a send function that awaits a `TaskCompletionSource<PingProbe>` and ignores its token; capture `RunTokenSource`; `Task.Run(watcher.Dispose).WaitAsync(TimeSpan.FromSeconds(3))` completes without an exception; at that moment the captured source is not disposed; after the test completes the `TaskCompletionSource` and awaits `WatchTask`, the source is disposed within 3 seconds (polled). Fails today on the "not disposed" assertion, since `Dispose` disposes the source under a running loop.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PingWatcherTests"`
Expected: A14, the `StartAsync` and `StopAsync` rows of A16, the `StopAsync` row of `A_failed_loop_is_not_rethrown_by_Dispose_or_StopAsync` and `Dispose_is_bounded_when_the_ping_ignores_cancellation` FAIL for the reasons named; the rest PASS.

- [ ] **Step 3: Implement**

1. The loop reads its token from a local captured when `StartAsync` creates the source, never from the field, and never touches `_cts` after that.
2. `StartAsync` disposes the token source of a finished run before it creates the next one.
3. `StopAsync` returns when there is no run. Otherwise it cancels and awaits the task: for a task that was still running it swallows `OperationCanceledException` only, as today; for a task that had already ended it swallows whatever that run threw. It then disposes the source and clears both fields.
4. `Dispose` sets the disposed flag, cancels, and waits for the watch task for at most `TimeoutMs` plus 1,000 ms, ignoring every exception of the task. When the task has ended it disposes the source and the `Ping` (when the watcher owns one) and clears the fields, so `IsRunning` is false. When the wait ran out it returns, and a continuation on the task disposes the source and the `Ping` once the loop does end. A second `Dispose` does nothing. `Dispose` never throws.
5. The public constructors, `PollResultsAsync` and the recorded results are unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PingWatcherTests"`
Expected: PASS. Run it a second time and expect PASS again (the task changes concurrent disposal).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Net/Watching/PingWatcher.cs tests/Darkraise.Core.Tests/Net/Watching/PingWatcherTests.cs
git commit -m "fix(net): wait for the ping loop in Dispose"
```

### Task 6: The proxy-list fetch

**Files:**
- Modify: `src/Darkraise/Net/ProxyProviders/HttpProxyProviderBase.cs` (`FetchStringAsync`)
- Modify: the `catch (Exception ex)` of `GetProxiesAsync` in `FreeProxyListProvider.cs`, `GimmeProxyProvider.cs`, `OpenProxyProvider.cs`, `ProxyListProvider.cs`, `ProxyScrapeProvider.cs`, `PubProxyProvider.cs` and `SslProxiesProvider.cs` under `src/Darkraise/Net/ProxyProviders`
- Test: `tests/Darkraise.Core.Tests/Net/ProxyProviders/ProxyFetchTests.cs`

**Interfaces:**
- Consumes: C3.
- Produces: nothing a later task consumes.

**Items:** 4, 10

**Depends on:** Task 2, Task 4

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Add the seam first, with the old behaviour: `internal static Task<string?> FetchStringAsync(HttpClient client, string url, CancellationToken cancellationToken)` holding today's body, and the protected overload calling it with `Client`. The A18 tests build `new HttpClient(scriptedHandler)` and use a content that counts its `Dispose` calls.

- `ProxyFetchTests.cs::A_cancelled_call_throws_from_every_provider` (integration, A17; seven rows, one per provider type): `GetProxiesAsync(new CancellationToken(canceled: true))` throws (`Assert.ThrowsAnyAsync<OperationCanceledException>`). Fails today because each returns a failed `GetProxiesResult`.
- `ProxyFetchTests.cs::The_fetch_returns_the_body_or_null_and_disposes_the_response` (integration, A18; four rows): a 200 answer with the body `1.2.3.4:80` returns that text and the content was disposed once; a 500 answer returns null and the content was disposed once; `Fail(HttpRequestError.ConnectionError)` returns null; `Stall()` with the client's `Timeout` 50 ms returns null. Fails today on the two disposal assertions.
- `ProxyFetchTests.cs::The_fetch_lets_cancellation_and_other_failures_through` (integration, A18; two rows): `Stall()` with a caller token cancelled after 50 ms throws (`ThrowsAnyAsync<OperationCanceledException>`); the URL `not a url` with a client that has no `BaseAddress` throws `InvalidOperationException`. Fails today because both return null.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ProxyFetchTests"`
Expected: all three FAIL for the reasons named. A17 must finish in seconds; a slow row means a provider reached the network (Assumptions).

- [ ] **Step 3: Implement**

1. The internal `FetchStringAsync` disposes its response (`using`), returns null for an `HttpRequestException` (a non-success status included) and for an `OperationCanceledException` while the caller's token is not cancelled, and lets every other exception through, a cancellation of the caller's token among them. Its XML comment and the protected overload's say so.
2. Each of the seven providers' `catch (Exception ex)` gets the filter `when (ex is not OperationCanceledException)`. Nothing else in the providers changes.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Net"`
Expected: PASS, every test of the namespace.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Net/ProxyProviders tests/Darkraise.Core.Tests/Net/ProxyProviders/ProxyFetchTests.cs
git commit -m "fix(net): let cancellation through the proxy fetch"
```

### Task 7: The SMTP reply reader

**Files:**
- Create: `src/Darkraise/Mailing/SmtpReplyReader.cs` (C6)
- Test: `tests/Darkraise.Core.Tests/Mailing/SmtpReplyReaderTests.cs`

**Interfaces:**
- Consumes: C7 (M3, M4).
- Produces: C6.

**Items:** 11

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Tests read from a `MemoryStream`, or from a test stream that hands out its bytes in chunks of a given size and counts the bytes read from it. Every test of this step fails today because `SmtpReplyReader` does not exist.

- `SmtpReplyReaderTests.cs::Lines_end_at_crlf_or_lf` (unit, A22): over the bytes of `250-first\r\n250 second\nlast\r\n`, three `ReadLineAsync` calls return `250-first`, `250 second` and `last`; over `a\rb\r\n` one call returns the four characters `a`, CR, `b` (a lone CR does not end a line). Fails today because `SmtpReplyReader` is not defined.
- `SmtpReplyReaderTests.cs::A_line_split_across_reads_is_returned_whole` (unit, A22): the bytes of `250 split across reads\r\n` handed out one byte per read return that line; text holding `é` (two UTF-8 bytes split across two reads) is decoded as `é`.
- `SmtpReplyReaderTests.cs::The_end_of_the_stream_throws` (unit, A22; three rows): an empty stream; `250 OK\r\n` followed by nothing, on the second call; `250 partial` with no line end. Each throws `InvalidOperationException` with M4, and the partial text is never returned.
- `SmtpReplyReaderTests.cs::A_line_may_hold_4096_bytes` (unit, A23): 4,096 bytes of `a` followed by CRLF returns a string of length 4,096; 4,097 bytes of `a` followed by CRLF throws `InvalidOperationException` with M3; the same two with a bare LF.
- `SmtpReplyReaderTests.cs::An_endless_line_throws_after_at_most_8192_bytes` (unit, A23): over a stream that yields `a` forever (in reads of up to 1,000 bytes), `ReadLineAsync` throws `InvalidOperationException` with M3 and the stream's read count is at most 8,192.
- `SmtpReplyReaderTests.cs::HasBufferedData_reports_bytes_beyond_the_line_returned` (unit, §3.6): over `220 Ready\r\n250 injected\r\n` in one read, after the first `ReadLineAsync` `HasBufferedData` is true, and after the second it is false; over `220 Ready\r\n` alone it is false after the line.
- `SmtpReplyReaderTests.cs::A_cancelled_token_cancels_the_read` (unit): over a stream whose read never completes until its token is cancelled, `ReadLineAsync(token)` throws (`ThrowsAnyAsync<OperationCanceledException>`) once the token is cancelled.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SmtpReplyReaderTests"`
Expected: FAIL at the build (`SmtpReplyReader` does not exist). Then add the class with members that throw `NotImplementedException`, run again, and expect every test to FAIL at run time.

- [ ] **Step 3: Implement**

1. `SmtpReplyReader` as C6 states: it owns a byte buffer, reads from the stream with `ReadAsync(buffer, cancellationToken)` and looks for LF in what it holds. It does not dispose the stream.
2. A line longer than `MaxLineBytes`, not counting its line end, throws `InvalidOperationException` with M3. The check runs as soon as the reader holds 4,098 bytes with no LF among them, or finds a LF that ends a longer line, so it never holds more than 8,192 unread bytes.
3. A read that returns 0 bytes throws `InvalidOperationException` with M4, whether or not part of a line is buffered.
4. Bytes after the returned line stay in the buffer for the next call, and `HasBufferedData` reports them.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SmtpReplyReaderTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Mailing/SmtpReplyReader.cs tests/Darkraise.Core.Tests/Mailing/SmtpReplyReaderTests.cs
git commit -m "feat(mailing): add a bounded SMTP reply reader"
```

### Task 8: SMTP session rules

**Files:**
- Modify: `src/Darkraise/Mailing/DefaultSmtpClient.cs` (`SendCoreAsync`, `AuthenticateAsync`, `SendCommandAsync`, `ReadResponseAsync`, `ReadResponseCoreAsync`, `BuildMimeMessage`)
- Create: `tests/Darkraise.Core.Tests/Mailing/ScriptedSmtpServer.cs` (C8)
- Test: `tests/Darkraise.Core.Tests/Mailing/SmtpSessionTests.cs`
- Test: `tests/Darkraise.Core.Tests/Mailing/SmtpClientTests.cs` (the four `ReadResponse_*` tests change reader; new `BuildMimeMessage` cases)

**Interfaces:**
- Consumes: C4, C6, C7.
- Produces: C8 (used only by this task's tests).

**Items:** 5, 13

**Depends on:** Task 1, Task 7

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** security

- [ ] **Step 1: Write the failing test**

Create C8. Every client uses `Host` `127.0.0.1`, the server's port, `ReadWriteTimeout` 30 seconds and `SocketType` `PlainText` unless stated; the message is from `a@example.com` to `b@example.com`, subject `s`, text body `hello`. Each `SendAsync` is awaited with `.WaitAsync(TimeSpan.FromSeconds(5))`.

- `SmtpSessionTests.cs::A_plain_session_delivers_the_message` (integration, A20, guard): against `AcceptMessageAsync`. Asserts `Success` true, and the `Transcript`'s lines hold, in this order, a line starting `EHLO `, `MAIL FROM:<a@example.com>`, `RCPT TO:<b@example.com>`, `DATA`, then the message, the line `.`, and `QUIT`; and the last non-empty line of the message before the `.` decodes from base64 to `hello`.
- `SmtpSessionTests.cs::Data_after_the_STARTTLS_reply_ends_the_session` (integration, A19): `SocketType` `StartTls`, `Username` and `Password` set; the script answers `EHLO` with `250-test\r\n250 STARTTLS` and `STARTTLS` with `220 Ready\r\n250 injected` in one send. Asserts `Success` false, `RawResponse` equal to M2, and the `Transcript` ends with `STARTTLS\r\n`. Fails today because the client starts a TLS handshake, so bytes follow the command.
- `SmtpSessionTests.cs::A_STARTTLS_reply_other_than_220_fails_the_send` (integration, A37): the same, `STARTTLS` answered `250 OK`. Asserts `Success` false, `RawResponse` starting `STARTTLS failed:`, and the `Transcript` ends with `STARTTLS\r\n`. Fails today for the same reason.
- `SmtpSessionTests.cs::A_host_with_invalid_characters_is_refused_before_connecting` (integration, A21; three rows): `Host` set to `smtp.example.com\r\nX-Injected: 1`, to `smtp example.com` and to `smtp.example.com>`, with a port nothing listens on. Asserts `Success` false and `RawResponse` equal to M1. Written after the fix (spec §4): before it, the call would try to resolve the host.
- `SmtpClientTests.cs::BuildMimeMessage_RefusesAHostWithInvalidCharacters` (unit, A21): for each of those three hosts `BuildMimeMessage` throws `ArgumentException` with M1; for `smtp.example.com`, `127.0.0.1` and `[::1]` it returns text holding `@<host>>` in its `Message-ID` line. Fails today because nothing throws and the first host puts `X-Injected: 1` on a line of its own.
- `SmtpSessionTests.cs::An_endless_reply_line_fails_the_send` (integration, A23): the script sends 8,193 bytes of `a` with no line end as its greeting, then waits. Asserts `Success` false and `RawResponse` equal to M3. Fails today because the read waits for the 30-second timeout, past the 5-second wait.
- `SmtpSessionTests.cs::A_send_the_server_accepted_succeeds_without_a_QUIT_reply` (integration, A38): `AcceptMessageAsync` with `closeAfter: line => line == "."`, so the server answers the end of the data with `250 queued`, closes the connection and never answers `QUIT`. Asserts `Success` true. Fails today because the failed `QUIT` turns the result into a failure.
- `SmtpClientTests.cs::ReadResponse_SingleLine_ParsesCorrectly`, `ReadResponse_MultiLine_ParsesCorrectly`, `ReadResponse_ErrorCode_ParsesCorrectly`, `ReadResponse_4xxCode_ParsesCorrectly` (extend): each builds `new SmtpReplyReader(stream)` in place of the `StreamReader`; names, inputs and expectations stay.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Mailing"`
Expected: before any change to `DefaultSmtpClient`, with the four `ReadResponse_*` edits and the A21 `SendAsync` test left out so the project builds: A19, A37, `BuildMimeMessage_RefusesAHostWithInvalidCharacters`, A23 and A38 FAIL for the reasons named; A20 PASSES.

- [ ] **Step 3: Implement**

1. `ReadResponseAsync`, `ReadResponseCoreAsync`, `SendCommandAsync` and `AuthenticateAsync` take an `SmtpReplyReader` in place of the `StreamReader`; `ReadResponseCoreAsync` reads lines with `ReadLineAsync` and keeps its 1,000-line limit, its code parsing and its messages. `SendCoreAsync` creates one reader over the connected stream and, after a TLS upgrade, a new one over the TLS stream. The writer stays a `StreamWriter`. Apply the four `ReadResponse_*` edits.
2. A host check, one private static method: a host is invalid when any character is a control character, white space, `<` or `>`. `SendCoreAsync` returns `Failure(M1)` for an invalid `Host` before it creates the `TcpClient`. `BuildMimeMessage` throws `new ArgumentException(M1)` for one, before it writes anything: the message alone, with no parameter name, so `Message` is exactly M1 (the neighbouring `ArgumentException`s pass `nameof(...)`, which appends ` (Parameter '...')`). A null `Host` is handled as today.
3. `STARTTLS`: the reply's code must be 220, else `Failure($"STARTTLS failed: {reply text}")` as a refused `STARTTLS` gives today. Then, when the reader's `HasBufferedData` is true, return `Failure(M2)`: no TLS handshake, no `QUIT`, no further command. Only then does the upgrade start; its failure handling stays.
4. `QUIT` is best effort once the reply to the end of the data was a success: whatever `SendCommandAsync` throws there, a cancellation included, is swallowed and the successful `SendResult` is returned.
5. Add the A21 `SendAsync` test now.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Mailing"`
Expected: PASS, every test of the namespace, the existing `SmtpClientTests` among them.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Mailing/DefaultSmtpClient.cs tests/Darkraise.Core.Tests/Mailing/ScriptedSmtpServer.cs tests/Darkraise.Core.Tests/Mailing/SmtpSessionTests.cs tests/Darkraise.Core.Tests/Mailing/SmtpClientTests.cs
git commit -m "fix(mailing): refuse data after the STARTTLS reply"
```

### Task 9: RateLimiter counts

**Files:**
- Modify: `src/Darkraise/RateLimitation/RateLimiter.cs` (`UseAsync`)
- Test: `tests/Darkraise.Core.Tests/RateLimitation/RateLimiterTests.cs`

**Interfaces:**
- Consumes: C7 (M5).
- Produces: nothing a later task consumes.

**Items:** 6

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

The tests use a hand-written `ITrackingClient` holding `Usage` and `Limit`: `CanUseAsync` returns `Usage < Limit`, `GetUsageAsync` returns a `LimitTrackingObject` with both, `UpdateUsageCountAsync` stores the count, and `Calls` counts every call of the three.

- `RateLimiterTests.cs::A_negative_count_is_refused_before_the_client_is_called` (unit, A24): usage 5, limit 10, `UseAsync("s", -1, default)` throws `ArgumentOutOfRangeException`; `Calls` is 0 and `Usage` is 5. Fails today because the usage becomes 4.
- `RateLimiterTests.cs::A_sum_past_int_MaxValue_is_refused` (unit, A25): usage 10, limit `int.MaxValue`, `UseAsync("s", int.MaxValue, default)` throws `InvalidOperationException` with M5; `Usage` is 10. Fails today because the sum wraps negative and is stored.
- `RateLimiterTests.cs::Counts_up_to_the_limit_are_accepted` (unit, A26, guard): usage 3, limit 5: a count of 0 succeeds and `Usage` stays 3; a count of 2 succeeds and `Usage` is 5; a count of 1 then throws `InvalidOperationException` with M5 and `Usage` stays 5.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RateLimiterTests"`
Expected: A24 and A25 FAIL for the reasons named; A26 PASSES.

- [ ] **Step 3: Implement**

1. `UseAsync` throws `ArgumentOutOfRangeException` for a negative `count` (parameter name `count`) after its null checks and before it takes the lock.
2. The new usage is computed as `long`; above the limit it throws `InvalidOperationException` with M5 and the usage is not updated; otherwise the sum, which now fits an `int`, is stored. `CanUseAsync` is unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RateLimiterTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/RateLimitation/RateLimiter.cs tests/Darkraise.Core.Tests/RateLimitation/RateLimiterTests.cs
git commit -m "fix(ratelimit): refuse negative and overflowing counts"
```

### Task 10: The Telegram poller and read-only calls

**Files:**
- Modify: `src/Darkraise/Telegram/Polling/UpdatePoller.cs`, `src/Darkraise/Telegram/Polling/IUpdateHandler.cs` (XML comments)
- Modify: `src/Darkraise/Telegram/TelegramBotClient.cs` (both `RequestAsync` overloads)
- Test: `tests/Darkraise.Core.Tests/Telegram/Polling/UpdatePollerTests.cs`
- Test: `tests/Darkraise.Core.Tests/Telegram/TelegramBotClientRetryTests.cs`

**Interfaces:**
- Consumes: C1, C4.
- Produces: nothing a later task consumes.

**Items:** 1, 7, 9

**Depends on:** Task 1, Task 2

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

The poller tests use a hand-written `ITelegramBotClient` whose `GetUpdatesAsync` records the `offset` of each call and answers from a queue of steps (a batch to return, an exception to throw, or "wait on the token"); when the queue is empty it waits on the token. Every other member throws `NotSupportedException`. The handler is a hand-written `IUpdateHandler` that records the update ids it handled and the exceptions it was given, and runs a per-update action. The batch `B` is three updates with ids 1, 2 and 3. `PollingOptions.ErrorRetryDelay` is 1 ms unless stated. Each test cancels the poller's token once the fake has seen the call it waits for, and awaits `StartPollingAsync` with `.WaitAsync(TimeSpan.FromSeconds(3))`.

- `UpdatePollerTests.cs::A_failed_update_is_reported_once_and_skipped` (integration, A27, guard): `B`, the handler throws `InvalidOperationException` for update 2. Asserts `HandleErrorAsync` was called once with that exception, the handled ids are 1, 2, 3 (2 once), and the second `GetUpdatesAsync` call has offset 4.
- `UpdatePollerTests.cs::A_cancellation_thrown_by_a_handler_is_a_failure_like_any_other` (integration, A29; two rows): for update 2 the handler throws `OperationCanceledException` while the poller's token is not cancelled; or it throws `InvalidOperationException` and `HandleErrorAsync` then throws `OperationCanceledException`. Asserts the four observations of the test above (the error handler called once), and that no two `GetUpdatesAsync` calls carry the same offset. Fails today because the second call carries offset 2 again.
- `UpdatePollerTests.cs::StartPollingAsync_returns_when_its_token_is_cancelled` (integration, A30; three rows): the token is cancelled while `GetUpdatesAsync` waits; while the handler of update 2 waits on its token; and, with `ErrorRetryDelay` 30 seconds, after a `GetUpdatesAsync` call threw `InvalidOperationException` and `HandleErrorAsync` was called. Asserts `StartPollingAsync` completes without an exception. Fails today on the third row (`TaskCanceledException`).
- `UpdatePollerTests.cs::A_cancelled_poller_reports_nothing_and_skips_nothing` (integration, A30; two rows): the handler of update 2 waits on its token and the test cancels it; or the handler of update 2 cancels the poller's token itself and then throws `InvalidOperationException`. Asserts `HandleErrorAsync` was not called, `StartPollingAsync` returned, and a second `StartPollingAsync` on the same poller (with a new token) makes a `GetUpdatesAsync` call with offset 2. Fails today on the second row (the error handler is called and the offset moves to 3).
- `TelegramBotClientRetryTests.cs::Read_only_calls_are_replayed_and_sends_are_not` (integration, A6; five rows): a `TelegramBotClient` with `BaseApiUrl` a `LoopbackServer`'s `Url`, `BotToken` `t` and `Retry` with `MaxRetries` 1 and `BaseDelay` 1 ms. The server records each request line (`POST /bott/<method> HTTP/1.1`), answers the first request with the row's status and the body `{"ok":false,"error_code":<status>,"description":"x"}`, and every later one with 200 and `{"ok":true,"result":<result>}`, where `<result>` is `[]` for `getUpdates`, `{"id":1,"is_bot":true,"first_name":"b"}` for `getMe`, `{"file_id":"f","file_unique_id":"u"}` for `getFile` and `{"message_id":1,"date":0,"chat":{"id":1,"type":"private"}}` for `sendMessage`. Rows: `GetUpdatesAsync()`, `GetMeAsync()` and `GetFileAsync("f")` after a 503 each produce two request lines for their method and return; `SendMessageAsync(1, "hi")` after a 503 produces one request line and throws `TelegramException`; `SendMessageAsync(1, "hi")` after a 429 produces two and returns. Fails before Step 3 on the first three rows: Task 2 is done by now, every call is a POST, and an unmarked POST is no longer replayed after a 503 (one request line, a `TelegramException`).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~UpdatePollerTests|FullyQualifiedName~TelegramBotClientRetryTests"`
Expected: A29, the third row of `StartPollingAsync_returns_when_its_token_is_cancelled`, the second row of `A_cancelled_poller_reports_nothing_and_skips_nothing` and the first three rows of A6 FAIL for the reasons named; A27 and the other rows PASS.

- [ ] **Step 3: Implement**

1. `UpdatePoller`, per update: when `HandleUpdateAsync` throws anything, and the poller's token is cancelled, `StartPollingAsync` returns at once (no error report, the offset not moved). Otherwise `HandleErrorAsync` is called once; whatever it throws while the token is not cancelled is swallowed, and when the token is cancelled `StartPollingAsync` returns without moving the offset. Then the offset moves past the update.
2. `UpdatePoller`, per `GetUpdatesAsync` call: a failure while the token is cancelled returns. Otherwise it is reported through `HandleErrorAsync` as today (its exceptions swallowed), and a cancellation during the `ErrorRetryDelay` returns instead of throwing.
3. XML comments (A28) on `UpdatePoller`, `StartPollingAsync`, `IUpdateHandler.HandleUpdateAsync` and `HandleErrorAsync` state: an update whose handler throws is passed to `HandleErrorAsync` once, the poller moves past it and does not deliver it again; this covers every exception, a cancellation included, unless the poller's own token is cancelled; and because the offset reaches Telegram only with the next `getUpdates` call, updates of the last batch handled before the poller stops can be delivered again when a new poller starts. The comment in the `catch` that says the offset "must advance regardless" is replaced by a one-line pointer to that rule.
4. `TelegramBotClient.RequestAsync` (both overloads) calls `WithSafeToRetry()` on its request when `method.StartsWith("get", StringComparison.Ordinal)`, and leaves every other request unmarked. The multipart uploads are not touched.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Telegram"`
Expected: PASS, every test of the namespace.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Telegram/Polling/UpdatePoller.cs src/Darkraise/Telegram/Polling/IUpdateHandler.cs src/Darkraise/Telegram/TelegramBotClient.cs tests/Darkraise.Core.Tests/Telegram/Polling/UpdatePollerTests.cs tests/Darkraise.Core.Tests/Telegram/TelegramBotClientRetryTests.cs
git commit -m "fix(telegram): skip every failed update once"
```

### Task 11: Swagger only in Development

**Files:**
- Modify: `src/Darkraise.Api/DarkraiseApiOptions.cs` (`EnableSwagger`)
- Modify: `src/Darkraise.Api/DarkraiseApiBuilder.cs` (`ConfigureServices`, `ConfigureMiddleware`)
- Test: `tests/Darkraise.Tests/Api/SwaggerDefaultTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing a later task consumes.

**Items:** 8

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

Each case builds `DarkraiseApi.CreateBuilder(new WebApplicationOptions { EnvironmentName = <environment> })`, calls `WithoutHttpsRedirection()` and the row's configuration, sets `Builder.WebHost.UseUrls("http://127.0.0.1:0")`, builds and starts the application, requests the paths with an `HttpClient` on the first of `app.Urls`, and stops and disposes the application. `S` is the status of `/swagger/v1/swagger.json`, `U` of `/swagger/index.html`, `H` of `/health`.

- `tests/Darkraise.Tests/Api/SwaggerDefaultTests.cs::Swagger_is_not_mapped_outside_Development_by_default` (integration, A31; rows `Production`, `Staging`): default options. Asserts `S` and `U` are 404 and `H` is 200. Fails today because `S` and `U` are 200.
- `tests/Darkraise.Tests/Api/SwaggerDefaultTests.cs::Swagger_follows_the_environment_or_the_explicit_choice` (integration, A32; three rows): `Development` with default options gives `S` 200, `U` 200, `H` 200; `Production` after `WithSwagger()` gives the same; `Development` after `WithSwagger(false)` gives `S` 404, `U` 404, `H` 200. Guard: all three rows pass today.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SwaggerDefaultTests"`
Expected: the two A31 rows FAIL (`S` and `U` are 200); the three A32 rows PASS. If the `Development` row of A32 fails on today's code, Swashbuckle 7.2.0 does not serve `swagger.json` here: stop the task, do not weaken A32, and put it on the run's pending list with `scripts/auto-run decision add --id swagger-net10 --question "A32's Development case fails on unchanged code: <the status and body seen>" --task 11` (spec §4: a defect outside the epic).

- [ ] **Step 3: Implement**

1. `DarkraiseApiOptions.EnableSwagger` becomes `public bool? EnableSwagger { get; set; }` with no initialiser. Its XML comment says: null, the default, maps Swagger and its UI only in the Development environment; true maps them in every environment; false in none.
2. `DarkraiseApiBuilder.ConfigureServices` registers the API explorer and Swagger when `_options.EnableSwagger ?? _builder.Environment.IsDevelopment()`; `ConfigureMiddleware` maps Swagger and its UI when `_options.EnableSwagger ?? app.Environment.IsDevelopment()`. `WithSwagger(bool enable = true)` keeps its signature; its XML comment gains the default's meaning.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Api"`
Expected: PASS, the five rows and the existing `ApiRegistrationTests`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Api/DarkraiseApiOptions.cs src/Darkraise.Api/DarkraiseApiBuilder.cs tests/Darkraise.Tests/Api/SwaggerDefaultTests.cs
git commit -m "fix(api): map Swagger only in Development"
```

### Task 12: Documentation, checks and CI

**Files:**
- Modify: `CHANGELOG.md` (the `[Unreleased]` section)
- Modify: `CLAUDE.md` ("REST HTTP Client", "Telegram Bot", the `Darkraise.Api` line of "External Dependency Projects")

**Interfaces:**
- Consumes: C1, C2, C5 and the behaviour of Tasks 1 to 11.
- Produces: nothing.

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7, Task 8, Task 9, Task 10, Task 11

**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: No new test, because this task writes prose no script reads and runs the suites that already hold every test of Tasks 1 to 11**

- [ ] **Step 2: Write the documentation**

1. `CHANGELOG.md`, under `[Unreleased]` (A34). In `### Added`, one entry naming the four members: `RestRequest.SafeToRetry`, `RestRequestBuilder.WithSafeToRetry`, `RestClientOptions.MaxResponseBytes` (default 64 MiB), `RestClientOptions.PooledConnectionLifetime` (default two minutes). In `### Changed`, these eleven entries in this order (the items of spec §3.10, whose wording is the authority), the first four and entries 6, 7 and 8 starting with `**Breaking:**`:
   1. With a retry policy, POST, PATCH and any other non-idempotent request are no longer replayed on 5xx, 408, a timeout or a transport error after the request may have been sent; mark a request with `WithSafeToRetry()` to get the old behaviour for it.
   2. `RetryPolicy.ExecuteAsync` takes the request as its first argument.
   3. A transport failure or timeout from `RestClient.ExecuteAsync` has status 0, not 500.
   4. `ExecuteAsync` refuses a response body over 64 MiB after decompression: the response keeps its status and headers, has no content, and carries an `HttpRequestException` with `HttpRequestError.ConfigurationLimitExceeded`; raise `MaxResponseBytes` or read the body with `OpenResponseAsync`.
   5. A `RestClient` closes a pooled connection two minutes after it was opened, when the request on it ends.
   6. Swagger and its UI are mapped only in Development unless `WithSwagger()` is called; `EnableSwagger` is `bool?`.
   7. `RateLimiter.UseAsync` throws `ArgumentOutOfRangeException` for a negative count and "Rate limit exceeded" for a sum that would overflow.
   8. A cancelled `GetProxiesAsync` throws `OperationCanceledException` instead of returning a failed result; the protected `HttpProxyProviderBase.FetchStringAsync` throws on cancellation and no longer swallows exceptions other than `HttpRequestException` and a timeout.
   9. The SMTP client fails the send when the server answers `STARTTLS` with a code other than 220 or sends data after that reply, when `Host` holds a control character, white space, `<` or `>`, and when a reply line is longer than 4,096 bytes; a send the server accepted is reported as successful whatever happens to `QUIT`.
   10. `PingWatcher.Dispose` returns after the watch loop has ended, or after the ping timeout plus one second, and never throws.
   11. `UpdatePoller` skips an update whose handler or error handler threw `OperationCanceledException`, as it skips any failed update, and `StartPollingAsync` returns on cancellation during the error delay; once the poller's token is cancelled, a handler's exception is no longer reported and the update is not skipped.
2. `CLAUDE.md`, under "REST HTTP Client", after the code block: with a retry policy, GET, HEAD, OPTIONS, TRACE, PUT and DELETE replay as before, and any other request only on 429 or on a failed name lookup or refused connection, unless it is built with `WithSafeToRetry()`; the rule is the retry policy's alone (the .NET handler may resend on a dead pooled connection); `ExecuteAsync` reports a transport failure or timeout as status 0 with the cause in `ErrorException`; `MaxResponseBytes` (64 MiB, after decompression, `ExecuteAsync` only: a larger body leaves the status and headers, no content, and `HttpRequestError.ConfigurationLimitExceeded`); `PooledConnectionLifetime` (two minutes).
3. `CLAUDE.md`, under "Telegram Bot", after the code block: `UpdatePoller` passes an update whose handler throws to `HandleErrorAsync` once and does not deliver it again; updates of the last batch before a stop can arrive again after a restart; with `TelegramBotOptions.Retry`, only the `get*` methods are replayed after a failure that may have reached Telegram.
4. `CLAUDE.md`, the `Darkraise.Api` line: Swagger and its UI are mapped only in the Development environment unless `WithSwagger()` is called (`EnableSwagger` is `bool?`).

- [ ] **Step 3: Run the checks**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/warnings.sh core Net/ Mailing/ RateLimitation/ Telegram/ > <ledger dir>/warnings-after.txt`, then `dotnet build-server shutdown`
Expected: `diff <ledger dir>/warnings-before.txt <ledger dir>/warnings-after.txt` shows no added warning (Task 1 wrote the first file before any edit); an added one is fixed. `<ledger dir>` is what `scripts/dforge-path ledger docs/dforge/plans/2026-12-08-net-mailing-api-defects.md` prints.

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`
Expected (A33): every failure is one of the foreign failures Global Constraints names; no failed test is in a class this plan added or changed. List the failed tests in the ledger line.

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 python3 -m unittest discover -s tools/tests -v > <ledger dir>/tools-tests-after.txt 2>&1`, then `dotnet build-server shutdown`
Expected: the lines ending `... FAIL` or `... ERROR` in `<ledger dir>/tools-tests-after.txt` name the same tests as those lines in `<ledger dir>/tools-tests-before.txt` (Task 1 wrote it before any edit; the command exits 1 for failures of other epics, Assumptions). A test that fails only in the second file is this plan's: it reads `CHANGELOG.md` or `CLAUDE.md`, and the documentation is corrected until the lists match.

- [ ] **Step 4: Commit**

```bash
git add CHANGELOG.md CLAUDE.md
git commit -m "docs: record the net, mailing and API changes"
```

- [ ] **Step 5: Push and run CI**

1. Run `git status --short` and `git log --oneline -15` and confirm the tree is clean apart from `.superpowers/` and the commits are this plan's.
2. Run `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/net-mailing-api-defects` (no force; if the remote branch exists with other history, stop and put it on the pending list).
3. Run `tools/ci-wait.sh --event push` for the pushed commit and read each job's conclusion.
4. Run `CI_DISPATCH_BRANCH=feat/net-mailing-api-defects tools/ci-dispatch.sh windows=true macos=true` once and wait for it.
5. In the Linux, Windows and macOS logs, search for failed tests whose class is one of `RestClientTransportFailureTests`, `RestClientRetryTests`, `RestClientResponseCapTests`, `RestClientHandlerTests`, `PingWatcherTests`, `ProxyFetchTests`, `SmtpReplyReaderTests`, `SmtpSessionTests`, `SmtpClientTests`, `RateLimiterTests`, `UpdatePollerTests`, `TelegramBotClientRetryTests`, `SwaggerDefaultTests`, `RetryPolicyTests`, `RestClientBodyTimeoutTests` or `RestClientStreamTests`. Expected: none. Failures outside these classes that Global Constraints names as foreign are reported, not fixed.
6. If `A_request_the_server_received_is_never_reported_as_unsent` or `A_post_the_server_received_is_not_replayed` fails on Windows or macOS because a received request is reported as `ConnectionError`, narrow `RetryPolicy`'s rule: an `HttpRequestException` with `ConnectionError` proves the request did nothing only when its inner `SocketException` has the `SocketErrorCode` `ConnectionRefused`, `HostUnreachable` or `NetworkUnreachable`. Record the ruling with `scripts/auto-run ruling add` and push the fix as step 2 does. Any other red test of this plan's classes is fixed in this plan's files and pushed the same way; then steps 3 to 5 run again for that commit.
7. Record the run URLs and each job's conclusion in the ledger line.
