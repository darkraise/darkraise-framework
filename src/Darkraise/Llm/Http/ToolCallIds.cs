using System.Globalization;

namespace Darkraise.Llm.Http;

/// <summary>
/// Gives the tool calls of a conversation ids that every provider takes. A conversation can come from another provider, whose ids
/// have another form, or from a local model that uses the same id in every turn.
/// </summary>
internal static class ToolCallIds
{
    /// <summary>Chooses the ids to write.</summary>
    /// <param name="messages">A conversation that <see cref="ChatRequests.Validate"/> accepted.</param>
    /// <param name="nativeFormat">
    /// The codec's own <see cref="ProviderContent.Format"/>. A message in it goes back unchanged, so its ids and those of its results
    /// stay.
    /// </param>
    /// <returns>
    /// For each message the ids of its calls or of its results, in their order; an empty list for a message with neither.
    /// </returns>
    internal static IReadOnlyList<IReadOnlyList<string>> Choose(IReadOnlyList<ChatMessage> messages, string nativeFormat)
    {
        var taken = messages.SelectMany(message => message.Parts.OfType<ToolCallPart>()).Select(call => call.Id).ToHashSet();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var chosen = new List<IReadOnlyList<string>>(messages.Count);
        var number = 0;
        IReadOnlyList<string> open = [];
        foreach (var message in messages)
        {
            if (message.Role == ChatRole.Tool)
            {
                chosen.Add(open);
                continue;
            }

            var isNative = message.Native?.Format == nativeFormat;
            open = [.. message.Parts.OfType<ToolCallPart>().Select(call => IdFor(call.Id, isNative))];
            chosen.Add(open);
        }
        return chosen;

        string IdFor(string id, bool isNative)
        {
            if (isNative || (ChatRequests.IsIdentifier(id) && !used.Contains(id)))
            {
                used.Add(id);
                return id;
            }

            string made;
            do made = string.Create(CultureInfo.InvariantCulture, $"call_{++number}");
            while (!taken.Add(made));
            return made;
        }
    }
}
