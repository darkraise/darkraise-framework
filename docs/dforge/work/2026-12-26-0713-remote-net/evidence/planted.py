"""Breaks the rules one at a time and demands that the tests of planted.md go red (D4 of the plan).

    python docs/dforge/work/2026-12-26-0713-remote-net/evidence/planted.py                 every fault
    python docs/dforge/work/2026-12-26-0713-remote-net/evidence/planted.py --phase 4       those that planted.md gives phase 4
    python docs/dforge/work/2026-12-26-0713-remote-net/evidence/planted.py F1 F15          these

All faults that are taken stand in one build, each behind `Planted.On("F1")`, which an environment variable switches on. With none
switched on, every named test has to pass and none may skip; then with each fault, each of its tests has to fail in at least one row.
A clause that needs several places has an entry for each, with the same id and the same tests.
It refuses to start when a file it changes differs from HEAD, and puts the files back however it ends; when it was killed, the next
start does that first. Nobody edits meanwhile. The builds and the runs go through tools/dq/dq.
Exit: 0 when every fault was found, 1 when one was not or the build failed, 2 for bad arguments or a tree that is not clean.
"""

import concurrent.futures
import dataclasses
import json
import os
import pathlib
import re
import signal
import subprocess
import sys
import time

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parents[4]
MODULE = "src/Darkraise/Net/"
SWITCH = MODULE + "Planted.cs"
OUT = ROOT / "artifacts/planted"
KEPT = OUT / "kept.json"
HOST = ROOT / "tests/Darkraise.Net.Dev/bin/Release/net10.0/darkraise-core-tests.dll"
AT_A_TIME = 3
SWITCH_TEXT = """namespace Darkraise.Net;

internal static class Planted
{
    private static readonly string? Fault = Environment.GetEnvironmentVariable("DARKRAISE_PLANTED");

    internal static bool On(string fault) => Fault == fault;
}
"""


@dataclasses.dataclass
class Fault:
    id: str
    file: str  # below src/Darkraise/Net
    text: str  # stands there once
    replacement: str
    tests: list


