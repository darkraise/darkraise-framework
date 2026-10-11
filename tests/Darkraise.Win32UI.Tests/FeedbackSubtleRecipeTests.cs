namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

// Task 3.5 (SF-3/SF-4): Alert and Avatar adopt the §3.4 semantic subtle recipe — hue in the icon/border/fill,
// text stays neutral. NotificationCard (SF-1) and Banner (SF-5) are covered in NotificationTests.cs and
// BannerTests.cs respectively, alongside the pre-existing tests for those controls.

[Collection("ThemeManager")]
public class AlertSubtleRecipeTests
{
    public AlertSubtleRecipeTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(Alert alert, int w = 300, int h = 100)
    {
        alert.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(alert);
        alert.ArrangeOverride(new Rectangle(0, 0, w, h));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(alert, ctx, w, h);
        return ctx;
    }

    [Theory]
    [InlineData(SemanticVariant.Info, IconKind.Info)]
    [InlineData(SemanticVariant.Success, IconKind.CircleCheck)]
    [InlineData(SemanticVariant.Warning, IconKind.TriangleAlert)]
    [InlineData(SemanticVariant.Destructive, IconKind.CircleX)]
    public void FixedGlyph_MapsEachSemanticVariant(SemanticVariant variant, IconKind expected) =>
        Assert.Equal(expected, variant.FixedGlyph());

    [Theory]
    [InlineData(SemanticVariant.Default)]
    [InlineData(SemanticVariant.Accent)]
    public void FixedGlyph_IsNull_ForNeutralVariants(SemanticVariant variant) => Assert.Null(variant.FixedGlyph());

