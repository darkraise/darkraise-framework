namespace Darkraise.Win32UI.Controls.Completion;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Suggests the language keywords (and built-in types/constants) of the editor's current language, sourced
/// from the syntax tokenizer so the keyword set never drifts from the highlighter.
/// </summary>
public sealed class KeywordCompletionProvider : ICompletionProvider
{
    public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
    {
        string prefix = context.Prefix;
        foreach (string word in SyntaxTokenizers.For(context.Language).CompletionWords)
        {
            if (word.Length > prefix.Length && word.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                yield return new CompletionItem { Label = word, Kind = CompletionItemKind.Keyword };
        }
    }
}
