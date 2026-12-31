namespace Darkraise.Llm;

/// <summary>One message of a conversation.</summary>
public sealed record ChatMessage(ChatRole Role, IReadOnlyList<ChatPart> Parts)
{
    /// <summary>The parts. A copy with other parts (<c>with</c>) has no <see cref="Native"/>, so a changed message is sent as it was changed.</summary>
    public IReadOnlyList<ChatPart> Parts
    {
        get;
        init
        {
            field = value;
            Native = null;
        }
    } = Parts;

    /// <summary>
    /// The message as its provider sent it, or null. The same provider gets this back unchanged in place of
    /// <see cref="Parts"/>, because signatures and encrypted reasoning are valid only so; another provider gets the parts.
    /// </summary>
    public ProviderContent? Native { get; init; }

    /// <summary>The text parts, joined.</summary>
    public string Text => string.Concat(Parts.OfType<TextPart>().Select(part => part.Text));

    /// <summary>A message of the user with one text.</summary>
    public static ChatMessage User(string text) => new(ChatRole.User, [new TextPart(text)]);

    /// <summary>A message of the user with texts, pictures and documents.</summary>
    public static ChatMessage User(params IReadOnlyList<ChatPart> parts) => new(ChatRole.User, parts);

    /// <summary>A message of the model that the program wrote itself, such as an example.</summary>
    public static ChatMessage Assistant(string text) => new(ChatRole.Assistant, [new TextPart(text)]);

    /// <summary>The answer to a message with tool calls: one result for each call, in the order of the calls.</summary>
    public static ChatMessage ToolResults(params IReadOnlyList<ToolResultPart> results) => new(ChatRole.Tool, results);
}
