# Reading of the draft: `Net/Http`, `Telegram`, `Crawling`

Read: today's sources, the old contract, the draft (commit `8f044c1f5`) and the `release/10.0` sources of .NET. Nothing was built.
"Tried" means a small script against a raw socket or `System.Uri` on .NET 11.0.1, not on .NET 10. Places without a folder are in
`src/Darkraise/Net/Http`. The defects are in v1.0.1 too, but for H3 to H5: there a `BaseUrl` stood before every resource. That an
absolute resource wins came after the release (`b650a7720`) and is not in the changelog.

## 1. The rules

| Rule | Real today | Who notices | Verdict |
|---|---|---|---|
| H1 line breaks in headers | Yes, header injection. `RestClient.cs:402,409`: `TryAddWithoutValidation` checks no value. Tried: `v\r\nX-Injected: 1` reaches the wire as two headers. A *name* with a break is dropped, not sent. A bearer token is safe (`AuthenticationHeaderValue` throws). | A caller whose key ends in a newline (read from a file) gets `ArgumentException` | **Keep**, own decision |
| H2 redirects | Yes, a secret leaks. .NET drops `Authorization` (and `Proxy-Authorization`) at every step; an API key header, `Cookie` and a hand-set `Host` go to the other host (key and cookie tried). | A caller whose key has to follow to a second host gets 401 | **Keep, change**: see 2.1 |
| H3 client's authenticator only at `BaseUrl`'s origin | Yes, a secret leaks, and v1.0.1 did not do it with a `BaseUrl`. `RestClient.cs:320` takes the authenticator whatever the host: next links, pre-signed URLs, a resource from outside | Only a caller of the unreleased code with one token for two hosts: 401 without a hint | **Keep, change**: same upgrade exception as H2; way out is `WithAuthenticator` |
| H4 resource with a colon | Yes, a regression: `documents:commit` worked in v1.0.1 and throws `NotSupportedException` today (tried: it counts as a well-formed absolute URL) | Nobody relies on it | **Keep** |
| H5 absolute URL that is not "well formed" | Yes, wrong host. Tried: a space, a pipe, `[ ]`, `{ }`, `"`, a backslash or `%zz` in the URL sends it behind `BaseUrl` | Nobody relies on it | **Keep**; the changelog names H3 to H5 as one change since v1.0.1 |
| H6 empty body of a typed call | Yes for 204 and HEAD: a success is reported as "Deserialization failed" | A caller that treats an empty 200 as an error gets success with null, or 0 for a value type | **Keep, narrow** to 204, 205 and HEAD. An empty 200 or 201 where JSON was promised stays a failure |
| H7 request timeout longer than the client's | Yes, cut without a word (`RestClient.cs:289-301`) | The call waits as long as it was told | **Keep** |
| H8 infinite request timeout | Yes, it means the client's timeout today | A stalled stream then hangs for ever, as asked | **Keep**, own decision |
| H9 hanging authenticator or middleware | Yes, a hang. `RestClient.cs:322,324,347` await without the token | An additive interface member. A mock that answers every member with a default skips the old method | **Keep** for the authenticator. The middleware half (`AbandonableCall`, internal overloads) is optional; no user is known |
| H10 body that does not decompress | Yes, an exception escapes `ExecuteAsync`. Tried: gzip and deflate give `InvalidDataException`; Brotli gives `InvalidOperationException` by the .NET 10 source and `HttpRequestException` on .NET 11 | Safe methods now retry it | **Keep** |
| H11 quoted charset, H12 `utf-7`, H13 byte order mark | Yes. Wrong text; with `utf-7` a server makes `ExecuteAsync` throw (tried: `NotSupportedException`); a mark breaks JSON | Text without U+FEFF | **Keep**. UTF-16 with a mark and no charset stays wrong: register |
| H14 case of response header names, H15 status in the download exception | Yes, small (`RestClient.cs:471-474`, `281`) | Nobody | **Keep** |
| H16 content headers | Yes, `AddHeader("Content-Type", …)` is dropped (`RestClient.cs:409`) | A hand-set `multipart/form-data` is ignored and works today. The draft puts it in place of the type with the boundary, and the upload breaks | **Keep, change**: see 2.2 |
| H17 body without a type | Yes, the body is lost (`RestClient.cs:399`), only through `RestRequest` directly | Nobody relies on it | **Keep** |
| H18 one text for a timeout | Yes, two texts by a race | Only the text | **Keep** |
| H19 middleware list | A race, rare (`MiddlewarePipeline.cs:5-6`) | Nobody | **Keep**, cheap |
| H20 `UseCookies` | Yes, a client shared by several users mixes their cookies | Nobody, the default stays | **Keep** |
| H21 user agent | Yes, two are joined (`RestClient.cs:60-64`) | The server sees another user agent. The contract does not call it a change | **Keep**, list it as noticeable |
| H22a `Retry-After` above `MaxDelay` | A choice, not a defect; the cap was in v1.0.1 | With the default 30 s and `Retry-After: 60` a call that succeeds after some waits today fails at once; a bot loses its message | **Leave out**. Say in the documentation of `MaxDelay` that a longer wait needs a larger one |
| H22b infinite `MaxDelay` | Yes, a hang: -1 ms comes back as the delay and the first retry waits for ever (`Retry/RetryPolicy.cs:110-129`) | Nobody | **Keep** |
| H22c setters refuse nonsense, H22d response disposed when `ShouldRetry` throws | Yes. `MaxRetries = -1` sends nothing at all | A caller with a negative value gets an exception at the setter | **Keep** |
| H23 retry on the client's clock | Internal | Nobody | **Keep** |
| L0 no text when the level is off | Cosmetic | Nobody | **Keep** |
| L1-L4 masks in the log | Yes, secrets in the log: an API key under its own name in the response line, a token when the host begins with `bot` (`Middleware/LoggingMiddleware.cs:49-61`), user information, `client_secret` | Log text only | **Keep** |
| A1 public constructor of the builder | No defect; a new feature | Nobody asked for it | **Leave out**, register |
| A2 request header names without case | Yes, `accept` and `Accept` are both sent | Nobody | **Keep** |
| N1 `ConfigureAwait(false)` | Yes, `.Result` on a UI thread deadlocks | Middleware, a retry's authenticator and `ShouldRetry` may run off the caller's context | **Keep**, say so in the changelog |

