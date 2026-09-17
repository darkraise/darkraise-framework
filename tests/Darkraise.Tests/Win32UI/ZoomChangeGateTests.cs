namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Core;

/// <summary>
/// The deferral rules for a live zoom change, with no window attached: a change is held while a
/// gesture or a native move/size loop owns the window, repeated requests coalesce to the latest,
/// and the held value is handed over once nothing blocks it.
/// </summary>
public class ZoomChangeGateTests
{
    [Fact]
    public void Unblocked_TakesTheRequestedFactor()
    {
        var gate = new ZoomChangeGate();
        gate.Request(1.44f);

        Assert.True(gate.TryTake(out float factor));
        Assert.Equal(1.44f, factor);
    }

    [Fact]
    public void NothingRequested_TakesNothing()
    {
        var gate = new ZoomChangeGate();

        Assert.False(gate.TryTake(out _));
    }

    [Fact]
    public void Taking_ClearsThePendingValue()
    {
        var gate = new ZoomChangeGate();
        gate.Request(1.2f);
        gate.TryTake(out _);

        Assert.False(gate.HasPending);
        Assert.False(gate.TryTake(out _));
    }

    [Fact]
    public void Gesturing_HoldsTheChange()
    {
        var gate = new ZoomChangeGate { IsGesturing = true };
        gate.Request(1.2f);

        Assert.True(gate.Blocked);
        Assert.True(gate.HasPending);
        Assert.False(gate.TryTake(out _));
    }

    [Fact]
    public void SizeMove_HoldsTheChange()
    {
        var gate = new ZoomChangeGate { IsInSizeMove = true };
        gate.Request(1.2f);

        Assert.False(gate.TryTake(out _));
    }

    [Fact]
    public void RepeatedRequests_CoalesceToTheLatest()
    {
        var gate = new ZoomChangeGate { IsGesturing = true };
        gate.Request(1.2f);
        gate.Request(1.44f);
        gate.Request(0.833f);
        gate.IsGesturing = false;

        Assert.True(gate.TryTake(out float factor));
        Assert.Equal(0.833f, factor);
        Assert.False(gate.TryTake(out _));
    }

    [Fact]
    public void BothBlocksMustClear()
    {
        var gate = new ZoomChangeGate { IsGesturing = true, IsInSizeMove = true };
        gate.Request(1.2f);

        gate.IsGesturing = false;
        Assert.False(gate.TryTake(out _));

        gate.IsInSizeMove = false;
        Assert.True(gate.TryTake(out float factor));
        Assert.Equal(1.2f, factor);
    }
}
