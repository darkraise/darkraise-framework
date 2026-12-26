# Flows and use cases, each with the tests that prove it

One row for each flow and each way it can fail. **Rules** are those of `contract.md`. **There** names tests that are in the tree once phase 2 is done, the draft's and today's. **To write** says at which level and in which phase a test is still missing;
the phase writes it and puts its name under **Written**. `evidence/work_check.py` holds the table to the code; that a test proves its row is the reviewer's reading.

Levels: `unit`, scripted handlers, streams and clocks. `wire`, a real counterpart: `HttpSite` (the HTTP server of .NET, http.sys on Windows, another implementation than the client's), `LoopbackServer` (a socket that sends what the test says, also over TLS and in the part of a proxy)
or the operating system's pipes. `ci`, seen by the real test projects alone: a second process, in classes whose files end with `ProcessTests.cs` and which the quick check leaves out, and the fuzz stores; on this PC `evidence/before_push.sh` runs them. Everything else runs in `tools/net-check.sh`.

## HTTP: where a request goes, and which secrets go along

| Flow | What happens | Rules | There | To write | Written |
|---|---|---|---|---|---|
| Q1 | Each verb, with a body and without, at a real server over a kept connection: status, headers, text, JSON | - | - | wire 4 | wire RestClientVerbTests.Each_verb_reaches_a_real_server_over_one_connection; wire RestClientVerbTests.Json_goes_to_a_real_server_and_comes_back |
| Q2 | A redirect within the origin: each status, the method, the body, a chunked one too | H2 | wire RestClientRedirectTests.The_client_follows_redirects_itself; wire RestClientRedirectTests.A_body_is_sent_again_to_where_a_307_leads; unit RedirectHandlerTests.A_step_has_the_method_and_the_body_that_the_status_asks_for; unit RedirectHandlerTests.The_mark_of_a_chunked_body_goes_with_the_body | wire 4 | wire RestClientRedirectSiteTests.A_step_within_a_site_has_the_method_and_the_body_that_the_status_asks_for |
| Q3 | A login: 302 sets a cookie and the page it leads to gets it | H2, H20 | - | wire 4 | wire RestClientRedirectSiteTests.A_cookie_that_a_login_sets_goes_to_the_page_it_leads_to |
| Q4 | A redirect to another origin: the authenticator's header, `Cookie` and `Host` stay behind, and do not come back on the way back | H2 | wire RestClientRedirectTests.An_api_key_in_a_header_stays_with_its_origin; wire RestClientRedirectTests.An_api_key_in_a_header_does_not_come_back; wire RestClientRedirectTests.Credentials_among_the_default_headers_stay_with_their_origin; unit RedirectHandlerTests.At_another_origin_the_credentials_go_and_do_not_come_back | - | |
| Q5 | Within the origin the key goes along; one in the query is not carried to where a redirect leads | H2 | wire RestClientRedirectTests.An_api_key_in_a_header_goes_along_within_its_origin; wire RestClientRedirectTests.An_api_key_in_the_query_is_not_carried_along; unit RedirectHandlerTests.Within_one_origin_only_the_authorization_goes | - | |
| Q6 | A server upgrades `http` to `https`: with the default ports the credentials stay, in the redirect and for a link of the API; with another port or host, or back to `http`, they do not | H2, H3 | - | unit 4 | unit RedirectHandlerTests.An_upgrade_to_https_on_the_default_ports_keeps_the_credentials; unit RestClientUrlTests.A_link_to_https_gets_the_clients_credentials_on_the_default_ports |
| Q7 | Over real TLS: `http` leads to `https` and is followed, `https` to `http` is not | H2 | unit RedirectHandlerTests.No_step_leads_from_https_to_http | wire 3 | wire RestClientTlsTests.A_step_from_http_to_https_is_followed; wire RestClientTlsTests.A_step_from_https_to_http_is_not_followed |
| Q8 | Too many redirects, none wanted, a status with a location that is no redirect, a `Location` that is no URL: the 3xx is the answer and nothing is thrown | H2 | unit RedirectHandlerTests.After_the_last_step_the_redirect_is_the_answer; wire RestClientRedirectTests.The_options_say_how_far_redirects_are_followed; unit RedirectHandlerTests.Another_status_is_the_answer_whatever_location_it_has; unit RedirectHandlerTests.A_redirect_that_leads_nowhere_is_the_answer | wire 4 | wire RestClientRedirectSiteTests.What_is_not_followed_is_the_answer |
| Q9 | A relative `Location`, `/x` on Linux among them, and the fragment | H2 | unit RedirectHandlerTests.A_location_is_resolved_and_inherits_the_fragment | wire 4 | wire RestClientRedirectSiteTests.A_relative_location_and_the_fragment |
| Q10 | A redirect of a call that streams and of a download | H2 | - | wire 4 | wire RestClientRedirectSiteTests.A_stream_and_a_download_are_redirected_as_a_call_is |
| Q11 | A step is cancelled; the response of a step is disposed before the next | H2 | unit RedirectHandlerTests.A_step_can_be_cancelled; unit RedirectHandlerTests.The_response_of_a_step_is_disposed_before_the_next_send | - | |
| Q12 | Each step has trace headers of its own, with a real `Activity` | H2 | unit RedirectHandlerTests.Each_step_has_trace_headers_of_its_own_unless_the_caller_wrote_them | wire 4 | wire RestClientRedirectSiteTests.Each_step_is_a_span_of_its_own_in_the_callers_trace |
| Q13 | The client's authenticator: at the origin of `BaseUrl`, for a link to another host, without a `BaseUrl`; a request's own goes everywhere | H3 | unit RestClientUrlTests.The_clients_credentials_go_to_the_origin_of_its_base_url_alone; unit RestClientUrlTests.Without_a_base_url_the_clients_credentials_go_everywhere; unit RestClientUrlTests.A_requests_own_credentials_go_wherever_it_goes | wire 4 | wire RestClientUrlTests.At_real_servers_the_clients_credentials_stay_at_its_base_url_and_a_requests_own_do_not |
| Q14 | A resource with a colon, one that is a URL with a space, a query before a fragment | H4, H5 | unit RestClientUrlTests.Only_a_resource_with_an_http_scheme_is_a_url_of_its_own; unit RestClientUrlTests.A_query_goes_before_the_fragment_of_an_absolute_resource | - | |
| Q15 | A URL that is none is refused | H5 | unit RestClientUrlTests.An_absolute_resource_that_is_no_url_is_refused | - | |
| Q16 | Cookies between two calls, kept and not kept | H20 | wire RestClientCookieTests.A_cookie_goes_with_the_next_call_only_when_the_client_keeps_cookies; unit RestClientCookieTests.Cookies_are_kept_by_default | - | |
| Q18 | A client with a proxy: the proxy gets the whole URL, a redirect behind it too, and `Proxy-Authorization` that a caller set is not sent on | H2 | unit RestClientHandlerTests.The_other_options_reach_the_handler | wire 4 | wire RestClientRedirectSiteTests.A_proxy_gets_the_whole_url_of_each_step_and_its_credentials_once |
| Q19 | A server whose certificate is not trusted: status 0, an exception that says it is the secure connection, and a POST sent once | - | - | wire 3 | wire RestClientTlsTests.A_certificate_that_is_not_trusted_ends_the_call_and_sends_nothing |
| Q17 | No server, one that closes without an answer: a failed response with status 0 that says whether the request may have arrived | - | wire RestClientTransportFailureTests.A_closed_port_is_reported_as_a_connection_error; wire RestClientTransportFailureTests.A_request_the_server_received_is_never_reported_as_unsent; wire RestClientTransportFailureTests.The_typed_overload_copies_a_transport_failure | - | |

## HTTP: how long it takes, and what is sent again

| Flow | What happens | Rules | There | To write | Written |
|---|---|---|---|---|---|
| T1 | A server that accepts and never answers, or stops in the body: the client's timeout ends the call and says how long it was | H18 | wire RestClientTransportFailureTests.A_timeout_is_reported_with_status_0; unit RestClientBodyTimeoutTests.ResponseHeaders_StallObservesDeadline; unit RestClientBodyTimeoutTests.ResponseBody_StallObservesDefaultOrExplicitDeadline; unit RestClientDeadlineTests.The_text_of_a_timeout_does_not_depend_on_the_culture | - | |
| T2 | A request's own timeout, longer and shorter than the client's | H7 | unit RestClientDeadlineTests.A_requests_timeout_replaces_the_clients; unit RestClientDeadlineTests.A_longer_timeout_of_a_request_bounds_headers_and_body_together | wire 5 | |
| T3 | A request without a limit outlives the client's | H8 | unit RestClientDeadlineTests.An_infinite_timeout_of_a_request_bounds_nothing; unit RestClientDeadlineTests.An_infinite_timeout_of_a_request_does_not_bound_a_read | wire 5 | |
| T4 | A timeout that means nothing is refused, by the call and by the constructor | H7 | unit RestClientDeadlineTests.A_timeout_that_is_none_is_refused_by_the_call; unit RestClientDeadlineTests.A_timeout_that_is_none_is_refused_by_the_constructor; unit RestClientDeadlineTests.The_constructor_takes_every_other_timeout | - | |
| T5 | One deadline over several slow steps of a redirect | H7, H2 | - | wire 5 | |
| T6 | A stream: until the headers, then each read; with a request's timeout the whole body | H7, H18 | unit RestClientBodyTimeoutTests.StreamingBody_DefaultTimeoutAllowsAProgressingBodyToOutliveIt; unit RestClientBodyTimeoutTests.StreamingBody_ExplicitDeadlineRunsWhileConsumerIsIdle; unit RestClientDeadlineTests.A_streamed_call_throws_the_timeout | - | |
| T7 | The caller cancels before the headers, in the body, between two tries: it is no timeout | H18, H23 | unit RestClientDeadlineTests.A_cancellation_by_the_caller_is_not_called_a_timeout; unit RestClientBodyTimeoutTests.ResponseBody_CallerCancellationRemainsActiveAfterHeaders; unit RetryWaitTests.A_wait_can_be_cancelled; wire RestClientTransportFailureTests.A_cancelled_caller_token_still_throws | - | |
| T8 | An authenticator that never ends, that the caller gives up on, that fails after it was given up | H9 | unit RestClientDeadlineTests.An_authenticator_that_never_ends_does_not_hang_the_call; unit RestClientDeadlineTests.A_caller_can_cancel_while_an_authenticator_hangs; unit RestClientDeadlineTests.The_failure_of_an_abandoned_authenticator_is_observed | - | |
| T9 | An authenticator that fetches its token from a server: it answers, it refuses, it hangs | H9 | - | wire 5 | |
| T10 | 503 or 429, then success: after the back-off, after `Retry-After` in seconds and as a date | H23, H22 | unit RetryWaitTests.The_wait_is_what_the_server_asks_for_in_seconds; unit RetryWaitTests.The_wait_is_what_the_server_asks_for_with_a_date; unit RetryWaitTests.A_client_waits_on_its_own_clock | wire 5 | |
| T11 | `Retry-After` above `MaxDelay`: the wait is `MaxDelay`, as released | H22 | unit RetryWaitTests.A_wait_as_long_as_allowed_is_waited_for | unit 5 | |
| T12 | A `MaxDelay` without a limit, a back-off that overflows | H22 | unit RetryWaitTests.An_infinite_limit_cuts_nothing; unit RetryWaitTests.No_wait_is_longer_than_a_timer_can_hold; unit RetryWaitTests.A_back_off_that_overflows_is_cut_to_the_limit | - | |
| T13 | Retry options that mean nothing are refused | H22 | unit RetryWaitTests.The_options_refuse_what_means_nothing; unit RetryWaitTests.The_options_take_zero_and_an_infinite_limit | - | |
| T14 | `ShouldRetry` throws | H22 | unit RetryWaitTests.A_predicate_that_throws_ends_the_call_and_the_response | - | |
| T15 | A POST: sent again when nothing reached the server, once when it did | - | wire RestClientRetryTests.A_post_to_a_closed_port_is_tried_until_the_attempts_run_out; wire RestClientRetryTests.A_post_the_server_received_is_not_replayed; wire RestClientRetryTests.Unsafe_requests_are_sent_once_after_a_possible_send | - | |
| T16 | A POST that a server took and answered with 302 or 303, to a host that is down and to a page that answers 429, and one whose answer a middleware then fails on: it is not sent twice | H24 | - | wire 5, unit 5 | |
| T17 | Middleware is added while requests run | H19 | unit MiddlewarePipelineGrowthTests.A_middleware_that_is_added_while_a_request_runs_sees_the_next_one; unit MiddlewarePipelineGrowthTests.A_middleware_that_is_added_while_a_response_runs_sees_the_next_one; unit MiddlewarePipelineGrowthTests.Middleware_that_is_added_at_once_is_all_there | - | |

## HTTP: headers, bodies, answers and the log

| Flow | What happens | Rules | There | To write | Written |
|---|---|---|---|---|---|
| B1 | A header with a line break, from the request, the defaults, an authenticator, a middleware, a body's type: refused, and the server gets no request | H1 | unit RestClientHeaderTests.A_value_that_leaves_its_line_is_refused_before_the_send; unit RestClientHeaderTests.A_name_that_leaves_its_line_is_refused_before_the_send; unit RestClientHeaderTests.What_the_authenticator_wrote_is_checked_too; unit RestClientHeaderTests.What_a_middleware_wrote_is_checked_too; unit RestClientHeaderTests.The_type_of_a_body_is_checked_too; unit RestClientHeaderTests.A_streamed_call_is_checked_too; unit RestClientHeaderTests.A_default_header_that_leaves_its_line_is_refused_by_the_constructor | wire 6 | |
| B2 | A header of the body, given to the request: it replaces the body's own, goes without a body, never sets the length | H16 | unit RestClientHeaderTests.A_header_of_the_body_goes_to_the_body_and_replaces_its_own; unit RestClientHeaderTests.A_header_of_the_body_is_left_out_without_a_body; wire RestClientHeaderTests.The_body_gives_its_own_length; unit RestClientHeaderTests.A_header_of_a_body_among_the_default_headers_is_ignored | - | |
| B3 | An upload of several parts, with a hand-written `multipart/form-data` beside it, without a boundary and with one of its own: the server can still take the parts apart | H16 | - | wire 6 | |
| B4 | A name that is no header name is dropped, as today | H16 | - | unit 6 | |
| B5 | A body without a type | H17 | unit RestClientHeaderTests.A_body_without_a_type_is_sent_without_one | - | |
| B6 | The user agent: the client's, and one among the default headers | H21 | unit RestClientHeaderTests.A_default_user_agent_replaces_that_of_the_options; unit RestClientHeaderTests.The_user_agent_of_the_options_is_sent_otherwise | - | |
| B7 | One header, set twice in two cases | A2 | unit RestClientHeaderTests.A_header_is_sent_once_whatever_case_it_was_set_in; unit RestClientHeaderTests.The_headers_of_a_request_compare_their_names_without_case | - | |
| B8 | 204, 205 and HEAD of a typed call succeed without a value; an empty 200 and 201 fail | H6 | unit RestClientContentTests.A_successful_response_without_a_body_stays_successful | wire 6 | |
| B9 | gzip, deflate and br: read, read behind a redirect, damaged, broken off | H10 | wire RestClientContentTests.A_body_that_does_not_decompress_is_a_failed_response; unit RestClientContentTests.An_exception_of_a_middleware_goes_through_untouched | wire 6 | |
| B10 | The charset: named, in quotes, unknown, refused by .NET | H11, H12 | unit RestClientContentTests.The_text_follows_the_charset_and_leaves_out_a_byte_order_mark | - | |
| B11 | A byte order mark before text and before JSON | H13 | unit RestClientContentTests.A_byte_order_mark_does_not_spoil_JSON | - | |
| B12 | The headers of a response, asked for in any case | H14 | unit RestClientContentTests.The_headers_of_a_response_compare_their_names_without_case; unit RestClientContentTests.The_default_headers_of_a_response_compare_their_names_without_case | - | |
| B13 | JSON that is none: a failed response with its status, text and bytes | H25 | - | unit 6 | |
| B14 | A body over the cap, at the cap, and one that grows over it when it is decompressed | - | wire RestClientResponseCapTests.A_body_over_the_cap_is_refused_and_keeps_its_status_and_headers; wire RestClientResponseCapTests.A_body_at_the_cap_is_returned_whole; wire RestClientResponseCapTests.Decompressed_bytes_count_against_the_cap | - | |
| B15 | A body that breaks off, by its length and in a chunk: a failed response, and an exception of the stream | - | - | wire 6 | |
| B16 | A download that is refused says which status it had | H15 | unit RestClientContentTests.A_refused_download_says_which_status_it_had | - | |
| B17 | A user interface blocks on `.Result`, with an authenticator, a retry and a middleware | C1 | unit LibraryAwaitTests.RestClient_posts_nothing_to_the_callers_context; unit LibraryAwaitTests.RetryPolicy_posts_nothing_to_the_callers_context; unit LibraryAwaitTests.The_build_fails_on_an_await_that_names_no_context | - | |
| G1 | The log has a line for a request and one for its response, and costs nothing when it is off | L0 | unit LoggingMiddlewareTests.A_request_and_its_response_are_a_line_each; unit LoggingMiddlewareTests.Nothing_is_logged_when_the_level_is_off | - | |
| G2 | A credential in the query or the fragment is masked, by twenty names; another parameter stays | L4 | unit LoggingMiddlewareTests.The_value_of_a_credential_is_masked; unit LoggingMiddlewareTests.The_value_of_another_parameter_stays; unit LoggingMiddlewareTests.A_relative_url_is_masked_too | - | |
| G3 | A bot token in the path, and user information | L2, L3 | unit LoggingMiddlewareTests.Only_the_part_that_is_a_credential_is_masked | - | |
| G4 | The key that an authenticator puts into the query, and what a redirect leads to | L1 | unit LoggingMiddlewareTests.The_parameter_an_api_key_authenticator_adds_is_masked; wire LoggingMiddlewareTests.What_a_redirect_leads_to_is_masked_too | - | |

## JSON-RPC

| Flow | What happens | Rules | There | To write | Written |
|---|---|---|---|---|---|
| K1 | Two sides ask and answer each other over the system's pipes, with both framings | J3 | unit JsonRpcConnectionTests.Request_IsAnsweredWithTheHandlersResult; unit JsonRpcConnectionTests.Request_WorksWithContentLengthFraming; unit JsonRpcConnectionTests.Notification_ReachesItsHandler | wire 7 | |
| K2 | The handler of a request asks the other side back | J3 | - | unit 7 | |
| K3 | The handler of a notification asks the other side back | J3 | unit JsonRpcConnectionOrderTests.A_notification_handler_may_wait_for_an_answer | - | |
| K4 | Partial results as notifications, then the answer: all of them are handled when the caller goes on | J3 | - | unit 7 | |
| K5 | Work that a notification's handler left behind asks: its answer keeps its place | J3 | - | unit 7 | |
| K6 | A message behind a notification waits for its handler; a reply that is stuck keeps no answer back | J3 | unit JsonRpcConnectionOrderTests.A_message_behind_a_notification_waits_until_its_handler_has_ended; unit JsonRpcConnectionOrderTests.A_reply_that_is_stuck_keeps_no_answer_from_its_request | - | |
| K7 | An answer, and the end of the input, behind 2,000 waiting messages are read | J1, J3 | - | unit 7 | |
| K22 | The other side goes away while a notification's handler waits for a queued answer through other code: five seconds later the answer is delivered and the run ends | J1, J3 | - | unit 7 | |
| K8 | The other side goes away while requests wait and handlers run: they fail, replies are written, the run ends | J1 | unit JsonRpcConnectionEndTests.A_handler_that_waits_for_an_answer_ends_when_the_other_side_goes_away; unit JsonRpcConnectionEndTests.The_end_of_the_input_fails_pending_requests_before_it_waits_for_the_handlers; unit JsonRpcConnectionEndTests.Messages_that_were_read_before_the_end_are_still_answered; unit JsonRpcConnectionTests.SendRequestAsync_FailsWhenTheConnectionEnds | wire 7 | |
| K9 | An answer that was read before the end is delivered; when the run is cancelled it fails | J1, J3 | - | unit 7 | |
| K10 | The run is cancelled, before and after the end of the input; the input is malformed | J1 | unit JsonRpcConnectionEndTests.Cancelling_the_run_fails_pending_requests_before_it_waits_for_the_handlers; unit JsonRpcConnectionEndTests.Cancelling_after_the_end_of_the_input_still_ends_the_run; unit JsonRpcConnectionEndTests.A_malformed_header_fails_pending_requests_before_it_waits_for_the_handlers | - | |
| K11 | The connection is disposed while requests wait | J8 | unit JsonRpcConnectionWriteTests.Dispose_ends_the_messages_under_way_and_refuses_later_ones | unit 8 | |
| K12 | A request is cancelled by the other side; its handler cleans up slowly and the connection goes on | J10 | unit JsonRpcConnectionTests.CancelIncomingRequest_CancelsTheHandlerAndAnswersWhenAsked | unit 8 | |
| K13 | A message is cancelled before its turn and in the middle of the write, over a full pipe: the other side reads whole messages alone | J2 | unit JsonRpcConnectionWriteTests.A_cancelled_message_whose_turn_has_come_still_goes_out_whole; unit JsonRpcConnectionWriteTests.A_cancelled_message_whose_turn_has_not_come_is_not_sent | wire 8 | |
| K14 | The other side stops reading and closes: the write fails, and every later one names it | J2, J5 | unit JsonRpcConnectionWriteTests.After_a_failed_message_every_later_one_and_the_run_name_the_first_failure; unit JsonRpcConnectionWriteTests.A_reply_that_fails_with_any_exception_is_kept_until_the_input_has_ended | wire 8 | |
| K15 | The run is cancelled or disposed while the output is stuck | J2 | unit JsonRpcConnectionWriteTests.Cancelling_the_run_cuts_a_message_that_is_stuck_and_ends_the_output; unit JsonRpcConnectionWriteTests.Cancelling_the_run_does_not_wait_for_an_output_that_looks_at_no_token; unit JsonRpcConnectionWriteTests.Dispose_ends_a_run_that_waits_for_a_reply_that_is_stuck; unit JsonRpcConnectionWriteTests.Nothing_goes_out_once_a_cancelled_run_has_ended | - | |
| K16 | A result that cannot be written as JSON, a tool's `NaN` among them | J5 | unit JsonRpcConnectionWriteTests.What_cannot_be_written_as_JSON_is_answered_with_the_reason_and_is_no_failed_write | unit 8 | |
| K17 | Each form of an error that a peer sends | J4, J7 | unit JsonRpcConnectionAnswerTests.An_error_that_is_no_object_fails_the_request_and_is_its_data; unit JsonRpcConnectionAnswerTests.An_error_that_is_null_is_no_error; unit JsonRpcConnectionAnswerTests.An_error_message_that_is_no_text_counts_as_absent; unit JsonRpcConnectionAnswerTests.An_error_object_with_an_unreadable_member_name_still_fails_the_request | - | |
| K18 | Input that is no message, no JSON or no text: answered, and the reading goes on | J7 | unit JsonRpcConnectionAnswerTests.Text_that_is_no_text_is_answered_and_the_reading_goes_on; unit JsonRpcConnectionTests.RunAsync_AnswersMalformedInputAndEndsAtEndOfInput; unit JsonRpcMessageTests.Read_SortsEveryMessageAndThrowsForNone; unit JsonRpcMessageTests.Read_BoundsTheNesting | - | |
| K19 | A message over the bound, a buffer that has grown | J6 | unit JsonRpcConnectionTests.RunAsync_SkipsAMessageLongerThanTheBound; unit JsonRpcMessageReaderTests.ReadAsync_LetsGoOfALargeBufferBeforeItWaitsForTheNextMessage; unit JsonRpcMessageReaderTests.ReadAsync_KeepsABufferOfOrdinarySize | - | |
| K20 | A byte order mark before the first message, with both framings | J9 | - | unit 8 | |
| K21 | Hostile input, by the stores of `net-jsonrpc` and `net-sse` | J6, J7 | ci NetFuzzTargetTests.The_dearest_input_passes_within_the_budgets; ci NetFuzzTargetTests.The_corpus_passes_and_not_all_of_it_is_refused; ci NetFuzzTargetTests.Only_the_documented_exception_is_a_refusal | - | |

## MCP and server-sent events

| Flow | What happens | Rules | There | To write | Written |
|---|---|---|---|---|---|
| V1 | A client starts a server as a program: handshake, list, call, close; the program ends by itself with 0 | M1 | unit McpServerTests.ToolsList_DescribesEveryToolInOrder; unit McpServerTests.ToolsCall_ReturnsContentStructuredContentAndProgress | ci 9 | |
| V2 | A tool writes to the console: it lands in standard error and spoils no message | M1 | - | ci 9 | |
| V3 | A call that reports much progress is cancelled while the client does not read: each line is a whole message | J2, M1 | unit McpServerProgressTests.A_call_cancelled_while_it_reports_progress_leaves_no_half_message | ci 9 | |
| V4 | The program is killed while a request waits: the client's request fails and its run ends | J1, M1 | - | ci 9 | |
| V5 | A client that begins with a byte order mark | J9, M1 | - | ci 9 | |
| V6 | Clients of the older revisions and of the stateless one, unknown tools, a tool that throws, a cancelled call | - | unit McpServerTests.Initialize_AnswersWithTheClientsRevisionWhenSupportedAndTheLatestHandshakeRevisionOtherwise; unit McpServerTests.ModernRequest_IsServedStatelesslyWithResultTypeAndServerInfo; unit McpServerTests.ToolsCall_TurnsAHandlerExceptionIntoAnErrorResultAndAnUnknownToolIntoAProtocolError; unit McpServerTests.Cancelled_CancelsTheRunningCallAndSendsNoResponse | - | |
| E1 | An event stream of a real server, in chunks that cut a line and a character | S1 | unit RestStreamResponseSseExtensionsTests.ReadServerSentEventsAsync_ReadsAnEventStreamAndABodyWithoutAType; unit SseReaderTests.ReadAsync_HandlesLineEndsSplitAcrossReads; unit SseReaderTests.ReadAsync_JoinsDataLinesAndAcceptsEveryLineEnding | wire 9 | |
| E2 | The server refuses with 401: the call throws and the text of the refusal can be read | S1 | unit RestStreamResponseSseExtensionsTests.ReadServerSentEventsAsync_RefusesAStatusThatIsNoSuccessWhenItIsCalled | wire 9 | |
| E3 | Another content type: its events are read; without one event the end throws and names the type | S1 | - | wire 9 | |
| E4 | The stream breaks off inside an event, by a reset and by a close: an exception, and no half event | S1 | unit SseReaderTests.ReadAsync_DiscardsAnEventWithoutItsBlankLineAndABlockWithoutData | wire 9 | |
| E5 | A stream that is quiet for longer than the client's timeout, and one asked for without a limit | S3, H8 | - | wire 9 | |
| E6 | A caller comes back with `Last-Event-ID` after `Retry`, misses no event, and stops at a 204 | S1, S2, S3 | unit SseReaderTests.ReadAsync_ReadsEventIdAndRetryAndCarriesTheIdForward; unit SseReaderTests.ReadAsync_GivesTheRetryOfABlockWithoutDataToTheNextEventAlone | wire 9 | |
| E7 | A line over the bound, arguments that mean nothing | S1 | unit SseReaderTests.ReadAsync_RejectsALineLongerThanTheBound; unit RestStreamResponseSseExtensionsTests.ReadServerSentEventsAsync_ChecksItsArgumentsBeforeTheResponse | - | |

## Routes, pings, names and proxies

They go with phases 10 and 11. No level is `wire`: neither a real route nor a proxy site can be had in a test.

| Flow | What happens | Rules | There | To write | Written |
|---|---|---|---|---|---|
| Z1 | A trace that is not continuous ends by itself, and pings nobody without a pause; where the destination never answers it goes on until it is stopped | R1 | - | unit 10 | |
| Z2 | A probe that cannot be sent: the hop and the watcher go on | R2 | - | unit 10 | |
| Z3 | Several hops get the destination's answer: the lowest is it | R4 | - | unit 10 | |
| Z4 | The status and the name of a hop, without a history, after a lost probe, after a change of address | R5, R6 | - | unit 10 | |
| Z5 | The times of a hop: a router's, the last probe's | R7, R8 | - | unit 10 | |
| Z6 | A second start, a dispose while the name is resolved, a stop and a new start on another route | R9 | - | unit 10 | |
| Z7 | A system that sends no payload of ours, and one that names a router otherwise | W1, R10 | - | unit 10 | |
| Z8 | Calls that wait in `Pinger` and `ProxyService` when these are disposed | P3 | - | unit 11 | |
| Z9 | A reverse lookup that hangs is cancelled | D3 | - | unit 11 | |
| Z10 | No proxy answers a ping: the call ends, also with a provider that never gives the same one twice, which is asked ten times at most | X1 | - | unit 11 | |
| Z11 | A provider that throws beside one that works, and alone | X6 | - | unit 11 | |
| Z12 | What a list of proxies can hold: IPv6, a port that is none, names of this machine, SOCKS | X4, X7, X9, X10 | unit ProxyServiceTests.A_provider_with_only_zero_hosts_fails; unit ProxyModelParsingTests.IsPrivateOrReservedAddress_CoversReservedRanges | unit 11 | |
| Z13 | A user interface blocks on a ping, a lookup, a proxy; a poll reports on its thread | C2 | - | unit 11 | |
