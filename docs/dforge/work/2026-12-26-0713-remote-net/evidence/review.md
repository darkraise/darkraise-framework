# Verify's review of 9d3f56c..091771d

Five reviewers (dforge:judge-opus-xhigh), by area. What each found, shortened; paths are below `src/Darkraise/Net/`, tests below `tests/Darkraise.Core.Tests/Net/`, unless they say more.

## A: HTTP, redirects, headers, bodies, log

- F101 [Medium] Http/Internal/RedirectHandler.cs:88: a `Location` whose host .NET parses but cannot turn into IDN is followed and `UriFormatException` leaves the call; H2 point 1 promises the 3xx as the response and no exception. Shown on .NET 10: 302 with `Location: http://⒈com/` (raw UTF-8) throws; also `a<U+200D>b.test`, `<U+00AD>`, `<U+0378>.test`. Q8 tries only `//h:99999` and `http://`
- F102 [Medium] Http/RestClient.cs:589: `HasBoundary` uses `MediaTypeHeaderValue.TryParse`; when .NET's strict parser refuses the type, a given `Content-Type` replaces that of a multipart body that has a boundary. H16: "never ... whatever it says". Shown: header `multipart/form-data` replaces `multipart/form-data; boundary=----=_Part_1`, `multipart/form-data; boundary=AaB03x;`, `multipart/related; boundary=a/b`. The upload worked before
- F103 [Medium] Http/Auth/BearerTokenAuthenticator.cs:7: `WithBearerToken("abc\n")` throws `FormatException` that names no header; H1, IRestClient.cs:25 and :47 and CHANGELOG.md:530 promise `ArgumentException` that names it
- F104 [Low] CHANGELOG.md:506: a redirect that cannot be followed gives the 3xx where .NET threw (`//127.0.0.1:99999/x`, `myapp://callback`, `ftp://`); neither table nor changelog says so
- F105 [Low] Http/Middleware/LoggingMiddleware.cs:48: every logged URL is in its escaped form now (`AbsoluteUri` for `ToString()`); neither table nor changelog
- F106 [Low] plan.md:34: .NET's telemetry event for a redirect is gone; no row, no changelog line
- F107 [Low] Http/RestClientRedirectTests.cs:204: no test holds that the credentials of the REQUEST's own authenticator (`WithAuthenticator`) stay behind at a redirect to another origin; right today
- F108 [Low] Http/Middleware/LoggingMiddlewareTests.cs:156: G1/L0 "costs nothing when it is off" is shown only as "no line is written"

## B: HTTP, deadlines, retries, awaits, test servers

- F201 [Medium] Http/RestClientDeadlineSiteTests.cs:18, :51: no test holds H7's "`HttpClient.Timeout` is infinite" (Http/RestClient.cs:68): all move a `ManualClock` and end in milliseconds; with `Timeout = _timeout` T2 and T3 would stay green
- F202 [Medium] LibraryAwaitTests.cs:30: row B17 says "`.Result`, with an authenticator, a retry and a middleware"; the `RestClient` test has none of them, so `ConfigureAwait(true)` at RestClient.cs:479 or :409 or in Middleware/MiddlewarePipeline.cs stays green
- F203 [Medium] Http/Internal/RedirectHandler.cs:116: `if (!BecomesGet(request.Method, status)) return;` stands before the mark `WasActedOn`. A GET marked `SafeToRetry = false` behind 300 to 303, or a PATCH behind 300 to 302, is sent again to the first server when the page behind says 429 or cannot be reached. The letter of H24 ("at a step that turns the method into GET") is met, its reason is not
- F204 [Low] Http/RestRequest.cs:47: the documentation of `SafeToRetry` says a 429 is always replayed; behind a 303 it is not (H24)
- F205 [Low] Http/Retry/RetryPolicy.cs:116: an `HttpRequestException` or `OperationCanceledException` that `ShouldRetry` throws no longer counts as a failed attempt; no row, no changelog line
- F206 [Low] Http/Retry/RetryPolicy.cs:173: a `Retry-After` above `int.MaxValue` seconds waits `MaxDelay`; before it was ignored. H22(a) says "stays as released"
- F207 [Low] Http/Retry/RetryPolicy.cs:76: `|| maxDelay > LongestWait` (a finite `MaxDelay` such as `TimeSpan.MaxValue`) has no test (H22(b), T12)
- F208 [Low] Http/Retry/RetryPolicy.cs:85: no test holds that the response of a failed attempt is disposed before the wait

