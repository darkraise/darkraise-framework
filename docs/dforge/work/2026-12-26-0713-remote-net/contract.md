# Part 12 contract: `src/Darkraise/Net`

Paths without a prefix are under `src/Darkraise/Net/`, tests under `tests/Darkraise.Core.Tests/Net/`. "The draft" is commit 8f044c1f5.

- It takes the place of the draft's contract. A rule keeps the id it had there, so that the draft's comments and the readers' notes can still be followed. **Amended** marks one that says something else now: there the draft is wrong and
  the phase changes it. **New** has nothing in the draft. What was left out stands at the end.
- The number behind a rule is the phase that answers for it: its tests, its planted faults, the XML documentation of the members it changes, and its line in `CHANGELOG.md`, which phase 2 does not take from the draft.
- A rule with words behind `Changelog:` is one that a caller can notice. It stands in a row of `plan.md`, "What a caller can notice", which is its decision, and the words stand in the changelog as they are here; the entry says more where that helps. **Breaking.** marks those after which working code of
  a caller can act otherwise. A rule that nobody can notice says **Unseen.** `work_check.py` demands one or the other of each rule.
- "Removed" is a header that is taken off the message, "sent on" one that goes to the next step.
- The public API grows by one property, `RestClientOptions.UseCookies`. No public member goes, none becomes `[Obsolete]`, and no interface grows.
- Tests that pin today's behaviour stay as they are, but for those that a rule names.

```csharp
public sealed class RestClientOptions { public bool UseCookies { get; set; } = true; }                                  // H20
public sealed class RestClient { internal static HttpMessageHandler CreateTransport(RestClientOptions options); }       // H2: CreateHandler, whose result tests pin, inside a RedirectHandler
public sealed class RetryPolicy { internal RetryPolicy(RetryOptions options, TimeProvider timeProvider);                 // H23
    private static bool WasActedOn(HttpResponseMessage? response, HttpRequestException? failure); }                      // H24
public sealed class JsonRpcConnection { internal JsonRpcConnection(…, TimeProvider timeProvider); }                      // J3: the public constructor's parameters and a clock
internal sealed class RedirectHandler(HttpMessageHandler inner, int maxRedirects) : DelegatingHandler                    // Http/Internal
{   static readonly HttpRequestOptionsKey<IReadOnlyCollection<string>> CredentialHeaders;                                // the names RestClient records
    static readonly HttpRequestOptionsKey<bool> WasActedOn; const string WasActedOnData; }                               // H24: on the message, and in Exception.Data
internal static class UriOrigin { static bool IsSame(Uri a, Uri b); static bool MayCarryCredentials(Uri from, Uri to); } // H2, H3
// Routes, pings, names and proxies: the constructors through which a test gives its own sender, lookup, clock or providers, with the draft's signatures
public sealed class RouteTracer { internal RouteTracer(RouteTracingOptions options, Func<IPAddress, int, CancellationToken, Task<PingProbe>> send, DnsLookup lookup, TimeProvider timeProvider); }   // phase 10
internal sealed record DnsLookup(…);                                                                                     // phase 10, in DnsHelper.cs; the internal overloads of DnsHelper that take it: phase 11
public sealed class Pinger { internal Pinger(Func<string, int, PingProbe> send, Func<string, int, CancellationToken, Task<PingProbe>> sendAsync); }                                                  // phase 11
public sealed class ProxyService { internal ProxyService(IPinger pinger, ISimpleLoggerFactory? loggerFactory, IReadOnlyList<IProxyProvider> providers); }                                              // phase 11
internal enum JsonRpcMessageKind { Request, Notification, Response, Ignored, Rejected }
internal readonly record struct JsonRpcMessage(…) { static JsonRpcMessage Read(ReadOnlySpan<byte> payload); }            // JsonRpc/JsonRpcMessage.cs, as in the draft
```

## HTTP: where a request goes, and which secrets go along

