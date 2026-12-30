namespace Darkraise.Net.Sse;

/// <summary>
/// One event of a <c>text/event-stream</c> response, as dispatched by the WHATWG event-stream parser.
/// </summary>
/// <param name="Event">The event type; <c>message</c> when the block carried no <c>event</c> field.</param>
/// <param name="Data">The data lines joined with a line feed. A sentinel such as <c>[DONE]</c> is ordinary data.</param>
/// <param name="Id">
/// The last event id seen so far. It carries over to later events that have no <c>id</c> field, as the standard requires,
/// and is <see langword="null"/> until the stream sets one.
/// </param>
/// <param name="Retry">
/// The reconnection time in milliseconds when this event's block, or one without data between it and the event before,
/// carried a valid <c>retry</c> field; the last such field counts. One that no event follows is not seen.
/// </param>
public sealed record ServerSentEvent(string Event, string Data, string? Id = null, int? Retry = null)
{
    /// <summary>The event type used when a block has no <c>event</c> field.</summary>
    public const string DefaultEvent = "message";
}
