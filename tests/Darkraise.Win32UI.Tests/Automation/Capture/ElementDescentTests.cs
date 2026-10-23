using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public class ElementDescentTests
{
    const nint Window = 0x1234;

    static CancellationToken Token => TestContext.Current.CancellationToken;

    static FakeAccessible Node(
        string name,
        ElementRole role,
        (int, int, int, int) location,
        ElementState state = ElementState.None
    ) => new(name, role) { Location = location, State = state };

    // The client root (0, 0, 400, 300) holds, in order: a window "Save" whose identity does not read, a hidden window
    // "Save", a visible window "Save" whose button is inset by a one-pixel border, a grouping with no extent around
    // "Inner", the panes "Wide" and "Big" (Big inside Wide) with "Small" in Big, and the buttons "A" and "B", which
    // have the same rect.
    static FakeAccessible Tree()
    {
        var unreadable = Node("Save", ElementRole.Window, (0, 0, 400, 300));
        unreadable.StateResult = FakeAccessible.E_FAIL;
        return Node("Root", ElementRole.Client, (0, 0, 400, 300))
            .Add(
                unreadable,
                Node("Save", ElementRole.Window, (0, 0, 100, 30), ElementState.Invisible)
                    .Add(Node("Save", ElementRole.PushButton, (0, 0, 100, 30))),
                Node("Save", ElementRole.Window, (100, 0, 100, 30))
                    .Add(
                        Node("", ElementRole.TitleBar, (100, 0, 100, 30), ElementState.Invisible),
                        Node("Save", ElementRole.PushButton, (101, 1, 98, 28))
                    ),
                Node("", ElementRole.Grouping, (0, 0, 0, 0)).Add(Node("Inner", ElementRole.PushButton, (200, 100, 50, 20))),
                Node("Wide", ElementRole.Pane, (0, 140, 400, 160)),
                Node("Big", ElementRole.Pane, (0, 150, 400, 150)).Add(Node("Small", ElementRole.PushButton, (10, 160, 40, 20))),
                Node("A", ElementRole.PushButton, (300, 0, 50, 50)),
                Node("B", ElementRole.PushButton, (300, 0, 50, 50))
            );
    }

    [Theory]
    [InlineData(150, 15, "push button", "Save", "window \"Save\"#2/push button \"Save\"", 101, 1, 199, 29)]
    [InlineData(100, 0, "push button", "Save", "window \"Save\"#2/push button \"Save\"", 101, 1, 199, 29)]
    [InlineData(50, 15, "client", "Root", "", 0, 0, 400, 300)]
    [InlineData(210, 105, "push button", "Inner", "grouping/push button \"Inner\"", 200, 100, 250, 120)]
    [InlineData(20, 170, "push button", "Small", "pane \"Big\"/push button \"Small\"", 10, 160, 50, 180)]
    [InlineData(310, 10, "push button", "A", "push button \"A\"", 300, 0, 350, 50)]
    public void ThePoint_IsPickedWithTheFindersPath(
        int x,
        int y,
        string role,
        string name,
        string path,
        int left,
        int top,
        int right,
        int bottom
    )
    {
        var root = Tree();
        var picked = ElementDescent.From(root.ToElement(), Window, new AutoPoint(x, y), Token);
        Assert.Equal(new PickedElement(new(Window), role, name, path, new AutoRect(left, top, right, bottom)), picked);
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void ACancelledDescent_Throws_AndReleasesEveryElement()
    {
        var root = Tree();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            ElementDescent.From(root.ToElement(), Window, new AutoPoint(150, 15), cancelled.Token)
        );
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void ARootWhoseIdentityDoesNotRead_PicksNothing()
    {
        var root = Node("Root", ElementRole.Client, (0, 0, 400, 300));
        root.RoleResult = FakeAccessible.E_FAIL;
        Assert.Null(ElementDescent.From(root.ToElement(), Window, new AutoPoint(5, 5), Token));
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }
}
