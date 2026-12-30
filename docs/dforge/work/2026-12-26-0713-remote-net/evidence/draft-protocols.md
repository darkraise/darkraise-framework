# Draft review: JSON-RPC, MCP and server-sent events

By reading alone; nothing was built or run. "Today" is `src/Darkraise/Net`, "draft" is commit `8f044c1f5`. The folder has not
changed since the draft's parent. `JsonRpc`, `Mcp` and `Sse` came after `v1.0.1` and have no CHANGELOG entry. Only
their own tests use them in the repository.

Short names: *Conn* `JsonRpc/JsonRpcConnection.cs`, *Reader* `JsonRpc/JsonRpcMessageReader.cs`, *Msg* `JsonRpc/JsonRpcMessage.cs`
(new in the draft), *SseExt* `Sse/RestStreamResponseSseExtensions.cs`.

## 1. The rules

| Rule | Real today | Who notices | Verdict |
|---|---|---|---|
| J1 end of input | Yes, a hang. Conn:235-238 waits for the handlers before it fails the pending requests. A handler that awaits its own `SendRequestAsync` never ends, so `RunAsync` and the process stay after the other side has gone. | A server that asks its client something from a handler. Replies of running handlers are still written. New: such a handler gets `EndOfStreamException` and its request is answered `-32603`. | keep |
| J2 whole frames | Yes, a corrupted stream. Conn:441 writes under the caller's token (from :140, :161 and `Mcp/McpTypes.cs:153`). A cancel in the middle of a write leaves half a frame, and the next message follows it. Needs a full pipe, so rare. | A tool call cancelled while it reports progress. New: a cancel ends the wait, not the write; after a cancelled or failed `RunAsync` a later notification throws `IOException`, today it is still sent. | keep |
| J3 the read loop runs no handler | Yes, a deadlock. Conn:304 awaits the notification handler on the read loop, so a handler that awaits `SendRequestAsync` stops the connection, each time. Typical: a language server that asks for the configuration in `initialized`. | See 2.1: with the contract's rule an answer overtakes the notifications in front of it. | **keep but change** |
| J4 `error` that is no object | Yes, a wrong result. Conn:380 falls through and returns `null` as a success. | Only with a sloppy peer. | keep |
| J5 failed replies | Yes, a lost reply and a hang. Conn:409 lets `ArgumentException` (a result with `NaN`) and `InvalidOperationException` (a completed `PipeWriter`) through: no reply; Conn:235 then throws in the `finally`, so :236-238 never fail the pending requests. From 64 requests on, :223 drops the faulted task and the error is lost. | Any handler that returns `NaN`; `McpToolResult.StructuredContent` set directly. New: `-32603` with the reason. | keep |
| J6 buffer above 1 MiB | Yes, but only memory: `ArrayBufferWriter.Clear` keeps up to 64 MiB for the life of the connection. | Nobody. | keep, lowest priority; one test is enough |
| J7 text that is no text | Yes, a peer ends the connection, and with it a stdio server. Conn:256 catches `JsonException` alone; `"id":"\ud800"` throws `InvalidOperationException` at :270. | Nobody with a sound peer. | keep |
| S1 check of the response | Yes, a silent failure: an error page gives no events and no error (SseExt:29). | Servers that send events under another type (`text/plain`, `application/json`) work today and would be refused. | **keep but change** |
| S2 `retry` without data | Yes, cosmetics to low. `Sse/SseReader.cs:177` (`EventState.Dispatch`) forgets it at each blank line; `retry: 3000` in a block of its own is common. | A caller who reads `Retry` sees a value where it was null. | keep |
| N1 awaits | No await is missing, in the draft neither. | Nobody. | nothing to do here |

Against the standards:

- **S2.** The event-stream standard sets the reconnection time when the field is read, and a block with empty data is dropped
  without touching it. Carrying the value to the next event is the nearest thing this API can say. A time that no
  event follows stays lost; the documentation should say so.
- **S1.** The standard fails the connection for a status other than 200 or another type, so the contract is right by the book.
  Softer: throw at the call for a status outside 200-299 alone (body unread, so the caller can read the error text). With
  another type read on, and throw `HttpRequestException(InvalidResponse)` with the type when the stream ends without one event.
- **J3 and cancellation.** `$/cancelRequest` must not overtake its request, and in one queue it does not. It does wait for a long
  notification handler in front of it, as today. The library does not know the method names, so this is a sentence for the
  remarks. `McpServer` is not affected: its two notification handlers end at once.

### J3 as it should read

Replaced on 2026-12-26: the panel found two more ways to hang and an answer held back in this text. `contract.md` J3 and J1 hold.

1. An answer keeps its place in the order of arrival, as today. Exception: the answer to a request that a notification handler
   sent and that is still running completes at once. (An `AsyncLocal` scope object, stored with the pending request and marked
   as ended when the handler ends. A plain flag would stay set in background work the handler started.)
