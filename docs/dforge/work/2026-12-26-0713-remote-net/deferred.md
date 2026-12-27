# What waits, from part 12 of the Remote module

## 1. Long polling of the Telegram client can time out every time

- Kind: later
- Why: `TelegramBotClient.GetUpdatesAsync` does not lengthen the HTTP timeout and `TelegramConstants.HttpTimeoutBuffer` is used nowhere, so a `TelegramBotOptions.Timeout` at or below the polling time turns each idle poll into an error; the defaults work. It lies outside `Net`. Rule H7 makes it one line, a request timeout of the polling time plus the buffer
- Affects: nothing

## 2. The crawler reads every page as UTF-8

- Kind: later
- Why: `CrawlClient.ReadBodyAsync` and `RestCrawlTransport` drop the charset of the answer, so a page in another one is garbled; outside `Net`
- Affects: nothing

## 3. `CrawlPolicy` has a second copy of the check for reserved addresses

- Kind: later
- Why: of the programme's list "Put off": done when the copy is gone and `CrawlPolicy` still refuses every literal it refuses today
- Affects: nothing

## 4. Charsets that .NET knows only with its code pages fall back to UTF-8 in silence

- Kind: later
- Why: `windows-1252`, `shift_jis` and others need `CodePagesEncodingProvider` registered, which is the application's to do; the text of a response does not say that it was guessed. UTF-16 with a byte order mark and no charset is read as UTF-8 too
- Affects: nothing

## 5. A `BaseUrl` with a query gives a wrong URL

- Kind: later
- Why: `https://h/v1?key=a` and `users` give `https://h/v1?key=a/users`; mending it needs a decision which query wins
- Affects: nothing

## 6. Small ones of the HTTP client

- Kind: later
- Why: `ApiKeyAuthenticator` says nothing when its header name is refused and adds a second value to one that is there; `WithStringBody` sends UTF-8 without saying so; a client disposed during the wait of a retry throws instead of giving a failed response. An authenticator that takes a token, bounded middleware and a public constructor of `RestRequestBuilder`, for a class of the caller's that implements `IRestClient`, wait for somebody who needs them
- Affects: nothing

## 7. A `RestClient` with a handler or a certificate callback of the caller's

- Kind: later
- Why: of the programme's list "Put off"; due when a consumer needs one
- Affects: nothing

## 8. XML documentation of the public members of `Net/Http` that this part does not touch

- Kind: later
- Why: of the programme's list "Put off"; done when CS1591 is an error in `Net/Http/.editorconfig`
- Affects: nothing

## 9. An answer that cannot be read leaves its request waiting

- Kind: later
- Why: longer than `maxMessageBytes`, nested too deep or with a member twice, it has no id that can be trusted, so `SendRequestAsync` hears nothing until its token or the end; its documentation says so (phase 8)
- Affects: nothing

## 10. `JsonRpcConnection`: a bound on requests that run at once and on the bytes that wait

- Kind: later
- Why: of the programme's list "Put off". Messages behind a slow handler of a notification wait in memory now (J3), where today they held the other side back; running requests have no bound today either. Due with a server that faces peers it does not trust; today's are local tools. The error replies to messages that are none wait the same way while the other side does not read them
- Affects: nothing

## 11. `McpServer` offers revision 2025-03-26, which asks a server to take batches

- Kind: later
- Why: it refuses them; no client that sends them is known
- Affects: nothing

## 12. Routes, watches and pings: what needs a decision or a rewrite

- Kind: later
- Why: `RouteTracer.Hops` lists the hops beyond the destination; a stop in the first second may not wait for every probe; callers of one `Pinger` wait for one another; a watch of `0.0.0.0` or with a payload over 65,500 bytes ends in silence
- Affects: nothing

## 13. Names: a cancelled lookup and an unknown host

- Kind: later
- Why: a cancelled `DnsHelper` call says "Cannot resolve host" or gives null, and one method throws `SocketException` where `ArgumentException` was documented; the documentation is mended here (D3), the behaviour is relied on
- Affects: nothing

## 14. Proxies: what needs a decision

- Kind: later
- Why: a provider that failed is out until `Reset`; a service built before its providers are registered stays empty until `Reset`; `Reset` waits for a fetch; the reserved IPv6 ranges and full-width digits pass `ProxyModel`; `ProxyServiceOptions`, `RouteTracingOptions.PollingIntervalMs` and three constants are read by nothing
- Affects: nothing

## 15. Whether the seven free proxy sites still answer, and in the format that is read

- Kind: later
- Why: of the programme's list "Put off"; a run by hand against the live sites, which no test reaches
- Affects: nothing

## 16. A nightly of this branch, for the gates that only it can meet

- Kind: only yours
- Why: gates 4 (every fuzz target but `net-sse` and `net-jsonrpc`), 6, 10 and 14 need `gh workflow run nightly.yml --ref feat/remote-net` on the final head. It holds up to 10 of the 20 runners that all of the owner's projects share for about 10 hours, and `master`'s own nightly waits behind it. Not approved for the build on 2026-12-26: the owner decides at the landing of this branch, the programme's last, and no phase, acceptance line or check counts on it
- Affects: nothing
- Closing it takes: that command, and a green run, which `gh run list --workflow nightly.yml --branch feat/remote-net` shows. It meets gates 6, 10 and 14; read 14 before the next commit, which moves the head it compares. Then gate 4: for each target that `python tools/gates/fuzz_floor.py` names, `gh run download <run> -n fuzz-<target>-<attempt> -D <dir>` and
  `python tools/fuzz/run.py take <dir>`, and one commit of the ledgers
