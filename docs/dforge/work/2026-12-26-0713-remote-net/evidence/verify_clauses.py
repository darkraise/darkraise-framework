"""Clauses that no fault of planted.md stands for, broken one at a time as planted.py does: those that the reviewers of Verify chose (R)
and one for each test that Verify wrote for code that was right already (V). A1 of the plan; docs in planted.py.

    python docs/dforge/work/2026-12-26-0713-remote-net/evidence/verify_clauses.py [R1 V3 ...]
"""

import re
import sys

import planted
from planted import CLIENT, EVENTS, LOCK, MESSAGE, PROXIES, PROXY, READER, REDIRECT, RETRY, RPC, SSE, TRACER, Fault  # noqa: F401

DNS = "DnsHelper.cs"
MCP = "Mcp/McpServer.cs"
TYPES = "Mcp/McpTypes.cs"
PIPE = "Http/Middleware/MiddlewarePipeline.cs"


def on(id, text):
    return text.replace("ON", f'Planted.On("{id}")')


def clause(id, file, text, replacement, *tests):
    return Fault(id, file, text, on(id, replacement), list(tests))


planted.FAULTS = [
    clause("R1", CLIENT, "httpRequest.Options.Set(RedirectHandler.CredentialHeaders, credentials);",
           "httpRequest.Options.Set(RedirectHandler.CredentialHeaders, ON && request.Authenticator is not null ? [] : credentials);",
           "RestClientRedirectTests.A_key_of_the_requests_own_authenticator_stays_with_its_origin"),
    clause("R2", CLIENT, '''TrimStart().StartsWith("multipart/",''', '''TrimStart().StartsWith(ON ? "multipart/form-data" : "multipart/",''',
           "RestClientHeaderTests.A_type_of_parts_that_dotnet_cannot_read_keeps_its_boundary"),
    clause("R3", CLIENT, '''!resource.StartsWith("http://", StringComparison.OrdinalIgnoreCase)''',
           '''!resource.StartsWith("http://", ON ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)''',
           "RestClientUrlTests.Only_a_resource_with_an_http_scheme_is_a_url_of_its_own"),
    clause("R4", CLIENT, "{ Timeout = Timeout.InfiniteTimeSpan };", "{ Timeout = ON ? _timeout : Timeout.InfiniteTimeSpan };",
           "RestClientDeadlineSiteTests.The_clients_timeout_cuts_no_longer_one_on_the_real_clock_either"),
    clause("R5", CLIENT, "await Middleware.ProcessRequestAsync(httpRequest).ConfigureAwait(false);",
           "await Middleware.ProcessRequestAsync(httpRequest).ConfigureAwait(ON);",
           "LibraryAwaitTests.RestClient_posts_nothing_whatever_part_of_a_call_waits"),
    clause("R6", RETRY, "                response.Dispose();\n            }\n\n            await Task.Delay",
           "                if (!ON)\n                    response.Dispose();\n            }\n\n            await Task.Delay",
           "RetryWaitTests.The_answer_of_a_failed_attempt_is_let_go_before_the_wait"),
    clause("R7", READER, "input.ReadAsync(buffer, cancellationToken).AsTask().WaitAsync(cancellationToken)",
           "input.ReadAsync(buffer, cancellationToken).AsTask().WaitAsync(ON ? CancellationToken.None : cancellationToken)",
           "JsonRpcConnectionEndTests.Cancelling_the_run_ends_a_read_of_an_input_that_looks_at_no_token"),
    clause("R8", RPC, "        if (failure is not null)\n            await stop.CancelAsync()",
           "        if (failure is not null && !ON)\n            await stop.CancelAsync()",
           "JsonRpcConnectionEndTests.A_malformed_header_cancels_the_handlers_that_run"),
    clause("R9", RPC, "                if (stopToken.IsCancellationRequested)\n                    break;",
           "                if (!ON && stopToken.IsCancellationRequested)\n                    break;",
           "JsonRpcConnectionEndTests.Messages_that_wait_are_dropped_when_the_run_is_cancelled"),
    clause("R10", TRACER, "        source?.Cancel();\n        source?.Dispose();", "        if (!ON)\n            source?.Cancel();\n        source?.Dispose();",
           "RouteTracerRunTests.A_running_trace_ends_with_its_tracer_and_with_the_token_of_its_start"),
    clause("R11", TRACER, "CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)",
           "CancellationTokenSource.CreateLinkedTokenSource(ON ? CancellationToken.None : cancellationToken)",
           "RouteTracerRunTests.A_running_trace_ends_with_its_tracer_and_with_the_token_of_its_start"),
    clause("R12", DNS, "lookup.Addresses(hostname, cancellationToken)", "lookup.Addresses(hostname, ON ? CancellationToken.None : cancellationToken)",
           "DnsHelperTests.The_token_reaches_the_lookup_of_a_host_name"),
    clause("R13", SSE, "if (_data.Length + valueBytes.Length + 1 > maxDataChars)", "if (!ON && _data.Length + valueBytes.Length + 1 > maxDataChars)",
           "SseReaderTests.ReadAsync_RejectsAnEventWhoseDataIsLongerThanItsBound"),
    clause("R14", MCP, "await connection.RunAsync(cancellationToken).ConfigureAwait(false);",
           "await connection.RunAsync(ON ? CancellationToken.None : cancellationToken).ConfigureAwait(false);",
           "McpServerProgressTests.A_host_stops_a_server_that_nobody_asks_with_its_token"),
    clause("V1", RETRY, "|| maxDelay > LongestWait)", "|| (!ON && maxDelay > LongestWait))",
           "RetryWaitTests.No_wait_is_longer_than_a_timer_can_hold"),
    clause("V2", RPC, "        Close(static _ => true);\n        await _writing.CancelAsync()",
           "        Close(static _ => true);\n        if (!ON)\n            await _writing.CancelAsync()",
           "JsonRpcConnectionWriteTests.Nothing_goes_out_once_a_cancelled_run_has_ended"),
    clause("V3", RPC, "        foreach (var pending in _pending.Values)\n            pending.Completion.TrySetException(Disposed());",
           "        foreach (var pending in _pending.Values.Where(one => !ON || !one.IsAnswered))\n            pending.Completion.TrySetException(Disposed());",
           "JsonRpcConnectionEndTests.Dispose_fails_a_request_whose_answer_waits"),
    clause("V4", RPC, "            _ = ObserveAsync(request.Cancellation.CancelAsync());",
           "            _ = ON ? request.Cancellation.CancelAsync() : ObserveAsync(request.Cancellation.CancelAsync());",
           "JsonRpcConnectionOrderTests.What_a_callback_on_a_cancelled_requests_token_throws_is_observed"),
    clause("V5", RPC, "            if (_isAnswered)\n                return false;", "            if (!ON && _isAnswered)\n                return false;",
           "JsonRpcConnectionOrderTests.The_first_of_two_answers_counts"),
    clause("V6", RPC, "            await _output.FlushAsync(_writing.Token)", "            if (!ON)\n                await _output.FlushAsync(_writing.Token)",
           "JsonRpcConnectionWriteTests.Every_message_is_flushed"),
    clause("V7", PROXIES, "when (!cancellationToken.IsCancellationRequested)", "when (ON || !cancellationToken.IsCancellationRequested)",
           "ProxyRotationTests.A_cancelled_call_passes_no_provider_over"),
    clause("V8", TYPES, "internal void Complete() => _completed = true;", "internal void Complete() => _completed = !ON;",
           "McpServerProgressTests.Progress_of_a_call_that_has_finished_is_not_sent"),
    clause("V9", EVENTS, "SseReader.ReadAsync(response.Content, maxLineBytes, cancellationToken)",
           "SseReader.ReadAsync(response.Content, maxLineBytes, ON ? CancellationToken.None : cancellationToken)",
           "ServerSentEventsSiteTests.A_quiet_stream_ends_with_the_callers_token"),
    clause("V10", TRACER, "Task.WhenAll(run.Namings).WaitAsync(cancellationToken)",
           "Task.WhenAll(run.Namings).WaitAsync(ON ? CancellationToken.None : cancellationToken)",
           "RouteTracerRunTests.A_stop_does_not_wait_for_a_name"),
    clause("V11", TRACER, "(IsRunning || (wasRunning && HasEndedByItself))", "(IsRunning || (!ON && wasRunning && HasEndedByItself))",
           "RouteTracerRunTests.A_trace_that_ends_during_a_report_is_reported_once_more"),
    clause("V12", TRACER, "(IsRunning || (wasRunning && HasEndedByItself))", "(IsRunning || (wasRunning && (ON || HasEndedByItself)))",
           "RouteTracerRunTests.A_trace_that_is_ended_during_a_report_is_not_reported_again"),
]

if __name__ == "__main__":
    if sys.argv[1:] == ["--check"]:
        for fault in planted.FAULTS:
            found = planted.read(planted.MODULE + fault.file).replace("\r\n", "\n").count(fault.text)
            if found != 1:
                print(fault.id, fault.file, found)
        sys.exit()
    if any(not re.fullmatch(r"[RV]\d+", one) for one in sys.argv[1:]):
        sys.exit(__doc__)
    sys.exit(planted.main())
