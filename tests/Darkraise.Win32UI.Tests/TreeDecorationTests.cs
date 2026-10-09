namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public class TreeDecorationTests
{
    [Fact]
    public void Column_DefaultsToZero()
    {
        Assert.Equal(0, TreeDecoration.Badge("M").Column);
        Assert.Equal(0, TreeDecoration.Muted("3").Column);
        Assert.Equal(0, TreeDecoration.GlyphIcon(IconKind.Folder).Column);
    }

    [Fact]
    public void Factories_SetColumn()
    {
        Assert.Equal(1, TreeDecoration.Badge("VIP", SemanticVariant.Warning, column: 1).Column);
        Assert.Equal(2, TreeDecoration.Muted("9", column: 2).Column);
        Assert.Equal(3, TreeDecoration.GlyphIcon(IconKind.Folder, null, column: 3).Column);
    }
}
