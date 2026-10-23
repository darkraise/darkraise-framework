using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Elements;

public class UIElementComTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    static string?[] NamesOf(UIElement[] elements)
    {
        var names = elements.Select(element => element.Name).ToArray();
        foreach (var element in elements)
            element.Dispose();
        return names;
    }

    [Fact]
    public void Getters_ReadTheObjectThroughCom()
    {
        var node = new FakeAccessible("Save") { State = ElementState.Focusable | ElementState.Default, Value = "v" };
        using var element = node.ToElement();
        Assert.Equal("Save", element.Name);
        Assert.Equal("v", element.Value);
        Assert.Null(element.Description);
        Assert.Equal(ElementRole.PushButton, element.Role);
        Assert.Equal(ElementState.Focusable | ElementState.Default, element.State);
        Assert.Equal("Press", element.DefaultAction);
        Assert.Equal(new AutoRect(10, 20, 40, 60), element.Rect);
        Assert.Equal(0, element.ChildCount);
        Assert.Empty(element.Children);
    }

    [Fact]
    public void Children_ListTheChildObjectsInOrder()
    {
        var root = new FakeAccessible("root").Add(new FakeAccessible("a"), new FakeAccessible("b"), new FakeAccessible("c"));
        using var element = root.ToElement();
        Assert.Equal(3, element.ChildCount);
        Assert.Equal(["a", "b", "c"], NamesOf(element.Children));
    }

    [Fact]
    public void SimpleChildren_AreElementsOfTheObjectThatOwnsThem()
    {
        var list = new FakeAccessible("list", ElementRole.List) { SimpleChildren = 2 }.Add(new FakeAccessible("first"));
        using var element = list.ToElement();
        var children = element.Children;
        try
        {
            Assert.Equal(["first", "list.2", "list.3"], children.Select(child => child.Name));
            Assert.Equal(ElementRole.ListItem, children[1].Role);
            Assert.Equal(0, children[1].ChildCount);
            Assert.Empty(children[1].Children);
            using var owner = children[1].Parent;
            Assert.Equal("list", owner?.Name);
        }
        finally
        {
            foreach (var child in children)
                child.Dispose();
        }
    }

    [Fact]
    public void Parent_OfAChildObject_IsItsParent()
    {
        var child = new FakeAccessible("child");
        new FakeAccessible("parent").Add(child);
        using var element = child.ToElement();
        using var parent = element.Parent;
        Assert.NotNull(parent);
        Assert.Equal("parent", parent.Name);
        using var grandparent = parent.Parent;
        Assert.Null(grandparent);
    }

    [Fact]
    public void Siblings_FollowTheParentsChildOrder()
    {
        var first = new FakeAccessible("a");
        var middle = new FakeAccessible("b");
        var last = new FakeAccessible("c");
        new FakeAccessible("root").Add(first, middle, last);
        using var element = middle.ToElement();
        using var next = element.NextSibling;
        using var previous = element.PreviousSibling;
        Assert.Equal("c", next?.Name);
        Assert.Equal("a", previous?.Name);
        using var firstElement = first.ToElement();
        using var beforeFirst = firstElement.PreviousSibling;
        Assert.Null(beforeFirst);
        using var lastElement = last.ToElement();
        using var afterLast = lastElement.NextSibling;
        Assert.Null(afterLast);
    }

    [Fact]
    public void DisposingOneElement_LeavesAnotherOverTheSameObjectWorking()
    {
        var node = new FakeAccessible("shared") { SimpleChildren = 1 };
        var first = node.ToElement();
        using var second = node.ToElement();
        var simple = second.Children.Single();
        first.Dispose();
        simple.Dispose();
        Assert.Equal("shared", second.Name);
        Assert.Equal(1, second.ChildCount);
    }

    [Fact]
    public void Dispose_ReleasesEveryReferenceTheElementHeld()
    {
        var node = new FakeAccessible("x");
        var element = node.ToElement();
        Assert.True(node.ReferenceCount > 0);
        element.Dispose();
        FakeAccessible.AssertReleased([node]);
    }

    [Fact]
    public void Getters_OfADisposedElement_ReturnTheFailureValues()
    {
        var element = new FakeAccessible("gone").Add(new FakeAccessible("child")).ToElement();
        element.Dispose();
        Assert.Null(element.Name);
        Assert.Null(element.Value);
        Assert.Equal(ElementRole.None, element.Role);
        Assert.Equal(ElementState.None, element.State);
        Assert.Equal(AutoRect.Empty, element.Rect);
        Assert.Equal(0, element.ChildCount);
        Assert.Empty(element.Children);
        Assert.Null(element.Parent);
        Assert.True(element.WndContainer.IsNull);
        element.Dispose();
    }

    [Fact]
    public void Getters_WhenTheObjectFails_ReturnTheFailureValues()
    {
        using var element = new FakeAccessible("broken")
        {
            StateResult = FakeAccessible.E_FAIL,
            RoleResult = FakeAccessible.E_FAIL,
        }.ToElement();
        Assert.Equal(ElementState.None, element.State);
        Assert.Equal(ElementRole.None, element.Role);
        Assert.Null(element.Value);
        Assert.Equal("broken", element.Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFailedRoleOrStateRead_ReleasesWhatTheObjectFilledIn(bool stateFails)
    {
        var filler = new FakeAccessible("filler");
        using (
            var element = new FakeAccessible("x")
            {
                StateResult = stateFails ? FakeAccessible.E_FAIL : FakeAccessible.S_OK,
                RoleResult = stateFails ? FakeAccessible.S_OK : FakeAccessible.E_FAIL,
                FilledOnFailure = filler,
            }.ToElement()
        )
        {
            if (stateFails)
                Assert.Equal(ElementState.None, element.State);
            else
                Assert.Equal(ElementRole.None, element.Role);
            Assert.False(element.TryReadIdentity(out _, out _, out _, Token));
        }
        FakeAccessible.AssertReleased([filler]);
    }

    [Fact]
    public void TryReadIdentity_ReadsTheRoleTheNameAndTheStateOnce()
    {
        var visits = new List<string>();
        using var element = new FakeAccessible("ok", ElementRole.Link)
        {
            State = ElementState.Focused,
            Visits = visits,
        }.ToElement();
        Assert.True(element.TryReadIdentity(out var role, out var name, out var state, Token));
        Assert.Equal(ElementRole.Link, role);
        Assert.Equal("ok", name);
        Assert.Equal(ElementState.Focused, state);
        Assert.Equal(["ok"], visits);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TryReadIdentity_FailsWhenTheStateOrTheRoleFails(bool stateFails)
    {
        using var element = new FakeAccessible("x")
        {
            StateResult = stateFails ? FakeAccessible.E_FAIL : FakeAccessible.S_OK,
            RoleResult = stateFails ? FakeAccessible.S_OK : FakeAccessible.E_FAIL,
        }.ToElement();
        Assert.False(element.TryReadIdentity(out _, out _, out _, Token));
    }

    [Theory]
    [InlineData(FakeAccessible.S_FALSE, true)]
    [InlineData(FakeAccessible.DISP_E_MEMBERNOTFOUND, true)]
    [InlineData(FakeAccessible.E_NOTIMPL, true)]
    [InlineData(FakeAccessible.E_FAIL, false)]
    public void TryReadIdentity_ReadsAMissingNameAsNone_ButFailsOnAFailingOne(int nameResult, bool readable)
    {
        using var element = new FakeAccessible("x") { NameResult = nameResult }.ToElement();
        Assert.Equal(readable, element.TryReadIdentity(out _, out var name, out _, Token));
        Assert.Null(name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TryReadIdentity_ChecksTheTokenBetweenCalls(bool cancelOnState)
    {
        using var cts = new CancellationTokenSource();
        var visits = new List<string>();
        var roleReads = 0;
        using var element = new FakeAccessible("x")
        {
            Visits = visits,
            OnStateRead = () =>
            {
                if (cancelOnState)
                    cts.Cancel();
            },
            OnRoleRead = () =>
            {
                roleReads++;
                cts.Cancel();
            },
        }.ToElement();
        Assert.ThrowsAny<OperationCanceledException>(() => element.TryReadIdentity(out _, out _, out _, cts.Token));
        Assert.Equal(cancelOnState ? 0 : 1, roleReads);
        Assert.Empty(visits);
    }

    [Fact]
    public void ReadChildren_CancelledBetweenChildren_ReleasesTheOnesItMade()
    {
        using var cts = new CancellationTokenSource();
        var root = new FakeAccessible("root")
        {
            OnChildRead = index =>
            {
                if (index == 2)
                    cts.Cancel();
            },
        }.Add(new FakeAccessible("a"), new FakeAccessible("b"), new FakeAccessible("c"));
        using (var element = root.ToElement())
            Assert.ThrowsAny<OperationCanceledException>(() => element.ReadChildren(cts.Token));
        Assert.Equal(2, root.ChildReads);
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void Navigate_KeepsOnlyTheElementItReturns()
    {
        var a1 = new FakeAccessible("a1");
        var a2 = new FakeAccessible("a2");
        var a = new FakeAccessible("a").Add(a1, a2);
        var b = new FakeAccessible("b");
        var root = new FakeAccessible("root").Add(a, b);
        using (var element = root.ToElement())
        {
            using (var grandchild = element.Navigate("firstchild", 2))
            {
                Assert.Equal("a1", grandchild?.Name);
                FakeAccessible.AssertReleased([a, a2, b]);
            }
            using (var last = element.Navigate("lastchild"))
            {
                Assert.Equal("b", last?.Name);
                FakeAccessible.AssertReleased([a, a1, a2]);
            }
        }
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void FirstMatchSearches_KeepOnlyTheElementTheyReturn()
    {
        var root = new FakeAccessible("root").Add(
            new FakeAccessible("x", ElementRole.ListItem).Add(new FakeAccessible("y")),
            new FakeAccessible("x", ElementRole.ListItem)
        );
        using (var element = root.ToElement())
        {
            using (var byName = element.FindByName("y"))
                Assert.Equal("y", byName?.Name);
            using (var byRole = element.FindByRole(ElementRole.ListItem))
                Assert.Equal("x", byRole?.Name);
        }
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void FindAll_WhenThePredicateThrows_ReleasesEverything()
    {
        var root = new FakeAccessible("root").Add(
            new FakeAccessible("a").Add(new FakeAccessible("boom")),
            new FakeAccessible("b")
        );
        using (var element = root.ToElement())
        {
            Assert.Throws<InvalidOperationException>(() =>
                element.FindAll(e => e.Name == "boom" ? throw new InvalidOperationException("boom") : true)
            );
        }
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void Children_OfAnEnumeratingObject_AreReadFromTheBatchedCall()
    {
        var child = new FakeAccessible("child").Add(new FakeAccessible("a"), new FakeAccessible("b"));
        var root = new EnumeratingAccessible("root");
        root.Add(child);
        using (var element = root.ToElement())
        {
            var children = element.Children;
            try
            {
                Assert.Single(children);
                Assert.True(root.NextCalls > 0, "the children were not read through IEnumVARIANT.Next");
                Assert.Equal(2, children[0].ChildCount);
                Assert.Equal("child", children[0].Name);
            }
            finally
            {
                foreach (var found in children)
                    found.Dispose();
            }
        }
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }
}
