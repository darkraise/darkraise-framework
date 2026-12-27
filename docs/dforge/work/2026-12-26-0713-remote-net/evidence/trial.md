# The trial of the draft

Phase 1, 2026-12-27, on `trial/remote-net` at 6740e9eae: the draft 8f044c1f5 laid over 8076a41d7 and the commit behind it by
`take_draft.sh`, which merged everything (exit 0, 112 files). Windows, .NET 10.0.16. The branch is never pushed. Phase 2 takes it by a
squash, and the owner may delete it after that.

## What did not compile

| Where | Error | The change on the trial branch | Phase |
|---|---|---|---|
| `Net/LibraryAwaitTests.cs` | CS0234, `Darkraise.Tests.Net.Routing` | the five tests of what the script leaves out (`ProxyService`, `PingWatcher`, `RouteTracer`, `DnsHelper`, `Pinger`) are out, and the guard reads `Net/Http/.editorconfig` | 2; the five come back in 10 and 11 |
| `Net/Http/RestClientDeadlineTests.cs` | `LateFailure` lies under `Remote/`, which the part `others` leaves out | it is `tests/Darkraise.Core.Tests/LateFailure.cs`, namespace `Darkraise.Tests`, in the parts `remote` and `ssh` by name, in `others` by default, and in both quick checks | 2 |
| `Net/Http/RestClientDeadlineTests.cs(151)` | CS0103, `TestCulture` | `TestCulture.cs` is in `Darkraise.Net.Dev` | 2 |

Nothing in `src/Darkraise/Net` failed to compile.

## What the analyzers found

Not mended on the trial branch.

| Where | Finding | Phase |
|---|---|---|
| `Net/Http/SentRequests.cs(8)` | CS1573, twice: `Method` and `Url` have no `param` tag and the others do | 2 |
| `Net/JsonRpc/JsonRpcConnectionWriteTests.cs(132)` | CA2016: the handler's token is not given to `SendNotificationAsync` | 2 |

## What was red

`tools/net-check.sh`: 735 passed, 1 failed. `before_push.sh guards`: `Darkraise.Tests` 37,228 and `Darkraise.Acceptance.Tests` 127 (3 skipped),
none failed; the core tests 843 passed, 2 failed.

| Test | Cause | Phase |
|---|---|---|
| `RestClientContentTests.A_body_that_does_not_decompress_is_a_failed_response`, the case `br` | this PC, not the code: see "A filter on this PC" | 2 |
| `RetryWaitTests.A_back_off_that_overflows_is_cut_to_the_limit`, seen with `Linear`, in the guards alone | the test. It moves the clock 10 s in all to pass the first wait, which is 5 to 10 s by its jitter, and `ManualClock` stands at the due time while a timer fires, so the second wait can begin at 5 s. When both waits together are under 14.999 s, the third call comes inside the step that expects two. By the arithmetic that is one run in eight for each of the three cases | 2 |

## A filter on this PC

An answer over plain HTTP on 127.0.0.1 with `Content-Encoding: br` and a body that is no Brotli reaches the client without its body: head whole,
0 of 29 bytes, then the end. .NET says so with decompression switched off too (`ResponseEnded`), and two plain sockets in Python lose it in the
same way. The body arrives when the request is no HTTP, when the encoding is `gzip`, `x-br` or not named, when it is one byte, and when it is
valid Brotli. So a filter reads HTTP on the loopback here. The drivers of ESET (`epfwwfp`) and of Internet Download Manager (`IDMWFP`) run; which
of them it is was not tried, and nothing of the PC was changed.

- `BrotliStream` alone throws `InvalidOperationException` for each of these bodies, which the draft catches. The rule holds.
- Phase 2 gives the case `br` a connection in memory (`SocketsHttpHandler.ConnectCallback`), with every assertion as it is. `gzip` and `deflate` stay on the loopback.
- Phase 6 (row B9) does the same for each damaged `br` body. Such a test over plain loopback cannot pass here and says nothing.

## The answers to the trials

1. **Damaged and cut bodies** (`SocketsHttpHandler`, 200,000 bytes; the same whether read whole or as a stream, but that the whole read wraps the last row in an `HttpRequestException`):

   | Body | gzip | deflate | br |
   |---|---|---|---|
   | is not compressed | `InvalidDataException` | `InvalidDataException` | `InvalidOperationException` (the decoder alone) |
   | 200 bytes in the middle changed | `InvalidDataException` | `InvalidDataException` | **nothing**, wrong bytes |
   | a byte of the end changed | `InvalidDataException` | `InvalidDataException` | **nothing**, wrong bytes |
   | cut, with a `Content-Length` that fits | **nothing**, a part of the text | **nothing** | **nothing** |
   | cut to one byte, or empty | nothing, an empty text | nothing | nothing |
   | the connection breaks off before `Content-Length` | `HttpIOException(ResponseEnded)` | the same | the same |

   So .NET 10 notices no body that was cut before it was sent, and br has no checksum. H10 says so now.
2. **`Proxy-Authorization`:** .NET 10's own handler sends it with the first request and drops it at the redirect, within one origin and to another, as it does `Authorization`. The draft's handler, which sends it on, would be a step back; H2 stands.
3. **`JsonNode`, for J7:** `InvalidOperationException` each time and no other type, for a lone surrogate, broken UTF-8 (`DecoderFallbackException` inside) and a cut sequence. **When** differs: a lone surrogate in a member name throws in `Parse`, at any depth; broken UTF-8 in a member name of the message throws at the first look for any member; text in a value throws only where that value is read. J7 stands.
4. **Pipes:** a write of 1 MiB that is cancelled after the reader took 100,000 bytes leaves exactly those 100,000 on the other side, for an anonymous pipe, the same as a `FileStream`, and a named pipe with and without `Asynchronous`. So a pipe of the system does cut a frame, and F34 names K13 too. When the reader had taken nothing, the whole write was withdrawn and nothing was cut: K13 has to read a part before it cancels. Tried on Windows alone.

## Time

The whole run took 20 s, 9 s of them compiling. The slowest ten; none is the draft's:

| s | Test |
|---|---|
| 8.2 | `RestClientRetryTests.A_post_to_a_closed_port_is_tried_until_the_attempts_run_out` |
| 4.0 | `NetMailingApiDefectsAcceptanceTests.a7_a_closed_port_gives_status_0` |
| 2.0 | `RestClientTransportFailureTests.The_typed_overload_copies_a_transport_failure` |
| 2.0 | `RestClientTransportFailureTests.A_closed_port_is_reported_as_a_connection_error` |
| 2.0 | `RestClientTests.ExecuteAsync_InvalidUrl_ReturnsErrorResponse` |
| 1.1 | `PingWatcherTests.Dispose_is_bounded_when_the_ping_ignores_cancellation` |
| 1.1 | `NetMailingApiDefectsAcceptanceTests.a36_Dispose_never_throws_after_a_failed_loop_or_a_ping_that_never_ends` |
| 1.0 | `NetMailingApiDefectsAcceptanceTests.a7_a_body_that_stalls_past_the_deadline_gives_status_0` |
| 0.7 | `NetMailingApiDefectsAcceptanceTests.a1_idempotent_requests_are_sent_three_times[11]` |
| 0.6 | `NetMailingApiDefectsAcceptanceTests.a1_idempotent_requests_are_sent_three_times[8]` |
