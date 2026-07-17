namespace Darkraise.Win32UIShowcase.CodeEditor.Providers;

using Darkraise.Win32UI.Controls.Symbols;

/// <summary>
/// A tiny hand-rolled C# outline (spec §4): file-scoped namespace, one type, and its
/// members, scanned line-by-line so breadcrumbs and Ctrl+Shift+O track live edits.
/// Deliberately heuristic — it understands exactly the shapes the seed documents use
/// (doc comments, one access-modifier member per line, brace or expression bodies).
/// </summary>
public sealed class CSharpOutlineProvider : IDocumentSymbolProvider
{
    private static readonly string[] MemberModifiers = ["public ", "private ", "protected ", "internal ", "static "];

    public IReadOnlyList<DocumentSymbol> GetSymbols(SymbolContext context)
    {
        string? namespaceName = null;
        int namespaceLine = 0;
        string? typeName = null;
        int typeLine = 0;
        var members = new List<DocumentSymbol>();
        int lastLine = context.LineCount - 1;

        for (int i = 0; i < context.LineCount; i++)
        {
            string line = context.GetLine(i).TrimEnd();
            string t = line.TrimStart();
            if (t.StartsWith("namespace ", StringComparison.Ordinal))
            {
                namespaceName = t["namespace ".Length..].TrimEnd(';');
                namespaceLine = i;
                continue;
            }
            if (TypeName(t) is { } type)
            {
                typeName = type;
                typeLine = i;
                continue;
            }
            if (
                typeName is null
                || line.Length - t.Length != 4
                || !StartsWithModifier(t)
                || t.Contains(" class ", StringComparison.Ordinal)
            )
                continue;

            if (Member(t, i, typeName, context) is { } member)
                members.Add(member);
        }

        if (typeName is null)
            return [];

        var typeSymbol = new DocumentSymbol
        {
            Name = typeName,
            Kind = SymbolKind.Class,
            Line = typeLine,
            EndLine = lastLine,
            Children = members,
        };
        if (namespaceName is null)
            return [typeSymbol];
        return
        [
            new DocumentSymbol
            {
                Name = namespaceName,
                Kind = SymbolKind.Namespace,
                Line = namespaceLine,
                EndLine = lastLine,
                Children = [typeSymbol],
            },
        ];
    }

    private static string? TypeName(string trimmed)
    {
        int idx = trimmed.IndexOf("class ", StringComparison.Ordinal);
        if (idx < 0 || !StartsWithModifier(trimmed))
            return null;
        string rest = trimmed[(idx + "class ".Length)..];
        int end = rest.IndexOfAny([' ', ':', '(']);
        return end < 0 ? rest : rest[..end];
    }

    private static DocumentSymbol? Member(string trimmed, int line, string typeName, SymbolContext context)
    {
        int paren = trimmed.IndexOf('(');
        bool expressionBodied = trimmed.Contains("=>", StringComparison.Ordinal);
        if (paren > 0 && !trimmed.StartsWith("using", StringComparison.Ordinal))
        {
            string name = IdentifierBefore(trimmed, paren);
            if (name.Length == 0)
                return null;
            return new DocumentSymbol
            {
                Name = name,
                Kind = name == typeName ? SymbolKind.Constructor : SymbolKind.Method,
                Line = line,
                EndLine = expressionBodied || trimmed.EndsWith(';') ? line : MemberEnd(line, context),
            };
        }
        if (trimmed.Contains(" event ", StringComparison.Ordinal))
            return new DocumentSymbol
            {
                Name = LastIdentifier(trimmed.TrimEnd(';')),
                Kind = SymbolKind.Field,
                Line = line,
                EndLine = line,
            };
        if (expressionBodied || trimmed.Contains("{ get", StringComparison.Ordinal))
        {
            int cut = expressionBodied
                ? trimmed.IndexOf("=>", StringComparison.Ordinal)
                : trimmed.IndexOf('{', StringComparison.Ordinal);
            return new DocumentSymbol
            {
                Name = LastIdentifier(trimmed[..cut].TrimEnd()),
                Kind = SymbolKind.Property,
                Line = line,
                EndLine = line,
            };
        }
        return null;
    }

    /// <summary>A brace-bodied member ends at the next line that is exactly a 4-indented closing brace.</summary>
    private static int MemberEnd(int startLine, SymbolContext context)
    {
        for (int i = startLine + 1; i < context.LineCount; i++)
            if (context.GetLine(i).TrimEnd() == "    }")
                return i;
        return startLine;
    }

    private static bool StartsWithModifier(string trimmed) =>
        MemberModifiers.Any(m => trimmed.StartsWith(m, StringComparison.Ordinal));

    private static string IdentifierBefore(string text, int index)
    {
        int end = index;
        int start = end;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_'))
            start--;
        return text[start..end];
    }

    private static string LastIdentifier(string text)
    {
        int end = text.Length;
        while (end > 0 && !char.IsLetterOrDigit(text[end - 1]) && text[end - 1] != '_')
            end--;
        int start = end;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_'))
            start--;
        return text[start..end];
    }
}
