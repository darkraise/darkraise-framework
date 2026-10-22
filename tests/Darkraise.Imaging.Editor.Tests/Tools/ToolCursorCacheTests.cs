using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

[Collection("ThemeManager")]
public sealed class ToolCursorCacheTests
{
    public ToolCursorCacheTests()
    {
        ThemeManager.Initialize();
        // Direct2D is initialised by the first window or offscreen target; the real builder needs it.
        using var _ = new OffscreenRenderer(1, 1);
    }

    private static CustomCursor Tiny() => CustomCursor.FromBgra(new byte[] { 0, 0, 0, 255 }, 1, 1, 0, 0);

    [Fact]
    public void TheSameKey_IsBuiltOnce()
    {
        var cache = new ToolCursorCache((_, _) => Tiny());

        var first = cache.Get(ToolCursors.Wand, 32);
        var second = cache.Get(ToolCursors.Wand, 32);

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal(1, cache.BuildCountForTest);
    }

    [Fact]
    public void AnotherSizeOrBadge_IsAnotherCursor()
    {
        var cache = new ToolCursorCache((_, _) => Tiny());

        var small = cache.Get(ToolCursors.Wand, 32);
        var large = cache.Get(ToolCursors.Wand, 48);
        var badged = cache.Get(ToolCursors.Wand.WithBadge(IconKind.Plus), 32);

        Assert.NotSame(small, large);
        Assert.NotSame(small, badged);
        Assert.Equal(3, cache.BuildCountForTest);
    }

    [Fact]
    public void AFailedBuild_ResolvesToNull_AndIsNotRetried()
    {
        var cache = new ToolCursorCache(
            (_, _) => throw new InvalidOperationException("Direct2D could not rasterize the glyph cursor.")
        );

        Assert.Null(cache.Get(ToolCursors.Crop, 32));
        Assert.Null(cache.Get(ToolCursors.Crop, 32));

        Assert.Equal(1, cache.BuildCountForTest);
        Assert.Equal([(ToolCursors.Crop, 32)], cache.FailedForTest);
    }

    [Fact]
    public void TheDefaultBuilder_RasterizesARealCursor()
    {
        var cache = new ToolCursorCache();

        var cursor = cache.Get(ToolCursors.Eyedropper, 32);

        Assert.NotNull(cursor);
        Assert.NotEqual(IntPtr.Zero, cursor.Handle);
    }
}
