using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using Darkraise.Net.Http;

namespace Darkraise.Net.Sse;

/// <summary>Reads server-sent events from a response opened with <see cref="RestClient.OpenResponseAsync"/>.</summary>
/// <remarks>
/// <para>
/// The status is checked when the method is called, so an error page is not read as a stream without events. A type other
/// than <c>text/event-stream</c> is read all the same, because servers send events under <c>text/plain</c> and
/// <c>application/json</c>; when such a stream ends without one event, the read throws. A response that names no type, and a
/// 204, may end without one. A caller who wants whatever the body holds reads it with
/// <see cref="SseReader.ReadAsync(Stream, CancellationToken)"/> over <see cref="RestStreamResponse.Content"/>.
/// </para>
/// <para>
/// <see cref="RestClientOptions.Timeout"/>, 30 seconds unless set, bounds each read, so it cuts a stream that is quiet for
/// longer. A request whose own timeout is <see cref="Timeout.InfiniteTimeSpan"/> has no such bound.
/// </para>
/// <para>
/// A stream may end or break off at any time. The caller comes back with the last id, after the pause that the server asked
/// for, and stays away after a 204, by which a server says that there is no more to come. An id that is not ASCII cannot be sent
/// back, so the stream begins anew then:
/// </para>
/// <code>
/// string? lastId = null;
/// var pause = TimeSpan.FromSeconds(3);
/// while (true)
/// {
///     try
///     {
///         var request = client.Get(url).WithTimeout(Timeout.InfiniteTimeSpan);
///         if (!string.IsNullOrEmpty(lastId) &amp;&amp; Ascii.IsValid(lastId)) // .NET sends no header with another character.
///             request.AddHeader("Last-Event-ID", lastId);
///         await using var response = await client.OpenResponseAsync(request.Build(), cancellationToken);
///         if (response.StatusCode == HttpStatusCode.NoContent)
///             return;
///         await foreach (var item in response.ReadServerSentEventsAsync(cancellationToken))
///         {
///             lastId = item.Id ?? lastId;
///             if (item.Retry is { } milliseconds)
///                 pause = TimeSpan.FromMilliseconds(milliseconds);
///             show(item);
///         }
///     }
///     catch (IOException) { } // The stream broke off.
///     catch (HttpRequestException failure) when (failure.StatusCode is null) { } // The server cannot be reached.
///     await Task.Delay(pause, cancellationToken);
/// }
/// </code>
/// </remarks>
public static class RestStreamResponseSseExtensions
{
    private const string EventStreamType = "text/event-stream";

    /// <summary>
    /// Reads the response body as an event stream. The caller still disposes the response, also when its status is refused;
    /// its body is unread then.
    /// </summary>
    /// <param name="response">The open response.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The events in stream order.</returns>
    /// <exception cref="HttpRequestException">
    /// The status is outside 200 to 299, and is the exception's <see cref="HttpRequestException.StatusCode"/>; the call itself
    /// throws. Or the response names a content type other than <c>text/event-stream</c> and has ended without an event, and
    /// <see cref="HttpRequestException.HttpRequestError"/> is <see cref="HttpRequestError.InvalidResponse"/>.
    /// </exception>
    public static IAsyncEnumerable<ServerSentEvent> ReadServerSentEventsAsync(
        this RestStreamResponse response,
        CancellationToken cancellationToken = default
    ) => ReadServerSentEventsAsync(response, SseReader.DefaultMaxLineBytes, cancellationToken);

    /// <summary>
    /// Reads the response body as an event stream. The caller still disposes the response, also when its status is refused;
    /// its body is unread then.
    /// </summary>
    /// <param name="response">The open response.</param>
    /// <param name="maxLineBytes">The bound on the bytes of one line; see <see cref="SseReader.ReadAsync(Stream, int, CancellationToken)"/>.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The events in stream order.</returns>
    /// <exception cref="HttpRequestException">
    /// The status is outside 200 to 299, and is the exception's <see cref="HttpRequestException.StatusCode"/>; the call itself
    /// throws. Or the response names a content type other than <c>text/event-stream</c> and has ended without an event, and
    /// <see cref="HttpRequestException.HttpRequestError"/> is <see cref="HttpRequestError.InvalidResponse"/>.
    /// </exception>
    public static IAsyncEnumerable<ServerSentEvent> ReadServerSentEventsAsync(
        this RestStreamResponse response,
        int maxLineBytes,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineBytes);

        var status = (int)response.StatusCode;
        if (status is < 200 or > 299)
        {
            throw new HttpRequestException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server answered with the status {status}, not with an event stream."
                ),
                inner: null,
                response.StatusCode
            );
        }

        var events = SseReader.ReadAsync(response.Content, maxLineBytes, cancellationToken);
        return
            response.StatusCode == HttpStatusCode.NoContent
            || TypeOf(response) is not { } type
            || type.Equals(EventStreamType, StringComparison.OrdinalIgnoreCase)
            ? events
            : ReadOtherTypeAsync(events, type, response.StatusCode, cancellationToken);
    }

    /// <summary>The type that the response names, also when .NET cannot read it, as "text/html;", or null when it names none.</summary>
    private static string? TypeOf(RestStreamResponse response) =>
        response.ContentType
        ?? (
            response.Headers.TryGetValue("Content-Type", out var values)
            && values is [var text, ..]
            && text.Split(';')[0].Trim() is { Length: > 0 } named
                ? named
                : null
        );

    private static async IAsyncEnumerable<ServerSentEvent> ReadOtherTypeAsync(
        IAsyncEnumerable<ServerSentEvent> events,
        string type,
        HttpStatusCode status,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var any = false;
        await foreach (var item in events.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            any = true;
            yield return item;
        }
        if (!any)
        {
            throw new HttpRequestException(
                HttpRequestError.InvalidResponse,
                $"The server answered with the content type '{type}', not with '{EventStreamType}', and without an event.",
                inner: null,
                status
            );
        }
    }
}
