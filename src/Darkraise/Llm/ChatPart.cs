namespace Darkraise.Llm;

/// <summary>One part of a message. The kinds are fixed: every provider has to know each of them.</summary>
public abstract record ChatPart
{
    private protected ChatPart() { }
}

/// <summary>Text.</summary>
public sealed record TextPart(string Text) : ChatPart;

/// <summary>What the model showed of its reasoning. It is for people: a provider gets its own reasoning back through <see cref="ChatMessage.Native"/>.</summary>
public sealed record ReasoningPart(string Text) : ChatPart;

/// <summary>A picture, a document or another file: its bytes, or an address from which the provider fetches it.</summary>
public sealed record FilePart : ChatPart
{
    /// <summary>A file that is sent with the request.</summary>
    /// <param name="data">The whole file.</param>
    /// <param name="mediaType">Such as <c>image/png</c> or <c>application/pdf</c>.</param>
    public FilePart(ReadOnlyMemory<byte> data, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(mediaType);
        (Data, MediaType) = (data, mediaType);
    }

    /// <summary>A file that the provider fetches. The client never does.</summary>
    /// <param name="address">Its address.</param>
    /// <param name="mediaType">Such as <c>image/png</c> or <c>application/pdf</c>.</param>
    public FilePart(Uri address, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(mediaType);
        (Address, MediaType) = (address, mediaType);
    }

    /// <summary>The bytes; empty when <see cref="Address"/> is set.</summary>
    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>The address, or null.</summary>
    public Uri? Address { get; }

    /// <summary>The media type.</summary>
    public string MediaType { get; }

    /// <summary>The name shown to the model, or null.</summary>
    public string? FileName { get; init; }
}

/// <summary>A call the model wants made.</summary>
/// <param name="Id">Links the call to its <see cref="ToolResultPart"/>.</param>
/// <param name="Name">The tool.</param>
/// <param name="Arguments">The arguments as JSON text. It comes from a model, so it may be no JSON at all.</param>
public sealed record ToolCallPart(string Id, string Name, string Arguments) : ChatPart;

/// <summary>What a tool gave for one call.</summary>
public sealed record ToolResultPart(string CallId, string Name, ToolOutput Output) : ChatPart;

/// <summary>
/// A part that the program writes in a provider's own JSON, for content that has no type here. One that is sent to another provider
/// fails the request. A client never makes one: what it does not know in an answer is in <see cref="ChatMessage.Native"/>.
/// </summary>
public sealed record ProviderPart(ProviderContent Content) : ChatPart;