# One entry for each row of planted.md, written by the phase that the row names:
# Fault("F1", "Http/RestClient.cs", """<text that stands there once>""", """<its replacement, with Planted.On("F1")>""", ["Class.Method"]),
CLIENT = "Http/RestClient.cs"
TRACER = "Routing/RouteTracer.cs"
LOCK = "ClosableLock.cs"
PROXIES = "ProxyService.cs"
PROXY = "Models/ProxyModel.cs"
REDIRECT = "Http/Internal/RedirectHandler.cs"
ORIGIN = "Http/Internal/UriOrigin.cs"
RETRY = "Http/Retry/RetryPolicy.cs"
LINES = "Http/Internal/HeaderLines.cs"
RPC = "JsonRpc/JsonRpcConnection.cs"
READER = "JsonRpc/JsonRpcMessageReader.cs"
MESSAGE = "JsonRpc/JsonRpcMessage.cs"
LOG = "Http/Middleware/LoggingMiddleware.cs"
EVENTS = "Sse/RestStreamResponseSseExtensions.cs"
SSE = "Sse/SseReader.cs"
FAULTS = [
    Fault(
        "F1",
        REDIRECT,
        """if (request.Options.TryGetValue(CredentialHeaders, out var credentials))""",
        """if (!Planted.On("F1") && request.Options.TryGetValue(CredentialHeaders, out var credentials))""",
        [
            "RestClientRedirectTests.An_api_key_in_a_header_stays_with_its_origin",
            "RedirectHandlerTests.At_another_origin_the_credentials_go_and_do_not_come_back",
        ],
    ),
    Fault(
        "F2",
        REDIRECT,
        """Remove(request, OriginHeaders);""",
        """Remove(request, Planted.On("F2") ? ["Host"] : OriginHeaders);""",
        [
            "RestClientRedirectTests.Credentials_among_the_default_headers_stay_with_their_origin",
            "RedirectHandlerTests.At_another_origin_the_credentials_go_and_do_not_come_back",
        ],
    ),
    Fault(
        "F3",
        REDIRECT,
        """        request.Headers.Authorization = null;""",
        """        if (!Planted.On("F3"))
            request.Headers.Authorization = null;""",
        [
            "RedirectHandlerTests.Within_one_origin_only_the_authorization_goes",
        ],
    ),
    Fault(
        "F4",
        REDIRECT,
        """        request.Headers.ProxyAuthorization = null;""",
        """        if (!Planted.On("F4"))
            request.Headers.ProxyAuthorization = null;""",
        [
            "RedirectHandlerTests.The_credentials_for_a_proxy_go_at_every_step",
        ],
    ),
    Fault(
        "F5",
        REDIRECT,
        """|| current.Scheme == Uri.UriSchemeHttps)""",
        """|| (!Planted.On("F5") && current.Scheme == Uri.UriSchemeHttps))""",
        [
            "RedirectHandlerTests.No_step_leads_from_https_to_http",
        ],
    ),
    Fault(
        "F6",
        CLIENT,
        """        httpRequest.Options.Set(RedirectHandler.CredentialHeaders, credentials);""",
        """        if (!Planted.On("F6"))
            httpRequest.Options.Set(RedirectHandler.CredentialHeaders, credentials);""",
        [
            "RestClientRedirectTests.The_client_tells_the_handler_which_headers_the_authenticator_added_or_changed",
        ],
    ),
    Fault(
        "F7",
        ORIGIN,
        """        IsSame(from, to)
""",
        """        (Planted.On("F7") && IsSameHost(from, to))
        || IsSame(from, to)
""",
        [
            "RedirectHandlerTests.An_upgrade_to_https_on_the_default_ports_keeps_the_credentials",
            "RestClientUrlTests.A_link_to_https_gets_the_clients_credentials_on_the_default_ports",
        ],
    ),
    Fault(
        "F8",
        CLIENT,
        """(Options.BaseUrl is not { } baseUrl ||""",
        """(Planted.On("F8") || Options.BaseUrl is not { } baseUrl ||""",
        [
            "RestClientUrlTests.The_clients_credentials_go_to_the_origin_of_its_base_url_alone",
            "RestClientUrlTests.An_api_key_in_the_query_is_added_at_the_origin_of_the_base_url_alone",
        ],
    ),
    Fault(
        "F9",
        ORIGIN,
        """left.Port == right.Port""",
        """(Planted.On("F9") || left.Port == right.Port)""",
        [
            "RestClientUrlTests.The_clients_credentials_go_to_the_origin_of_its_base_url_alone",
        ],
    ),
    Fault(
        "F10",
        CLIENT,
        """        if (
            Options.BaseUrl is not null
            && !resource.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !resource.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        )""",
        """        if (
            Options.BaseUrl is not null
            && (
                Planted.On("F10") && !Uri.IsWellFormedUriString(resource, UriKind.Absolute)
                || !resource.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    && !resource.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            )
        )""",
        [
            "RestClientUrlTests.Only_a_resource_with_an_http_scheme_is_a_url_of_its_own",
        ],
    ),
    Fault(
        "F11",
        CLIENT,
        """UseCookies = options.UseCookies,""",
        """UseCookies = Planted.On("F11") || options.UseCookies,""",
        [
            "RestClientCookieTests.A_cookie_goes_with_the_next_call_only_when_the_client_keeps_cookies",
        ],
    ),
    Fault(
        "F12",
        CLIENT,
        """authenticator.AuthenticateAsync(httpRequest), cancellationToken)""",
        """authenticator.AuthenticateAsync(httpRequest), Planted.On("F12") ? CancellationToken.None : cancellationToken)""",
        [
            "RestClientDeadlineTests.An_authenticator_that_never_ends_does_not_hang_the_call",
            "RestClientDeadlineSiteTests.An_authenticator_whose_server_never_answers_ends_with_the_timeout",
        ],
    ),
    Fault(
        "F13",
        CLIENT,
        """        return requested;""",
        """        return Planted.On("F13") && requested > _timeout ? _timeout : requested;""",
        [
            "RestClientDeadlineTests.A_requests_timeout_replaces_the_clients",
            "RestClientDeadlineSiteTests.A_request_with_a_longer_timeout_outlives_the_clients",
        ],
    ),
    Fault(
        "F14",
        RETRY,
        """maxDelay = LongestWait;""",
        """maxDelay = Planted.On("F14") && maxDelay == Timeout.InfiniteTimeSpan ? TimeSpan.FromSeconds(30) : LongestWait;""",
        [
            "RetryWaitTests.An_infinite_limit_cuts_nothing",
        ],
    ),
    Fault(
        "F15",
        RETRY,
        """        RedirectHandler.IsActedOn(response?.RequestMessage)""",
        """        !Planted.On("F15") && RedirectHandler.IsActedOn(response?.RequestMessage)""",
        [
            "RestClientReplayTests.A_post_that_a_server_took_is_not_sent_again_when_its_page_says_429",
            "RestClientReplayTests.A_post_that_a_server_took_is_not_sent_again_when_its_page_cannot_be_reached",
            "RestClientReplayTests.What_one_step_says_holds_for_the_steps_behind_it",
            "RestClientReplayTests.A_post_whose_answer_a_middleware_fails_on_is_not_sent_again",
            "RestClientReplayTests.A_post_whose_429_stands_behind_a_redirect_and_a_middleware_fails_on_is_not_sent_again",
        ],
    ),
    Fault(
        "F15",
        RETRY,
        """failure?.Data.Contains(RedirectHandler.WasActedOnData) == true""",
        """!Planted.On("F15") && failure?.Data.Contains(RedirectHandler.WasActedOnData) == true""",
        [
            "RestClientReplayTests.A_post_that_a_server_took_is_not_sent_again_when_its_page_says_429",
            "RestClientReplayTests.A_post_that_a_server_took_is_not_sent_again_when_its_page_cannot_be_reached",
            "RestClientReplayTests.What_one_step_says_holds_for_the_steps_behind_it",
            "RestClientReplayTests.A_post_whose_answer_a_middleware_fails_on_is_not_sent_again",
            "RestClientReplayTests.A_post_whose_429_stands_behind_a_redirect_and_a_middleware_fails_on_is_not_sent_again",
        ],
    ),
    Fault(
        "F16",
        CLIENT,
        """            HeaderLines.ThrowIfBroken(key, value, nameof(request));""",
        """            if (!Planted.On("F16"))
                HeaderLines.ThrowIfBroken(key, value, nameof(request));""",
        [
            "RestClientHeaderTests.A_value_that_leaves_its_line_is_refused_before_the_send",
            "RestClientHeaderSiteTests.A_header_with_a_line_break_reaches_no_server",
        ],
    ),
    Fault(
        "F16",
        CLIENT,
        """            HeaderLines.ThrowIfBroken(httpRequest, nameof(request));""",
        """            if (!Planted.On("F16"))
                HeaderLines.ThrowIfBroken(httpRequest, nameof(request));""",
        [
            "RestClientHeaderTests.A_value_that_leaves_its_line_is_refused_before_the_send",
            "RestClientHeaderSiteTests.A_header_with_a_line_break_reaches_no_server",
        ],
    ),
    Fault(
        "F17",
        LINES,
        """if (request.Content is { } content)""",
        """if (!Planted.On("F17") && request.Content is { } content)""",
        [
            "RestClientHeaderTests.The_type_of_a_body_is_checked_too",
        ],
    ),
    Fault(
        "F18",
        CLIENT,
        """                HeaderLines.ThrowIfBroken(key, value, nameof(options));""",
        """                if (!Planted.On("F18"))
                    HeaderLines.ThrowIfBroken(key, value, nameof(options));""",
        [
            "RestClientHeaderTests.A_default_header_that_leaves_its_line_is_refused_by_the_constructor",
        ],
    ),
    Fault(
        "F19",
        LINES,
        """in its name or value.",""",
        """in its name or value.{(Planted.On("F19") ? value : "")}",""",
        [
            "RestClientHeaderTests.A_value_that_leaves_its_line_is_refused_before_the_send",
            "RestClientHeaderTests.A_name_that_leaves_its_line_is_refused_before_the_send",
        ],
    ),
    Fault(
        "F20",
        CLIENT,
        """keepType: HasBoundary(""",
        """keepType: !Planted.On("F20") && HasBoundary(""",
        [
            "RestClientHeaderSiteTests.An_upload_of_several_parts_can_be_taken_apart_whatever_type_is_given",
        ],
    ),
    Fault(
        "F21",
        CLIENT,
        """if (request.BodyBytes is not null)""",
        """if (request.BodyBytes is not null && !(Planted.On("F21") && request.BodyContentType is null))""",
        [
            "RestClientHeaderTests.A_body_without_a_type_is_sent_without_one",
        ],
    ),
    Fault(
        "F22",
        CLIENT,
        """when (ex is InvalidDataException or (InvalidOperationException and not ObjectDisposedException))""",
        """when (!Planted.On("F22") && ex is InvalidDataException or (InvalidOperationException and not ObjectDisposedException))""",
        [
            "RestClientContentTests.A_body_that_does_not_decompress_is_a_failed_response",
        ],
    ),
    Fault(
        "F23",
        LOG,
        """if (string.Equals(name, apiKeyName, StringComparison.OrdinalIgnoreCase))""",
        """if (!Planted.On("F23") && string.Equals(name, apiKeyName, StringComparison.OrdinalIgnoreCase))""",
        ["LoggingMiddlewareTests.The_parameter_an_api_key_authenticator_adds_is_masked"],
    ),
    Fault(
        "F24",
        LOG,
        """RedactUserInfo(text[authorityStart..pathStart]),""",
        """Planted.On("F24") ? RedactPath(text[authorityStart..pathStart]) : RedactUserInfo(text[authorityStart..pathStart]),""",
        ["LoggingMiddlewareTests.Only_the_part_that_is_a_credential_is_masked"],
    ),
    Fault(
        "F24",
        LOG,
        """RedactParameters(text[queryStart..fragmentStart], apiKeyName),""",
        """RedactParameters(Planted.On("F24") ? RedactPath(text[queryStart..fragmentStart]) : text[queryStart..fragmentStart], apiKeyName),""",
        ["LoggingMiddlewareTests.Only_the_part_that_is_a_credential_is_masked"],
    ),
    Fault(
        "F25",
        LOG,
        """        return SensitiveNames.Contains(plain)""",
        """        if (Planted.On("F25"))
            plain = escapedName;
        return SensitiveNames.Contains(plain)""",
        ["LoggingMiddlewareTests.The_value_of_a_credential_is_masked"],
    ),
    Fault(
        "F50",
        REDIRECT,
        """        request.RequestUri = target;""",
        """        if (Planted.On("F50") && (int)status is 307 or 308)
            request.Options.Set(WasActedOn, true);
        request.RequestUri = target;""",
        [
            "RestClientReplayTests.A_post_that_was_only_sent_on_is_sent_again_after_a_429",
            "RestClientReplayTests.A_post_that_was_only_sent_on_is_sent_again_after_a_failed_connection",
        ],
    ),
    Fault(
        "F26",
        RPC,
        """        // First of all, because a handler that is waited for below may itself wait for an answer that cannot come.
""",
        """        if (Planted.On("F26"))
        {
            waiting.Writer.Complete();
            await dispatch.ConfigureAwait(false);
        }
""",
        ["JsonRpcConnectionEndTests.A_handler_that_waits_for_an_answer_ends_when_the_other_side_goes_away"],
    ),
    Fault(
        "F27",
        RPC,
        """                else if (_closed)""",
        """                else if (_closed && !Planted.On("F27"))""",
        ["JsonRpcConnectionEndTests.The_end_of_the_input_fails_pending_requests_before_it_waits_for_the_handlers"],
    ),
    Fault(
        "F28",
        RPC,
        """            else if (message.Kind != JsonRpcMessageKind.Ignored)""",
        """            else if (Planted.On("F28") && message.Kind == JsonRpcMessageKind.Notification)
            {
                await NotifyAsync(message, stopToken).ConfigureAwait(false);
            }
            else if (message.Kind != JsonRpcMessageKind.Ignored)""",
        ["JsonRpcConnectionOrderTests.A_notification_handler_may_wait_for_an_answer"],
    ),
    Fault(
        "F29",
        RPC,
        """                    await NotifyAsync(message, stopToken).ConfigureAwait(false);
                    continue;""",
        """                    if (Planted.On("F29"))
                        running.Add(NotifyAsync(message, stopToken));
                    else
                        await NotifyAsync(message, stopToken).ConfigureAwait(false);
                    continue;""",
        ["JsonRpcConnectionOrderTests.A_message_behind_a_notification_waits_until_its_handler_has_ended"],
    ),
    Fault(
        "F30",
        RPC,
        """                if (pending.Sender is { HasEnded: false })""",
        """                if (Planted.On("F30") || pending.Sender is { HasEnded: false })""",
        [
            "JsonRpcConnectionOrderTests.The_notifications_before_an_answer_are_handled_when_the_caller_goes_on",
            "JsonRpcConnectionOrderTests.An_answer_on_another_connection_than_the_handlers_keeps_its_place",
        ],
    ),
    Fault(
        "F31",
        RPC,
        """            scope.HasEnded = true;""",
        """            scope.HasEnded = !Planted.On("F31");""",
        ["JsonRpcConnectionOrderTests.An_answer_to_work_that_an_ended_handler_left_behind_keeps_its_place"],
    ),
    # The two halves of K9 the wrong way round: the end fails an answer that waits, a cancel leaves it.
    Fault(
        "F32",
        RPC,
        """Close(failure is null ? static pending => !pending.IsAnswered : static _ => true);""",
        """Close(failure is null != Planted.On("F32") ? static pending => !pending.IsAnswered : static _ => true);""",
        [
            "JsonRpcConnectionEndTests.An_answer_that_was_read_before_the_end_is_delivered_in_its_place",
            "JsonRpcConnectionEndTests.An_answer_that_still_waits_fails_when_the_run_is_cancelled_or_its_reader_fails",
        ],
    ),
    Fault(
        "F32",
        RPC,
        """    {
        Close(static _ => true);""",
        """    {
        Close(Planted.On("F32") ? static pending => !pending.IsAnswered : static _ => true);""",
        [
            "JsonRpcConnectionEndTests.An_answer_that_was_read_before_the_end_is_delivered_in_its_place",
            "JsonRpcConnectionEndTests.An_answer_that_still_waits_fails_when_the_run_is_cancelled_or_its_reader_fails",
        ],
    ),
    Fault(
        "F51",
        RPC,
        """            foreach (var pending in _pending.Values)
                pending.Deliver();""",
        """            foreach (var pending in Planted.On("F51") ? [] : _pending.Values)
                pending.Deliver();""",
        ["JsonRpcConnectionEndTests.Five_seconds_after_the_end_an_answer_that_a_handler_waits_for_through_other_code_is_delivered"],
    ),
    Fault(
        "F33",
        RPC,
        """        foreach (var pending in _pending.Values)
            pending.Completion.TrySetException(Disposed());""",
        """        foreach (var pending in Planted.On("F33") ? [] : _pending.Values)
            pending.Completion.TrySetException(Disposed());""",
        ["JsonRpcConnectionWriteTests.Dispose_fails_the_requests_that_wait_for_an_answer"],
    ),
    Fault(
        "F34",
        RPC,
        """await _output.WriteAsync(frame, _writing.Token)""",
        """await _output.WriteAsync(frame, Planted.On("F34") ? withdrawal : _writing.Token)""",
        [
            "JsonRpcConnectionWriteTests.A_cancelled_message_whose_turn_has_come_still_goes_out_whole",
            "JsonRpcConnectionPipeTests.A_message_cancelled_in_the_middle_of_a_full_pipe_goes_out_whole_and_one_before_its_turn_not_at_all",
        ],
    ),
    Fault(
        "F35",
        RPC,
        """if (withdrawal.IsCancellationRequested || Volatile.Read(ref _writeFailure) is not null)""",
        """if (withdrawal.IsCancellationRequested || (!Planted.On("F35") && Volatile.Read(ref _writeFailure) is not null))""",
        ["JsonRpcConnectionWriteTests.After_a_failed_message_every_later_one_and_the_run_name_the_first_failure"],
    ),
    Fault(
        "F36",
        RPC,
        """if (await writing.WaitAsync(waiting.Token).ConfigureAwait(false))""",
        """if (await writing.WaitAsync(Planted.On("F36") ? CancellationToken.None : waiting.Token).ConfigureAwait(false))""",
        ["JsonRpcConnectionWriteTests.Cancelling_the_run_does_not_wait_for_an_output_that_looks_at_no_token"],
    ),
    Fault(
        "F37",
        RPC,
        """if (answer["error"] is { } error)""",
        """if (answer["error"] is { } error && (error is JsonObject || !Planted.On("F37")))""",
        ["JsonRpcConnectionAnswerTests.An_error_that_is_no_object_fails_the_request_and_is_its_data"],
    ),
    Fault(
        "F38",
        RPC,
        """            response = FailureFrame(id, exception);""",
        """            if (Planted.On("F38"))
                Interlocked.CompareExchange(ref _writeFailure, exception, null);
            response = Planted.On("F38") ? null : FailureFrame(id, exception);""",
        ["JsonRpcConnectionWriteTests.What_cannot_be_written_as_JSON_is_answered_with_the_reason_and_is_no_failed_write"],
    ),
    Fault(
        "F39",
        MESSAGE,
        """when (exception is JsonException or InvalidOperationException)""",
        """when (exception is JsonException || (exception is InvalidOperationException && !Planted.On("F39")))""",
        ["JsonRpcConnectionAnswerTests.Text_that_is_no_text_is_answered_and_the_reading_goes_on"],
    ),
    Fault(
        "F40",
        RPC,
        """            return null; // A lone surrogate or broken UTF-8.""",
        """            if (Planted.On("F40"))
                throw;
            return null; // A lone surrogate or broken UTF-8.""",
        ["JsonRpcConnectionAnswerTests.An_error_message_that_is_no_text_counts_as_absent"],
    ),
    Fault(
        "F41",
        READER,
        """ReadLineAsync(MaxHeaderLineBytes, cancellationToken)""",
        """ReadLineAsync(Planted.On("F41") ? int.MaxValue : MaxHeaderLineBytes, cancellationToken)""",
        [
            "JsonRpcMessageReaderTests.ReadAsync_RefusesALongHeaderLineWithoutTheMemoryForIt",
            "JsonRpcMessageReaderTests.ReadAsync_TakesNoMemoryForAContentLengthAboveTheBound",
        ],
    ),
    Fault(
        "F41",
        READER,
        """            if (!tooLarge)
                _message.Write(_buffer.AsSpan(_start, take));""",
        """            if (!tooLarge || Planted.On("F41"))
                _message.Write(_buffer.AsSpan(_start, take));""",
        [
            "JsonRpcMessageReaderTests.ReadAsync_RefusesALongHeaderLineWithoutTheMemoryForIt",
            "JsonRpcMessageReaderTests.ReadAsync_TakesNoMemoryForAContentLengthAboveTheBound",
        ],
    ),
    Fault(
        "F42",
        READER,
        """if (_buffer.AsSpan(0, _end).StartsWith(ByteOrderMark))""",
        """if (!Planted.On("F42") && _buffer.AsSpan(0, _end).StartsWith(ByteOrderMark))""",
        [
            "JsonRpcConnectionTests.RunAsync_SkipsAByteOrderMarkBeforeTheFirstMessage",
            "JsonRpcMessageReaderTests.ReadAsync_SkipsOneByteOrderMarkAtTheStartAlone",
        ],
    ),
    Fault(
        "F43",
        EVENTS,
        """if (status is < 200 or > 299)""",
        """if (!Planted.On("F43") && status is (< 200 or > 299))""",
        ["RestStreamResponseSseExtensionsTests.ReadServerSentEventsAsync_RefusesAStatusThatIsNoSuccessWhenItIsCalled"],
    ),
    Fault(
        "F44",
        EVENTS,
        """if (!any)""",
        """if (!any && !Planted.On("F44"))""",
        ["ServerSentEventsSiteTests.Events_of_another_content_type_are_read_and_an_end_without_one_throws"],
    ),
    Fault(
        "F45",
        SSE,
        """            _data.Clear();
            _event = null;""",
        """            _data.Clear();
            if (Planted.On("F45"))
                _retry = null;
            _event = null;""",
        ["SseReaderTests.ReadAsync_GivesTheRetryOfABlockWithoutDataToTheNextEventAlone"],
    ),
    Fault(
        "F46",
        TRACER,
        """            if (_options.ContinuousMode)
            {""",
        """            if (Planted.On("F46") && !_options.ContinuousMode)
                continue;
            if (_options.ContinuousMode)
            {""",
        [
            "RouteTracerTests.A_trace_that_is_not_continuous_ends_when_the_destination_has_answered",
            "RouteTracerTests.A_trace_that_is_not_continuous_waits_for_every_hop_before_the_destination",
            "RouteTracerTests.Without_an_answer_of_the_destination_each_hop_is_probed_at_every_interval_until_the_stop",
        ],
    ),
    Fault(
        "F47",
        LOCK,
        """        _ = _closing.CancelAsync();""",
        """        if (Planted.On("F47"))
            _turn.Dispose();
        else
            _ = _closing.CancelAsync();""",
        [
            "PingerTests.A_call_that_waits_when_the_pinger_is_disposed_ends",
            "ProxyRotationTests.Calls_that_wait_when_the_service_is_disposed_end",
        ],
    ),
    Fault(
        "F48",
        PROXIES,
        """call.Requests.GetValueOrDefault(name) < MostRequestsOfACall""",
        """(Planted.On("F48") || call.Requests.GetValueOrDefault(name) < MostRequestsOfACall)""",
        [
            "ProxyRotationTests.A_call_that_finds_no_proxy_pings_each_one_once_and_fails",
            "ProxyRotationTests.A_provider_that_never_gives_the_same_proxy_twice_is_asked_ten_times",
            "ProxyRotationTests.What_one_call_has_tried_the_next_one_tries_again",
        ],
    ),
    Fault(
        "F48",
        PROXIES,
        """                {
                    call.Finished.Add(providerName);
                    continue;""",
        """                {
                    if (!Planted.On("F48"))
                        call.Finished.Add(providerName);
                    continue;""",
        [
            "ProxyRotationTests.A_call_that_finds_no_proxy_pings_each_one_once_and_fails",
            "ProxyRotationTests.A_provider_that_never_gives_the_same_proxy_twice_is_asked_ten_times",
            "ProxyRotationTests.What_one_call_has_tried_the_next_one_tries_again",
        ],
    ),
    Fault(
        "F49",
        PROXY,
        """name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)""",
        """(!Planted.On("F49") && name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))""",
        [
            "ProxyModelTests.A_parsed_proxy_becomes_a_web_proxy_and_its_text_reads_back",
            "ProxyModelTests.Names_of_this_machine_and_an_address_with_a_dot_behind_are_private",
            "ProxyRotationTests.A_proxy_with_an_IPv6_host_is_handed_out",
            "ProxyRotationTests.A_proxy_with_an_impossible_port_is_dropped",
            "ProxyRotationTests.ProxyScrape_is_asked_for_http_proxies_alone",
        ],
    ),
    Fault(
        "F49",
        PROXY,
        """Host.Contains(':') && !Host.StartsWith('[')""",
        """!Planted.On("F49") && Host.Contains(':') && !Host.StartsWith('[')""",
        [
            "ProxyModelTests.A_parsed_proxy_becomes_a_web_proxy_and_its_text_reads_back",
            "ProxyModelTests.Names_of_this_machine_and_an_address_with_a_dot_behind_are_private",
            "ProxyRotationTests.A_proxy_with_an_IPv6_host_is_handed_out",
            "ProxyRotationTests.A_proxy_with_an_impossible_port_is_dropped",
            "ProxyRotationTests.ProxyScrape_is_asked_for_http_proxies_alone",
        ],
    ),
    Fault(
        "F49",
        PROXIES,
        """p.Port is >= 1 and <= 65535""",
        """(Planted.On("F49") || p.Port is >= 1 and <= 65535)""",
        [
            "ProxyModelTests.A_parsed_proxy_becomes_a_web_proxy_and_its_text_reads_back",
            "ProxyModelTests.Names_of_this_machine_and_an_address_with_a_dot_behind_are_private",
            "ProxyRotationTests.A_proxy_with_an_IPv6_host_is_handed_out",
            "ProxyRotationTests.A_proxy_with_an_impossible_port_is_dropped",
            "ProxyRotationTests.ProxyScrape_is_asked_for_http_proxies_alone",
        ],
    ),
    Fault(
        "F49",
        "ProxyProviders/ProxyScrapeProvider.cs",
        """    internal const string ApiUrl =
        "https://api.proxyscrape.com/v2/?request=displayproxies&protocol=http&""",
        """    internal static readonly string ApiUrl =
        "https://api.proxyscrape.com/v2/?request=displayproxies&protocol="
        + (Planted.On("F49") ? "all" : "http")
        + "&""",
        [
            "ProxyModelTests.A_parsed_proxy_becomes_a_web_proxy_and_its_text_reads_back",
            "ProxyModelTests.Names_of_this_machine_and_an_address_with_a_dot_behind_are_private",
            "ProxyRotationTests.A_proxy_with_an_IPv6_host_is_handed_out",
            "ProxyRotationTests.A_proxy_with_an_impossible_port_is_dropped",
            "ProxyRotationTests.ProxyScrape_is_asked_for_http_proxies_alone",
        ],
    ),
]


