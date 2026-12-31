namespace Darkraise.Llm;

/// <summary>A language model that answers a conversation: a hosted provider, a server on this machine or the local engine.</summary>
/// <remarks>
/// Every failure is in the answer's <see cref="ChatResponse.Error"/>. Only the caller's own cancellation, a disposed client and a
/// request that is wrong in itself (<see cref="ArgumentException"/>) are thrown. A client can be used by several threads.
/// </remarks>
public interface IChatClient : IDisposable
{
    /// <summary>The short name of the provider, such as <c>anthropic</c>, for logs.</summary>
    string Provider { get; }

    /// <summary>The model of a request that names none.</summary>
    string Model { get; }

    /// <summary>Gets the whole answer.</summary>
    Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the answer piece by piece. The last update, and only that one, has a <see cref="ChatUpdate.Response"/>; it is there
    /// after a failure too, unless the caller cancelled. Leaving the loop early ends the request.
    /// </summary>
    IAsyncEnumerable<ChatUpdate> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default);
}
