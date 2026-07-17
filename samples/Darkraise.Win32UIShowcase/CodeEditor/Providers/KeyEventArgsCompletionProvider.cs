namespace Darkraise.Win32UIShowcase.CodeEditor.Providers;

using Darkraise.Win32UI.Controls.Completion;

/// <summary>
/// The seeded "KeyEventArgs members" completion provider (spec §4): when the word being
/// completed is a member access on the identifier <c>e</c>, offers the five mocked members
/// with their type names in the <see cref="CompletionItem.Detail"/> column. Registered
/// first with a negative sort priority so the members outrank (and de-duplicate over) the
/// built-in keyword/document-word candidates.
/// </summary>
public sealed class KeyEventArgsCompletionProvider : ICompletionProvider
{
    private static readonly (string Name, string Type)[] Members =
    [
        ("Key", "Key"),
        ("KeyChar", "char"),
        ("KeyCode", "int"),
        ("KeyData", "KeyData"),
        ("KeyValue", "int"),
    ];

    public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
    {
        if (!IsMemberAccessOnE(context))
            return [];
        return Members
            .Where(m => m.Name.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase))
            .Select(m => new CompletionItem
            {
                Label = m.Name,
                Kind = CompletionItemKind.Property,
                Detail = m.Type,
                SortPriority = -100,
            });
    }

    private static bool IsMemberAccessOnE(CompletionContext context)
    {
        string line = context.LineText;
        int start = context.Column - context.Prefix.Length;
        if (start < 2 || start > line.Length || line[start - 1] != '.')
            return false;
        int receiverEnd = start - 1;
        int receiverStart = receiverEnd;
        while (receiverStart > 0 && IsIdentifierChar(line[receiverStart - 1]))
            receiverStart--;
        return line[receiverStart..receiverEnd] == "e";
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
