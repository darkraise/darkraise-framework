namespace Darkraise.Win32UI.Controls.Completion;

using System;
using System.Collections.Generic;

/// <summary>
/// Suggests distinct identifier-like words already present in the document (the built-in, language-agnostic
/// fallback). Words must be longer than the prefix so the word currently being typed isn't suggested back.
/// </summary>
public sealed class DocumentWordCompletionProvider : ICompletionProvider
{
    private const int MaxWords = 400;

    public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string prefix = context.Prefix;
        for (int line = 0; line < context.LineCount; line++)
        {
            string s = context.GetLine(line);
            int i = 0;
            while (i < s.Length)
            {
                if (IsWordChar(s[i]) && !char.IsDigit(s[i]))
                {
                    int j = i + 1;
                    while (j < s.Length && IsWordChar(s[j]))
                        j++;
                    if (j - i > prefix.Length && s.AsSpan(i, prefix.Length).Equals(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        string word = s[i..j];
                        if (seen.Add(word))
                            yield return new CompletionItem { Label = word, Kind = CompletionItemKind.Word };
                    }
                    i = j;
                }
                else
                {
                    i++;
                }
            }
            if (seen.Count > MaxWords)
                yield break;
        }
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