- **H2** (phase 4) **Breaking. Amended.** The client follows redirects itself. `CreateTransport` returns `CreateHandler(options)`, and with `FollowRedirects` that handler with `AllowAutoRedirect = false` inside a `RedirectHandler`.
  1. What .NET's handler does stays: 300, 301, 302, 303, 307 and 308 with a `Location`; a relative one is resolved against the current URL, an absent fragment inherited; no step from `https` to `http`; POST becomes GET on 300, 301 and
     302, any method but GET and HEAD on 303, and the body is removed with it; 307 and 308 send the body again; after `MaxRedirects` steps the last 3xx is the response; the earlier response is disposed; `RequestMessage.RequestUri` is the
     final URL. `Authorization` **and `Proxy-Authorization`** are removed at every step, within one origin too. A target that is no `http` or `https` URL, or a `Location` that gives no URL, is not followed: the 3xx is the response, and no exception
     leaves the call.
  2. New: at a step to another origin `Cookie`, `Host` and the headers named in `CredentialHeaders` are removed too, and do not come back when a later step returns to the first origin. `RestClient` fills that option with the names of the headers that
     an authenticator, the client's or the request's own, added or changed.
  3. **An origin** is scheme, host and port. One step to another origin removes nothing of 2: from `http` to `https` on the same host with the default port on both sides (`UriOrigin.MayCarryCredentials`). Without it each call to an `http`
     `BaseUrl` whose server upgrades would end as 401.
  4. The trace headers that .NET writes for one step are removed before the next, unless the caller wrote them.
  5. Every other header is sent on. The documentation of `DefaultHeaders`, `AddHeader` and `IRequestMiddleware` says that a key given there follows a redirect to another host, and that an authenticator's does not.
  Changelog: "a redirect to another origin no longer takes along the authenticator's headers, `Cookie` and `Host`"
  *Verify, 2026-12-27:* a `Location` whose host has no name for the network, such as `http://⒈com/`, leads nowhere too: the 3xx is the response (F101).
- **H3** (phase 4) **Breaking. Amended.** `RestClientOptions.Authenticator` is applied when `BaseUrl` is null or `UriOrigin.MayCarryCredentials(BaseUrl, <the request's URL>)`, which is true for the same origin. That holds for a key in the query
  too. `RestRequest.Authenticator` is always applied: a caller who means another host says it there, and the documentation of both says so. Changelog: "`RestClientOptions.Authenticator` is used for the origin of `BaseUrl` alone"
- **H4** (phase 4) **Breaking.** A resource is a URL of its own exactly when it begins with `http://` or `https://`, in any case. Everything else goes behind `BaseUrl`, as in v1.0.1: `documents:commit` reaches `<BaseUrl>/documents:commit`. Without
  `BaseUrl` nothing changes. Changelog: "a resource that begins with `http://` or `https://` is a URL of its own"
- **H5** (phase 4) **Breaking.** Such a URL is used even when it is not "well formed": `https://cdn.example/my file` reaches `cdn.example`, the space escaped. One that is no URL throws `UriFormatException`. Changelog: "a space in such a URL is escaped"
- **H20** (phase 4) `UseCookies` reaches the handler. Its documentation says what the default means: a cookie that a server sets on one call goes with every later call of the client to that server, so a client shared by several users sets it to
  false. Changelog: "`RestClientOptions.UseCookies`"

## HTTP: how long it takes, and what is sent again

- **H7** (phase 5) **Breaking.** A request's `Timeout`, longer or shorter, replaces the client's. Without one the client's `Timeout` holds as today, which for a stream means until the headers and then for each read. A request's value that is zero,
  negative (but infinite) or above `int.MaxValue` milliseconds throws `ArgumentOutOfRangeException` when the call begins. The deadline on the client's `TimeProvider` is the one clock: `HttpClient.Timeout` is infinite, and the constructor itself refuses
  what `HttpClient` refused. One deadline holds for all steps of a redirect. Changelog: "a request's `Timeout` replaces the client's also when it is longer", "a request timeout that is zero, negative or too long for a timer is refused"
