using System.Globalization;

namespace Darkraise.Llm;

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
    /// <param name="exactLength">How many letters and digits an id has to have, without any mark; null for the usual form.</param>
    /// <returns>
    /// For each message the ids of its calls or of its results, in their order; an empty list for a message with neither.
    /// </returns>
    internal static IReadOnlyList<IReadOnlyList<string>> Choose(
        IReadOnlyList<ChatMessage> messages,
        string nativeFormat,
        int? exactLength = null
    )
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
            if (isNative || (HasForm(id) && !used.Contains(id)))
            {
                used.Add(id);
                return id;
            }

            string made;
            do made = exactLength is { } length
                ? (++number).ToString($"D{length}", CultureInfo.InvariantCulture)
                : Usual(++number);
            while (!taken.Add(made));
            return made;
        }

        bool HasForm(string id) =>
            exactLength is { } length ? id.Length == length && id.All(char.IsAsciiLetterOrDigit) : ChatRequests.IsIdentifier(id);
    }

    /// <summary>Gives the calls of an answer ids that no call before has.</summary>
    /// <param name="messages">The conversation that is answered.</param>
    /// <returns>An id for each call, without an end.</returns>
    internal static IEnumerable<string> ForAnswer(IReadOnlyList<ChatMessage> messages)
    {
        var taken = messages.SelectMany(message => message.Parts.OfType<ToolCallPart>()).Select(call => call.Id).ToHashSet();
        for (var number = 1; ; number++)
        {
            if (!taken.Contains(Usual(number)))
                yield return Usual(number);
        }
    }

    private static string Usual(int number) => string.Create(CultureInfo.InvariantCulture, $"call_{number}");
}