    [Fact]
    public void Default_UsesNeutralFill_AndNeutralBorder_NoIcon()
    {
        var tokens = ThemeManager.Current;
        var alert = new Alert { Variant = SemanticVariant.Default, Title = "Heads up" };
        Assert.Equal(tokens.Surface1, alert.CurrentBoxStyle.Background);
        Assert.Equal(tokens.Border, alert.CurrentBoxStyle.BorderColor);

        var ctx = Render(alert);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Accent_UsesPrimarySubtleFill_AndPrimaryBorder_NoFixedIcon()
    {
        var tokens = ThemeManager.Current;
        var alert = new Alert { Variant = SemanticVariant.Accent, Title = "New feature" };
        Assert.Equal(tokens.Primary.Base.WithAlpha(36), alert.CurrentBoxStyle.Background);
        Assert.Equal(tokens.Primary.Base, alert.CurrentBoxStyle.BorderColor);

        var ctx = Render(alert);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Theory]
    [InlineData(SemanticVariant.Info)]
    [InlineData(SemanticVariant.Success)]
    [InlineData(SemanticVariant.Warning)]
    [InlineData(SemanticVariant.Destructive)]
    public void SemanticVariant_PaintsSubtleFill_VariantBorder_AndFixedGlyphInSubtleForeground(SemanticVariant variant)
    {
        var tokens = ThemeManager.Current;
        var set = variant.Colors(tokens)!;
        var alert = new Alert { Variant = variant, Title = "Something happened" };

        // §3.4 subtle fill: variant Base @14% (α36) — never a pre-blended lerp constant.
        Assert.Equal(set.Base.WithAlpha(36), alert.CurrentBoxStyle.Background);
        Assert.Equal(set.Base, alert.CurrentBoxStyle.BorderColor);

        var ctx = Render(alert);
        var stroke = Assert.Single(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Equal(ThemeTokens.SubtleForegroundFor(set), stroke.Color);
    }

    [Fact]
    public void Title_IsAlwaysForeground_NeverTintedByVariant_RegressionForDestructive()
    {
        var tokens = ThemeManager.Current;
        var alert = new Alert { Variant = SemanticVariant.Destructive, Title = "Payment failed" };
        var ctx = Render(alert);
        var title = ctx.Texts.Single(t => t.Text == "Payment failed");
        Assert.Equal(tokens.Foreground, title.Color);
        Assert.NotEqual(tokens.Destructive.Base, title.Color);
    }

    [Fact]
    public void Body_IsAlwaysForegroundMuted()
    {
        var tokens = ThemeManager.Current;
        var alert = new Alert
        {
            Variant = SemanticVariant.Warning,
            Title = "T",
            Description = "Body text",
        };
        var ctx = Render(alert);
        var body = ctx.Texts.Single(t => t.Text == "Body text");
        Assert.Equal(tokens.ForegroundMuted, body.Color);
    }

    [Fact]
    public void FixedGlyph_ShiftsTitleRight_ByIconSizePlusSpacingMdGap()
    {
        var tokens = ThemeManager.Current;
        var withIcon = new Alert { Variant = SemanticVariant.Info, Title = "Heads up" };
        var withoutIcon = new Alert { Variant = SemanticVariant.Default, Title = "Heads up" };
        float xWith = Render(withIcon).Texts.Single(t => t.Text == "Heads up").X;
        float xWithout = Render(withoutIcon).Texts.Single(t => t.Text == "Heads up").X;
        // 16px leading glyph (design-system.md §8 / feedback.md Alert anatomy) + SpacingMd gap.
        Assert.Equal(xWithout + 16f + tokens.SpacingMd, xWith);
    }
}

[Collection("ThemeManager")]
public class AvatarIdentityRecipeTests
{
    public AvatarIdentityRecipeTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(Avatar avatar)
    {
        avatar.IsVisualNode = true;
        avatar.ArrangeOverride(new Rectangle(0, 0, 32, 32));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(avatar, ctx, 32, 32);
        return ctx;
    }

    [Fact]
    public void Neutral_Default_UsesSurface3Fill_ForegroundInitials_OnePixelBorder()
    {
        var tokens = ThemeManager.Current;
        var avatar = new Avatar { Initials = "JD" };
        Assert.Equal(tokens.Surface3, avatar.CurrentBoxStyle.Background);
        Assert.Equal(tokens.Border, avatar.CurrentBoxStyle.BorderColor);
        Assert.Equal(1f, avatar.CurrentBoxStyle.BorderWidth);

        var ctx = Render(avatar);
        var text = ctx.Texts.Single(t => t.Text == "JD");
        Assert.Equal(tokens.Foreground, text.Color);
    }

    [Fact]
    public void Neutral_Default_NeverPaintsSolidPrimary_RegressionForClickableLook()
    {
        // §1.3: a solid-Primary avatar reads as clickable — every default avatar used to be one.
        var tokens = ThemeManager.Current;
        var avatar = new Avatar { Initials = "JD" };
        Assert.NotEqual(tokens.Primary.Base, avatar.CurrentBoxStyle.Background);
        Assert.NotEqual(tokens.Primary.Foreground, Render(avatar).Texts.Single(t => t.Text == "JD").Color);
    }

    [Fact]
    public void IdentityColor_UsesChartColorSubtleFill_AndChartColorInitials_NoBorder()
    {
        var tokens = ThemeManager.Current;
        var avatar = new Avatar
        {
            Initials = "AL",
            IdentityKey = "user-42",
            UseIdentityColor = true,
        };
        var expected = tokens.ChartColors[(int)(Avatar.IdentityHash("user-42") % (uint)tokens.ChartColors.Length)];

        Assert.Equal(expected.WithAlpha(36), avatar.CurrentBoxStyle.Background);
        Assert.Null(avatar.CurrentBoxStyle.BorderColor);

        var ctx = Render(avatar);
        var text = ctx.Texts.Single(t => t.Text == "AL");
        Assert.Equal(expected, text.Color);
    }

    [Fact]
    public void IdentityColor_FallsBackToInitials_WhenIdentityKeyUnset()
    {
        var tokens = ThemeManager.Current;
        var avatar = new Avatar { Initials = "JD", UseIdentityColor = true };
        var expected = tokens.ChartColors[(int)(Avatar.IdentityHash("JD") % (uint)tokens.ChartColors.Length)];
        Assert.Equal(expected.WithAlpha(36), avatar.CurrentBoxStyle.Background);
    }

    [Fact]
    public void IdentityColor_IsStableAcrossInstances_SameKeyTwice_SameColor()
    {
        // status.md: "hash identity → color once per identity key, so a person keeps their hue across
        // every view and session" — must not use string.GetHashCode (randomized per process).
        var a1 = new Avatar { IdentityKey = "alice", UseIdentityColor = true };
        var a2 = new Avatar { IdentityKey = "alice", UseIdentityColor = true };
        Assert.Equal(a1.CurrentBoxStyle.Background, a2.CurrentBoxStyle.Background);
    }

    [Fact]
    public void IdentityColor_SpreadsAcrossDifferentKeys()
    {
        var tokens = ThemeManager.Current;
        var keys = new[] { "alice", "bob", "carol", "dave", "erin", "frank", "grace" };
        var buckets = keys.Select(k => Avatar.IdentityHash(k) % (uint)tokens.ChartColors.Length).Distinct().Count();
        Assert.True(buckets > 1, "expected more than one distinct chart-color bucket across 7 varied identity keys");
    }

    [Fact]
    public void CustomBackground_WinsOverIdentityColor_AndStaysBorderless()
    {
        var tokens = ThemeManager.Current;
        var custom = tokens.Success.Base;
        var avatar = new Avatar
        {
            IdentityKey = "alice",
            UseIdentityColor = true,
            CustomBackground = custom,
        };
        Assert.Equal(custom, avatar.CurrentBoxStyle.Background);
        Assert.Null(avatar.CurrentBoxStyle.BorderColor);
    }
}