## 2. Changes to rules that are kept

1. **H2.** The rest of the rule is right against .NET 10: 300-303 and 307/308, the method table, no https to http, fragment, disposal, `Authorization` dropped within one origin too (what v1.0.1 did; keep it and document it).
   1. Drop `Proxy-Authorization` at every step as well. .NET does (tried), the draft does not.
   2. A step from `http` to `https` on the same host with default ports keeps the authenticator's headers and `Cookie`. An `http` `BaseUrl` whose server upgrades works today; under the rule every call becomes a 401.
   3. The trace headers have to go between two steps. The draft does it; the contract does not say it. .NET does it only when its own redirects are on.
   4. The rule covers the authenticator's headers only. An API key in `DefaultHeaders`, in `AddHeader` or from a middleware still goes to the other host. The documentation of all three has to say so.
2. **H16.** A hand-set `multipart/*` without a `boundary` never replaces the type of a multipart body. Leave out the exception for a name that is no header name: the call works today. A name with CR, LF or NUL still throws, by H1; the draft gets that only through the exception of H16.

## 3. Faults of the draft

1. `tests/Darkraise.Core.Tests/Net/Http/RestClientDeadlineTests.cs:5,232` uses `LateFailure`, which lies under `Remote/`. The part `FrameworkTestsPart=others` removes that folder, so the NativeAOT publish of CI does not compile. Move `LateFailure.cs` to the suite's root and list it in the part `remote`.
2. `Internal/RedirectHandler.cs:80` (`MoveTo`) leaves `Proxy-Authorization` in the message. This is a leak that today's client does not have.
3. `Internal/UriOrigin.IsSame` makes an upgrade to https another origin: key and cookie are lost (2.1.2), and by H3 the client's token is not sent to an `https` link of an `http` `BaseUrl`.
4. `RestClient.SetContentHeader` replaces a multipart type and loses the boundary (2.2).
5. `RestClient.ExecuteAsync<T>` takes every empty 2xx as success with default data.
6. A `POST` is sent twice after a redirect (4.1). The draft keeps the fault, though its own handler could now see it.
7. The redirect event of .NET's HTTP telemetry is no longer written. Accept it and say so.
8. A header with an invalid name throws in a request and is dropped in silence in `DefaultHeaders`. Without the exception (2.2) both are the same.
9. An abandoned response middleware goes on with a disposed response. It is documented, and falls away without the middleware half of H9.
10. No compile error or analyzer error was found by reading in the library's sources.

