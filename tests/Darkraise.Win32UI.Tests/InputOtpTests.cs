namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class InputOtpTests
{
    public InputOtpTests() => ThemeManager.Initialize();

    private const int Back = 0x08; // VK_BACK

    [Fact]
    public void Typing_Appends_AndAutoAdvances()
    {
        var otp = new InputOTP { Length = 4 };
        otp.OnChar('1');
        otp.OnChar('2');
        Assert.Equal("12", otp.Value);
        Assert.Equal(2, otp.ActiveSlotForTest); // active = frontier (next empty)
    }

    [Fact]
    public void Backspace_RemovesLast_AndMovesBack()
    {
        var otp = new InputOTP { Length = 4 };
        otp.OnChar('1');
        otp.OnChar('2');
        otp.OnChar('3');
        otp.OnKeyDown(Back);
        Assert.Equal("12", otp.Value);
        Assert.Equal(2, otp.ActiveSlotForTest);
    }

    [Fact]
    public void Backspace_OnEmpty_IsNoOp()
    {
        var otp = new InputOTP { Length = 4 };
        otp.OnKeyDown(Back);
        Assert.Equal("", otp.Value);
        Assert.Equal(0, otp.ActiveSlotForTest);
    }

    [Fact]
    public void ActiveSlot_IsAlwaysFrontier_NeverIntermediate()
    {
        // The active slot is derived from value length, so it can never land on an
        // intermediate empty slot while later slots are filled (no gaps possible).
        var otp = new InputOTP { Length = 6 };
        otp.OnChar('a');
        otp.OnChar('b');
        otp.OnChar('c');
        Assert.Equal(3, otp.ActiveSlotForTest);
    }

    [Fact]
    public void Full_ClampsActiveSlot_AndIgnoresFurtherInput()
    {
        var otp = new InputOTP { Length = 3 };
        otp.OnChar('1');
        otp.OnChar('2');
        otp.OnChar('3');
        otp.OnChar('4'); // ignored — already full
        Assert.Equal("123", otp.Value);
        Assert.Equal(2, otp.ActiveSlotForTest); // clamped to the last slot
    }

    [Fact]
    public void Completed_FiresWhenAllSlotsFilled()
    {
        string? done = null;
        var otp = new InputOTP { Length = 2 };
        otp.Completed += v => done = v;
        otp.OnChar('1');
        Assert.Null(done);
        otp.OnChar('2');
        Assert.Equal("12", done);
    }

    [Fact]
    public void ValueChanged_FiresOnEachEdit()
    {
        int count = 0;
        var otp = new InputOTP { Length = 4 };
        otp.ValueChanged += _ => count++;
        otp.OnChar('1');
        otp.OnKeyDown(Back);
        Assert.Equal(2, count);
    }

    [Fact]
    public void Whitespace_AndControlChars_AreRejected()
    {
        var otp = new InputOTP { Length = 4 };
        otp.OnChar(' ');
        otp.OnChar('\t');
        otp.OnChar('\b');
        Assert.Equal("", otp.Value);
    }

    [Fact]
    public void Disabled_IgnoresTypingAndBackspace()
    {
        var otp = new InputOTP { Length = 4, Enabled = false };
        otp.OnChar('1');
        otp.OnKeyDown(Back);
        Assert.Equal("", otp.Value);
    }

    [Fact]
    public void Digit_IsRenderedCenteredInItsSlot()
    {
        var otp = new InputOTP { Length = 4, IsVisualNode = true };
        otp.OnChar('7');
        var size = otp.MeasureOverride(new Size(400, 100));
        otp.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(otp, ctx, otp.Width, otp.Height);

        var glyph = Assert.Single(ctx.Texts, t => t.Text == "7");
        Assert.Equal(1, glyph.HAlign); // horizontally centered
        Assert.Equal(1, glyph.VAlign); // vertically centered
    }

    [Fact]
    public void NumericOnly_RejectsNonDigits()
    {
        var otp = new InputOTP { Length = 6, NumericOnly = true };
        otp.OnChar('a');
        otp.OnChar('5');
        otp.OnChar('!');
        otp.OnChar('7');
        Assert.Equal("57", otp.Value);
    }

    [Fact]
    public void NumericOnly_Default_AllowsLetters()
    {
        var otp = new InputOTP { Length = 6 };
        otp.OnChar('a');
        Assert.Equal("a", otp.Value);
    }

    [Fact]
    public void NumericOnly_SetTrue_FiltersExistingValue()
    {
        var otp = new InputOTP { Length = 6, Value = "1a2b3" };
        Assert.Equal("1a2b3", otp.Value); // default allows any printable char
        otp.NumericOnly = true;
        Assert.Equal("123", otp.Value); // toggling on re-filters to digits
    }

    [Fact]
    public void Length_Decrease_TruncatesValue()
    {
        var otp = new InputOTP { Length = 6 };
        otp.OnChar('1');
        otp.OnChar('2');
        otp.OnChar('3');
        otp.Length = 2;
        Assert.Equal("12", otp.Value);
    }

    [Fact]
    public void Slots_FillSurfaceSunken_NotPageBackground()
    {
        var otp = new InputOTP { Length = 4, IsVisualNode = true };
        var size = otp.MeasureOverride(new Size(400, 100));
        otp.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(otp, ctx, otp.Width, otp.Height);

        var slots = ctx.Rects.Where(r => r.Op == "FillRoundedRectWithBorder").ToList();
        Assert.Equal(4, slots.Count);
        Assert.All(slots, s => Assert.Equal(ThemeManager.Current.SurfaceSunken, s.Color));
    }

    // ── §6/TI-6: keyboard focus adds the outside halo on the ACTIVE slot ──

    private static RecordingDrawingContext RenderOtp(InputOTP otp)
    {
        var size = otp.MeasureOverride(new Size(400, 100));
        otp.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(otp, ctx, otp.Width, otp.Height);
        return ctx;
    }

    [Fact]
    public void KeyboardFocus_PaintsHaloAroundActiveSlot()
    {
        var t = ThemeManager.Current;
        var otp = new InputOTP { Length = 4, IsVisualNode = true };
        otp.IsFocused = true;
        otp.IsFocusVisible = true;

        var ctx = RenderOtp(otp);
        var haloColor = t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        var halo = Assert.Single(ctx.Rects, r => r.Color.Equals(haloColor));
        Assert.Equal(ThemeTokens.FocusHaloWidth, halo.Thickness, 0.01f);
        Assert.True(halo.W < 60f, $"halo must hug one slot, was {halo.W}px wide");
    }

    [Fact]
    public void PointerFocus_NoHalo()
    {
        var t = ThemeManager.Current;
        var otp = new InputOTP { Length = 4, IsVisualNode = true };
        otp.IsFocused = true; // pointer focus: the active slot's accent border is the only feedback

        var ctx = RenderOtp(otp);
        var haloColor = t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        Assert.DoesNotContain(ctx.Rects, r => r.Color.Equals(haloColor));
    }
}