- **H8** (phase 5) **Breaking.** `InfiniteTimeSpan` on a request means no limit at all: none on headers and body, none on a read. Changelog: "`Timeout.InfiniteTimeSpan` on a request means no limit"
- **H9** (phase 5) **Breaking. Amended.** An authenticator that never ends does not hang the call: it is awaited under the attempt's deadline and the caller's token (`AbandonableCall`), what is abandoned runs on by itself and its failure is
  observed. The documentation of `IAuthenticator` says so. The interface gets no second member, and middleware is awaited as today: it changes messages and is documented as code that has to end. Changelog: "an authenticator that does not end no longer hangs the call"
- **H18** (phase 5) When the deadline ends an attempt and the caller did not cancel, `ErrorException` is a `TaskCanceledException` with the message `The request timed out after <n> seconds.`, in the invariant culture, and a `TimeoutException` inside;
  `OpenResponseAsync` and `DownloadStreamAsync` throw the same. The retry policy sees it as it does today. A read of an open stream is unchanged. Changelog: "the message of a timeout says how long it was"
- **H19** (phase 2) **Unseen.** `AddRequest` and `AddResponse` of the pipeline replace an array under a lock. A phase of a request runs through the array it found when it began.
- **H22** (phase 5) **Breaking. Amended.** (a) `Retry-After` stays as released: the wait is the longer of it and the back-off, and never above `MaxDelay`. The documentation of `MaxDelay` says that a server which asks for more is asked again too early
  unless it is raised. (b) `MaxDelay = InfiniteTimeSpan` caps nothing, and a single wait is at most what a timer can hold, `uint.MaxValue - 1` ms. (c) The setters refuse `MaxRetries` below 0, a negative `BaseDelay` and a negative `MaxDelay`
  that is not infinite with `ArgumentOutOfRangeException`. (d) A response is disposed when `ShouldRetry` throws, and the exception goes on as it is. Changelog: "`RetryOptions` refuses negative values"
  *Verify, 2026-12-27:* "as released" has one exception: a number of seconds above `int.MaxValue` waits `MaxDelay`, where it was ignored (F206).
- **H23** (phase 5) **Unseen.** The policy's waits and its reading of an HTTP date use the client's `TimeProvider`. The documentation of `Timeout` says that it bounds one attempt, and that with a retry policy a call lasts up to `MaxRetries` + 1 of them and the
  waits between.
- **H24** (phase 5) **Breaking. New.** A request that is not safe to repeat is not sent again once a server has acted on it. Today only the last step counts: a server that takes an order and redirects to a page that answers 429, or to a host that is down,
  gets the order twice. With 300, 301, 302 or 303 the server says that it has dealt with the request, and the POST becomes a GET. **With 307 and 308 it has not:** it asks for the same request at another URL, so a 429 or a failed connection there still
  proves that nothing was done, and the request is sent again as today.
  `RedirectHandler` sets `WasActedOn` on the message at a step that turns the method into GET, and it stays for the later steps. The policy sees the message through `response.RequestMessage` (`??=`). When a later step throws, it sees the exception alone: the handler puts `WasActedOnData` into the `Data` of the
  `HttpRequestException` and lets it go on as it is. The same holds without a redirect when a server has answered and a response middleware then fails on a connection of its own: `RestClient.SendAsync` puts `WasActedOnData` into every `HttpRequestException` that is thrown after the transport has given a response, unless that is a 429 without the
  mark, which says that the server did nothing. `RetryPolicy` asks for both marks in one place before it replays a request that is neither safe by its method nor marked as idempotent. No public signature changes; the remarks of `RetryPolicy.ExecuteAsync` say that a policy used alone, over another client, sees no redirect. Changelog: "a POST that a server has acted on is not sent again"
  *Verify, 2026-12-27:* the mark is set at every 300, 301, 302 and 303, also where the method stays: a PATCH, and a GET that is marked `SafeToRetry = false` (F203).