## 4. What the old review missed

1. **A `POST` can be sent twice.** `RetryPolicy.WasNeverSent` (`Retry/RetryPolicy.cs:98-99`) and the 429 rule (`:47`) look at the last hop only. Server A takes the order and answers 303 to a host that is down, or to a page that answers 429; the policy takes this as proof that nothing was done, and the order goes out again. Fix: the redirect handler marks the request once a server has answered it, and a marked request that is not safe is not replayed.
2. **Long polling can time out every time.** `Telegram/TelegramBotClient.GetUpdatesAsync` (59-78) does not lengthen the HTTP timeout. `TelegramConstants.HttpTimeoutBuffer` (10 s) exists for it and is used nowhere. With the defaults (100 s and 30 s) it works. With `TelegramBotOptions.Timeout` at or below the polling timeout every idle poll ends as an error and a pause. H7 makes the fix one line: a request timeout of polling time plus buffer.
3. **A `Location` that gives no URL throws `UriFormatException` out of `ExecuteAsync`** (tried with `//host:99999/x`). A server can do this to any caller. H2 fixes it, but the contract does not name it.
4. **The crawler reads every page as UTF-8.** `Crawling/CrawlClient.ReadBodyAsync` (385); `Crawling/Internal/RestCrawlTransport` (24-28) hands on the media type without the charset. A Latin-1 or windows-125x page is garbled.
5. **Known charsets fall back to UTF-8 in silence**: `windows-1252`, `shift_jis`, `gb2312` (`RestClient.TryGetEncoding`, 489-503). .NET knows them only after its `CodePagesEncodingProvider` is registered.
6. **`ApiKeyAuthenticator` ignores a refused name** (`Auth/ApiKeyAuthenticator.cs:10`): a wrong header name sends no key and says nothing. A header of that name that is already there gets a second value.
7. **A `BaseUrl` with a query gives a wrong URL** (`RestClient.BuildUri`, 422-423): `https://h/v1?key=a` and `users` give `https://h/v1?key=a/users`.
8. `ExecuteAsync<T>` loses `RawBytes` when the JSON is malformed (170-179). Small.
9. `RestRequestBuilder.WithStringBody` sends UTF-8 without a charset. Small; register.
10. A client disposed during a retry's wait throws `ObjectDisposedException` instead of a failed response. Small; register.

Suggested: 1, 2, 3 and 8 in this work; 4, 5, 6 and 7 each as a decision or a register entry.

## 5. Tests

1. **Tests of today.** In `Net/Http` the draft changes a comment in `RestClientBodyTimeoutTests.cs` and no assertion. By reading, none of today's tests turns red, also not in `net-mailing-api-defects.acceptance.cs`: `CreateHandler`, which tests pin, stays.
2. **Draft tests that change with the verdicts above:** `RestClientContentTests.A_successful_response_without_a_body_stays_successful` (rows 200 and 201), `RestClientHeaderTests.A_name_that_is_no_header_name_is_refused`, `RetryWaitTests.A_longer_wait_than_allowed_returns_the_response_at_once`, `RestRequestBuilderConstructorTests`, and the rows of `RestClientUrlTests` and `RedirectHandlerTests` that go from `http` to `https` on one host.
3. **Clauses without a test:** `Proxy-Authorization` at a step; the upgrade to https; a hand-set type over a multipart body; no replay of a `POST` after a redirect; an API key in the query with H3; the failure of an abandoned middleware is observed.
4. **Through a real socket (`LoopbackServer`):** most of `RestClientRedirectTests`, the first of `RestClientCookieTests`, the decompression rows, `The_body_gives_its_own_length`, `LoggingMiddlewareTests.What_a_redirect_leads_to_is_masked_too`. **Scripted only:** all of `RedirectHandlerTests` (method table, chunked mark, trace headers, https to http), the URL, deadline and retry-wait tests, the rest of the header and content tests. H1 is never looked at on the wire.
5. **What the server can do.** `tests/Darkraise.Core.Tests/Net/LoopbackServer.cs` is a `TcpListener` with HTTP/1.1 written by hand. A connection can serve several requests and chunked answers, but the test writes them; `Response` always closes. No TLS, no HTTP/2; `ReadBodyAsync` knows `Content-Length` only.
6. **Kestrel is not available.** `Darkraise.Core.Tests.csproj` has no reference to ASP.NET Core, and the suite is published with NativeAOT. TLS can be had with `SslStream` over the same listener, a certificate made in the test and an internal way to trust it.
7. **Flows to try against a real server:**
   1. login: `Set-Cookie` on a 302, the cookie used at the landing page;
   2. http to https on one host, and https to http (needs TLS);
   3. 307 with a body, to the same and to another origin, on a kept connection;
   4. a redirect of `OpenResponseAsync` and of `DownloadStreamAsync`;
   5. one deadline over several slow hops;
   6. a retry around a redirect, with a dead second host and with 429 (4.1);
   7. a gzip body after a redirect;
   8. trace headers with a real `Activity`;
   9. a relative `Location: /x` on Linux, where such a text can parse as a file path;
   10. a header value with a line break, looked at on the server's side.

