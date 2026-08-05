namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class ContainerControlTests
{
    [Fact]
    public void BringToFront_MovesTheChildToTheEnd()
    {
        var parent = new Panel();
        var a = new Panel();
        var b = new Panel();
        parent.Add(a);
        parent.Add(b);

        parent.BringToFront(a);

        Assert.Same(a, parent.Children[^1]);
        Assert.Same(b, parent.Children[0]);
    }

    [Fact]
    public void BringToFront_IsANoOpForAControlThatIsNotAChild()
    {
        var parent = new Panel();
        var a = new Panel();
        parent.Add(a);

        parent.BringToFront(new Panel());

        Assert.Same(a, Assert.Single(parent.Children));
    }
}