## HTTP: headers, bodies, answers and the log

- **H1** (phase 6) **Breaking. Amended.** A header cannot leave its line. The names and values of the request's own headers are looked at before they are added, because .NET drops a broken name without a word; right before the send, after the authenticator and the middleware, every request and content header is
  looked at once more. CR, LF or NUL makes the call throw `ArgumentException`, which names the header and never its value; nothing is sent and nothing replayed. `DefaultHeaders` are checked the same way by the constructor, which then disposes its handler. Changelog: "throws `ArgumentException` for a header with a line break"
- **H16** (phase 6) **Breaking. Amended.** A content header given to a request (`Content-Type`, `Content-Language`, `Content-Encoding`, …) goes to the body's headers and replaces what the body set. It is left out when there is no body, and
  `Content-Length` always. **A given `Content-Type` never replaces the type of a `multipart/*` body that has a boundary, whatever it says:** `WithMultipartBody` makes the boundary itself, so neither a type without one nor one copied from a browser with a boundary of its own can match the body. Callers write both today, they are ignored, and
  the uploads work. A name that is no header name is dropped as today, so the draft's exception for it goes; one with a line break is H1's. Content headers in `DefaultHeaders` stay ignored; the documentation of all says so. Changelog: "a content header given with `AddHeader` reaches the body"
- **H17** (phase 6) **Breaking.** `BodyBytes` without `BodyContentType` is sent, without a `Content-Type`; until now the body was lost. Changelog: "a body without a content type is sent"
- **H21** (phase 6) **Breaking.** A `User-Agent` in `DefaultHeaders`, in any case, replaces `RestClientOptions.UserAgent` instead of being appended to it. Changelog: "a `User-Agent` in `DefaultHeaders` replaces the client's own"
- **A2** (phase 6) The builder's header dictionary and the default of `RestRequest.Headers` compare names without case, so `AddHeader("accept", x).AcceptJson()` sends one `Accept`, the later one. Changelog: "the header names of a request compare without case"
- **H6** (phase 6) **Breaking. Amended.** `ExecuteAsync<T>` takes 204, 205 and every successful answer to HEAD, which have no body by definition, as a success whose `Data` is default. An empty 200 or 201 where JSON was promised stays the failure it is today.
  The documentation of `Data` says that success alone does not mean there is a value. Changelog: "a 204 or 205 answer and one to HEAD is a success without `Data`"
- **H10** (phase 6) **Breaking.** A body that does not decompress is a failed response, status 0, with `HttpRequestException(HttpRequestError.InvalidResponse, …, inner)`; it was an exception out of `ExecuteAsync`. Only the reading of the body is wrapped: an
  exception of a middleware goes through untouched. The retry policy sees it as a transport failure. On .NET 10 gzip and deflate throw `InvalidDataException`, br `InvalidOperationException`.
  What .NET does not notice stays a success: a body cut before it was sent, with a `Content-Length` that fits, and a br body with other bytes in it, which has no checksum (`evidence/trial.md`). Changelog: "a body that does not decompress is a failed response"
