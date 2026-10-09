using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// <see cref="ContextMenu.RenderToBitmap"/> — the path a documentation capture takes instead of
/// opening a real popup, which would take mouse capture and put a window on screen.
/// </summary>
[Collection("ThemeManager")]
public class ContextMenuRenderTests
{
    public ContextMenuRenderTests() => ThemeManager.Initialize();

    [Fact]
    public void AnEmptyMenu_RendersNothing()
    {
        var menu = new ContextMenu();

        Assert.Null(menu.RenderToBitmap(out int width, out int height));
        Assert.Equal(0, width);
        Assert.Equal(0, height);
    }

    [Fact]
    public void AMenu_RendersAtItsOpenSize_WithoutEverShowing()
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Text = "Open", Icon = IconKind.FileText });
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(new MenuItem { Text = "Delete", Icon = IconKind.Trash2 });

        var bgra = menu.RenderToBitmap(out int width, out int height);

        // Null rather than a throw on a host without Direct2D, which is the documented contract and
        // the only way this can legitimately come back empty.
        if (bgra is null)
            return;

        Assert.Equal(width * height * 4, bgra.Length);
        Assert.True(width > 0 && height > 0);

        // Taller with more rows, which is the only size claim worth making without pinning metrics
        // that density and theme are both entitled to move.
        var taller = new ContextMenu();
        for (var i = 0; i < 8; i++)
            taller.Items.Add(new MenuItem { Text = $"Item {i}" });
        taller.RenderToBitmap(out _, out int tallerHeight);
        Assert.True(tallerHeight > height);

        // Something was actually painted: a menu that rendered as fully transparent would mean the
        // chrome/rows pair never ran.
        Assert.Contains(bgra.Where((_, i) => i % 4 == 3), alpha => alpha != 0);
    }
}
