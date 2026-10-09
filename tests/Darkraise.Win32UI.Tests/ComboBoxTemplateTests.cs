namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The two painter seams the script node editor needs: a dropdown row and the closed trigger both
/// hand their slot to a delegate instead of drawing text, so a consumer can put an emblem beside a
/// label without reimplementing the control.
/// </summary>
[Collection("ThemeManager")]
public class ComboBoxTemplateTests
{
    public ComboBoxTemplateTests() => ThemeManager.Initialize();

    private static ComboBox Make()
    {
        var cb = new ComboBox();
        cb.Items.AddRange(["Alpha", "Bravo", "Charlie"]);
        return cb;
    }

    private static RecordingDrawingContext PaintTrigger(ComboBox cb)
    {
        var ctx = new RecordingDrawingContext();
        cb.OnPaintContent(ctx, new Rectangle(0, 0, 200, 32));
        return ctx;
    }

    private static RecordingDrawingContext PaintList(ComboBox cb)
    {
        var list = cb.CreateDropdownListForTest();
        var ctx = new RecordingDrawingContext();
        list.OnPaintContent(ctx, new Rectangle(0, 0, 200, 200));
        return ctx;
    }

    [Fact]
    public void BothTemplatesAreNullByDefault()
    {
        var cb = new ComboBox();

        Assert.Null(cb.ItemTemplate);
        Assert.Null(cb.SelectedTemplate);
    }

    [Fact]
    public void AnItemTemplatePaintsEveryRowAndSuppressesTheRowText()
    {
        var cb = Make();
        var seen = new List<ListBoxItemContext>();
        cb.ItemTemplate = (ctx, item) =>
        {
            seen.Add(item);
            ctx.FillRectangle(item.Bounds.X, item.Bounds.Y, item.Bounds.Width, item.Bounds.Height, item.Foreground);
        };

        var painted = PaintList(cb);

        Assert.Equal([0, 1, 2], seen.Select(s => s.Index));
        Assert.Equal(["Alpha", "Bravo", "Charlie"], seen.Select(s => s.Text));
        Assert.Equal(3, painted.Rects.Count(r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Foreground));
        Assert.DoesNotContain(painted.Texts, t => t.Text == "Alpha");
    }

    [Fact]
    public void AnItemTemplateRowCarriesTheSelectionHighlightAndTokens()
    {
        var cb = Make();
        cb.SelectedIndex = 1;
        var seen = new List<ListBoxItemContext>();
        cb.ItemTemplate = (_, item) => seen.Add(item);

        PaintList(cb);

        Assert.Equal([false, true, false], seen.Select(s => s.IsSelected));
        Assert.Equal([false, true, false], seen.Select(s => s.IsHovered));
        Assert.All(seen, s => Assert.Same(ThemeManager.Current, s.Tokens));
        Assert.All(seen, s => Assert.Equal(ThemeManager.Current.ControlHeight, s.Bounds.Height));
    }

    [Fact]
    public void AFilteredRowReportsTheIndexIntoItemsNotTheRowIndex()
    {
        var cb = Make();
        cb.Searchable = true;
        cb.ApplyFilterForTest("r");
        var seen = new List<ListBoxItemContext>();
        cb.ItemTemplate = (_, item) => seen.Add(item);

        PaintList(cb);

        Assert.Equal([1, 2], seen.Select(s => s.Index));
        Assert.Equal(["Bravo", "Charlie"], seen.Select(s => s.Text));
    }

    [Fact]
    public void WithoutATemplateTheRowsStillDrawTheirText()
    {
        var painted = PaintList(Make());

        Assert.Contains(painted.Texts, t => t.Text == "Alpha");
        Assert.Contains(painted.Texts, t => t.Text == "Charlie");
    }

    [Fact]
    public void ASelectedTemplatePaintsTheClosedBoxAndSuppressesItsText()
    {
        var cb = Make();
        cb.SelectedIndex = 2;
        var slots = new List<(Rectangle Bounds, int Index)>();
        cb.SelectedTemplate = (ctx, bounds, index) =>
        {
            slots.Add((bounds, index));
            ctx.FillRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, ThemeManager.Current.Primary.Base);
        };

        var painted = PaintTrigger(cb);

        var slot = Assert.Single(slots);
        Assert.Equal(2, slot.Index);
        Assert.True(slot.Bounds.Width > 0);
        Assert.Contains(painted.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Primary.Base);
        Assert.DoesNotContain(painted.Texts, t => t.Text == "Charlie");
    }

    [Fact]
    public void ASelectedTemplateLeavesThePlaceholderAndTheSearchFilterAlone()
    {
        var cb = Make();
        cb.Placeholder = "Pick one";
        int calls = 0;
        cb.SelectedTemplate = (_, _, _) => calls++;

        Assert.Contains(PaintTrigger(cb).Texts, t => t.Text == "Pick one");
        Assert.Equal(0, calls);

        cb.SelectedIndex = 0;
        cb.Searchable = true;
        cb.ApplyFilterForTest("ra");

        Assert.Contains(PaintTrigger(cb).Texts, t => t.Text == "ra");
        Assert.Equal(0, calls);
    }

    [Fact]
    public void WithoutASelectedTemplateTheClosedBoxStillDrawsItsText()
    {
        var cb = Make();
        cb.SelectedIndex = 0;

        Assert.Contains(PaintTrigger(cb).Texts, t => t.Text == "Alpha");
    }
}
