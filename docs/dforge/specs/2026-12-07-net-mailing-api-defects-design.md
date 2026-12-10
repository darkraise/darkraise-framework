# Net, mailing and API defects — design

**Written 2026-12-07.** Framework improvement programme, epic M2 #4
(`docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md` row 4; programme spec
`docs/dforge/specs/2026-12-06-framework-improvement-design.md` R67, audit defects D20 to D27 of
`docs/dforge/notes/2026-12-05-framework-audit.md`). darkraise-framework branch `feat/framework-improvement` in
`../darkraise-framework-improvement`, to be fast-forwarded to `24ff9657b`, which holds the finished Jobs
reliability, Settings and Text epics and `master` as of 2026-12-07. Requirement register:
`docs/dforge/registers/2026-12-07-net-mailing-api-defects.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-07).

1. **Process.** The handoff asked to continue the programme's registers and this is a roadmap epic, so fast mode
   was not offered, as in the Text epic. `Process: architectural, depth full — interface, risk`.
2. **D20, what a retry policy replays.** Offered: idempotent methods, plus any request that provably did nothing;
   idempotent methods only; keep replaying everything and add an opt-out. Answer: **"Idempotent, plus
   proven-unsent (Recommended)"**. As offered: GET, HEAD, OPTIONS, TRACE, PUT and DELETE replay as today. POST and
   PATCH replay only on a 429 answer or on a failure before anything was sent (name resolution, connection
   refused). A request can be marked safe to replay, and the Telegram client marks its read-only calls (§3.1).
3. **D21, how a transport failure is reported.** Offered: status 0 with the cause in `ErrorException`; throw the
   exception. Answer: **"Status 0, cause in ErrorException (Recommended)"**. As offered: `ExecuteAsync` still
   returns a `RestResponse`; `StatusCode` is 0 and `IsSuccessful` is false (§3.2).
4. **D26, a Telegram update whose handler failed.** Offered: keep skipping it and document the rule; opt-in
   redelivery with a bound; redelivery by default with a bound. Answer: **"Keep skipping, document the rule
   (Recommended)"**. As offered: a failed update is reported to `HandleErrorAsync` once and is not delivered again;
   the rule is written into the API documentation and pinned by a test (§3.8). R67 allows this ("or the rule is
   the owner's").
5. **Ruled without asking** (design choices made while writing this spec; each is open to the spec review):
   - **Where the epic starts.** The Text branch `auto/text-document-defects` (`24ff9657b`) is finished and kept,
     and it contains `master` (`git rev-list --left-right --count HEAD...master` printed `82 0` on 2026-12-07).
     Following the owner's answer to the same question in the Text epic ("Stack and sync master"),
     `feat/framework-improvement` is fast-forwarded to it when this spec is committed; no merge is needed.
   - A request is marked with `RestRequest.SafeToRetry` (`bool?`) and `RestRequestBuilder.WithSafeToRetry`
     (§3.1). No policy-wide switch restores the old behaviour: the per-request mark is R67's "unless told
     otherwise", and a switch that replays every POST is the defect.
   - "Provably did nothing" is exactly three outcomes: a 429 response, and an `HttpRequestException` whose
     `HttpRequestError` is `NameResolutionError` or `ConnectionError` (§3.1). A failed TLS handshake and a failed
     proxy tunnel are left out: they also send nothing, but they were not probed and a replay rarely helps.
   - The Telegram client marks the methods whose name starts with `get` (`getMe`, `getUpdates`, `getChat`,
     `getChatMember`, `getChatMemberCount`, `getFile`). The Bot API names its read-only methods that way.
   - `RetryPolicy.ExecuteAsync` takes the request; the overload without it is removed (§3.1). Nothing outside
     `RestClient` and its tests calls it.
   - The cap is on by default at 64 MiB (`RestClientOptions.MaxResponseBytes`), applies to `ExecuteAsync` only,
     and counts bytes after decompression (§3.2). `OpenResponseAsync` and `DownloadStreamAsync` hand the body to
     the caller and stay uncapped.
   - Pooled connections live two minutes by default (`RestClientOptions.PooledConnectionLifetime`), the lifetime
     `IHttpClientFactory` gives a handler for the same reason (§3.3). The proxy-list fetch's shared client gets
     the same lifetime (register row 10).
   - `PingWatcher.Dispose` waits for the loop (§3.4). Both awaits of the loop observe the token, and the loop
     runs on the thread pool, so the wait ends promptly and cannot deadlock a UI thread.
   - The seven proxy providers stop turning a cancellation into a failed result (§3.5, register row 10).
     Without that, the cancellation `FetchStringAsync` rethrows is swallowed one level up, and `ProxyService`
     removes a healthy provider because a caller cancelled.
   - The SMTP client reads replies with its own bounded line reader, and a reply line may hold 4,096 bytes
     (§3.6, register row 11). RFC 5321 §4.5.3.1.5 limits a reply line to 512 bytes.
   - An SMTP `Host` is refused when it holds a control character, white space, `<` or `>` (§3.6). R67 names CR
     and LF; the others would also break the `Message-ID` header the host is written into.
   - `RateLimiter.UseAsync` accepts a count of zero (§3.7). R67 names negative counts.
   - Two more defects of `UpdatePoller` are taken into this epic as register row 9 (§3.8): a handler that throws
     `OperationCanceledException` (a timeout inside the handler) makes the poller fetch and fail the same update
     forever, and a cancellation during the error delay leaves `StartPollingAsync` by throwing. The owner's rule
     of decision 4 does not hold without the first.
   - `DarkraiseApiOptions.EnableSwagger` becomes `bool?`: `null`, the default, means "in the Development
     environment only"; `WithSwagger()` and `WithSwagger(false)` set it for every environment (§3.9). The value
     is read when the application is built, so it follows the environment whatever the order of the calls.
   - After the critic (see `## Critic findings`): a response over the cap keeps its status and headers, because
     `RestClient` reads the head first and buffers the body itself (§3.2), so status 0 means only that no
     complete response was received; the poller's rule also covers an exception from `HandleErrorAsync` (§3.8); the retry
     rule is checked against real connections that the server closes or resets after reading the request
     (A35); `PingWatcher.Dispose` never throws and its wait has a bound (§3.4); the `STARTTLS` reply must be 220
     (§3.6); six items of §3.10 are marked Breaking.
   - After the spec review (see `## Review rulings`): a fifth adjacent defect is taken in as register row 13
     (§3.6, A38): once the server has accepted a message, a failed `QUIT` no longer turns the send into a
     failure. Responses without a body are exempt from the cap, a failure while the body is read stays
     retryable, and status 0 means no complete response (§3.2); a seventh item of §3.10 is marked Breaking.
   - CI early run: none. `CLAUDE.md` records the owner's rule of 2026-11-29, "CI runs once per epic, pushed at
     its end".
