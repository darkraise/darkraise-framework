namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// S-18 (Task 8.3 Wave 1c): selection.md RadioGroup Invalid row — "all unselected indicators take
/// a Destructive stroke … clears the moment a selection is made"; the atom row: "the atom shows a
/// Destructive stroke when its group is invalid". The 12px message + icon below the group belong
/// to the wrapping Field. Busy is N/A for the radio family by spec.
/// </summary>
[Collection("ThemeManager")]
public class RadioGroupInvalidTests
{
    private const int VkHome = 0x24;

    public RadioGroupInvalidTests() => ThemeManager.Initialize();

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    private static Color RingStroke(RadioButton rb)
    {
        // DrawIndicator paints the ring as the outer FillEllipse, then the inner fill over it.
        var ctx = new RecordingDrawingContext();
        rb.OnPaintContent(ctx, new Rectangle(0, 0, 120, 24));
        return ctx.Rects.First(r => r.Op == "FillEllipse").Color;
    }

    private static RadioButton Option(RadioGroup group, int index) => (RadioButton)group.Children[index];

    [Fact]
    public void HasError_UnselectedIndicators_TakeDestructiveStroke()
    {
        var t = ThemeManager.Current;
        var group = new RadioGroup().AddOption("Comfort", "comfort").AddOption("Compact", "compact");

        group.HasError = true;

        Assert.True(ColorEq(RingStroke(Option(group, 0)), t.Destructive.Base));
        Assert.True(ColorEq(RingStroke(Option(group, 1)), t.Destructive.Base));
    }

    [Fact]
    public void HasError_SelectedAtom_KeepsNeutralStroke()
    {
        var t = ThemeManager.Current;
        var group = new RadioGroup().AddOption("Comfort", "comfort").AddOption("Compact", "compact");
        Option(group, 0).OnClick();

        group.HasError = true;

        Assert.False(ColorEq(RingStroke(Option(group, 0)), t.Destructive.Base));
        Assert.True(ColorEq(RingStroke(Option(group, 1)), t.Destructive.Base));
    }

    [Fact]
    public void Selection_ClearsHasError_AndRestoresStrokes()
    {
        var t = ThemeManager.Current;
        var group = new RadioGroup().AddOption("Comfort", "comfort").AddOption("Compact", "compact");
        group.HasError = true;

        group.OnKeyDown(VkHome); // keyboard selection commits — "clears the moment a selection is made"

        Assert.False(group.HasError);
        Assert.False(ColorEq(RingStroke(Option(group, 1)), t.Destructive.Base));
    }

    [Fact]
    public void Options_AddedWhileInvalid_InheritTheStroke()
    {
        var t = ThemeManager.Current;
        var group = new RadioGroup().AddOption("Comfort", "comfort");
        group.HasError = true;

        group.AddOption("Compact", "compact");

        Assert.True(ColorEq(RingStroke(Option(group, 1)), t.Destructive.Base));
    }
}
