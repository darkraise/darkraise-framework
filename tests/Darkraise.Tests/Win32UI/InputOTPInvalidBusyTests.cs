namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// TI-9 Invalid/Busy slice (Task 8.3 Wave 1c): text-input.md InputOTP states — Invalid = all slot
/// borders <c>Destructive</c>, the value clears and the active slot returns to the first (the
/// message belongs to the wrapping Field); Busy = slots at rest with input ignored, a 16px spinner
/// + "Verifying…" Small text below the slots, focus preserved.
/// </summary>
[Collection("ThemeManager")]
public class InputOTPInvalidBusyTests
{
    private const int VkBack = 0x08;

    public InputOTPInvalidBusyTests() => ThemeManager.Initialize();

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    private static RecordingDrawingContext Paint(InputOTP otp, int w = 400, int h = 120)
    {
        var ctx = new RecordingDrawingContext();
        otp.OnPaintContent(ctx, new Rectangle(0, 0, w, h));
        return ctx;
    }

    [Fact]
    public void HasError_ClearsValue_ActiveSlotReturnsToFirst()
    {
        var otp = new InputOTP { Value = "123" };

        otp.HasError = true;

        Assert.Equal("", otp.Value);
        Assert.Equal(0, otp.ActiveSlotForTest);
        Assert.True(otp.HasError);
    }

    [Fact]
    public void HasError_PaintsEverySlotBorderDestructive()
    {
        var t = ThemeManager.Current;
        var otp = new InputOTP { HasError = true };

        var slots = Paint(otp).Rects.Where(r => r.Op == "FillRoundedRectWithBorder").ToList();
        Assert.Equal(6, slots.Count);
        Assert.All(slots, s => Assert.True(ColorEq(s.BorderColor, t.Destructive.Base)));
    }

    [Fact]
    public void TypingAgain_ClearsHasError()
    {
        var otp = new InputOTP { Value = "123456" };
        otp.HasError = true;

        otp.OnChar('9'); // retry begins — the failure marker must not outlive the rejected code

        Assert.False(otp.HasError);
        Assert.Equal("9", otp.Value);
    }

    [Fact]
    public void IsBusy_IgnoresTyping_KeepsFocusable()
    {
        var otp = new InputOTP { Value = "12" };
        otp.IsBusy = true;

        otp.OnChar('3');
        Assert.Equal("12", otp.Value);

        Assert.False(otp.OnKeyDown(VkBack));
        Assert.Equal("12", otp.Value);
        Assert.True(otp.Focusable); // focus preserved
    }

    [Fact]
    public void IsBusy_PaintsSpinnerAndVerifyingText_BelowTheSlots()
    {
        var otp = new InputOTP { IsBusy = true };

        var ctx = Paint(otp);
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "StrokePath" && r.Thickness == 2.5f)); // SpinnerArc track + arc
        var status = Assert.Single(ctx.Texts, tx => tx.Text == "Verifying…");
        var slots = ctx.Rects.Where(r => r.Op == "FillRoundedRectWithBorder").ToList();
        Assert.True(status.Y >= slots.Max(s => s.Y + s.H)); // renders below the slot row
    }

    [Fact]
    public void IsBusy_GrowsTheMeasuredHeightForTheStatusRow()
    {
        var idle = new InputOTP().MeasureOverride(new Size(500, 200)).Height;
        var busy = new InputOTP { IsBusy = true }.MeasureOverride(new Size(500, 200)).Height;

        Assert.True(busy > idle);
    }

    [Fact]
    public void IsBusy_SlotsAtRest_NoActiveAccentBorderOrCaret()
    {
        var t = ThemeManager.Current;
        var otp = new InputOTP { IsFocused = true, IsBusy = true };

        var ctx = Paint(otp);
        Assert.DoesNotContain(
            ctx.Rects,
            r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.BorderColor, t.Primary.Base)
        );
    }
}
