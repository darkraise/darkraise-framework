namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>An item can replace from an earlier column than the word the list opened on — a whole path in a string.</summary>
[Collection("ThemeManager")]
public class CodeDisplayCompletionReplaceTests
{
    private const int End = 0x23;

    public CodeDisplayCompletionReplaceTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class OneItem(CompletionItem item) : ICompletionProvider
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            yield return item;
        }
    }

    private static CodeDisplay Accept(string code, CompletionItem item)
    {
        var cd = new CodeDisplay
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        cd.ClearCompletionProviders();
        cd.AddCompletionProvider(new OneItem(item));
        cd.HandleKey(End, false, false);
        cd.TriggerCompletion();
        Assert.True(cd.IsCompletionActive);
        cd.AcceptCompletion();
        return cd;
    }

    [Fact]
    public void AWholePathItem_ReplacesFromItsColumn()
    {
        string code = "local H = require(\"components/he";
        var cd = Accept(code, new CompletionItem { Label = "components/health", ReplaceStartColumn = code.IndexOf('"') + 1 });
        Assert.Equal("local H = require(\"components/health", cd.Code);
    }

    [Fact]
    public void AnItemWithoutAColumn_ReplacesOnlyTheWord()
    {
        Assert.Equal("x = health", Accept("x = he", new CompletionItem { Label = "health" }).Code);
    }

    [Fact]
    public void AColumnPastTheWordStart_IsIgnored()
    {
        Assert.Equal("x = health", Accept("x = he", new CompletionItem { Label = "health", ReplaceStartColumn = 100 }).Code);
    }
}
