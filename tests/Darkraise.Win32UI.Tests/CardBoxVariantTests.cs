namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CardBoxVariantTests
{
    public CardBoxVariantTests() => ThemeManager.Initialize();

    [Fact]
    public void Card_SemanticVariants_RecolourBorderToTokenSet()
    {
        var t = ThemeManager.Current;
        var card = new Card();
        Assert.Null(card.BorderColor); // Default → neutral border (driven by ShowBorder, not an override)

        card.BorderVariant = SemanticVariant.Success;
        Assert.Equal(t.Success.Base, card.BorderColor);
        card.BorderVariant = SemanticVariant.Info;
        Assert.Equal(t.Info.Base, card.BorderColor);
        card.BorderVariant = SemanticVariant.Warning;
        Assert.Equal(t.Warning.Base, card.BorderColor);
        card.BorderVariant = SemanticVariant.Destructive;
        Assert.Equal(t.Destructive.Base, card.BorderColor);
        card.BorderVariant = SemanticVariant.Accent;
        Assert.Equal(t.Primary.Base, card.BorderColor);

        card.BorderVariant = SemanticVariant.Default;
        Assert.Null(card.BorderColor);
    }

    [Fact]
    public void Card_CustomVariant_UsesCustomColorWithAccentFallback()
    {
        var card = new Card { BorderVariant = SemanticVariant.Custom };
        Assert.Equal(ThemeManager.Current.Primary.Base, card.BorderColor); // unset custom → accent fallback

        var teal = AccentColor.GetBaseColor(AccentPreset.Teal); // one of the 18 theme swatches
        card.CustomBorderColor = teal;
        Assert.Equal(teal, card.BorderColor);

        var arbitrary = new Color(123, 45, 67);
        card.CustomBorderColor = arbitrary; // any colour
        Assert.Equal(arbitrary, card.BorderColor);
    }

    [Fact]
    public void Box_BorderVariant_ColoursBorderEvenWithoutBordered()
    {
        var t = ThemeManager.Current;
        var box = new Box();
        Assert.Null(box.BorderColor); // Box has no border by default

        box.BorderVariant = SemanticVariant.Destructive;
        Assert.Equal(t.Destructive.Base, box.BorderColor); // coloured border shows without Bordered

        box.BorderVariant = SemanticVariant.Default;
        Assert.Null(box.BorderColor); // back to the Bordered-driven neutral border
    }

    [Fact]
    public void Box_CustomBorder_AcceptsArbitraryColour()
    {
        var box = new Box { CustomBorderColor = new Color(9, 8, 7), BorderVariant = SemanticVariant.Custom };
        Assert.Equal(new Color(9, 8, 7), box.BorderColor);
    }

    [Fact]
    public void CustomColourSetBeforeVariant_AppliesOnceCustomSelected()
    {
        var card = new Card();
        card.CustomBorderColor = new Color(1, 2, 3); // variant still Default → no border override yet
        Assert.Null(card.BorderColor);

        card.BorderVariant = SemanticVariant.Custom;
        Assert.Equal(new Color(1, 2, 3), card.BorderColor);
    }
}