2. An answer that was read before the input ended is delivered, not failed by J1. When the run is cancelled, answers still in
   the queue are failed.
3. The bound of 128 waiting messages becomes 1,024. It is a bound on the count, not a promise about memory.

If the phase has no room for this, leave J3 out and write into the remarks that a notification handler must not await a request.
That is better than the contract's J3.

## 2. Faults of the draft

1. **An answer overtakes notifications.** Draft Conn:313-314 completes a response while earlier notifications still wait in the
   queue. `$/progress` with partial results sends the whole result as notifications and then an empty response; the caller of
   `SendRequestAsync` would go on before they were handled and lose results. Today Conn:304 rules this out. The contract asks for
   it, and `JsonRpcConnectionOrderTests.cs:75-90` and `:114-130` pin it.
2. **128 messages can still deadlock** (draft Conn:46, :316). The handler waits for an answer, 128 other messages come first, the
   reader stops. A client that reopens many documents can send that many. No worse than today, but it now fails seldom
   instead of always. The remarks (:22-23) speak only of a handler that never ends.
3. **Memory with a flood.** The queue holds up to 128 messages of up to 64 MiB each; today one message waits. Running requests
   have no bound, today or in the draft. Keep the contract's row for both.
4. **`RunAsync` throws when cancelled after the input has ended** (draft Conn:270-281). Today it returns normally. Its
   documentation already promises the exception. Keep, but say it in the CHANGELOG entry.
5. **`Dispose` leaves sent requests waiting** (draft Conn:286-295), as today: without a token and without the end of `RunAsync`
   they wait for ever. One line would fail them. Recommended.
6. **`net-jsonrpc` hashes too much.** `NetJsonRpcTarget.cs:38` names the whole `JsonRpc` folder, so each edit of the connection,
   which the target never runs, voids its campaign hour. Name the reader, the message, the framing and the error codes.
   `net-sse` (`NetSseTarget.cs:33`) likewise: `SseReader.cs` and `ServerSentEvent.cs`.
7. By reading, nothing that will not compile, no analyzer error (CA2213, CA2000 and CA2025 are off at `latest-recommended`), no
   unobserved exception and no path that loses the turn at the writer.

## 3. What the old review missed

1. **An answer that cannot be read leaves its request waiting for ever.** Longer than `maxMessageBytes` (Conn:212-217), nested
   deeper than 64 or with a duplicate member (Conn:254-259): the peer gets an error with a null id, `SendRequestAsync` hears
   nothing. Without a token it hangs. Document it, and register it.
2. **A byte order mark breaks the first message.** Reader:35-43 does not skip it, `SseReader` does. A .NET client that sets
   `StandardInputEncoding = Encoding.UTF8` should send one (to be tried); `initialize` then gets "Parse error". With
   `Content-Length` framing the connection ends (Reader:59). Small fix; recommended.
3. **A cancel runs the handler's code on the read loop.** Conn:180 calls `Cancel()`, and the handler's continuation runs inside
   it. Blocking cleanup in a cancelled tool stops the connection, in the draft its dispatcher. Likely fix:
   `CancelAsync`. Low.
4. **A quiet event stream is cut after 30 seconds.** `RestClientOptions.Timeout` (default 30 s) bounds each read of a stream, and
   an explicit request timeout bounds the whole body. `ReadServerSentEventsAsync` says neither. With H7 the answer is
   `InfiniteTimeSpan` on the request; say it there.
5. **`McpServer` offers revision 2025-03-26** (`McpServer.cs:39`), which requires a server to accept batches; it refuses them. No
   client that sends them is known. Register.
6. Looked at, not worth a change: ids compared by text (Conn:470; peers repeat the id as they got it); a response id `1.0` is
   ignored (Conn:375); the last of two `Content-Length` headers wins (Reader:89); any number of header lines (none is kept).

## 4. Tests

1. No test of today is changed, and none should turn red. The draft adds files, and one test to `SseReaderTests`.
2. With J3 changed, `JsonRpcConnectionOrderTests.cs:35-130` (four tests) has to be rewritten.
3. No test: the order of notification and answer; an answer in the queue when the input ends; the 8,192 bytes of a header line
   and a too large `Content-Length` (the corpus covers the second, not the first); a tool with `NaN` in `StructuredContent`;
   `McpServer.RunStdioAsync` (no test at all, today or in the draft); S1 over real HTTP.
4. May stay green when the clause is broken, because they look at once: `JsonRpcConnectionOrderTests.cs:104` (number of reads),
   `JsonRpcConnectionEndTests.cs:175` (`run.IsCompleted`).
