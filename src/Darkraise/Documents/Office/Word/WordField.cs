using System.Text;

namespace Darkraise.Documents.Office.Word;

/// <summary>A field that the reader is in: first its code, then what the program made of it.</summary>
internal sealed class WordField
{
    internal const int MaxNested = 64;

    internal StringBuilder Code { get; } = new();

    internal bool IsInResult { get; private set; }

    internal string? Link { get; private set; }

    internal void BeginResult()
    {
        IsInResult = true;
        Link = LinkOf(Code.ToString());
    }

    /// <summary>Where the code of a field leads to: <c>HYPERLINK "address" \l "bookmark"</c>.</summary>
    internal static string? LinkOf(string code)
    {
        code = code.Trim();
        if (!code.StartsWith("HYPERLINK", StringComparison.OrdinalIgnoreCase))
            return null;
        string? address = null,
            bookmark = null;
        for (int at = "HYPERLINK".Length; at < code.Length; )
        {
            if (char.IsWhiteSpace(code[at]))
                at++;
            else if (code[at] == '\\' && at + 1 < code.Length)
            {
                char option = char.ToLowerInvariant(code[at + 1]);
                at += 2;
                // These three have a value.
                if (option is 'l' or 'o' or 't')
                {
                    string value = ReadValue(code, ref at);
                    if (option == 'l')
                        bookmark = value;
                }
            }
            else
            {
                string value = ReadValue(code, ref at);
                address ??= value;
            }
        }

        return bookmark is { Length: > 0 } ? $"{address}#{bookmark}"
            : address is { Length: > 0 } ? address
            : null;
    }

    private static string ReadValue(string code, ref int at)
    {
        while (at < code.Length && char.IsWhiteSpace(code[at]))
            at++;
        if (at == code.Length)
            return "";
        var value = new StringBuilder();
        bool isQuoted = code[at] == '"';
        if (isQuoted)
            at++;
        for (; at < code.Length && (isQuoted ? code[at] != '"' : !char.IsWhiteSpace(code[at])); at++)
        {
            if (code[at] == '\\' && at + 1 < code.Length && code[at + 1] is '\\' or '"')
                at++;
            value.Append(code[at]);
        }

        at++;
        return value.ToString();
    }
}
