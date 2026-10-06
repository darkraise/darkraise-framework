// tests/Darkraise.Imaging.Editor.Tests/Canvas/CaretBlinkTests.cs
using Darkraise.Imaging.Editor.Canvas;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// The caret's own animation, kept apart from anything that draws so the phase rule can be asserted
/// without a window — the same split <see cref="AntsModel"/> already makes for the marching ants, whose
/// dash offset advances on the same FX-06 frame tick.
/// </summary>
public sealed class CaretBlinkTests
{
    [Fact]
    public void ACaretStartsVisible()
    {
        // A caret that began its life in the invisible half of the cycle would leave the person who
        // just clicked staring at nothing for half a second.
        Assert.True(new CaretBlink().Visible);
    }

    [Fact]
    public void ItTurnsOffAfterOneHalfPeriod_AndBackOnAfterTheNext()
    {
        var blink = new CaretBlink();

        blink.OnTick(CaretBlink.HalfPeriodMs + 1);
        Assert.False(blink.Visible);

        blink.OnTick(CaretBlink.HalfPeriodMs);
        Assert.True(blink.Visible);
    }

    [Fact]
    public void ManySmallTicksAccumulate_TheSameAsOneLargeOne()
    {
        // The scheduler ticks at roughly 8 ms, so the phase has to survive being advanced in slivers.
        // Measured a quarter-period PAST the on/off boundary rather than exactly on it: summing a
        // hundred floats lands within an epsilon of the total, and an assertion sitting on the
        // boundary would be testing float rounding rather than accumulation.
        const float span = CaretBlink.HalfPeriodMs * 1.25f;
        var slivers = new CaretBlink();
        for (int i = 0; i < 100; i++)
            slivers.OnTick(span / 100f);
        var whole = new CaretBlink();
        whole.OnTick(span);

        Assert.False(whole.Visible); // the premise: this span really does cross the boundary
        Assert.Equal(whole.Visible, slivers.Visible);
    }

    [Fact]
    public void TypingRestartsTheCycle_SoTheCaretIsSolidWhileSomeoneTypes()
    {
        // Photoshop, Word and every text field on Windows do this. Without it, a keystroke landing in
        // the dark half of the cycle types into what looks like a dead field.
        var blink = new CaretBlink();
        blink.OnTick(CaretBlink.HalfPeriodMs + 1);
        Assert.False(blink.Visible); // the premise: it really was off

        blink.Restart();

        Assert.True(blink.Visible);
    }

    [Fact]
    public void ALiveSelectionHoldsTheCaretSteady()
    {
        // With text selected the caret is an edge of the highlight, not a separate thing to look for,
        // and a blinking edge reads as a rendering fault.
        var blink = new CaretBlink { SelectionLive = true };

        blink.OnTick(CaretBlink.HalfPeriodMs + 1);

        Assert.True(blink.Visible);
    }

    [Fact]
    public void ClearingTheSelectionResumesBlinking_FromAFreshCycle()
    {
        var blink = new CaretBlink { SelectionLive = true };
        blink.OnTick(CaretBlink.HalfPeriodMs * 10);

        blink.SelectionLive = false;

        // Not simply "off because ten half-periods elapsed": the phase held still while the selection
        // was live, so what resumes is a whole visible half, not the tail of one nobody could see.
        Assert.True(blink.Visible);
        blink.OnTick(CaretBlink.HalfPeriodMs + 1);
        Assert.False(blink.Visible);
    }
}