6. **The two defaults.** Asked at the spec review (2026-12-08). The cap of 64 MiB for a buffered response (A11),
   with the memory cost stated: **"Right: 64 MiB (Recommended)"**. The pooled connection lifetime of two minutes
   (A12): **"Right: 2 minutes (Recommended)"**.
7. **End-of-epic CI.** Asked at the spec review: push HEAD to `origin feat/net-mailing-api-defects` at the end of
   the run and dispatch the Windows and macOS jobs, or record the CI as owed. Answer: **"Push and dispatch
   (Recommended)"**, consented 2026-12-08. As offered: one push with an explicit refspec and no force, the Linux
   push run awaited, then one dispatch with `windows=true macos=true`; never `master`, never tags (§5).
8. **Spec review.** Answer: **"Approve and run unattended"**. The session had reached its context budget, so the
   run is started and the plan written in the next session, after a handoff.

Early CI: none

Finish: keep

Worktree: in-place

## 1. Problem

The audit found eight defects in `Darkraise.Net`, `Darkraise.Mailing`, `Darkraise.RateLimitation`,
`Darkraise.Telegram` and `Darkraise.Api`. Reading the code on 2026-12-07 confirmed each and found four more in
the same lines (register rows 9 to 12).

- **D20.** A `RestClient` with a retry policy replays every request on 5xx, 408, 429 and transport errors,
  whatever its method (`src/Darkraise/Net/Http/Retry/RetryPolicy.cs:28,50-57,66-73`). A POST the server carried
  out before the connection dropped is sent again. `TelegramBotClient` sends every call as POST
  (`Telegram/TelegramBotClient.cs:414-432`), so a bot with `TelegramBotOptions.Retry` set can send a message
  twice.
- **D21.** When no HTTP answer arrives (connection error, timeout), `ExecuteAsync` returns a response with status
  500 (`Net/Http/RestClient.cs:119-127`), which a caller cannot tell from a server that answered 500. Nothing
  limits the size of a buffered response (`RestClient.cs:35,406`); `HttpClient`'s own limit is 2 GiB.
- **D22.** `RestClient` builds an `HttpClientHandler` with no connection lifetime (`RestClient.cs:47-63`), so a
  long-lived client keeps its pooled connections, and the addresses they were opened to, until the server closes
  them. `HttpProxyProviderBase` keeps one static client the same way for the life of the process
  (`Net/ProxyProviders/HttpProxyProviderBase.cs:12-20`, row 10).
- **D23.** `PingWatcher.Dispose` cancels, disposes and clears the token source and returns while the watch loop
  is still running (`Net/Watching/PingWatcher.cs:169-179`). The loop reads the cleared field
  (`PingWatcher.cs:71,80,104`) and the disposed `Ping`. A watch that ends by itself never has its token source
  disposed (`PingWatcher.cs:59-64,147-150`, row 12). `HttpProxyProviderBase.FetchStringAsync` never disposes its
  response, and its bare `catch` returns null for a cancellation as well (`HttpProxyProviderBase.cs:36-48`); each
  of the seven providers then catches every exception and reports a failed provider, and
  `ProxyService.FetchProxiesAsync` removes a provider that failed (`Net/ProxyService.cs:107-121`), so a cancelled
  call drops a healthy provider.
- **D24.** After a successful `STARTTLS` reply the SMTP client discards the plaintext `StreamReader`
  (`Mailing/DefaultSmtpClient.cs:122-128`). Bytes that reader had buffered past the reply, which only someone
  between client and server can add before encryption starts, are dropped without notice instead of ending the
  session. `SmtpOptions.Host` is written into the `Message-ID` header without a check for CR or LF
  (`DefaultSmtpClient.cs:435`). A reply line has no length limit (`DefaultSmtpClient.cs:381`, row 11).
- **D25.** `RateLimiter.UseAsync` adds `count` to the usage unchecked (`RateLimitation/RateLimiter.cs:26`). A
  negative count lowers the recorded usage, and a sum past `int.MaxValue` wraps to a negative number, passes the
  limit check and is stored.
- **D26.** `UpdatePoller` moves its offset past an update whose handler threw
  (`Telegram/Polling/UpdatePoller.cs:26-44`). The owner's ruling keeps that (decision 4). Two cases do not follow
  it (row 9): a handler that throws `OperationCanceledException` while the poller's own token is not cancelled
  escapes the batch (`UpdatePoller.cs:30`), the offset stays, and the same update is fetched and fails again
  after every `ErrorRetryDelay`; and a cancellation during that delay throws out of `StartPollingAsync`
  (`UpdatePoller.cs:63`) where every other cancellation returns.
- **D27.** `DarkraiseApiOptions.EnableSwagger` defaults to true (`src/Darkraise.Api/DarkraiseApiOptions.cs:23`)
  and the builder maps Swagger and its UI whenever it is set (`DarkraiseApiBuilder.cs:219-226,269-275`), so a
  production host publishes its API description unless the application turns it off.

## 2. Scope