- **H11** (phase 6) One pair of quotes around the charset is taken off. Changelog: "a charset in quotes is read"
- **H12** (phase 6) A charset that .NET does not know or refuses (`utf-7`) falls back to UTF-8 and throws nothing. Changelog: "a charset that .NET refuses falls back to UTF-8"
- **H13** (phase 6) The byte order mark of the encoding used is not part of `Content`; it stays in `RawBytes`, and JSON behind it is read. Changelog: "a byte order mark is not part of `Content`"
- **H14** (phase 6) `RestResponse.Headers` compares names without case, its default value too. Changelog: "the header names of a response compare without case"
- **H15** (phase 6) The exception of `DownloadStreamAsync` for a status outside 200 to 299 carries that `StatusCode`; its message stays. Changelog: "the exception of `DownloadStreamAsync` carries the status"
- **H25** (phase 6) **New.** `ExecuteAsync<T>` keeps `RawBytes` when the JSON is malformed, as it keeps `Content`. Changelog: "`RawBytes` is kept when the JSON is malformed"
- **L0** (phase 2) **Unseen.** `LoggingMiddleware` builds nothing when `logger.IsEnabled(LogLevel.Debug)` is false. Both lines are made from `Uri.AbsoluteUri` by the same method.
- **L1** (phase 2) The value of the query parameter that the request option `ApiKeyParam` names is masked, in the line of the response too, and behind a redirect. Changelog: "masks the parameter that an `ApiKeyAuthenticator` adds"
- **L2** (phase 2) In the path, and only there, every segment that begins with `bot` and goes on is masked behind these three letters; the host stays. Changelog: "masks every bot token in a path"
- **L3** (phase 2) User information is masked: `https://[REDACTED]@host/`. Changelog: "masks user information"
- **L4** (phase 2) A parameter's name is unescaped, put in lower case and freed of `-` and `_`. It is masked when it contains `token`, `secret`, `password`, `signature`, `credential` or `apikey`, or is `auth`, `key`, `sig` or `pwd`; in the fragment as in the
  query. Changelog: "masks more names of credentials"
- **C1** (phase 2) No `await` in `Net/Http` resumes on the caller's context: `ConfigureAwait(false)` on each, `await using` and `await foreach` included, and `Net/Http/.editorconfig` with `[*.cs]` and `dotnet_diagnostic.CA2007.severity = error` as the
  guard. A middleware behind the first wait, the authenticator of a retry and `ShouldRetry` may therefore run off the caller's context; the changelog says so. `JsonRpc`, `Mcp` and `Sse` have no bare await today. Changelog: "middleware may run off the caller's context"

## JSON-RPC, MCP and server-sent events

They came after v1.0.1 and stand in no changelog entry; phase 12 writes theirs. What a caller of today's code can notice is marked all the same.

- **J1** (phase 7) **Breaking.** When the input ends, the connection is closed first: every request that is still waiting and whose answer has not been read fails with `EndOfStreamException`, and a request sent later fails the same way at once. Only then does
  `RunAsync` wait for the messages it still holds and for the handlers, whose replies are written as today. Cancellation and a failure of the reader take the same path, and there all waiting requests fail. Cancelled after the input has ended, `RunAsync` throws `OperationCanceledException`, as its documentation says; today it
  returns. It waits for the replies to be written: where the other side has closed its end of the input and neither reads nor closes the output, the token or `Dispose` ends the run (K15), and the documentation says so. Changelog: "`JsonRpcConnection.RunAsync` ends when the other side goes away while a handler waits for an answer"
- **J3** (phase 7) **Breaking. Amended.** The reader runs no handler, writes nothing and never waits for room: the queue has no bound. One dispatcher empties it in the order of arrival, and the only thing it waits for is the handler of a notification. Requests and error replies (a rejected message, an id in use) are started on the
  thread pool and waited for when the run ends.
  1. **An answer keeps its place in the queue,** so the notifications before it have been handled when `SendRequestAsync` returns: partial results and progress are there. The draft completes every answer on reading and loses that. The reader notes on the pending request that its answer has been read.
  2. The answer to a request that a notification handler sent on the same connection, and that is still running, completes when it is read, because it would wait for itself. The mark is an `AsyncLocal` object that names its connection, that the pending request keeps, and that is ended when the handler ends; so work that an ended handler left behind is no exception any more.
     The notifications that belong to such a request are handled only after the handler has ended. The remarks say so: who wants partial results sends the request from work that the handler does not await.
  3. When the input ends, answers that were read are still delivered in their place. If the dispatcher has not emptied the queue five seconds later, on the connection's clock, all of them are delivered at once: a handler that waits for one through other code, without the mark of 2, would otherwise keep `RunAsync` for ever.
  4. Still forbidden, and said in the remarks of `OnNotification` and `SendRequestAsync`: a notification handler that never ends by itself, and one that waits, directly or through other work, for the answer to a request that it did not send itself, because that answer may stand behind it. Only a token that the caller cancels ends such a
     wait while the other side stays; the one that a handler is given ends with the connection. Letting such answers go after a time would break 1 for every slow handler.
  Changelog: "the handler of a notification may wait for the answer to a request it sent itself"
  *Verify, 2026-12-27:* an error reply takes its turn at the writer in the dispatcher and is written on the thread pool, so such replies keep their order; the mark is a field of the connection; still forbidden is also a wait of a notification's handler for its own request where the other side first asks something back (F305, F312).