def stop(message, code=2):
    print(message, file=sys.stderr)
    sys.exit(code)


def read(path):
    return (ROOT / path).read_bytes().decode("utf-8")


def write(path, text):
    (ROOT / path).write_bytes(text.encode("utf-8"))


def put_back():
    """Gives every file its own text again, unless somebody has changed the planted one since."""
    if not KEPT.exists():
        return
    changed = []
    for path, (own, planted) in json.loads(KEPT.read_text(encoding="utf-8")).items():
        there = read(path) if (ROOT / path).exists() else None
        if there == own:
            continue
        if there != planted:
            changed.append(path)
        elif own is None:
            (ROOT / path).unlink()
        else:
            write(path, own)
    if changed:
        stop(f"changed while a fault was planted in them; mend them by hand, then delete {KEPT}: {', '.join(changed)}", 1)
    KEPT.unlink()


def plant(faults):
    """The own and the planted text of each file, by its path."""
    texts, bad = {}, []
    places = {}
    for fault in faults:
        path = MODULE + fault.file
        own = read(path)
        crlf = "\r\n" in own
        text, new = (one.replace("\n", "\r\n") if crlf else one for one in (fault.text, fault.replacement))
        if own.count(text) != 1:
            bad.append(f"{fault.id}: its text stands {own.count(text)} times in {path}")
            continue
        if f'Planted.On("{fault.id}")' not in new:
            bad.append(f"{fault.id}: its replacement does not ask Planted.On(\"{fault.id}\")")
        places.setdefault(path, []).append((own.index(text), text, new, fault.id))
    for path, found in places.items():
        own = planted = read(path)
        end = len(own)
        for start, text, new, fault in sorted(found, reverse=True):
            if start + len(text) > end:
                bad.append(f"{fault}: its text overlaps with that of another fault in {path}")
            planted = planted[:start] + new + planted[start + len(text):]
            end = start
        texts[path] = (own, planted)
    if bad:
        stop("\n".join(bad), 1)
    texts[SWITCH] = (None, SWITCH_TEXT)
    return texts


