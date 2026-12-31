# Single clauses that no test holds

The draft and today's suite leave them open, and the rows of `flows.md` do not ask for them. The phase writes a test (`Class.Method`; several with `;`) into the last cell.

| Gap | Rule | What nothing would notice | Phase | Tests |
|---|---|---|---|---|
| N1 | H2 | `Proxy-Authorization` is sent on to the next step, as the draft does | 4 | RedirectHandlerTests.The_credentials_for_a_proxy_go_at_every_step |
| N2 | H2 | A header that the authenticator changed, and did not add, counts as its own | 4 | RestClientRedirectSiteTests.A_header_that_the_authenticator_changed_stays_with_its_origin |
| N3 | H3 | An API key in the query is added to the URL of another origin | 4 | RestClientUrlTests.An_api_key_in_the_query_is_added_at_the_origin_of_the_base_url_alone |
| N4 | H2 | The documentation's promise: a key in `DefaultHeaders`, `AddHeader` or a middleware does follow a redirect | 4 | RestClientRedirectSiteTests.A_key_that_no_authenticator_gave_follows_a_redirect |
| N5 | H9 | An authenticator that throws gives what it gives today, for `ExecuteAsync` and `OpenResponseAsync` | 5 | RestClientDeadlineTests.What_an_authenticator_throws_ends_the_call_as_it_is |
| N6 | H24 | After a redirect a GET, and a POST marked as idempotent, are still sent again | 5 | RestClientReplayTests.What_is_safe_to_repeat_is_sent_again_after_a_redirect |
| N7 | H23 | The wait before a retry counts against no attempt's timeout | 5 | RestClientDeadlineTests.The_wait_before_a_retry_counts_against_no_timeout |
| N8 | H22 | A `Retry-After` in the past or with nonsense in it leaves the back-off | 5 | RetryWaitTests.A_longer_back_off_wins |
| N9 | H1 | The exception holds the header's name and not its value, also for a name with a line break, which .NET would drop | 6 | RestClientHeaderTests.A_value_that_leaves_its_line_is_refused_before_the_send; RestClientHeaderTests.A_name_that_leaves_its_line_is_refused_before_the_send |
| N10 | H10 | A damaged body that is read as a stream throws what the documentation says | 6 | RestClientAnswerSiteTests.A_damaged_body_that_is_read_as_a_stream_throws_at_the_read; RestClientAnswerSiteTests.A_stream_that_is_no_brotli_throws_at_the_read |
| N11 | H13 | UTF-16 by its charset with a byte order mark | 6 | RestClientContentTests.The_text_follows_the_charset_and_leaves_out_a_byte_order_mark; RestClientContentTests.A_byte_order_mark_does_not_spoil_JSON |
| N12 | H6 | A value type: `Data` of a 204 is its default, and the documentation says so | 6 | RestClientContentTests.A_value_type_has_its_default_without_a_body |
| N13 | J3 | The answer to a request whose caller has given up, met in the queue, is dropped and nothing else | 7 | JsonRpcConnectionOrderTests.An_answer_whose_caller_gave_up_while_it_waited_is_dropped |
| N14 | J3 | An error as an answer keeps its place too | 7 | JsonRpcConnectionOrderTests.The_notifications_before_an_answer_are_handled_when_the_caller_goes_on |
| N15 | J6 | A header line over 8,192 bytes; a `Content-Length` above the bound takes no memory | 8 | JsonRpcMessageReaderTests.ReadAsync_RefusesALongHeaderLineWithoutTheMemoryForIt; JsonRpcMessageReaderTests.ReadAsync_TakesNoMemoryForAContentLengthAboveTheBound |
| N16 | J7 | A message nested too deep and one with a member twice are answered, and reading goes on | 8 | JsonRpcConnectionTests.RunAsync_AnswersAMessageNestedTooDeepAndOneWithAMemberTwice |
| N17 | S1 | The exception for another content type names the type and nothing of the body | 9 | RestStreamResponseSseExtensionsTests.ReadServerSentEventsAsync_NamesAnotherContentTypeAndNothingOfTheBody |
| N18 | J3 | Two programs with `Content-Length` framing, where a notification's handler asks back | 9 | McpServerProcessTests.With_Content_Length_a_program_asks_back_while_it_handles_a_notification |
| N19 | X1 | A provider of one proxy for each request is asked on after a dead one | 11 | ProxyRotationTests.A_provider_of_one_proxy_for_each_request_is_asked_on_after_a_dead_one |
| N20 | C2 | `PollResultsAsync` of both classes reports on the caller's context | 10 | LibraryAwaitTests.PollResultsAsync_reports_on_the_callers_context |
| N21 | W1 | Tracer and watcher send through `ProbePayload` | 10 | RouteTracerRunTests.The_probes_go_without_a_payload_once_the_system_has_refused_it; PingWatcherTests.The_pings_go_without_a_payload_once_the_system_has_refused_it |
| N22 | X6 | A provider that threw once is asked again by the next call | 11 | ProxyRotationTests.A_provider_that_throws_is_passed_over_and_asked_again_by_the_next_call |
| N23 | H24 | A POST that a 307 or 308 sent on is still sent again after a 429 and after a failed connection | 5 | RestClientReplayTests.A_post_that_was_only_sent_on_is_sent_again_after_a_429; RestClientReplayTests.A_post_that_was_only_sent_on_is_sent_again_after_a_failed_connection |
| N24 | J3 | A request that a notification's handler sent: its answer comes at once, its partial results after the handler has ended | 7 | JsonRpcConnectionOrderTests.An_answer_to_a_notifications_handler_comes_before_the_partial_results_it_stands_behind |
