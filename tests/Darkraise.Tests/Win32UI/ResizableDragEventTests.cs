namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class ResizableDragEventTests
{
    [Fact]
    public void Committed_event_reports_the_new_fraction()
    {
        var split = new Resizable { Left = new Panel(), Right = new Panel() };
        float? seen = null;
        split.LeftFractionCommitted += f => seen = f;

        split.SimulateHandleDragForTest(0.31f);

        Assert.NotNull(seen);
        Assert.Equal(0.31f, seen!.Value, 3);
    }

    [Fact]
    public void Setting_the_fraction_directly_does_not_raise_it()
    {
        var split = new Resizable { Left = new Panel(), Right = new Panel() };
        bool raised = false;
        split.LeftFractionCommitted += _ => raised = true;

        split.LeftFraction = 0.4f;

        Assert.False(raised);
    }
}