## 6. Faults to plant

Line numbers are the draft's.

1. **H2** `RedirectHandler.MoveTo`: do not remove the names in `CredentialHeaders`. The key goes to the other host. Red: `RestClientRedirectTests.An_api_key_in_a_header_stays_with_its_origin`, `RedirectHandlerTests.At_another_origin_the_credentials_go_and_do_not_come_back`.
2. **H2** `RedirectHandler.OriginHeaders`: without `Cookie`. Red: the same two.
3. **H2** `RedirectHandler.MoveTo`: keep `Authorization`. Red: `RedirectHandlerTests.Within_one_origin_only_the_authorization_goes`.
4. **H2** `RedirectHandler.FindTarget`: without the check of `current.Scheme`. Red: `RedirectHandlerTests.No_step_leads_from_https_to_http`, first row.
5. **H2** `RestClient.AuthenticateAsync`: do not set `CredentialHeaders`. Red: `RestClientRedirectTests.The_client_tells_the_handler_which_headers_the_authenticator_added_or_changed`.
6. **H2** keep `Proxy-Authorization`: no test yet.
7. **H3** `RestClient.AuthenticateAsync` (456): always take the client's authenticator. Red: `RestClientUrlTests.The_clients_credentials_go_to_the_origin_of_its_base_url_alone`.
8. **H3** `UriOrigin.IsSame`: without the port. Red: the row with `:8080` of the same test.
9. **H1** `RestClient.SendAsync` (417): no check. Red: `RestClientHeaderTests.A_value_that_leaves_its_line_is_refused_before_the_send`.
10. **H1** `HeaderLines.ThrowIfBroken`: skip the content's headers. Red: `RestClientHeaderTests.The_type_of_a_body_is_checked_too`.
11. **H1** constructor (63-64): no check of `DefaultHeaders`. Red: `RestClientHeaderTests.A_default_header_that_leaves_its_line_is_refused_by_the_constructor`.
12. **H5** `RestClient.BuildUri`: ask `Uri.IsWellFormedUriString` again. Red: `RestClientUrlTests.Only_a_resource_with_an_http_scheme_is_a_url_of_its_own`.
13. **H17** `RestClient.BuildHttpRequest` (533): ask for the type again; the body is lost. Red: `RestClientHeaderTests.A_body_without_a_type_is_sent_without_one`.
14. **H16** replace a multipart type: no test yet.
15. **H22b** `RetryPolicy.CalculateDelay` (124): without the infinite case. Red: `RetryWaitTests.An_infinite_limit_cuts_nothing`.
16. **H9** `RestClient.AuthenticateAsync`: await without `AbandonableCall`. Red: `RestClientDeadlineTests.An_authenticator_that_never_ends_does_not_hang_the_call`.
17. **L1** `LoggingMiddleware.IsSensitive`: without the option's name. Red: `LoggingMiddlewareTests.The_parameter_an_api_key_authenticator_adds_is_masked`.
18. **L2** `LoggingMiddleware.RedactPath` over the whole URL. Red: the row with `bot-api.example`.
19. **4.1** take the mark of an answered request away: no test yet.

## 7. To be settled by running

1. That the draft compiles, in both test parts and under NativeAOT.
2. That .NET 10.0.x drops `Proxy-Authorization` as 11.0.1 does (its source says so).
3. The exceptions of the three decompression rows on .NET 10, Brotli above all.
4. The flows of 5.7, a relative `Location` on Linux among them.