## C: JSON-RPC

- F301 [Medium] JsonRpc/JsonRpcConnection.cs:427: replies to bad messages pile up without a bound, and `if (running.Count >= 64) running.RemoveAll(...)` scans all unfinished ones at each new message: quadratic. Shown with the output stuck: 20,000 lines `1` 1.9 s of CPU, 60,000 11.7 s and 71 MiB; the base stopped reading at 16 KiB. J3 and deferred.md 10 name waiting messages and running requests, not this
- F302 [Medium] JsonRpc/JsonRpcConnection.cs:164, :21, CHANGELOG.md:565: they promise that an answer comes after all notifications before it; the five-second rule after the end of the input breaks that, and only the remarks of `RunAsync` say so (ten notifications of 0.7 s: 7 of 10 handled; base 10 of 10)
- F303 [Medium] JsonRpc/JsonRpcConnection.cs:696: the send that fails first throws `IOException` with the failure inside, where the base threw the failure itself (`ObjectDisposedException`, `InvalidOperationException`); no row, no changelog line (CHANGELOG.md:569 speaks of "every later send")
- F304 [Low] CHANGELOG.md:568: a notification after a cancelled or failed run throws; `Dispose` cuts a message that is being written: the first is in the table and not in the changelog, the second in neither
- F305 [Medium] JsonRpc/JsonRpcConnection.cs:25, :144: the documentation says that a notification's handler may await its own request; when the other side asks us something before it answers, that question waits behind the handler and both hang. It hung before too; the promise is new
- F306 [Medium] JsonRpc/JsonRpcMessageReader.cs:177: no test holds `.WaitAsync(cancellationToken)`, which ends a read from an input that ignores its token (a console) (K10). Planted: 100 tests green, the run never ends
- F307 [Medium] JsonRpc/JsonRpcConnection.cs:316: no test holds `await stop.CancelAsync()` when the reader fails (J1, K10). Planted: green, a handler that waits on its token holds the run for ever
- F308 [Medium] JsonRpc/JsonRpcConnection.cs:414: no test holds `if (stopToken.IsCancellationRequested)`: messages that wait are dropped at a cancel. Planted: green, a waiting request ran after the cancel
- F309 [Medium] JsonRpc/JsonRpcConnectionWriteTests.cs:89: `Nothing_goes_out_once_a_cancelled_run_has_ended` (K15) cannot fail for its clause, JsonRpcConnection.cs:330: `var wait = Task.Delay(Timeout.Infinite, token);` goes on elsewhere on .NET 10. With `new TaskCompletionSource().Task.WaitAsync(token)` it is red without line 330 and green with it
- F310 [Low] JsonRpc/JsonRpcConnection.cs:347, :259, :795, :714: four clauses without a test that can go red: `Dispose` fails a request whose answer waits in the queue; what a cancel callback throws is observed (J10); the first of two answers counts; each message is flushed
- F311 [Low] contract.md:129 says that `Cancel` runs nobody's code inline; for the token of `RunAsync` after the end of the input it does
- F312 [Low] contract.md:116, :118: two departures from J3 stand in the Log of phase 7 and not in the contract: the error reply takes its turn in the dispatcher; the mark is a field

## D: routes, watches, pings, names, proxies

