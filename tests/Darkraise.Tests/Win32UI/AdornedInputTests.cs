namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class AdornedInputTests
{
    public AdornedInputTests() => ThemeManager.Initialize();

    [Fact]
    public void Field_IsLastDockedChild_AfterAffixesSet()
    {
        var adorned = new AdornedInput
        {
            Prefix = new Panel { Width = 20, Height = 20 },
            Suffix = new Panel { Width = 30, Height = 20 },
        };
        Assert.Equal(3, adorned.Children.Count);
        Assert.Same(adorned.InputBox, adorned.Children[^1]); // Fill child must be arranged last
    }

    [Fact]
    public void WrappedField_IsFlat_NoDoubleChrome()
    {
        var field = new TextBox();
        _ = new AdornedInput(field);
        Assert.True(field.Flat);
    }

    [Fact]
    public void TextAndPlaceholder_ProxyToInnerField()
    {
        var adorned = new AdornedInput { Placeholder = "Search", Text = "abc" };
        Assert.Equal("Search", adorned.InputBox.Placeholder);
        Assert.Equal("abc", adorned.InputBox.Text);
    }

    [Fact]
    public void HasError_TurnsBorderDestructive()
    {
        var adorned = new AdornedInput { HasError = true };
        Assert.Equal(ThemeManager.Current.Destructive.Base, adorned.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void ReplacingAffix_DetachesOldWithoutDisposing_AndReDocksFieldLast()
    {
        var adorned = new AdornedInput();
        var first = new Panel { Width = 10, Height = 10 };
        adorned.Prefix = first;
        var second = new Panel { Width = 12, Height = 10 };
        adorned.Prefix = second;

        // Caller keeps ownership of the replaced affix: it is detached from the tree (not
        // disposed), so it's still usable and NOT a child of `adorned` anymore.
        Assert.DoesNotContain(first, adorned.Children);
        Assert.Contains(second, adorned.Children);
        Assert.Same(adorned.InputBox, adorned.Children[^1]);
    }
}
