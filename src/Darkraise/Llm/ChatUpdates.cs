namespace Darkraise.Llm;

/// <summary>Makes the whole answer from a stream.</summary>
internal static class ChatUpdates
{
    /// <summary>Reads a stream to its end and gives its response, so that <c>CompleteAsync</c> is made from <c>StreamAsync</c>.</summary>
    /// <param name="updates">The stream.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The response of the last update.</returns>
    /// <exception cref="InvalidOperationException">The stream ended without a response, which no client's may.</exception>
    internal static async Task<ChatResponse> ReadResponseAsync(
        IAsyncEnumerable<ChatUpdate> updates,
        CancellationToken cancellationToken
    )
    {
        ChatResponse? response = null;
        await foreach (var update in updates.WithCancellation(cancellationToken).ConfigureAwait(false))
            response = update.Response ?? response;
        return response ?? throw new InvalidOperationException("The stream of the chat client ended without a response.");
    }
}