- F401 [Medium] DnsHelper.cs:142: a reverse lookup that the token gives up on is left unobserved: `lookup.Name(address, cancellationToken).WaitAsync(cancellationToken)`; when it fails later, `TaskScheduler.UnobservedTaskException` is raised (shown). `AbandonableCall` handles that for H9
- F402 [Medium] Routing/RouteTracer.cs:336: with `ContinuousMode = false` a trace ends without waiting for the names it looks up, and `PollResultsAsync` ends with it: the last report has no names when a lookup is slower than the last probe. In v1.0.1 the poll went on until `StopAsync`
- F403 [Medium] Pinger.cs:110: a `PingAsync` in progress when the pinger is disposed returns 99999, "no answer", for a host that answers; the base threw `ObjectDisposedException`. No row, no changelog line
- F404 [Medium] Models/ProxyModel.cs:107: `[::1%1]:port` passes `TryParse` as public (`IPAddress.IsLoopback` is false with a zone) and X4 makes it usable: a proxy on this machine. The base threw in `ToWebProxy`
- F405 [Low] plan.md:58, CHANGELOG.md:616: the caller's own `IPinger` and `IProxyProvider` may run off the caller's context; not said
- F406 [Low] Routing/HopInfo.cs:71: a `HopInfo` that a caller builds and fills through `Stats` has lost its status (`LastStatus` was computed); no row, no changelog line
- F407 [Low] plan.md:67: the row P3, D3 promises an exception where a cancelled reverse lookup gives the address without a name
- F408 [Low] ProxyRotationTests.cs:110: `A_cancelled_call_passes_no_provider_over` stays green without ` when (!cancellationToken.IsCancellationRequested)` (ProxyService.cs:153)
- F409 [Low] Routing/RouteTracer.cs:361: no test holds that `Dispose`, or the token given to `StartAsync`, ends a running trace
- F410 [Low] DnsHelper.cs:111: no test holds that the token reaches a forward lookup
- F411 [Low] Routing/RouteTracer.cs:126: `StopAsync` beside `Dispose` can throw `ObjectDisposedException` (1 of 20,000); the base has the same race

## E: events, MCP, fuzz targets, tools, CI, documents

- F501 [Medium] Sse/RestStreamResponseSseExtensions.cs:47: the documented sample for coming back loops for ever when the last event id is not ASCII: .NET refuses the header with an `HttpRequestException` without a status, which the sample takes for "the server cannot be reached" (shown with `évé-1`)
- F502 [Medium] Sse/RestStreamResponseSseExtensions.cs:111: a `Content-Type` that .NET cannot parse (`text/html;`, `html`, `json; charset=utf-8`) counts as "without a type", so an error page ends as a stream without events and without an exception (shown). S1 excuses only a response that names none
- F503 [Medium] flows.md: no flow and no test has the caller stop a quiet event stream with its token, or the host stop an `McpServer` with its token; both work today
- F504 [Medium] Sse/SseReader.cs:136: no test holds the bound on the data of one event
- F505 [Low] Mcp/McpTypes.cs:156: no test holds that `ReportProgressAsync` does nothing once the call has finished
- F506 [Low] src/Darkraise/CLAUDE.md:64: "No await of the folder resumes on the caller's context", but the two `PollResultsAsync` do so on purpose
- F507 [Low] docs/guides/samples.md:68: the retry rule as it was before H24

No reviewer found an old test that was loosened, a limit that was raised, or a public member more than `RestClientOptions.UseCookies`. A8 is met.

## The judge on the mends, 091771d..83097ed

All 44 confirmed findings are gone; no changed test asks less; no new test was found that cannot fail. New:

- F601 [Medium] Routing/RouteTracer.cs:163: with `ContinuousMode = false`, a trace that ends while `progress.Report` runs is not reported again, so the last report can still lack the names. Mended: such a trace is reported once more, one that was stopped or disposed is not
- F602 [Low] Http/Internal/RedirectHandler.cs:133: a plain GET behind a 300 to 303 carries the mark too. When an authenticator or a middleware fetches with a `RestClient` of its own, is sent by a 302 to a host that is down and lets the exception out, the outer POST is not sent again, though it never left. It errs to the safe side; left
- F603 [Low] plan.md:368: the `Owner choice` lines left out four effects and part of what choice 1 affects. Choice 3 names them

## The judge on the mend of F601, 407bf1c

F601 and F603 are gone; nothing is broken; the two new tests can fail; no test asks less. New: F701 [Low], choice 3 did not name `RouteTracingOptions.cs`: mended.
