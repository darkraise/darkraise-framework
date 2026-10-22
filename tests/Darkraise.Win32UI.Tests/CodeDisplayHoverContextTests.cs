namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class CodeDisplayHoverContextTests
{
    public CodeDisplayHoverContextTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class Capture : IHoverProvider
    {
        public HoverContext? Last { get; set; }

        public HoverInfo? GetHover(HoverContext context)
        {
            Last = context;
            return new HoverInfo { Content = "x" };
        }
    }

    [Fact]
    public void BothHoverPaths_HandProvidersTheDocument()
    {
        var cd = new CodeDisplay
        {
            Code = "first\nsecond word\nthird",
            Width = 600,
            Height = 400,
        };
        var capture = new Capture();
        cd.AddHoverProvider(capture);

        cd.DebugHoverAt(1, 8);
        Assert.NotNull(capture.Last);
        Assert.Equal("word", capture.Last.Word);
        Assert.Equal(3, capture.Last.LineCount);
        Assert.Equal("third", capture.Last.GetLine(2));

        capture.Last = null;
        cd.DebugShowHover(0, 1);
        Assert.NotNull(capture.Last);
        Assert.Equal(3, capture.Last.LineCount);
        Assert.Equal("first", capture.Last.GetLine(0));
    }
}