- **J8** (phase 8) **New.** `Dispose` fails the requests that are still waiting for an answer with `ObjectDisposedException`. Today and in the draft they wait for ever when nobody runs the connection or gave a token. Changelog: "`Dispose` fails the requests that wait for an answer"
- **J10** (phase 8) **New.** `CancelIncomingRequest` does not run the handler's code on the read loop: the source is cancelled through the thread pool (`CancelAsync`, observed), so a tool that cleans up slowly does not stop the connection. That the handler
  may dispose the source meanwhile is part of the test. Changelog: "`CancelIncomingRequest` returns before the handler has seen the cancel"
- **J2** (phase 8) **Breaking.** A frame is written whole or the connection is over. The caller's token withdraws a message whose turn at the writer has not come; after that it ends the caller's wait only, and the frame goes out. The write runs under a source of
  the connection's own, cancelled when `RunAsync` is cancelled or fails and by `Dispose`. After a frame that failed or was cut, every later write fails with an `IOException` around the first failure, and `RunAsync` throws it when the input has ended.
  A send after `Dispose` throws `ObjectDisposedException`. Neither `Dispose` nor `Cancel` runs anybody's code inline. Changelog: "a cancelled message never leaves half a frame"
  *Verify, 2026-12-27:* "nobody's code inline" holds for `Dispose` and for the token of a send. Cancelling the token of `RunAsync` after the end of the input may run a handler and what awaits the run inside that `Cancel` (F311).
- **J4** (phase 8) An `error` member that is neither an object nor null fails the request with `JsonRpcException(InternalError, "Unknown error")` whose data is that value. Today it passes for a success with a null result. Changelog: "an `error` that is no object fails the request"
- **J5** (phase 8) Every failure to write a reply is kept, whatever its type. A result that cannot be written as JSON, such as one with `NaN`, is no failed write: it is found before the writer's turn, and the request is answered with `-32603` and the reason. Changelog: "a reply that cannot be written as JSON is answered with an error"
- **J6** (phase 8) **Unseen.** `JsonRpcMessageReader` lets go of a buffer above 1 MiB before it reads the next message. A header line longer than 8,192 bytes, and a `Content-Length` above the bound, are refused without the memory for them.
- **J7** (phase 8) Text that is no text does not end the connection. A lone surrogate or broken UTF-8 in a member name, `jsonrpc`, `id` or `method` is answered with `-32700` and a null id, and reading goes on. In the `message` of an error it counts as absent. An answer that cannot be read has no
  id to be trusted, so its request waits on; the documentation of `SendRequestAsync` says so and advises a token. Changelog: "text that is no text no longer ends the connection"
- **J9** (phase 8) **New.** A UTF-8 byte order mark before the first message is skipped, with both framings. A .NET client that sets `StandardInputEncoding` to UTF-8 sends one. Changelog: "a byte order mark before the first message is skipped"
- **M1** (phase 9) **Unseen.** **New.** `McpServer.RunStdioAsync` holds as a program of its own: the handshake, a list and a call over real standard streams; what a tool writes to `Console.Out` goes to standard error; when the client closes the input, the program ends by
  itself with what `Main` returns. No code is expected to change; there is no test of it today.
