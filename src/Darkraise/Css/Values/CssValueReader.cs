namespace Darkraise.Css.Values;

/// <summary>A cursor over component values that steps over whitespace, for the property grammars.</summary>
internal sealed class CssValueReader
{
    private readonly IReadOnlyList<CssComponentValue> _values;
    private int _index;

    internal CssValueReader(IReadOnlyList<CssComponentValue> values)
    {
        _values = values;
        SkipWhitespace();
    }

    internal int Position
    {
        get => _index;
        set => _index = value;
    }

    internal bool AtEnd => _index >= _values.Count;

    internal CssComponentValue? Peek => AtEnd ? null : _values[_index];

    internal CssComponentValue Next()
    {
        CssComponentValue value = _values[_index++];
        SkipWhitespace();
        return value;
    }

    // The next value is an identifier: its name ASCII-lowercased, else null.
    internal string? PeekKeyword() => Peek is CssToken { Kind: CssTokenKind.Ident } token ? Lower(token.Value) : null;

    internal bool TryKeyword(string lowercaseName)
    {
        if (PeekKeyword() != lowercaseName)
            return false;
        Next();
        return true;
    }

    internal bool PeekComma => Peek is CssToken { Kind: CssTokenKind.Comma };

    internal bool TryComma()
    {
        if (!PeekComma)
            return false;
        Next();
        return true;
    }

    internal bool TryDelim(char delim)
    {
        if (Peek is not CssToken { Kind: CssTokenKind.Delim } token || token.Value.Length != 1 || token.Value[0] != delim)
            return false;
        Next();
        return true;
    }

    internal bool PeekDelim(char delim) =>
        Peek is CssToken { Kind: CssTokenKind.Delim } token && token.Value.Length == 1 && token.Value[0] == delim;

    // CSS keywords match ASCII case-insensitively; other letters keep their case.
    internal static string Lower(string name)
    {
        foreach (char c in name)
        {
            if (c is >= 'A' and <= 'Z')
                return string.Create(
                    name.Length,
                    name,
                    static (span, source) =>
                    {
                        for (int i = 0; i < source.Length; i++)
                            span[i] = source[i] is >= 'A' and <= 'Z' ? (char)(source[i] + 32) : source[i];
                    }
                );
        }
        return name;
    }

    private void SkipWhitespace()
    {
        while (_index < _values.Count && _values[_index] is CssToken { Kind: CssTokenKind.Whitespace })
            _index++;
    }
}
