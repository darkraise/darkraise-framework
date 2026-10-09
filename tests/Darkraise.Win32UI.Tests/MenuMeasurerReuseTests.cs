namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// §M #3: Menu item widths must measure through the shared <see cref="DWriteTextMeasurer.Instance"/>.
/// A per-call instance gets a per-call IDWriteTextFormat cache whose COM entries are never released,
/// so each measure pass leaked one native format per item.
///
/// Shares the ThemeManager collection with <see cref="MenuTests"/> so the process-wide construction
/// count cannot be raced by another measurer being built concurrently.
/// </summary>
[Collection("ThemeManager")]
public class MenuMeasurerReuseTests
{
    public MenuMeasurerReuseTests() => ThemeManager.Initialize();

    [Fact]
    public void MeasureOverride_ConstructsNoAdditionalMeasurer()
    {
        var menu = new Menu();
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Items.Add(new MenuItem { Text = "Edit" });
        var unbounded = new Size(int.MaxValue, 200);
        menu.MeasureOverride(unbounded); // warm any one-time statics before the count is taken

        int before = DWriteTextMeasurer.ConstructedCountForTest;
        menu.MeasureOverride(unbounded);
        menu.MeasureOverride(unbounded);

        Assert.Equal(before, DWriteTextMeasurer.ConstructedCountForTest);
    }
}
