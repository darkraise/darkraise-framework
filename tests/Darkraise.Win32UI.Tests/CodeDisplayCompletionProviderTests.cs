namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The pluggable completion-provider system: built-in keyword completion sourced from the tokenizer, custom
/// providers, insert-text distinct from the label, keyword-wins de-duplication, and provider clearing.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayCompletionProviderTests
{
    private const int Down = 0x28,
        End = 0x23;

    public CodeDisplayCompletionProviderTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code, CodeLanguage lang = CodeLanguage.PlainText) =>
        new()
        {
            Code = code,
            Language = lang,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private sealed class FixedProvider(CompletionItem item) : ICompletionProvider
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            if (item.Label.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase))
                yield return item;
        }
    }

    private sealed class ListProvider(params CompletionItem[] items) : ICompletionProvider
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            foreach (var i in items)
                if (i.Label.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase))
                    yield return i;
        }
    }

    private sealed class MutableProvider : ICompletionProvider
    {
        public readonly List<string> Words = [];

        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            foreach (var w in Words)
                if (w.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase))
                    yield return new CompletionItem { Label = w };
        }
    }

    [Fact]
    public void Keyword_Completion_IsOfferedForLanguage()
    {
        var cd = Editor("cl", CodeLanguage.CSharp);
        cd.HandleKey(End, false, false); // caret after "cl"
        cd.TriggerCompletion();
        var labels = cd.DebugCompletionItems().ToList();
        int i = labels.IndexOf("class");
        Assert.True(i >= 0, "expected the C# keyword 'class'");
        Assert.Equal(CompletionItemKind.Keyword, cd.DebugCompletionKinds()[i]);
    }

    [Fact]
    public void PlainText_HasNoKeywordCompletions()
    {
        var cd = Editor("cl"); // PlainText → tokenizer offers no keywords
        cd.HandleKey(End, false, false);
        cd.TriggerCompletion();
        Assert.DoesNotContain("class", cd.DebugCompletionItems());
    }

    [Fact]
    public void CustomProvider_ItemsAppear()
    {
        var cd = Editor("");
        cd.AddCompletionProvider(new FixedProvider(new CompletionItem { Label = "hello", Kind = CompletionItemKind.Snippet }));
        cd.TriggerCompletion(); // empty prefix
        var labels = cd.DebugCompletionItems().ToList();
        int i = labels.IndexOf("hello");
        Assert.True(i >= 0);
        Assert.Equal(CompletionItemKind.Snippet, cd.DebugCompletionKinds()[i]);
    }

    [Fact]
    public void Accept_UsesInsertTextNotLabel()
    {
        var cd = Editor("");
        cd.AddCompletionProvider(
            new FixedProvider(
                new CompletionItem
                {
                    Label = "log",
                    InsertText = "console.log()",
                    Kind = CompletionItemKind.Snippet,
                }
            )
        );
        cd.TriggerCompletion();
        cd.AcceptCompletion();
        Assert.Equal("console.log()", cd.Code);
    }

    [Fact]
    public void Dedup_KeywordWinsOverDocumentWord()
    {
        // "class" exists both as a document word (line 0) and as a C# keyword; the keyword should survive.
        var cd = Editor("class\ncl", CodeLanguage.CSharp);
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false); // caret after "cl" on line 1
        cd.TriggerCompletion();
        var labels = cd.DebugCompletionItems().ToList();
        int i = labels.IndexOf("class");
        Assert.True(i >= 0);
        Assert.Equal(CompletionItemKind.Keyword, cd.DebugCompletionKinds()[i]);
    }

    [Fact]
    public void ClearCompletionProviders_DisablesCompletion()
    {
        var cd = Editor("foobar\nfo");
        cd.ClearCompletionProviders();
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false);
        cd.TriggerCompletion();
        Assert.False(cd.IsCompletionActive); // no providers → nothing to show
    }

    [Fact]
    public void Items_SortByPriorityThenLabel()
    {
        var cd = Editor("");
        cd.ClearCompletionProviders(); // isolate the ordering from built-ins
        cd.AddCompletionProvider(
            new ListProvider(
                new CompletionItem { Label = "zeta", SortPriority = 2 },
                new CompletionItem { Label = "alpha", SortPriority = 0 },
                new CompletionItem { Label = "mid", SortPriority = 1 }
            )
        );
        cd.TriggerCompletion();
        Assert.Equal(["alpha", "mid", "zeta"], cd.DebugCompletionItems().ToArray());
    }

    [Fact]
    public void Refresh_ReQueriesProviders()
    {
        var cd = Editor("");
        var provider = new MutableProvider();
        provider.Words.Add("apple");
        cd.AddCompletionProvider(provider);
        cd.TriggerCompletion(); // prefix "" → apple only
        Assert.DoesNotContain("apricot", cd.DebugCompletionItems());

        provider.Words.Add("apricot"); // changes mid-completion
        cd.OnChar('a'); // typing re-queries via RefreshCompletion (prefix "a")
        Assert.Contains("apricot", cd.DebugCompletionItems());
    }

    [Fact]
    public void DocumentWord_HasWordKind()
    {
        var cd = Editor("foobar\nfo");
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false);
        cd.TriggerCompletion();
        var labels = cd.DebugCompletionItems().ToList();
        int i = labels.IndexOf("foobar");
        Assert.True(i >= 0);
        Assert.Equal(CompletionItemKind.Word, cd.DebugCompletionKinds()[i]);
    }

    [Fact]
    public void Trigger_CollapsesSecondaryCarets()
    {
        var cd = Editor("alpha\nalbatross\nalcove");
        cd.AddCaretBelow();
        cd.AddCaretBelow();
        Assert.True(cd.CaretCount > 1);
        cd.TriggerCompletion(); // completion is a single-caret feature
        Assert.Equal(1, cd.CaretCount);
    }
}
