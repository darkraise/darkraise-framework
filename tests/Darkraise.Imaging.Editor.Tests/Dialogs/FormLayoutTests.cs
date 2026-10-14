using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class FormLayoutTests
{
    [Fact]
    public void EveryFieldGoesLabelLeftWithOneColumn()
    {
        var body = new StackPanel();
        var a = new Field { Label = "Width", Input = new NumberInput() };
        var b = new Field { Label = "Resolution (PPI)", Input = new NumberInput() };
        body.Add(a);
        body.Add(b);

        int width = FormLayout.Apply(body);

        Assert.True(width > 0);
        foreach (var f in new[] { a, b })
        {
            Assert.Equal(Orientation.Horizontal, f.Orientation);
            Assert.Equal(LabelTextAlign.Right, f.LabelTextAlign);
            Assert.Equal(width, f.LabelWidth);
        }
    }

    [Fact]
    public void NestedFieldsAreFoundToo()
    {
        var body = new StackPanel();
        var inner = new StackPanel();
        var field = new Field { Label = "Depth", Input = new ComboBox() };
        inner.Add(field);
        body.Add(inner);
        FormLayout.Apply(body);
        Assert.Equal(Orientation.Horizontal, field.Orientation);
    }

    [Fact]
    public void APairHoldsBothInputsAndTheSeparator()
    {
        var w = new NumberInput();
        var h = new NumberInput();
        var pair = FormLayout.Pair(w, "×", h);
        Assert.Contains(w, pair.Children);
        Assert.Contains(h, pair.Children);
        Assert.Contains(pair.Children, c => c is Label { Text: "×" });
    }

    [Fact]
    public void APairIsNamedSoItsFixedWidthsCanBeTold()
    {
        var pair = FormLayout.Pair(new NumberInput(), "×", new NumberInput());
        Assert.Equal(FormLayout.PairName, pair.Name);
    }
}
