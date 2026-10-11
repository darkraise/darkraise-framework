namespace Darkraise.Win32UI.Controls.Symbols;

using System.Collections.Generic;

/// <summary>
/// Built-in, language-agnostic outline: treats each indentation-based foldable region (a line whose body is more
/// indented) as a symbol, naming it from its declaration (handling Allman braces) and guessing the kind from
/// keywords. Single-line members without a body aren't surfaced — it's a structural outline, not a full parse.
/// </summary>
public sealed class IndentSymbolProvider : IDocumentSymbolProvider
{
    public IReadOnlyList<DocumentSymbol> GetSymbols(SymbolContext context)
    {
        int n = context.LineCount;
        var roots = new List<DocumentSymbol>();
        var stack = new List<(List<DocumentSymbol> Kids, int End)>();
        for (int i = 0; i < n; i++)
        {
            string s = context.GetLine(i);
            if (string.IsNullOrWhiteSpace(s))
                continue;
            int end = RegionEnd(context, i);
            if (end <= i)
                continue; // no nested body → not a scope symbol
            int declLine = DeclarationLine(context, i);
            string decl = context.GetLine(declLine);
            if (IsCommentLine(decl))
                continue; // a comment with an indented block below it isn't a symbol (its body still is)
            while (stack.Count > 0 && stack[^1].End < i)
                stack.RemoveAt(stack.Count - 1);
            var kids = new List<DocumentSymbol>();
            var symbol = new DocumentSymbol
            {
                Name = SymbolName(decl),
                Kind = SymbolKindOf(decl),
                Line = declLine,
                EndLine = end,
                Column = LeadingWhitespace(decl),
                Children = kids,
            };
            (stack.Count > 0 ? stack[^1].Kids : roots).Add(symbol);
            stack.Add((kids, end));
        }
        return roots;
    }

    // Last line of `start`'s body (the run of more-indented lines plus a trailing closing brace at its indent);
    // == start when not a scope header.
    private static int RegionEnd(SymbolContext ctx, int start)
    {
        int baseIndent = LeadingWhitespace(ctx.GetLine(start));
        int end = start;
        int j = start + 1;
        for (; j < ctx.LineCount; j++)
        {
            string t = ctx.GetLine(j);
            if (string.IsNullOrWhiteSpace(t))
                continue;
            if (LeadingWhitespace(t) > baseIndent)
                end = j;
            else
                break;
        }
        if (end == start)
            return end; // no body
        // Include an immediately-following closing-brace line at the base indent so the caret on "}" stays in scope.
        for (; j < ctx.LineCount; j++)
        {
            string t = ctx.GetLine(j);
            if (string.IsNullOrWhiteSpace(t))
                continue;
            string tr = t.Trim();
            if (LeadingWhitespace(t) <= baseIndent && tr.Length > 0 && (tr[0] == '}' || tr[0] == ')' || tr[0] == ']'))
                end = j;
            break;
        }
        return end;
    }

    private static bool IsCommentLine(string line)
    {
        string s = line.TrimStart();
        return s.StartsWith("//", StringComparison.Ordinal)
            || s.StartsWith("/*", StringComparison.Ordinal)
            || s.StartsWith('*')
            || s.StartsWith('#')
            || s.StartsWith("--", StringComparison.Ordinal)
            || s.StartsWith("<!--", StringComparison.Ordinal);
    }

    // For an Allman brace line ("{" on its own line), the declaration is the line above at the same indent.
    private static int DeclarationLine(SymbolContext ctx, int headerLine)
    {
        string h = ctx.GetLine(headerLine);
        int firstChar = FirstNonWhitespace(h);
        if (firstChar >= h.Length || h[firstChar] != '{')
            return headerLine;
        int braceIndent = LeadingWhitespace(h);
        for (int j = headerLine - 1; j >= 0; j--)
        {
            string s = ctx.GetLine(j);
            if (string.IsNullOrWhiteSpace(s))
                continue;
            int ind = LeadingWhitespace(s);
            if (ind == braceIndent)
                return j;
            if (ind < braceIndent)
                break;
        }
        return headerLine;
    }

    private static string SymbolName(string declaration)
    {
        string s = declaration.Trim();
        while (s.Length > 0 && (s[^1] == '{' || s[^1] == ':'))
            s = s[..^1].TrimEnd();
        return s.Length == 0 ? "{ }" : s;
    }

    private static SymbolKind SymbolKindOf(string line)
    {
        string s = line;
        if (s.Contains("namespace"))
            return SymbolKind.Namespace;
        if (s.Contains("interface"))
            return SymbolKind.Interface;
        if (s.Contains("enum"))
            return SymbolKind.Enum;
        if (s.Contains("struct"))
            return SymbolKind.Struct;
        if (s.Contains("class"))
            return SymbolKind.Class;
        if (s.Contains("def ") || s.Contains('('))
            return SymbolKind.Method;
        return SymbolKind.Property;
    }

    private static int FirstNonWhitespace(string s)
    {
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
            i++;
        return i;
    }

    private const int TabWidth = 4;

    // Visual indent width (a tab counts as TabWidth) so mixed tabs/spaces nest consistently.
    private static int LeadingWhitespace(string s)
    {
        int width = 0,
            i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
        {
            width += s[i] == '\t' ? TabWidth : 1;
            i++;
        }
        return width;
    }
}