In scope: `src/Darkraise/Net/Http` (`RestClient`, `RestClientOptions`, `RestRequest`, `RestRequestBuilder`,
`RestResponse`, `Retry/RetryPolicy`); `src/Darkraise/Net/Watching/PingWatcher.cs`;
`src/Darkraise/Net/ProxyProviders` (the base class and the seven providers' `catch`);
`src/Darkraise/Mailing/DefaultSmtpClient.cs` and one new internal reader beside it;
`src/Darkraise/RateLimitation/RateLimiter.cs`; `src/Darkraise/Telegram/Polling` (`UpdatePoller`,
`IUpdateHandler`'s documentation) and `TelegramBotClient.RequestAsync`; `src/Darkraise.Api`
(`DarkraiseApiOptions`, `DarkraiseApiBuilder`); their tests in `tests/Darkraise.Core.Tests` and
`tests/Darkraise.Tests/Api`; `CHANGELOG.md` and `CLAUDE.md`.

Out of scope:

- The performance findings of the same modules: P37 (`ConfigureAwait`), P38 (one SMTP connection per message),
  P43 (a typed REST call holds the body three times). They are milestone M5.
- Mail attachments, templates, connection reuse and DKIM (milestone M12).
- D28, the EF Core bridge (milestone M14).
- A cap or a size check for `OpenResponseAsync` and `DownloadStreamAsync`: the caller owns that body.
- Redelivery of failed Telegram updates (decision 4), and persisting the poller's offset.
- `NotionApiClient`, which uses an `HttpClient` its caller supplies.
- Nothing changes under `src/Darkraise/{Jobs,Data,Imaging,Settings,DependencyInjection,Text,Documents}`,
  `Darkraise.Jobs.EFCore`, `Darkraise.DataProvider.EFCore*`, `Darkraise.WpfEx` or `src/Darkraise.Win32UI`.

Consumers. Inside the framework, `TelegramBotClient` builds the only `RestClient` and is the only user of
`RestClientOptions.Retry`. `Darkraise.Crawling` calls `IRestClient.OpenResponseAsync` with GET on a client its
host supplies (`Crawling/Internal/RestCrawlTransport.cs:29`) and is unaffected: GET stays replayable, and
`OpenResponseAsync` is not capped and still throws. The seven proxy providers are the only users of `FetchStringAsync`; nothing uses
`RateLimiter`, `PingWatcher`, `UpdatePoller` or `DefaultSmtpClient` outside its own module and registration. No
sample sets a retry policy or maps Swagger. Among the apps under `/root/repositories` on 2026-12-07, darkhold and
doment reference the framework and neither uses any namespace this epic touches (`rg` for
`Darkraise.(Net|Telegram|Mailing|RateLimitation|Api)` found no file). The apps that are not on this host
(the modder, darkfoto and the others the programme spec counts) were not checked; §3.10 lists what a caller
would see.

## 3. Design

### 3.1 Request-aware retries (D20)

`RetryPolicy` decides from the request and from the outcome of the attempt, as tower's retry policies do
(programme spec, "Rust designs are adopted as designs").

- An outcome is **retryable** when it is a response for which `RetryOptions.ShouldRetry` returns true (with no
  predicate: status 500 or above, 408 or 429); an `HttpRequestException`; or an `OperationCanceledException`
  while the caller's token is not cancelled (a timeout). This is today's rule, widened from
  `TaskCanceledException` because `RestClient` now reads the body itself (§3.2) and a body read can throw the
  base type.
- A request is **safe to replay** when `RestRequest.SafeToRetry` is true, or it is null and the method is GET,
  HEAD, OPTIONS, TRACE, PUT or DELETE (the idempotent methods of RFC 9110 §9.2.2). `SafeToRetry = false` treats a
  request as unsafe whatever its method; like a POST, it is still replayed on an outcome that proves it did
  nothing. The property's XML comment says so, and says that the rule is the retry policy's alone: the .NET
  handler may itself resend a request on a pooled connection that died before any response byte arrived.
- An outcome **proves the request did nothing** when it is a 429 response, or an `HttpRequestException` whose
  `HttpRequestError` is `NameResolutionError` or `ConnectionError`.
- The policy replays when attempts remain, the outcome is retryable, and the request is safe to replay or the
  outcome proves it did nothing. Otherwise the response is returned, or the exception thrown, at once.

Delays, `Retry-After` and the attempt count are unchanged.

API:

- `RestRequest.SafeToRetry` (`bool?`, `init`), and `RestRequestBuilder.WithSafeToRetry(bool safe = true)`.
- `RetryPolicy.ExecuteAsync(RestRequest request, Func<Task<HttpResponseMessage>> action, CancellationToken
  cancellationToken = default)` replaces `ExecuteAsync(Func<Task<HttpResponseMessage>>, CancellationToken)`.
- `RestClient.ExecuteAsync` and `OpenResponseAsync` pass their request. `DownloadStreamAsync` does not retry, as
  today.
- `TelegramBotClient.RequestAsync` (both overloads) marks a request safe to replay when the method name starts
  with `get` (an ordinal comparison). Sends, edits, deletes, `answerCallbackQuery` and the multipart uploads,
  which do not go through `RequestAsync`, keep the default for POST: replayed on 429 and on an unsent failure
  only.

A custom `HttpMessageHandler` or middleware that throws an `HttpRequestException` without an `HttpRequestError`
gives `Unknown`, which proves nothing, so an unsafe request is not replayed.

### 3.2 Transport failures and the response cap (D21)

- When `ExecuteAsync` catches an `HttpRequestException`, or an `OperationCanceledException` the caller did not
  cause, it returns a response whose `StatusCode` is 0 (`default(HttpStatusCode)`), with `ErrorMessage` and
  `ErrorException` set as today. `IsSuccessful` is false. `RestResponse.StatusCode` gets an XML comment that says
  0 means no complete response was received: the failure or timeout came before the head or while the body was
  being read. It says nothing about whether the server carried the request out.
- `RestClientOptions.MaxResponseBytes` (`long`, default 67,108,864, which is 64 MiB). The constructor throws
  `ArgumentOutOfRangeException` for a value below 1 or above `int.MaxValue`, and reads the value once, as it
  reads `Timeout` and `Retry`.
- `ExecuteAsync` enforces the cap itself. Each attempt sends with `HttpCompletionOption.ResponseHeadersRead` and
  then buffers the body up to the cap (`HttpContent.LoadIntoBufferAsync(long, CancellationToken)`), under the
  same deadline that bounds the attempt today. The body is refused by its `Content-Length` before any of it is
  read, otherwise as the buffer passes the cap, counting decompressed bytes.
- A failure or timeout while the body is being read stays an exception inside the attempt, so the retry policy
  replays a safe request as it does today (the existing test
  `ExecuteAsync_BodyTimeoutRetriesWithoutExposingTheIncompleteBuffer` keeps passing), and the last one becomes
  the status-0 response.
- A response that has no body is not loaded and the cap is not applied: a response to HEAD, and a 204 or 304
  answer. Such a response can carry a `Content-Length` that describes the resource, which the cap would
  otherwise refuse. Its content is empty.
- A response over the cap keeps what the server sent: `StatusCode`, `Headers`, `ContentType` and `ResponseUri`
  are set, `Content` and `RawBytes` are null, `ErrorException` is the `HttpRequestException` whose
  `HttpRequestError` is `ConfigurationLimitExceeded`, and `IsSuccessful` is false. The retry policy sees that
  response like any other and decides on its status, so a 503 with an oversized error page is replayed for a
  safe request and a 200 is not replayed.
- Response middleware runs after the body is buffered, as today: on this path the body is loaded between
  `HttpClient.SendAsync` and `Middleware.ProcessResponseAsync`. For a response over the cap the content is
  replaced by an empty one that keeps the content headers, since a content whose load failed cannot be read
  again, and the middleware receives that.
- The typed `ExecuteAsync<T>` copies a failed response as it copies any other. `TelegramBotClient` already
  rethrows `ErrorException` when there is no content, so a transport failure surfaces from it as before.
- `OpenResponseAsync` and `DownloadStreamAsync` read headers only, are not capped, and keep throwing transport
  exceptions, as today.

### 3.3 Connection lifetime (D22, row 10)

- `RestClientOptions.PooledConnectionLifetime` (`TimeSpan`, default two minutes; `Timeout.InfiniteTimeSpan`
  keeps connections as long as the server allows, which is today's behaviour).
- `RestClient.CreateHandler` returns a `SocketsHttpHandler` with that lifetime and the settings it sets today:
  the proxy when one is given, `AllowAutoRedirect` and `MaxAutomaticRedirections`, `AutomaticDecompression`.
  `HttpClientHandler` is a wrapper over `SocketsHttpHandler` on every system core runs on, and does not expose
  the lifetime; the other defaults are the same.
- `HttpProxyProviderBase`'s static client is built on a `SocketsHttpHandler` with `UseProxy = false` and the
  default lifetime of that option (one constant serves both).

A request in flight is not affected: the pool closes a connection past its lifetime when the request on it
ends.

### 3.4 `PingWatcher` (D23, row 12)

- The loop reads its token from a local captured at start, never from the field.
- `Dispose` cancels, waits for the watch task to finish, then disposes the token source and the `Ping`. It
  never throws: a loop that ended with an exception (a target with neither host nor address, for example) is
  observed and ignored. A second `Dispose` does nothing.
- The wait is bounded by the ping timeout (`PingWatcherOptions.TimeoutMs`) plus one second. If the loop has not
  ended by then, `Dispose` returns, and the token source and the `Ping` are disposed when the loop does end, so
  the loop never touches a disposed object.
- `StopAsync` disposes the token source also when the task had already ended, without rethrowing that run's
  failure (today it returns silently in that case), and `StartAsync` disposes the token source of a finished run
  before it creates the next.
- An internal constructor takes the function that sends one ping, so tests need neither the network nor the
  privilege ICMP needs on Linux. The function returns the status, the address and the round-trip time as a
  value of its own, since `PingReply` has no public constructor.

### 3.5 The proxy-list fetch (D23, row 10)

- `FetchStringAsync` disposes its response. It returns null for an `HttpRequestException` and for a timeout (an
  `OperationCanceledException` while the caller's token is not cancelled). It lets a cancellation of the caller's
  token through. An internal overload takes the `HttpClient`, so tests pass one built on a stub handler.
- Each of the seven providers' `catch (Exception ex)` gets the filter `when (ex is not
  OperationCanceledException)`, so the cancellation reaches the caller of `GetProxiesAsync`, and
  `ProxyService.FetchProxiesAsync` no longer removes the provider.
- Any other exception from the fetch (an invalid URL) now reaches the provider's `catch`, which reports a failed
  provider with the exception's message where it reported "Empty response" before.

### 3.6 SMTP (D24, row 11)

- `SmtpReplyReader`, a new internal class in `src/Darkraise/Mailing`, reads reply lines from the stream through
  its own byte buffer. A line ends at CRLF or LF and is decoded as UTF-8. A line longer than 4,096 bytes, not
  counting its line end, throws
  `InvalidOperationException`, which the existing `catch` in `SendCoreAsync` turns into a failed `SendResult`. It
  exposes whether bytes are buffered beyond the last line returned. `ReadResponseAsync`, `SendCommandAsync` and
  `AuthenticateAsync` take it in place of `StreamReader`. A lone CR no longer ends a line (`StreamReader`
  accepted it; SMTP does not send it). When the connection closes, with or without a partial line read, the
  reader throws the `InvalidOperationException` ("Connection closed unexpectedly.") the client throws today; a
  partial line is never returned as a reply.
- The reply to `STARTTLS` must have the code 220 (RFC 3207 §4). Today any code from 200 to 399 is accepted
  (`DefaultSmtpClient.cs:99,619`); another code now fails the send as a refused `STARTTLS` does.
- After the reply to `STARTTLS` has been read and its code accepted, the client checks the reader. If any byte
  is buffered beyond that reply, `SendAsync` returns a failed result ("STARTTLS failed: the server sent data
  after its reply"), starts no TLS handshake and sends no further command. Bytes that arrive later are read by
  the handshake itself, which fails on anything that is not a TLS record.
- A `Host` that holds a control character (CR and LF among them), white space, `<` or `>` is refused before any
  connection is attempted: `SendAsync` returns a failed result ("SMTP host contains invalid characters").
  `BuildMimeMessage` makes the same check and throws `ArgumentException`, as it does for a header value with CR
  or LF, so the `Message-ID` cannot be written from such a host by any path.
- Once the server has accepted the message (its answer to the end of the data), `QUIT` is best effort: whatever
  it throws, a cancellation included, `SendAsync` returns the successful result (register row 13). Today `QUIT`
  runs in the same `try` (`DefaultSmtpClient.cs:203-207`), so a server that closes without answering it turns a
  delivered message into a failed result, and a caller that sends again delivers the mail twice. The new reader
  would make that more frequent, since a final `221` without a line end is no longer returned.

### 3.7 `RateLimiter` (D25)

- `UseAsync` throws `ArgumentOutOfRangeException` for a negative `count`, before it takes the lock or calls the
  client.
- The sum is computed as `long`. When it is above the limit, `UseAsync` throws the `InvalidOperationException`
  ("Rate limit exceeded") it throws today, and the usage is not updated.

### 3.8 The Telegram poller (D26, row 9)

- The rule, by the owner's ruling: an update whose handler throws is passed to `HandleErrorAsync` once, the
  poller moves past it, and this poller does not deliver it again. `UpdatePoller` and `IUpdateHandler` get XML
  comments that state the rule and one consequence of how Telegram confirms updates: the offset reaches Telegram
  with the next `getUpdates` call, so updates of the last batch handled before the poller stops can be delivered
  again when a new poller starts.
- The rule covers every exception a handler throws, `OperationCanceledException` included, unless the token
  passed to `StartPollingAsync` is cancelled. When that token is cancelled and the handler throws anything,
  `HandleErrorAsync` is not called, the offset does not move and `StartPollingAsync` returns. (Today an exception
  other than a cancellation is reported and skipped in that state too.)
- The same holds for `HandleErrorAsync`: whatever it throws while the poller's token is not cancelled is
  swallowed, as its other exceptions are today (`UpdatePoller.cs:38-41`), and the poller moves past the update.
  Today an `OperationCanceledException` from the error handler leaves the batch with the offset unmoved, and the
  update is handled again on every cycle.
- `StartPollingAsync` returns without an exception when its token is cancelled, also during the delay after a
  failed `getUpdates` call.
- The comment at `UpdatePoller.cs:32-33` is replaced by the rule.

### 3.9 Swagger (D27)

- `DarkraiseApiOptions.EnableSwagger` is `bool?` with the default `null`: Swagger and its UI are registered and
  mapped only when the host environment is Development. `true` maps them in every environment and `false` in
  none. `DarkraiseApiBuilder.WithSwagger(bool enable = true)` sets the value as today.
- `ConfigureServices` and `ConfigureMiddleware` both read `EnableSwagger ?? Environment.IsDevelopment()` when
  `Build` runs.

### 3.10 What callers observe

Each is a `CHANGELOG.md` entry. Items 1, 2, 3, 4, 6, 7 and 8 break source or change a result existing code can
depend on, and are marked Breaking.

1. With a retry policy, POST, PATCH and any other non-idempotent request are no longer replayed on 5xx, 408, a
   timeout or a transport error after the request may have been sent. Mark a request with `WithSafeToRetry()` to
   get the old behaviour for it.
2. `RetryPolicy.ExecuteAsync` takes the request as its first argument.
3. A transport failure or timeout from `ExecuteAsync` has status 0, not 500.
4. `ExecuteAsync` refuses a response body over 64 MiB after decompression: the response keeps its status and
   headers, has no content, and carries an `HttpRequestException` with
   `HttpRequestError.ConfigurationLimitExceeded`. Raise `MaxResponseBytes` or read the body with
   `OpenResponseAsync`.
5. A `RestClient` closes a pooled connection two minutes after it was opened, when the request on it ends.
6. Swagger and its UI are mapped only in Development unless `WithSwagger()` is called; `EnableSwagger` is
   `bool?`.
7. `RateLimiter.UseAsync` throws `ArgumentOutOfRangeException` for a negative count and "Rate limit exceeded" for
   a sum that would overflow.
8. A cancelled `GetProxiesAsync` throws `OperationCanceledException` instead of returning a failed result. The
   protected `HttpProxyProviderBase.FetchStringAsync` throws on cancellation and no longer swallows exceptions
   other than `HttpRequestException` and a timeout.
9. The SMTP client fails the send when the server answers `STARTTLS` with a code other than 220 or sends data
   after that reply, when `Host` holds a control character, white space, `<` or `>`, and when a reply line is
   longer than 4,096 bytes. A send the server accepted is reported as successful whatever happens to `QUIT`.
10. `PingWatcher.Dispose` returns after the watch loop has ended, or after the ping timeout plus one second, and
    never throws.
11. `UpdatePoller` skips an update whose handler or error handler threw `OperationCanceledException`, as it
    skips any failed update, and `StartPollingAsync` returns on cancellation during the error delay. Once the
    poller's token is cancelled, a handler's exception is no longer reported and the update is not skipped.

Added members: `RestRequest.SafeToRetry`, `RestRequestBuilder.WithSafeToRetry`,
`RestClientOptions.MaxResponseBytes`, `RestClientOptions.PooledConnectionLifetime`. No public type is added.

`CLAUDE.md` gets the retry rule (with the sentence that it is the policy's alone), status 0 and the two options
under "REST HTTP Client", the poller's rule under
"Telegram Bot", and the Swagger default where `Darkraise.Api` is described.

## 4. Testing

- Core tests live with the existing ones in `tests/Darkraise.Core.Tests` on `Darkraise.Testing`
  (`Net/Http/Retry/RetryPolicyTests.cs`, `Net/Http/RestClient*Tests.cs`, `Mailing/SmtpClientTests.cs`, and new
  files for `PingWatcher`, the proxy providers, `RateLimiter` and `UpdatePoller`, which have no tests today), so
  each runs under the JIT and in the NativeAOT host. The Swagger tests go to `tests/Darkraise.Tests/Api` on
  xUnit, where the API project's tests are.
- Each of D20 to D25, D27 and rows 9 to 12 has at least one regression test that is run and seen to fail on the
  code before its fix (programme spec §5): A2 for D20, A7 and A9 for D21, A12 for D22, A14 for D23's watcher, A17
  for D23's fetch and row 10, A19 and A21 for D24, A23 for row 11, A24 and A25 for D25, A29 for row 9, A31 for
  D27, A16 for row 12, A38 for row 13. D26 changes no behaviour; A27 pins the rule and passes before and after.
- Notes for the plan on seeing those fail. A9, A12, A14 and A23 need the new option or seam to exist, unused,
  before they can be run against the old behaviour. A12 asserts that the handler is a `SocketsHttpHandler` with
  the lifetime, or it could not fail today. Of A16's three clauses, the one after `Dispose` already passes
  today; the other two fail.
- A3's closed-port case and A35 keep the client's default timeout of 30 seconds. A short timeout could end the
  attempt before a system has refused the connection, and a timeout is, correctly, not replayed for a POST.
- Retry decisions are tested through `RestClient` with a stub `HttpMessageHandler` that returns a scripted
  sequence of responses and exceptions and counts the calls, with `BaseDelay` of one millisecond. The stub throws
  `HttpRequestException` with a chosen `HttpRequestError`. One case of A3 uses no stub: a POST to a loopback port
  nothing listens on, counted by the attempts the policy reports to a middleware. No test resolves a name.
- A6 points `TelegramBotOptions.BaseApiUrl` at a loopback `TcpListener` that answers from a script and records
  each request line; `TelegramBotClient` builds its own `RestClient`, so there is no handler to replace.
- The response cap is tested twice: with a stub handler (a `ByteArrayContent` body, which has a
  `Content-Length`, and a `StreamContent` over a stream that cannot seek, which has none), and once against a
  loopback `TcpListener` that serves a gzip body, as the existing stream tests already use a listener. The
  transport failure test connects to a loopback port that nothing listens on.
- A35 is the check the stub cannot make: it runs the retry policy against a real listener that reads the POST
  and then closes, resets, or resets while the body is still arriving, and counts what the listener received.
  Each case opens a new client, so no pooled connection is reused.
- A21's `SendAsync` clause is written after the fix; before it, that call would try to resolve the host. The
  clause seen to fail before the fix is the `BuildMimeMessage` one.
- D22 cannot be tested by behaviour without a DNS server. The tests read the lifetime from the handler
  `CreateHandler` returns and from the proxy base class's handler, through internals.
- The watcher's tests use the internal constructor of §3.4 with a send function that completes only some time
  after it is cancelled, so the old `Dispose` returns while the task is still running.
- The SMTP tests use a loopback `TcpListener` that plays a scripted server. The server writes its `STARTTLS`
  reply and the extra bytes in one `Send`, so both arrive in one read. The existing tests that call
  `ReadResponseAsync` with a `StreamReader` are changed to the new reader and keep their names.
- The poller's tests use a hand-written `ITelegramBotClient` that returns scripted batches from `GetUpdatesAsync`
  and records the offsets it was called with.
- The Swagger tests build the application with `WebApplicationOptions.EnvironmentName` set, listen on
  `http://127.0.0.1:0` without HTTPS redirection, and request `/swagger/v1/swagger.json` and
  `/swagger/index.html`. A32's Development case is run on today's code before the fix and must pass there,
  since today's code maps Swagger everywhere. No existing test builds the application, so whether Swashbuckle
  7.2.0 serves `swagger.json` on .NET 10 is not known; if that run fails, the task stops and reports it as a
  defect outside the epic, and A32 is not weakened.
- Existing tests: the six calls of `ExecuteAsync` in `RetryPolicyTests` gain a GET `RestRequest` argument (§3.10
  item 2) and keep their names and expectations, because `tests/Darkraise.Core.Tests/migration-baseline.txt` lists them by name; the four
  `ReadResponse_*` SMTP tests change reader and keep their names. No other existing test changes.
- The whole core suite runs once at the end, with the baseline of known foreign failures the Jobs, Settings and
  Text registers record.

## 5. CI

A push to `feat/**` runs the core suite on `ubuntu-24.04` under the JIT and NativeAOT. Windows and macOS run only
from `ci.yml`'s dispatch inputs `windows` and `macos`; this host covers neither. Three things here differ by
system: `HttpRequestError` values come from each system's socket errors (A3, A7), loopback listeners and a closed
port behave slightly differently (A7, A19), and Kestrel binds a loopback port in the Swagger tests (A31, A32).

The owner consented to the push at the spec review (decision 7). The plan's last task pushes HEAD to
`origin feat/net-mailing-api-defects` with an explicit refspec and no force, waits for the push run
(`tools/ci-wait.sh --event push`), dispatches `ci.yml` once with `windows=true macos=true` (`tools/ci-dispatch.sh`
with `CI_DISPATCH_BRANCH=feat/net-mailing-api-defects`) and reads the Net, Mailing, RateLimitation, Telegram and
Api tests in the runs. The failures the Jobs and Text registers record as foreign (Git A7 and A12, the imaging
`a27` tests, the tooling acceptance tests that rerun the core host, and the Settings test `a9` on Windows and
macOS) are expected in those runs and are not this epic's. The epic does not merge (`Finish: keep`); the merge
gates of `docs/dforge/gates.md` run when the programme branch merges. For those gates: the epic adds no public
type (gate 8) and no project (gate 2), and the one parser of external input it changes, the SMTP reply reader,
gains a line limit beside its existing limit of 1,000 lines and its read timeout (gate 7).

## Acceptance

Retries (D20)

A1. [test, high] With a retry policy of 3 retries, a GET, a HEAD, a PUT and a DELETE that each receive 503 twice and then 200 are sent three times and return 200; the same holds when the first two attempts throw an `HttpRequestException` or time out; a GET through `OpenResponseAsync` that receives 503 twice and then 200 is sent three times.
A2. [test, neg, high] With the same policy, a POST and a PATCH that receive 503, or 408, or whose first attempt throws an `HttpRequestException` with `HttpRequestError.ResponseEnded` or `Unknown`, or times out, are sent exactly once; the response with that status is returned, or `ExecuteAsync` returns a failed response holding that exception; a POST through `OpenResponseAsync` that receives 503 is sent once and the 503 is returned.
A3. [test, high] With the same policy, a POST that receives 429 twice and then 200 is sent three times and returns 200; a POST whose first two attempts throw an `HttpRequestException` with `HttpRequestError.ConnectionError`, or with `NameResolutionError`, is sent three times.
A4. [test, high] A POST built with `WithSafeToRetry()` that receives 503 twice and then 200 is sent three times; a GET built with `WithSafeToRetry(false)` that receives 503 is sent once, and one that receives 429 is replayed.
A5. [test, high] With `RetryOptions.ShouldRetry` set to a predicate that accepts only 502: a GET that receives 502 is replayed and one that receives 503 is not; a POST that receives 502 is not replayed; a POST that receives 429 is not replayed.
A6. [test, high] A `TelegramBotClient` with a retry policy sends `getUpdates`, `getMe` and `getFile` again after a 503, and sends `sendMessage` exactly once after a 503 and again after a 429.

Transport failures and the cap (D21)

A7. [test, neg, high] `ExecuteAsync` for a request to a loopback port nothing listens on, and for a request that times out, returns a response whose `StatusCode` is 0 and not 500, whose `IsSuccessful` is false and whose `ErrorException` is the `HttpRequestException` or an `OperationCanceledException`; a response whose head arrives and whose body then stalls past the deadline returns status 0 with the exception in the same way; `ExecuteAsync<T>` returns the same with `Data` unset; a server answer of 500 still has status 500 and no `ErrorException`.
A8. [test, neg, high] A request whose caller's token is cancelled still throws `OperationCanceledException` from `ExecuteAsync`.
A9. [test, neg, high] With `MaxResponseBytes` of 1,024, `ExecuteAsync` for a 200 response of 4,096 bytes, with a `Content-Length` and without one, returns a response whose `StatusCode` is 200, whose headers and `ResponseUri` are set, whose `Content` and `RawBytes` are null, whose `IsSuccessful` is false and whose `ErrorException` is an `HttpRequestException` with `HttpRequestError.ConfigurationLimitExceeded`; with a retry policy that request is sent once; a response of 1,024 bytes is returned whole; under the same cap a HEAD whose response declares `Content-Length: 4096` returns status 200 with `IsSuccessful` true and no `ErrorException`.
A10. [test, high] With `MaxResponseBytes` of 65,536, a gzip response of about 1 KiB that decompresses to 1 MiB is refused the same way; `OpenResponseAsync` and `DownloadStreamAsync` deliver the same body in full; with a retry policy, a GET that receives a 503 over the cap and then a 200 within it is sent twice and returns the 200.
A11. [test, confirmed] `RestClientOptions.MaxResponseBytes` defaults to 67,108,864 (64 MiB), and constructing a client with `MaxResponseBytes` of 0, of a negative number or above `int.MaxValue` throws `ArgumentOutOfRangeException`.
Connection lifetime (D22)

A12. [test, confirmed] The handler a `RestClient` builds has a `PooledConnectionLifetime` equal to `RestClientOptions.PooledConnectionLifetime`, which defaults to two minutes; with `Timeout.InfiniteTimeSpan` the handler's lifetime is infinite; the proxy, redirect and decompression options reach the handler as before; the proxy providers' shared client has a lifetime of two minutes and uses no proxy.A13. [test, high] A `RestClient` with default options still completes a GET and a POST against a loopback server, follows a redirect and decompresses a gzip body.

`PingWatcher` (D23, row 12)

A14. [test, high] When `Dispose` returns on a running watcher whose ping completes only 200 ms after it is cancelled, the watch task has completed, it ended by returning or by cancellation and not with any other exception, and `IsRunning` is false; a second `Dispose` returns at once.
A15. [test, high] After `StopAsync` the watcher can be started again and collects results; `StartAsync` after `Dispose` throws `ObjectDisposedException`.
A16. [test, high] For a watcher with `ContinuousMode` off that has finished its one ping, and for a watcher whose caller's token was cancelled, the token source of the finished run (which the watcher exposes to its tests through an internal member) is disposed after the next `StartAsync`, after `StopAsync` and after `Dispose`.

The proxy-list fetch (D23, row 10)

A17. [test, neg, high] `GetProxiesAsync` of each of the seven providers, called with a token that is already cancelled, throws `OperationCanceledException` and does not return a failed result.
A18. [test, high] The fetch, given a client whose handler is a stub, returns null for a 500 answer, for an `HttpRequestException` and for a timeout, returns the body for a 200 answer, and has disposed the response in each case; for an invalid URL it throws.

SMTP (D24, row 11)

A19. [test, neg, high] Against a scripted server that answers `STARTTLS` with `220 Ready` followed in the same write by `250 injected`, `SendAsync` returns a failed result whose message says the server sent data after its reply, and the server receives no byte after the `STARTTLS` command: no TLS handshake, no `AUTH`, no `MAIL FROM`.
A20. [test, high] Against a scripted server without TLS (`SmtpSocketType.PlainText`) a message is delivered as before: the commands arrive in order, the body is dot-stuffed and the result is successful.
A21. [test, neg, high] With `Host` set to `smtp.example.com\r\nX-Injected: 1`, to a host holding a space and to one holding `>`, `SendAsync` returns a failed result with the message "SMTP host contains invalid characters" (the message of a refused host, not of a failed lookup or connection), and `BuildMimeMessage` throws `ArgumentException`; `BuildMimeMessage` accepts the hosts `smtp.example.com`, `127.0.0.1` and `[::1]`.
A22. [test, high] The reply reader returns single-line and multi-line replies, lines ending in CRLF and in LF, and a reply split across several reads, with the same code and text as the existing tests expect; a stream that ends, at a line start or in the middle of a line, makes it throw `InvalidOperationException` and return no reply.
A23. [test, neg, high] The reply reader accepts a line of 4,096 bytes and throws `InvalidOperationException` for a line of 4,097 bytes; over a stream that never sends a line end it throws after reading no more than 8,192 bytes; a scripted server that sends such a line gets a failed result from `SendAsync`.

`RateLimiter` (D25)

A24. [test, neg, high] `UseAsync` with a count of -1 throws `ArgumentOutOfRangeException` and calls the tracking client not at all; the recorded usage is unchanged.
A25. [test, neg, high] With a usage of 10 and a limit of `int.MaxValue`, `UseAsync` with a count of `int.MaxValue` throws `InvalidOperationException` and the recorded usage stays 10.
A26. [test, high] Below the limit, `UseAsync` with a count of 0 succeeds and leaves the usage unchanged; a count that reaches the limit exactly succeeds and records it; after that, one more unit throws `InvalidOperationException`.

The Telegram poller (D26, row 9)

A27. [test, high] For a batch of three updates whose second handler call throws `InvalidOperationException`: `HandleErrorAsync` is called once with that exception, the third update is handled, the next `getUpdates` call carries the third update's id plus one as its offset, and the second update is not passed to the handler again.
A28. [demo, high] The XML comments of `UpdatePoller` and `IUpdateHandler` state that a failed update is reported once and not delivered again, and that updates of the last batch before a stop can be delivered again after a restart.
A29. [test, neg, high] The same batch whose second handler call throws `OperationCanceledException` while the poller's token is not cancelled gives the same four observations as A27, and so does a batch whose second handler call throws `InvalidOperationException` and whose `HandleErrorAsync` then throws `OperationCanceledException`; in neither case does the poller fetch the same offset twice.
A30. [test, high] `StartPollingAsync` returns without an exception when its token is cancelled during `getUpdates`, inside a handler, and during the delay after a failed `getUpdates` call; after a cancellation inside a handler, a second `StartPollingAsync` on the same poller calls `getUpdates` with an offset that still includes the update that was being handled; when a handler cancels the poller's token and then throws `InvalidOperationException`, `HandleErrorAsync` is not called, the offset does not move and `StartPollingAsync` returns.

Swagger (D27)

A31. [test, neg, high] An application built with default options in the Production environment answers 404 for `/swagger/v1/swagger.json` and for `/swagger/index.html`; the same holds in an environment named Staging.
A32. [test, high] In the Development environment with default options both paths answer 200; after `WithSwagger()` both answer 200 in Production; after `WithSwagger(false)` both answer 404 in Development; the health check path answers 200 in all four cases.

Whole epic

A33. [test, high] One run of `tools/test.sh --project core --exclude-trait Category=Corpus` on Linux, with no other core suite running, ends with a summary for both hosts (the xUnit host with at least 26,000 tests, `darkraise-core-tests` with at least 4,900), and every line of its log that starts with `failed ` names a test in one of four foreign groups: a name starting with `Darkraise.Imaging.`; a conformance row named `<directory>/<id>` (for example `png/basn3p08` or `png-apng/plays-3`); a test of `Darkraise.Tests.Acceptance.TestingPlatformToolingAcceptance`; or the Git test `A12:` or `A7:`. No `failed ` line names a test under `Darkraise.Tests.Net.`, `Darkraise.Tests.Mailing`, `Darkraise.Tests.RateLimitation`, `Darkraise.Tests.Telegram`, `Darkraise.Tests.Api` or `Darkraise.Tests.Crawling`, or a `NetMailingApiDefectsAcceptance` test.
A34. [demo, high] `CHANGELOG.md` holds every numbered item of §3.10, items 1, 2, 3, 4, 6, 7 and 8 marked Breaking, and the four added members.

Added after the critic

A35. [test, neg, high] With a retry policy of 3 retries and a loopback listener: a POST whose server reads the whole request and closes the connection, one whose server reads it and resets the connection, and one whose server resets the connection while a 16 MiB body is still being sent, each returns status 0, and the listener has accepted one connection and read one request in each case.
A36. [test, neg, high] `Dispose` on a watcher whose target has neither host nor address, so that its loop ended with an exception, does not throw; `Dispose` on a watcher with a ping timeout of 50 ms whose ping never completes, even when cancelled, returns within three seconds and does not throw.
A37. [test, neg, high] Against a scripted server that answers `STARTTLS` with `250 OK`, `SendAsync` returns a failed result and the server receives no byte after the `STARTTLS` command.

Added after the spec review

A38. [test, neg, high] Against a scripted server that answers the end of the data with `250` and then closes the connection without answering `QUIT`, `SendAsync` returns a successful result.

## Riskiest assumption

That `HttpRequestError` separates a request that was never sent from one that may have been carried out, so
that by replaying a POST on `NameResolutionError` or `ConnectionError` the retry policy adds no replay of a
request the server may have received (§3.1, A3). The .NET handler itself can resend a request on a pooled
connection that died before any response byte; that is outside `RestClient`, and `SafeToRetry`'s comment says so.

Evidence. A probe on 2026-12-07 (a file-based C# program run with `dotnet run` on this host, .NET 10, through
`SocketsHttpHandler`) printed, for a POST: `HttpRequestError=ConnectionError` with an inner `SocketException` for a
loopback port nothing listens on; `HttpRequestError=NameResolutionError` for `nonexistent.invalid`; and
`HttpRequestError=ResponseEnded` for a server that read the request and closed the connection without answering,
which is the case that must not be replayed. The documentation of the enumeration
(https://learn.microsoft.com/dotnet/api/system.net.http.httprequesterror) describes `ConnectionError` as a
transport-level failure while connecting to the remote endpoint and `NameResolutionError` as a failed DNS
lookup. A second run the same day covered the cases the critic named: a server that read the POST and then reset
the connection gave `ResponseEnded`, and a reset while a 64 MiB body was being sent gave `Unknown` (inner
`IOException`); neither is `ConnectionError`. A second POST on a pooled connection the server had already closed
succeeded on a new connection, and the server read each of the two requests once.

The same probes showed the cap of §3.2: with a buffer limit of 1,024, a body of 4,096 bytes gave
`HttpRequestError=ConfigurationLimitExceeded` with a `Content-Length` and without one; a gzip body of 1,051 bytes
that decompresses to 1 MiB was refused under a limit of 65,536 bytes and read whole under 4 MiB; and after
`ResponseHeadersRead`, `LoadIntoBufferAsync(1024, token)` threw the same error while the response's status (503)
and headers stayed readable.

What the probes did not cover is Windows and macOS, where the socket errors differ:
unverified — the plan's first task verifies it. That task writes A2, A3 (with the stub, and A3's
`ConnectionError` case against a real closed loopback port), A7 and A35, sees A2 fail before the fix, and the
end-of-epic CI runs them on both systems. If a system reports `ConnectionError` for a request the listener
received, "proves the request did nothing" is narrowed to a `ConnectionError` whose inner `SocketException` is
connection refused, host unreachable or network unreachable, and the run records that as a ruling.

## Critic findings

One `dforge:judge-opus` round on 2026-12-07
(`.dforge/critic-2026-12-07-net-mailing-api-defects-design-report.md`): 0 Blocker, 3 High, 3 Medium, 8 Nit.

- **High, an `OperationCanceledException` from `HandleErrorAsync` keeps the endless refetch of row 9.** Fixed:
  §3.8 covers the error handler, and A29 has the case.
- **High, a response over the cap reported as status 0 loses the status, the headers and the fact that the
  server answered.** Fixed: `RestClient` reads the head and buffers the body itself, so the response keeps its
  status and headers and the retry policy decides on the status (§3.2, A9, A10). The probe confirmed the
  mechanism.
- **High, no test checks that a request the server received is never reported as `ConnectionError`.** Fixed:
  A35 runs the three cases against a real listener on every system, the probe ran two of them on this host, and
  the riskiest assumption names the narrowing if a system disagrees.
- Medium, `Dispose` ignores only cancellation, so a loop that failed makes it throw. Taken: §3.4, A36.
- Medium, the unbounded wait in `Dispose` relies on the ping honouring cancellation. Taken: the wait is bounded
  (§3.4, A36).
- Medium, only the first item of §3.10 was marked Breaking. Taken: six items are.
- Nit, what `SafeToRetry = false` means on 429 and on an unsent request. Taken: §3.1.
- Nit, the `STARTTLS` reply is accepted with any code from 200 to 399. Taken: 220 is required (§3.6, A37).
- Nit, what the new reader does when the connection closes in the middle of a line. Taken: §3.6, A22.
- Nit, A9's case without a `Content-Length` cannot be built from a `ByteArrayContent`. Taken: §4.
- Nit, A21 resolves a name when run before the fix. Taken: §4.
- Nit, the fetch still returns null on failure, so every provider failure reads "Empty response from API".
  Not changed: that is today's behaviour and no requirement names it.
- Nit, "sent exactly once" in A2 is true of the retry policy only; the .NET handler may send again on a dead
  pooled connection. The probe showed the handler opens a new connection for the second request and each
  request reaches the server once; the stub tests have no pool.
- Nit, retry decisions leave no trace for someone debugging. Not changed: the logging middleware sees every
  attempt, and a trace of the decision has no consumer yet.

## Review rulings

One `dforge:judge-fable` round on 2026-12-08
(`.dforge/spec-review-2026-12-07-net-mailing-api-defects-design-1-report.md`): 34 rulings, 3 undecided (the two
defaults of A11 and A12 and the end-of-epic push, all asked at the spec review), no Blocker or High left open.
Each ruling is applied above.

- Decisions 2, 3 and 4 are carried out as the owner answered them (rulings 1 to 3).
- Where the epic starts, the per-request mark with no policy switch, the three "did nothing" outcomes, the
  removed `RetryPolicy` overload, the handler switch, the bounded `Dispose`, the providers' filter, the reply
  reader and its limit, the 220 rule, the Host rule, a zero count, `EnableSwagger` as `bool?` and no early CI
  are confirmed (rulings 4 to 6, 8, 13 to 18, 22, 24).
- The Telegram `get` comparison is ordinal; multipart uploads stay unmarked (ruling 7).
- The cap enforced by `RestClient` is confirmed, with `MaxResponseBytes` read once (ruling 9); a response to
  HEAD and a 204 or 304 answer are exempt (ruling 10, A9); status 0 means no complete response was received and
  a failure during the body stays retryable (ruling 11, A7); the timeout is an `OperationCanceledException`
  (ruling 12); the middleware order and the replaced content are pinned (ruling 29).
- The proxy providers' lifetime follows the option's default (ruling 13).
- `StopAsync` on an ended run does not rethrow; the ping seam returns its own value (ruling 14).
- §3.10 item 8 names `FetchStringAsync`'s change for subclasses, and A18 has the invalid URL (ruling 15).
- The line limit counts bytes without the line end (ruling 16).
- §3.10 item 7 is Breaking (ruling 19).
- Register rows 9 to 12 are all in the epic (ruling 20); row 13, `QUIT` after an accepted message, is added
  (ruling 21, A38).
- A32's Development case must pass on today's code first (ruling 22).
- The critic's three High findings are closed; A35 closes the third on Windows and macOS only through the CI
  run (ruling 23).
- §2 names `Darkraise.Crawling` as a user of `OpenResponseAsync` (ruling 25); §4's sentence on existing tests
  is corrected (ruling 26).
- A1 and A2 cover `OpenResponseAsync` (ruling 27); a cancelled poller reports nothing and skips nothing
  (ruling 28, A30).
- Nothing else is unbuildable or in conflict; every register row and item of §3.10 has a statement (rulings 30,
  31); the notes on which statements fail today and on the 30-second timeout are in §4 (rulings 32, 33).
- A11's question names the memory cost; A12's two options stand (ruling 34).
- The riskiest assumption is reworded to what the retry policy adds.