def run_host(name, tests, fault):
    """Runs the tests, a fault switched on or none, and gives how each row of each ended."""
    journal = OUT / f"{name}.journal"
    journal.unlink(missing_ok=True)
    arguments = [part for test in tests for part in ("--filter", f".{test}")]
    environment = dict(os.environ, DARKRAISE_PLANTED=fault or "")
    with open(OUT / f"{name}.log", "wb") as log:
        command = ["dotnet", str(HOST), *arguments, "--journal", str(journal)]
        try:
            code = subprocess.run(command, cwd=ROOT, env=environment, stdout=log, stderr=log, timeout=150).returncode
        except subprocess.TimeoutExpired:
            code = "no end after 150 s"
    ended = {test: [] for test in tests}
    if journal.exists():
        for line in journal.read_text(encoding="utf-8", errors="replace").split("\n"):
            cells = line.split("\t")
            if cells[0] == "end":
                test = ".".join(cells[1].split("[")[0].split(".")[-2:])
                if test in ended:
                    ended[test].append(cells[2])
    return code, ended


def judge(wanted):
    """Inside the queue: the runs. `wanted` is [[fault, [tests]], …]."""
    bad = []
    everything = sorted({test for _, tests in wanted for test in tests})
    code, ended = run_host("none", everything, None)
    for test in everything:
        if not ended[test] or set(ended[test]) != {"Passed"}:
            bad.append(f"no fault: {test} is not green: {sorted(set(ended[test])) or 'it did not run'}")
    if code != 0 and not bad:
        bad.append(f"no fault: the tests ended with {code} (artifacts/planted/none.log)")
    if bad:
        print("\n".join(bad))
        return 1

    def one(entry):
        fault, tests = entry
        started = time.monotonic()
        code, ended = run_host(fault, tests, fault)
        found = [f"{fault}: {test} stays green" for test in tests if "Failed" not in ended[test]]
        if code != 1 and not found:
            found.append(f"{fault}: the tests ended with {code} and not with 1 (artifacts/planted/{fault}.log)")
        return fault, found, time.monotonic() - started

    with concurrent.futures.ThreadPoolExecutor(AT_A_TIME) as pool:
        for fault, found, seconds in pool.map(one, wanted):
            print("\n".join(found) if found else f"{fault}: found, {seconds:.0f} s", flush=True)
            bad += found
    return 1 if bad else 0


