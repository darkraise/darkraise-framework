using Darkraise.Net.Http;

namespace Darkraise.Net.Sse;

/// <summary>Reads server-sent events from a response opened with <see cref="RestClient.OpenResponseAsync"/>.</summary>
public static class RestStreamResponseSseExtensions
{
    /// <summary>Reads the response body as an event stream. The caller still disposes the response.</summary>
    /// <param name="response">The open response.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The events in stream order.</returns>
    public static IAsyncEnumerable<ServerSentEvent> ReadServerSentEventsAsync(
        this RestStreamResponse response,
        CancellationToken cancellationToken = default
    ) => ReadServerSentEventsAsync(response, SseReader.DefaultMaxLineBytes, cancellationToken);

    /// <summary>Reads the response body as an event stream. The caller still disposes the response.</summary>
    /// <param name="response">The open response.</param>
    /// <param name="maxLineBytes">The bound on the bytes of one line; see <see cref="SseReader.ReadAsync(Stream, int, CancellationToken)"/>.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The events in stream order.</returns>
    public static IAsyncEnumerable<ServerSentEvent> ReadServerSentEventsAsync(
        this RestStreamResponse response,
        int maxLineBytes,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(response);
        return SseReader.ReadAsync(response.Content, maxLineBytes, cancellationToken);
    }
}