- **S1** (phase 9) **Breaking. Amended.** `ReadServerSentEventsAsync` throws `HttpRequestException` with the `StatusCode` when it is called on a response whose status is outside 200 to 299; the response stays the caller's, its body unread. A type other than `text/event-stream` is read on, because servers send events
  under `text/plain` and `application/json` and that works today; when such a stream ends without one event, it throws `HttpRequestException(HttpRequestError.InvalidResponse, …)` that names the type. The draft refuses such a type at once. **A response without a type, and a 204, may end without an event** and throw nothing; a 204 tells a client to
  stop coming back, which the documentation says. Changelog: "`ReadServerSentEventsAsync` throws for a status that is no success"
  *Verify, 2026-12-27:* a type that .NET cannot read, `text/html;`, is a type: such a stream without an event throws and names it (F502).
- **S2** (phase 9) A `retry` in a block without data goes with the next event. The documentation of `Retry` says that one which no event follows is not seen. Changelog: "a `retry` without data is given with the next event"
- **S3** (phase 9) **Unseen.** **New.** Documentation, and tests that hold it: the client's `Timeout`, 30 seconds unless set, bounds each read and therefore cuts an event stream that is quiet for longer; `Timeout.InfiniteTimeSpan` on the request is the way out (H8).
  How a caller comes back with `Last-Event-ID` stands there as a sample, which a test runs.

## Routes, pings, names and proxies

Phases 10 and 11, which stand alone: no other phase needs them. They write small mends on today's files; the draft's rewrites of these five classes are not taken.

- **R1** (phase 10) **Breaking.** With `ContinuousMode = false` a hop ends once the destination has answered and the hop has had one probe answered or lost, and never sends two probes without `ProbeIntervalMs` between. Today the hop of the destination
  probes without a pause until `StopAsync`. When all hops have ended, `IsRunning` is false. A destination that never answers is probed until `StopAsync`, as the option is documented, and its documentation says that too. Changelog: "a trace with `ContinuousMode = false` ends by itself once the destination has answered"
  *Verify, 2026-12-27:* the trace also waits for the names of its hops, under its token, so that the last report of a poll has them (F402); one that ends by itself while a report is made is reported once more (F601).
