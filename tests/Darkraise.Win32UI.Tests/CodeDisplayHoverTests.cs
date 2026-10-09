namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Hover tooltips: a provider supplies info for the word under the pointer. The dwell timer and popup render
/// can't be exercised headless, so these drive the provider query via DebugHoverAt.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayHoverTests
{
    public CodeDisplayHoverTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
        };

    private sealed class WordHoverProvider(Dictionary<string, string> docs) : IHoverProvider
    {
        public HoverInfo? GetHover(HoverContext c) =>
            docs.TryGetValue(c.Word, out var d) ? new HoverInfo { Title = c.Word, Content = d } : null;
    }

    [Fact]
    public void Hover_ReturnsProviderInfo()
    {
        var cd = Editor("foo bar");
        cd.AddHoverProvider(new WordHoverProvider(new() { ["foo"] = "the foo symbol" }));
        var info = cd.DebugHoverAt(0, 1); // pointer over "foo"
        Assert.NotNull(info);
        Assert.Equal("the foo symbol", info!.Content);
        Assert.Equal("foo", info.Title);
    }

    [Fact]
    public void Hover_UnknownWord_ReturnsNull()
    {
        var cd = Editor("foo bar");
        cd.AddHoverProvider(new WordHoverProvider(new() { ["foo"] = "x" }));
        Assert.Null(cd.DebugHoverAt(0, 5)); // over "bar"
    }

    [Fact]
    public void Hover_OverWhitespace_ReturnsNull()
    {
        var cd = Editor("foo   bar");
        cd.AddHoverProvider(new WordHoverProvider(new() { ["foo"] = "x", ["bar"] = "y" }));
        Assert.Null(cd.DebugHoverAt(0, 4)); // middle of the whitespace gap
    }

    [Fact]
    public void Hover_NoProvider_ReturnsNull()
    {
        var cd = Editor("foo");
        Assert.Null(cd.DebugHoverAt(0, 1));
    }

    [Fact]
    public void Hover_NotActiveInitially()
    {
        Assert.False(Editor("foo").DebugHoverActive);
    }

    private sealed class FixedHover(string content) : IHoverProvider
    {
        public HoverInfo? GetHover(HoverContext c) => new HoverInfo { Content = content };
    }

    [Fact]
    public void Hover_FirstNonNullProviderWins()
    {
        var cd = Editor("foo");
        cd.AddHoverProvider(new WordHoverProvider(new())); // returns null for everything
        cd.AddHoverProvider(new FixedHover("from second"));
        cd.AddHoverProvider(new FixedHover("from third"));
        Assert.Equal("from second", cd.DebugHoverAt(0, 1)!.Content);
    }

    [Fact]
    public void ClearHoverProviders_RemovesProviders()
    {
        var cd = Editor("foo");
        cd.AddHoverProvider(new FixedHover("x"));
        Assert.NotNull(cd.DebugHoverAt(0, 1));
        cd.ClearHoverProviders();
        Assert.Null(cd.DebugHoverAt(0, 1));
    }

    [Fact]
    public void Hover_DismissedOnCaretMove()
    {
        var cd = Editor("foo bar");
        cd.AddHoverProvider(new FixedHover("x"));
        cd.DebugShowHover(0, 1);
        Assert.True(cd.DebugHoverActive);
        cd.HandleKey(0x27, false, false); // Right — any caret move dismisses hover
        Assert.False(cd.DebugHoverActive);
    }

    [Fact]
    public void Hover_DismissedOnEdit()
    {
        var cd = new CodeDisplay
        {
            Code = "foo bar",
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        cd.AddHoverProvider(new FixedHover("x"));
        cd.DebugShowHover(0, 1);
        Assert.True(cd.DebugHoverActive);
        cd.OnChar('z'); // an edit drops the hover
        Assert.False(cd.DebugHoverActive);
    }
}