def pick(arguments):
    known = {fault.id for fault in FAULTS}
    if not arguments:
        return known
    if arguments[0] == "--phase":
        if len(arguments) != 2 or not arguments[1].isdigit():
            stop(__doc__)
        rows = re.findall(r"^\| (F\d+) \|.*\| (\d+) \|\s*$", (HERE / "planted.md").read_text(encoding="utf-8"), re.M)
        ids = {fault for fault, phase in rows if phase == arguments[1]}
        if not ids:
            stop(f"planted.md gives phase {arguments[1]} no fault")
    else:
        ids = set(arguments)
    if ids - known:
        stop(f"no entry for {', '.join(sorted(ids - known))}")
    return ids


def queued(name, command, environment=None):
    """Runs a command that waits for its turn, again while the PC stays busy; its output goes to a log and is given back."""
    for _ in range(4):
        with open(OUT / f"{name}.log", "wb") as log:
            code = subprocess.run(command, cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, env=environment).returncode
        if code != 75:
            break
    return code, (OUT / f"{name}.log").read_text(encoding="utf-8", errors="replace")


def shell():
    """The bash that runs the repository's scripts. On Windows it is that of Git: another one on the path belongs to WSL."""
    if os.name != "nt":
        return "bash"
    git = pathlib.Path(subprocess.run(["git", "--exec-path"], capture_output=True, text=True, check=True).stdout.strip())
    return str(next(parent / "bin/bash.exe" for parent in git.parents if (parent / "bin/bash.exe").exists()))


