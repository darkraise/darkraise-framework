namespace Darkraise.Win32UI.Controls.Snippets;

using System.Collections.Generic;
using System.Text;

/// <summary>A character span within a parsed snippet's rendered text.</summary>
public readonly record struct SnippetSpan(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>
/// One tab stop of a parsed snippet. <see cref="Index"/> is the navigation order (1, 2, … then 0 last).
/// <see cref="Spans"/> lists every occurrence (mirror) in document order; the first is where the caret lands
/// and edits originate, the rest are kept in sync (linked editing).
/// </summary>
public sealed class SnippetStop
{
    public required int Index { get; init; }

    public required IReadOnlyList<SnippetSpan> Spans { get; init; }
}

/// <summary>The result of parsing a snippet body: the literal text to insert and its tab stops.</summary>
public sealed class ParsedSnippet
{
    public required string Text { get; init; }

    /// <summary>Tab stops in navigation order (ascending positive indices, then the final stop 0).</summary>
    public required IReadOnlyList<SnippetStop> Stops { get; init; }

    public bool HasStops => Stops.Count > 0;
}

/// <summary>
/// Parses a TextMate/LSP-style snippet body into literal text plus tab stops. Supported syntax: <c>$1</c>,
/// <c>${1}</c>, <c>${1:default}</c>, the final stop <c>$0</c>, and mirrored indices (the same number used
/// more than once becomes a single linked stop). <c>\$</c>, <c>\}</c>, and <c>\\</c> are literal escapes.
/// Defaults are flat (no nested placeholders) — a deliberately bounded grammar.
/// </summary>
internal static class SnippetParser
{
    private abstract record Token;

    private sealed record Literal(string Text) : Token;

    private sealed record Stop(int Index, bool HasDefault, string Default) : Token;

    /// <summary>Whether <paramref name="body"/> contains an unescaped tab-stop reference (<c>$N</c> / <c>${…}</c>).</summary>
    public static bool LooksLikeSnippet(string? body)
    {
        if (string.IsNullOrEmpty(body))
            return false;
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '\\')
            {
                i++; // skip the escaped character
                continue;
            }
            if (c == '$' && i + 1 < body.Length && (char.IsDigit(body[i + 1]) || body[i + 1] == '{'))
                return true;
        }
        return false;
    }

    public static ParsedSnippet Parse(string? body)
    {
        body ??= "";
        var tokens = Tokenize(body);

        // Resolve each index's default text: the first occurrence that carries one wins, so mirrors agree.
        var defaults = new Dictionary<int, string>();
        foreach (var t in tokens)
            if (t is Stop s && s.HasDefault && !defaults.ContainsKey(s.Index))
                defaults[s.Index] = s.Default;

        var sb = new StringBuilder();
        var spans = new Dictionary<int, List<SnippetSpan>>();
        foreach (var t in tokens)
        {
            switch (t)
            {
                case Literal lit:
                    sb.Append(lit.Text);
                    break;
                case Stop stop:
                    string text = defaults.TryGetValue(stop.Index, out var d) ? d : "";
                    int start = sb.Length;
                    sb.Append(text);
                    if (!spans.TryGetValue(stop.Index, out var list))
                        spans[stop.Index] = list = [];
                    list.Add(new SnippetSpan(start, text.Length));
                    break;
            }
        }

        var stops = new List<SnippetStop>();
        var positive = new List<int>(spans.Keys);
        positive.RemoveAll(k => k == 0);
        positive.Sort();
        foreach (int index in positive)
            stops.Add(new SnippetStop { Index = index, Spans = spans[index] });
        if (spans.TryGetValue(0, out var zeroSpans))
            stops.Add(new SnippetStop { Index = 0, Spans = zeroSpans });
        else if (stops.Count > 0)
            stops.Add(new SnippetStop { Index = 0, Spans = [new SnippetSpan(sb.Length, 0)] }); // implicit exit

        return new ParsedSnippet { Text = sb.ToString(), Stops = stops };
    }

    private static List<Token> Tokenize(string body)
    {
        var tokens = new List<Token>();
        var literal = new StringBuilder();
        void Flush()
        {
            if (literal.Length > 0)
            {
                tokens.Add(new Literal(literal.ToString()));
                literal.Clear();
            }
        }

        int i = 0;
        while (i < body.Length)
        {
            char c = body[i];
            if (c == '\\' && i + 1 < body.Length && body[i + 1] is '$' or '}' or '\\')
            {
                literal.Append(body[i + 1]);
                i += 2;
                continue;
            }
            if (c == '$' && i + 1 < body.Length)
            {
                char next = body[i + 1];
                if (char.IsDigit(next))
                {
                    int j = i + 1;
                    int index = 0;
                    while (j < body.Length && char.IsDigit(body[j]))
                        index = index * 10 + (body[j++] - '0');
                    Flush();
                    tokens.Add(new Stop(index, false, ""));
                    i = j;
                    continue;
                }
                if (next == '{' && TryParseBraced(body, i, out var stop, out int after))
                {
                    Flush();
                    tokens.Add(stop);
                    i = after;
                    continue;
                }
            }
            literal.Append(c);
            i++;
        }
        Flush();
        return tokens;
    }

    // Parse "${N}" or "${N:default}" starting at body[start]=='$'. Returns false (treat '$' as literal) on a
    // malformed brace group.
    private static bool TryParseBraced(string body, int start, out Stop stop, out int after)
    {
        stop = null!;
        after = start;
        int i = start + 2; // past "${"
        if (i >= body.Length || !char.IsDigit(body[i]))
            return false;
        int index = 0;
        while (i < body.Length && char.IsDigit(body[i]))
            index = index * 10 + (body[i++] - '0');
        if (i < body.Length && body[i] == '}')
        {
            stop = new Stop(index, false, "");
            after = i + 1;
            return true;
        }
        if (i >= body.Length || body[i] != ':')
            return false;
        i++; // past ':'
        var def = new StringBuilder();
        while (i < body.Length && body[i] != '}')
        {
            if (body[i] == '\\' && i + 1 < body.Length && body[i + 1] is '$' or '}' or '\\')
            {
                def.Append(body[i + 1]);
                i += 2;
                continue;
            }
            def.Append(body[i++]);
        }
        if (i >= body.Length)
            return false; // unterminated
        stop = new Stop(index, true, def.ToString());
        after = i + 1; // past '}'
        return true;
    }
}
