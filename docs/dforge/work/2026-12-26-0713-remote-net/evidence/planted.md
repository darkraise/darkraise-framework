# Faults that `planted.py` plants

Each breaks one clause that keeps a secret, bounds a peer or keeps a caller from hanging. A phase writes its entries into `planted.py` with the texts of the code as it stands then. The tests of a row, or of the flow or gap named, have to go red with it.

| Fault | Rule | What is broken | Tests that go red | Phase |
|---|---|---|---|---|
| F1 | H2 | The headers named in `CredentialHeaders` are sent on to another origin | RestClientRedirectTests.An_api_key_in_a_header_stays_with_its_origin, RedirectHandlerTests.At_another_origin_the_credentials_go_and_do_not_come_back | 4 |
| F2 | H2 | `Cookie` is sent on to another origin | RestClientRedirectTests.Credentials_among_the_default_headers_stay_with_their_origin, RedirectHandlerTests.At_another_origin_the_credentials_go_and_do_not_come_back | 4 |
| F3 | H2 | `Authorization` is sent on to the next step | RedirectHandlerTests.Within_one_origin_only_the_authorization_goes | 4 |
| F4 | H2 | `Proxy-Authorization` is sent on to the next step | N1 | 4 |
| F5 | H2 | A step from `https` to `http` is followed | RedirectHandlerTests.No_step_leads_from_https_to_http | 4 |
| F6 | H2 | `RestClient` does not name the authenticator's headers | RestClientRedirectTests.The_client_tells_the_handler_which_headers_the_authenticator_added_or_changed | 4 |
| F7 | H2, H3 | `MayCarryCredentials` looks at the host alone | Q6 | 4 |
| F8 | H3 | The client's authenticator is used for every URL | RestClientUrlTests.The_clients_credentials_go_to_the_origin_of_its_base_url_alone, N3 | 4 |
| F9 | H3 | `UriOrigin.IsSame` leaves out the port | RestClientUrlTests.The_clients_credentials_go_to_the_origin_of_its_base_url_alone | 4 |
| F10 | H5 | A URL that is not well formed goes behind `BaseUrl` | RestClientUrlTests.Only_a_resource_with_an_http_scheme_is_a_url_of_its_own | 4 |
| F11 | H20 | `UseCookies` does not reach the handler | RestClientCookieTests.A_cookie_goes_with_the_next_call_only_when_the_client_keeps_cookies | 4 |
| F12 | H9 | The authenticator is awaited without a bound | RestClientDeadlineTests.An_authenticator_that_never_ends_does_not_hang_the_call | 5 |
| F13 | H7 | The shorter of the two timeouts holds | RestClientDeadlineTests.A_requests_timeout_replaces_the_clients | 5 |
| F14 | H22 | An infinite `MaxDelay` cuts the wait | RetryWaitTests.An_infinite_limit_cuts_nothing | 5 |
| F15 | H24 | `RetryPolicy` does not ask for the marks | T16 | 5 |
| F16 | H1 | Nothing is looked at before the send | RestClientHeaderTests.A_value_that_leaves_its_line_is_refused_before_the_send, B1 | 6 |
| F17 | H1 | The headers of the body are not looked at | RestClientHeaderTests.The_type_of_a_body_is_checked_too | 6 |
| F18 | H1 | The default headers are not looked at | RestClientHeaderTests.A_default_header_that_leaves_its_line_is_refused_by_the_constructor | 6 |
| F19 | H1 | The exception shows the value | N9 | 6 |
| F20 | H16 | A given type takes the place of a multipart type that has a boundary | B3 | 6 |
| F21 | H17 | A body without a type is not sent | RestClientHeaderTests.A_body_without_a_type_is_sent_without_one | 6 |
| F22 | H10 | The exception of a damaged body goes through | RestClientContentTests.A_body_that_does_not_decompress_is_a_failed_response | 6 |
| F23 | L1 | The name of the authenticator's parameter is not asked for | LoggingMiddlewareTests.The_parameter_an_api_key_authenticator_adds_is_masked | 2 |
| F24 | L2, L3 | The whole URL is searched for a bot token, and user information stays | LoggingMiddlewareTests.Only_the_part_that_is_a_credential_is_masked | 2 |
| F25 | L4 | A parameter's name is compared as it is written | LoggingMiddlewareTests.The_value_of_a_credential_is_masked | 2 |
| F26 | J1 | The connection is closed after the handlers were waited for | JsonRpcConnectionEndTests.A_handler_that_waits_for_an_answer_ends_when_the_other_side_goes_away | 7 |
| F27 | J1 | A request behind the end is taken | JsonRpcConnectionEndTests.The_end_of_the_input_fails_pending_requests_before_it_waits_for_the_handlers | 7 |
| F28 | J3 | The reader runs the handler of a notification | JsonRpcConnectionOrderTests.A_notification_handler_may_wait_for_an_answer | 7 |
| F29 | J3 | The dispatcher does not wait for the handler of a notification | JsonRpcConnectionOrderTests.A_message_behind_a_notification_waits_until_its_handler_has_ended | 7 |
| F30 | J3 | Every answer is completed on reading | K4 | 7 |
| F31 | J3 | The mark of a notification's handler never ends | K5 | 7 |
| F32 | J1, J3 | The end of the input fails an answer that waits in the queue | K9 | 7 |
| F33 | J8 | `Dispose` leaves the requests waiting | K11 | 8 |
| F34 | J2 | The write runs under the caller's token | JsonRpcConnectionWriteTests.A_cancelled_message_whose_turn_has_come_still_goes_out_whole, K13 | 8 |
| F35 | J2 | A message is written behind one that was cut | JsonRpcConnectionWriteTests.After_a_failed_message_every_later_one_and_the_run_name_the_first_failure | 8 |
| F36 | J2 | A cancelled run waits for the output | JsonRpcConnectionWriteTests.Cancelling_the_run_does_not_wait_for_an_output_that_looks_at_no_token | 8 |
| F37 | J4 | Only an object is an error | JsonRpcConnectionAnswerTests.An_error_that_is_no_object_fails_the_request_and_is_its_data | 8 |
| F38 | J5 | A result that is no JSON is found at the writer | JsonRpcConnectionWriteTests.What_cannot_be_written_as_JSON_is_answered_with_the_reason_and_is_no_failed_write | 8 |
| F39 | J7 | Only `JsonException` is caught | JsonRpcConnectionAnswerTests.Text_that_is_no_text_is_answered_and_the_reading_goes_on | 8 |
| F40 | J7 | The message of an error is read without a catch | JsonRpcConnectionAnswerTests.An_error_message_that_is_no_text_counts_as_absent | 8 |
| F41 | J6 | A header line has no bound | N15 | 8 |
| F42 | J9 | The byte order mark is not skipped | K20 | 8 |
| F43 | S1 | The status is not looked at | RestStreamResponseSseExtensionsTests.ReadServerSentEventsAsync_RefusesAStatusThatIsNoSuccessWhenItIsCalled | 9 |
| F44 | S1 | A stream of another type without an event ends in silence | E3 | 9 |
| F45 | S2 | A `retry` is forgotten at each blank line | SseReaderTests.ReadAsync_GivesTheRetryOfABlockWithoutDataToTheNextEventAlone | 9 |
| F46 | R1 | The hop of the destination probes without a pause | Z1 | 10 |
| F47 | P3 | The semaphore is disposed under those who wait | Z8 | 11 |
| F48 | X1 | A provider is asked without an end | Z10 | 11 |
| F49 | X9 | A name below `localhost` is public | Z12 | 11 |
| F50 | H24 | The mark is set at 307 and 308 too | N23 | 5 |
| F51 | J1, J3 | The answers in the queue are not let go five seconds after the end | K22 | 7 |