- **R2** (phase 10) A probe that the system could not send (`PingException`, `PlatformNotSupportedException`) counts as sent and lost, for the tracer's hop and the watcher; it does not end the loop. Changelog: "a probe that cannot be sent counts as lost"
- **R4** (phase 10) **Breaking.** The destination is the lowest hop that it answered, not the first to answer. The list keeps the hops beyond it, as today. Changelog: "`RouteTracer` takes the lowest hop that the destination answered"
- **R5** (phase 10) `HopInfo.LastStatus` is the status of the last probe, whatever `LogPingHistory` says. Changelog: "`HopInfo.LastStatus` is set without a history"
- **R6** (phase 10) A hop's name is looked up whenever its address changes, the old one cleared at once, and the answer kept only while the hop still has that address. Changelog: "the name of a hop follows its address"
- **R7** (phase 10) `LastUpdatedAt` moves with every probe. The documentation of `BestRtt` says what it holds before the first reply. Changelog: "`LastUpdatedAt` moves with every probe"
- **R8** (phase 10) **Breaking. New.** The time of a router's answer is measured by the tracer. .NET gives 0 for every answer but the destination's, so all hops before it show 0 ms today. Changelog: "the hops before the destination have a round-trip time"
- **R9** (phase 10) **New.** `StartAsync` forgets the hops and the destination of the run before. Of two starts while the name is being resolved the second is refused, and a tracer disposed meanwhile starts nothing (W3 of the draft's contract, for the tracer alone). Changelog: "a tracer that starts again forgets the run before"
- **R10** (phase 10) **New.** `IPStatus.TimeExceeded` is a router's answer like `TtlExpired`. It is what .NET reports where the system pings through its own program. Changelog: "`IPStatus.TimeExceeded` is a router's answer"
- **W1** (phase 10) Where the system sends no payload of ours (an unprivileged process on Linux), the probe is repeated without one and all later ones go without; the tracer's hops and the watcher send through `ProbePayload`, which comes from the draft whole. Changelog: "where the system sends no payload of ours"
- **P3** (phase 11) A call that waits in `Pinger` or `ProxyService` when it is disposed ends with `ObjectDisposedException` instead of never. Changelog: "a call that waits when `Pinger` or `ProxyService` is disposed ends"
  *Verify, 2026-12-27:* a ping that the disposal breaks off ends with `ObjectDisposedException` too, as it did in v1.0.1, and not with "no answer" (F403).
- **D3** (phase 11) **New.** The token ends the caller's wait for a reverse lookup in `DnsHelper`. Its documentation names the exceptions it throws today. Changelog: "the token ends a reverse lookup"
- **X1** (phase 11) **Breaking. Amended.** `GetNewProxyAsync` ends. Within one call a proxy that was tried is not pinged again, a provider whose answer held nothing untried is not asked again, and no provider is asked more than ten times; when none is left to ask, the documented `InvalidOperationException`. Today it never
  ends where pings are blocked, and a bound on rounds alone would not end it either: the built-in `GimmeProxyProvider` gives another proxy each time. Changelog: "`ProxyService.GetNewProxyAsync` ends when no provider has a proxy it has not tried"
- **X6** (phase 11) **Breaking. Amended.** A provider that throws is passed over for this call and stays registered. When no provider gave a list, the first such exception is thrown on. Changelog: "a proxy provider that throws no longer keeps the others from being asked"
- **X4** (phase 11) A proxy with an IPv6 host becomes a `WebProxy`, and `ToString` writes it in brackets. Changelog: "a proxy with an IPv6 host can be used"
  *Verify, 2026-12-27:* a private address with a zone, `[::1%1]`, is refused like the one without (F404).
- **X7** (phase 11) `ProxyService` drops a proxy whose port is outside 1 to 65535, whoever gave it. Changelog: "a proxy with an impossible port is dropped"
- **X9** (phase 11) `localhost.`, a name below `localhost` and `10.0.0.1.` are private to `ProxyModel`, as `localhost` and `10.0.0.1` are. Changelog: "names below `localhost` are private addresses"
- **X10** (phase 11) `ProxyScrapeProvider` asks for HTTP proxies alone. Changelog: "`ProxyScrapeProvider` asks for HTTP proxies alone"
- **C2** (phase 11) C1 for the rest of the folder: the 38 awaits of these files, and `.editorconfig` moves up to `Net/`. The 16 in `RouteTracer` and `PingWatcher` are phase 10's, the guard comes last. The two `PollResultsAsync` report on the caller's context as today, with `ConfigureAwait(true)`. A blocking `Ping` beside a `PingAsync`
  of the same UI thread and a `Reset` during a fetch no longer deadlock. Changelog: "a blocking `Ping` beside a `PingAsync` no longer hangs"

## Left out of the draft's contract

| Rule | Why |
|---|---|
| A1, the public constructor of `RestRequestBuilder` | a new feature that nobody asked for |
| H9, a second member of `IAuthenticator`, and bounded middleware | a mock that answers every member with a default would skip the old method; no user of the rest is known |
| H16, an exception for a name that is no header name | the call works today |
| H22a, a `Retry-After` above `MaxDelay` returned at once | with the defaults, a call that succeeds after a few waits today would fail |
| H6 for 200 and 201 | an empty answer where JSON was promised is a fault of the server that a caller wants to see |
| J3, answers completed on reading; a queue of 128 | loses partial results; a full queue hides the end of the input (J3 above) |
| S1, another content type refused at once | breaks servers that work today |
| R3, W2, W3 for the watcher, P1's private tables, P2, D1, D2, X2, X5, X8, X11, `ProxyTable`, every `[Obsolete]` | rewrites for faults that nobody meets, or a change that hurts more callers than it helps; what is worth keeping stands in `deferred.md` |