def main():
    arguments = sys.argv[1:]
    if arguments[:1] == ["--inside"]:
        return judge(json.loads((OUT / "wanted.json").read_text(encoding="utf-8")))
    ids = pick(arguments)
    OUT.mkdir(parents=True, exist_ok=True)
    if KEPT.exists():
        print("the last run was killed: its files are put back first")
        put_back()
    faults = [fault for fault in FAULTS if fault.id in ids]
    texts = plant(faults)
    changed = subprocess.run(
        ["git", "status", "--porcelain", "--", *texts], cwd=ROOT, capture_output=True, text=True, check=True
    ).stdout
    if changed:
        stop(f"commit these first, or put them back:\n{changed}")
    wanted = {fault.id: fault.tests for fault in faults}
    for fault in faults:
        if fault.tests != wanted[fault.id] or not fault.tests:
            stop(f"{fault.id}: its entries name no tests, or not the same", 1)
    (OUT / "wanted.json").write_text(json.dumps(list(wanted.items())), encoding="utf-8")

    bash, started = shell(), time.monotonic()
    for sign in (signal.SIGINT, signal.SIGTERM):
        signal.signal(sign, lambda *_: sys.exit(130))
    KEPT.write_text(json.dumps(texts), encoding="utf-8")
    try:
        for path, (_, planted) in texts.items():
            write(path, planted)
        code, said = queued("build", [bash, "tools/net-check.sh", "--list"])
        if code != 0:
            print(said[-6000:])
            print("the planted module does not compile")
            return 1
        print(f"{len(wanted)} faults in one build after {time.monotonic() - started:.0f} s")
        # The program is built, so its sources can go back before the runs.
    finally:
        put_back()
    command = [bash, "tools/dq/dq", "--limit", "900", sys.executable, str(pathlib.Path(__file__).resolve()), "--inside"]
    if os.name != "nt":
        command = command[4:]
    else:
        command[1:2] = ["-c", 'exec tools/dq/dq "$@"', "dq"]
    code, said = queued("runs", command)
    print(said.strip())
    print(f"{'every fault was found' if code == 0 else 'NOT every fault was found'} after {time.monotonic() - started:.0f} s")
    return 0 if code == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
