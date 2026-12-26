using System.Globalization;
using Darkraise.Net.Http;

namespace Darkraise.Net.Sse;

/// <summary>Reads server-sent events from a response opened with <see cref="RestClient.OpenResponseAsync"/>.</summary>
/// <remarks>
/// The response is checked when the method is called, so an error page is not read as a stream without events. A caller
/// who wants whatever the body holds reads it with <see cref="SseReader.ReadAsync(Stream, CancellationToken)"/> over
/// <see cref="RestStreamResponse.Content"/>.
/// </remarks>
public static class RestStreamResponseSseExtensions
{
    private const string EventStreamType = "text/event-stream";

    /// <summary>
    /// Reads the response body as an event stream. The caller still disposes the response, also when it is refused; its
    /// body is unread then.
    /// </summary>
    /// <param name="response">The open response.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The events in stream order.</returns>
    /// <exception cref="HttpRequestException">
    /// The status is outside 200 to 299, and is the exception's <see cref="HttpRequestException.StatusCode"/>; or the
    /// response names a content type other than <c>text/event-stream</c>, and
    /// <see cref="HttpRequestException.HttpRequestError"/> is <see cref="HttpRequestError.InvalidResponse"/>.
    /// </exception>
    public static IAsyncEnumerable<ServerSentEvent> ReadServerSentEventsAsync(
        this RestStreamResponse response,
        CancellationToken cancellationToken = default
    ) => ReadServerSentEventsAsync(response, SseReader.DefaultMaxLineBytes, cancellationToken);

    /// <summary>
    /// Reads the response body as an event stream. The caller still disposes the response, also when it is refused; its
    /// body is unread then.
    /// </summary>
    /// <param name="response">The open response.</param>
    /// <param name="maxLineBytes">The bound on the bytes of one line; see <see cref="SseReader.ReadAsync(Stream, int, CancellationToken)"/>.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The events in stream order.</returns>
    /// <exception cref="HttpRequestException">
    /// The status is outside 200 to 299, and is the exception's <see cref="HttpRequestException.StatusCode"/>; or the
    /// response names a content type other than <c>text/event-stream</c>, and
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
        if (response.ContentType is { } type && !type.Equals(EventStreamType, StringComparison.OrdinalIgnoreCase))
        {
            throw new HttpRequestException(
                HttpRequestError.InvalidResponse,
                $"The server answered with the content type '{type}', not with '{EventStreamType}'.",
                inner: null,
                response.StatusCode
            );
        }
        return SseReader.ReadAsync(response.Content, maxLineBytes, cancellationToken);
    }
}
