namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>Trigger characters open the list as they are typed after a name, ')' or ']' in code — never in a string
/// or comment, after a number, or as the second '.' of "..". The default set is empty.</summary>
[Collection("ThemeManager")]
public class CodeDisplayCompletionTriggerTests
{
    private const int End = 0x23;

    public CodeDisplayCompletionTriggerTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class MemberProvider : ICompletionProvider
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            if ("health".StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase))
                yield return new CompletionItem { Label = "health", Kind = CompletionItemKind.Field };
        }
    }

    private static CodeDisplay Editor(string code, bool triggers = true)
    {
        var cd = new CodeDisplay
        {
            Code = code,
            Language = CodeLanguage.Lua,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        cd.ClearCompletionProviders();
        cd.AddCompletionProvider(new MemberProvider());
        if (triggers)
        {
            cd.CompletionTriggerCharacters.Add('.');
            cd.CompletionTriggerCharacters.Add(':');
        }
        cd.GoToLine(int.MaxValue);
        cd.HandleKey(End, false, false);
        return cd;
    }

    [Theory]
    [InlineData("inst", '.')]
    [InlineData("inst.components.health", ':')]
    [InlineData("f()", ':')]
    [InlineData("t[1]", '.')]
    [InlineData("x1", '.')]
    public void Trigger_AfterANameOrACloser_OpensTheList(string code, char typed)
    {
        var cd = Editor(code);
        cd.OnChar(typed);
        Assert.True(cd.IsCompletionActive);
        Assert.Contains("health", cd.DebugCompletionItems());
    }

    [Theory]
    [InlineData("x = \"inst")]
    [InlineData("-- inst")]
    [InlineData("--[[\ninst")]
    [InlineData("x = 1")]
    [InlineData("x = ")]
    public void Trigger_InAStringACommentOrAfterANumber_OpensNothing(string code)
    {
        var cd = Editor(code);
        cd.OnChar('.');
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void SecondDotOfConcat_ClosesTheList()
    {
        var cd = Editor("local s = a");
        cd.OnChar('.');
        Assert.True(cd.IsCompletionActive);
        cd.OnChar('.');
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void EmptyDefault_OpensNothing()
    {
        Assert.Empty(new CodeDisplay().CompletionTriggerCharacters);
        var cd = Editor("inst", triggers: false);
        cd.OnChar('.');
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void TypeText_RunsTheTypingPath_AndExposesTheOpenList()
    {
        var cd = Editor("");
        cd.TypeText("inst.");
        Assert.True(cd.IsCompletionActive);
        Assert.Equal(new[] { "health" }, cd.CompletionItems.Select(i => i.Label));
        cd.TypeText("\nx");
        Assert.False(cd.IsCompletionActive);
        Assert.Empty(cd.CompletionItems);
        Assert.StartsWith("inst.\n", cd.Code, StringComparison.Ordinal);
        Assert.EndsWith("x", cd.Code, StringComparison.Ordinal);
    }

    private sealed class SnippetProvider : ICompletionProvider
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            if ("f".StartsWith(context.Prefix, StringComparison.Ordinal))
                yield return new CompletionItem { Label = "f", Snippet = "f(${1:x})" };
        }
    }

    [Fact]
    public void Trigger_InsideASnippetPlaceholder_OpensTheList()
    {
        var cd = Editor("");
        cd.AddCompletionProvider(new SnippetProvider());
        cd.TypeText("f");
        cd.TriggerCompletion();
        cd.AcceptCompletion();
        Assert.Equal("f(x)", cd.Code);
        cd.TypeText("inst.");
        Assert.True(cd.IsCompletionActive);
        Assert.Contains("health", cd.DebugCompletionItems());
    }
}