5. No test sleeps; real time is only an upper limit of 30 s.
6. **To try against something real:**
   - A process. `Darkraise.Tests.AskpassHost` can serve: it references the library, lies beside the core tests and is published
     natively for the `others` part. It needs a mode chosen by an argument, and no change of a project file.
     Flows: MCP handshake, list and call; cancel a call that writes large progress while the parent does not read, then parse
     every line; `Console.WriteLine` in a tool; close its input, expect exit code 0; kill
     it with a request pending; `Content-Length` framing with a notification handler that asks back; a byte order mark first.
   - HTTP. `LoopbackServer` can do it all: its callback writes raw bytes, waits on a task between two writes, closes or resets.
     `Response()` always sets `Content-Length`, so write a chunked head by hand.
     Flows: an event split inside a line and inside a character; a break in the middle of an event; 401 with a readable body; 200
     with JSON; events under `text/plain`; silence longer than the read timeout, on a manual clock.

## 5. The fuzz targets

1. They fit today's harness by reading. The harness types, `FuzzTargets.cs`, `PngDecodeTargetTests.cs`,
   `register.json` and the acceptance file have not changed since the draft's parent. `FuzzReplayTests`
   now deals the inputs out to four classes and needs no edit.
2. `net-jsonrpc` calls `JsonRpcMessage.Read`, so it needs the split of J7.
3. Seeds: `net-sse` 19 files, 20 KB, the largest 8 KB; `net-jsonrpc` 31 files, 209 KB, the largest 66 KB. They lie in `corpus/`,
   so they replay on each push, on a `feat/remote*` branch in the job `test-remote` (namespace `Darkraise.Imaging.Tests.Fuzzing`),
   with `NetFuzzTargetTests` and the acceptance file. The first kept campaign replaces hand-written seeds by its merge.
4. Nightly: one more campaign of 61 minutes for each, 73 targets instead of 71, eight at a time: about 20 minutes more in all.
   Gate 4 also wants one clean hour for each on the branch, after the last change of its sources.
5. Not measured: the heap ceiling of `net-jsonrpc` (256 MiB) against 40,959 lines that each cost an exception.

## 6. Faults to plant

Files are the draft's; the tests are in `Net/JsonRpc`.

| Rule | Break | What happens | Test that goes red |
|---|---|---|---|
| J1 | Conn `RunAsync`: `Close()` after `await dispatch` | hang at the end | `A_handler_that_waits_for_an_answer_ends_when_the_other_side_goes_away` |
| J1 | Conn `Close`: no `_closed = true` | a later request waits for ever | `The_end_of_the_input_fails_pending_requests_before_it_waits_for_the_handlers` |
| J2 | Conn `WriteInTurnAsync`: write under `withdrawal` | half a frame, then the next | `A_cancelled_message_whose_turn_has_come_still_goes_out_whole` |
| J2 | same: no look at `_writeFailure` | writes behind a cut frame | `After_a_failed_message_every_later_one_and_the_run_name_the_first_failure` |
| J2 | Conn `WriteAsync`: no `WaitAsync` on the write | a cancelled run hangs on a full pipe | `Cancelling_the_run_does_not_wait_for_an_output_that_looks_at_no_token` |
| J3 | Conn `ReadMessagesAsync`: run the notification there | deadlock | `A_notification_handler_may_wait_for_an_answer` |
| J3 | Conn `DispatchAsync`: not awaiting `NotifyAsync` | a request overtakes a notification | `A_message_behind_a_notification_waits_until_its_handler_has_ended` |
| J3 changed | complete every answer on reading | partial results lost | no test yet |
| J3 changed | `Close` fails an answer that is in the queue | lost reply | no test yet |
| J4 | Conn `CompletePending`: only `JsonObject` is an error | failure taken for success | `An_error_that_is_no_object_fails_the_request_and_is_its_data` |
| J5 | Conn `WriteInTurnAsync`: catch `IOException` alone | the failure is not kept, later messages follow a cut one | `After_a_failed_message_every_later_one_and_the_run_name_the_first_failure` (the test of the reply stays green: `WriteGuardedAsync` catches too) |
| J5 | Conn `HandleRequestAsync`: `Frame` outside the `try` | lost reply | `What_cannot_be_written_as_JSON_is_answered_with_the_reason_and_is_no_failed_write` |
| J7 | Msg `Read`: catch `JsonException` alone | a peer ends the connection | `Text_that_is_no_text_is_answered_and_the_reading_goes_on` |
| J7 | Conn `ReadErrorText`: no `catch` | the request fails with another code, its data lost | `An_error_message_that_is_no_text_counts_as_absent` |
| bound | Reader `ReadFramedAsync`: `MaxHeaderLineBytes` to `int.MaxValue` | a peer fills the memory | no test yet; the corpus stays green too |

## 7. To be settled by running

1. J2: which real outputs cut a frame on a cancel (redirected process input on Windows and Linux, a socket).
2. The seeds and the dearest inputs within the budgets.
3. That .NET 10 throws `InvalidOperationException` for each case of J7, also out of `JsonNode.Parse`.
4. `CancelAsync` in `CancelIncomingRequest`: the handler disposes the source meanwhile.
5. What a caller of the event reader sees when the server resets the connection inside an event.
