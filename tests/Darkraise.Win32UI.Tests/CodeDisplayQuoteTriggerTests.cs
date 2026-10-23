namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>A provider implementing <see cref="ICompletionTriggerFilter"/> decides whether a typed quote opens the
/// list; without one, quotes open nothing.</summary>
[Collection("ThemeManager")]
public class CodeDisplayQuoteTriggerTests
{
    private const int End = 0x23;

    public CodeDisplayQuoteTriggerTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class ComponentNames : ICompletionProvider, ICompletionTriggerFilter
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            if (context.LineText[..context.Column].EndsWith("AddComponent(\"", StringComparison.Ordinal))
            {
                yield return new CompletionItem { Label = "health" };
                yield return new CompletionItem { Label = "weapon" };
            }
        }

        public bool ShouldTriggerOnQuote(CompletionContext context, char quote) =>
            context.LineText[..context.Column].EndsWith("AddComponent(" + quote, StringComparison.Ordinal);
    }

    private sealed class Always : ICompletionProvider
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            yield return new CompletionItem { Label = "anything" };
        }
    }

    private static CodeDisplay Editor(string code, ICompletionProvider provider)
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
        cd.AddCompletionProvider(provider);
        cd.HandleKey(End, false, false);
        return cd;
    }

    [Fact]
    public void Quote_AfterAComponentCall_OpensTheList()
    {
        var cd = Editor("inst:AddComponent(", new ComponentNames());
        cd.OnChar('"');
        Assert.True(cd.IsCompletionActive);
        Assert.Equal(new[] { "health", "weapon" }, cd.DebugCompletionItems());
    }

    [Fact]
    public void Quote_Elsewhere_OpensNothing()
    {
        var cd = Editor("print(", new ComponentNames());
        cd.OnChar('"');
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void ClosingQuote_DoesNotOpenTheList()
    {
        var cd = Editor("inst:AddComponent(\"health", new ComponentNames());
        cd.OnChar('"');
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void ProviderWithoutTheFilter_NeverOpensOnAQuote()
    {
        var cd = Editor("inst:AddComponent(", new Always());
        cd.OnChar('"');
        Assert.False(cd.IsCompletionActive);
    }
}
