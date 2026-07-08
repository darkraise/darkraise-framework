namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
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

    [Fact]
    public void Builder_Prefix_MaterializesAdornedInput()
    {
        Control c = View.TextBox().Prefix(View.Icon(IconKind.Search));
        Assert.IsType<AdornedInput>(c);
    }

    [Fact]
    public void Builder_Plain_MaterializesBareTextBox()
    {
        Control c = View.TextBox();
        Assert.IsType<TextBox>(c);
    }

    [Fact]
    public void Builder_LeadingIcon_AddsMutedSearchIconPrefix()
    {
        var adorned = Assert.IsType<AdornedInput>((Control)View.TextBox().LeadingIcon(IconKind.Search));
        var icon = Assert.IsType<Icon>(adorned.Prefix);
        Assert.Equal(IconKind.Search, icon.Kind);
        Assert.Equal(16f, icon.IconSize);
        Assert.Equal(ThemeColor.Muted, icon.Color);
    }

    [Fact]
    public void Builder_SuffixThenPlaceholder_ChainsToInnerField()
    {
        var adorned = Assert.IsType<AdornedInput>((Control)View.TextBox().Suffix(new Panel()).Placeholder("Go"));
        Assert.Equal("Go", adorned.InputBox.Placeholder);
    }

    [Fact]
    public void Builder_TwoAffixesOnSameBuilder_ReuseSingleWrapper()
    {
        var tb = View.TextBox();
        Control viaPrefix = tb.Prefix(new Panel { Width = 10, Height = 10 });
        Control viaSuffix = tb.Suffix(new Panel { Width = 12, Height = 10 });

        // Both affix calls on the same TextBoxBuilder must upgrade to ONE AdornedInput,
        // not two wrappers each re-parenting the same field.
        Assert.Same(viaPrefix, viaSuffix);
        var adorned = Assert.IsType<AdornedInput>(viaPrefix);
        Assert.NotNull(adorned.Prefix);
        Assert.NotNull(adorned.Suffix);
        Assert.Same(adorned.InputBox, adorned.Children[^1]);
    }
}
