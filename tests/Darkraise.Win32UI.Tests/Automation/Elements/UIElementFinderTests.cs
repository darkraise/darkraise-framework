using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Elements;

public class UIElementFinderTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    static UIElementFinder Finder() => new(WindowHandle.Null);

    static FakeAccessible Dialog() =>
        new FakeAccessible("root", ElementRole.Client).Add(
            new FakeAccessible("OK"),
            new FakeAccessible("OK"),
            new FakeAccessible("", ElementRole.List).Add(
                new FakeAccessible("a", ElementRole.ListItem),
                new FakeAccessible("a", ElementRole.ListItem)
            ),
            new FakeAccessible("Cancel")
        );

    static FakeAccessible WithHiddenParts() =>
        new FakeAccessible("root", ElementRole.Client).Add(
            new FakeAccessible("same") { State = ElementState.Invisible },
            new FakeAccessible("same"),
            new FakeAccessible("hidden") { State = ElementState.Invisible }.Add(new FakeAccessible("under")),
            new FakeAccessible("away") { State = ElementState.Offscreen }
        );

    static string?[] PathsOf(UIElementFinder finder, FakeAccessible root)
    {
        var found = finder.FindAllFrom(root.ToElement(), Token);
        var paths = found.Select(element => element.Path).ToArray();
        foreach (var element in found)
            element.Dispose();
        return paths;
    }

    static string? PathOf(UIElementFinder finder, FakeAccessible root)
    {
        using var found = finder.FindFrom(root.ToElement(), Token);
        return found?.Path;
    }

    [Fact]
    public void FindAll_NamesEachElementByRoleNameAndOccurrence()
    {
        Assert.Equal(
            [@"push button ""OK""", @"push button ""OK""#2", @"push button ""Cancel"""],
            PathsOf(Finder().WithRole(ElementRole.PushButton), Dialog())
        );
        Assert.Equal(
            [@"list/list item ""a""", @"list/list item ""a""#2"],
            PathsOf(Finder().WithRole(ElementRole.ListItem), Dialog())
        );
    }

    [Fact]
    public void FindAll_ReturnsMatchesBelowMatches()
    {
        var root = new FakeAccessible("root", ElementRole.Client).Add(
            new FakeAccessible("x").Add(new FakeAccessible("x")),
            new FakeAccessible("y")
        );
        string[] both = [@"push button ""x""", @"push button ""x""/push button ""x"""];
        Assert.Equal(both, PathsOf(Finder().WithName("x"), root));
        Assert.Equal(both, PathsOf(Finder().WithPath(@"push button ""x""").WithName("x"), root));
    }

    [Fact]
    public void FindAll_IncludesAMatchingStartElementAndItsMatchingDescendants()
    {
        var root = new FakeAccessible("root", ElementRole.Client).Add(new FakeAccessible("inner", ElementRole.Client));
        Assert.Equal(["", @"client ""inner"""], PathsOf(Finder().WithRole(ElementRole.Client), root));
    }

    [Fact]
    public void Find_ReturnsTheFirstMatchWithItsPath()
    {
        Assert.Equal(@"push button ""OK""", PathOf(Finder().WithName("OK"), Dialog()));
        Assert.Equal(@"push button ""Cancel""", PathOf(Finder().WithName("Cancel"), Dialog()));
    }

    [Fact]
    public void TheRoot_WhenItMatches_HasTheEmptyPath() =>
        Assert.Equal("", PathOf(Finder().WithRole(ElementRole.Client), Dialog()));

    [Fact]
    public void AnElementWithAnUnlistedRole_HasNoPath_NorDoesAnythingUnderIt()
    {
        var root = new FakeAccessible("root", ElementRole.Client).Add(
            new FakeAccessible("odd", (ElementRole)0x99).Add(new FakeAccessible("inner"))
        );
        using var odd = Finder().WithName("odd").FindFrom(root.ToElement(), Token);
        using var inner = Finder().WithName("inner").FindFrom(root.ToElement(), Token);
        Assert.NotNull(odd);
        Assert.NotNull(inner);
        Assert.Null(odd.Path);
        Assert.Null(inner.Path);
    }

    [Theory]
    [InlineData("state")]
    [InlineData("role")]
    [InlineData("name")]
    public void AChildThatCannotBeRead_IsSkippedWithItsSubtreeAndNotCounted(string failing)
    {
        var broken = new FakeAccessible("x")
        {
            StateResult = failing == "state" ? FakeAccessible.E_FAIL : FakeAccessible.S_OK,
            RoleResult = failing == "role" ? FakeAccessible.E_FAIL : FakeAccessible.S_OK,
            NameResult = failing == "name" ? FakeAccessible.E_FAIL : FakeAccessible.S_OK,
        }.Add(new FakeAccessible("inside"));
        var root = new FakeAccessible("root", ElementRole.Client).Add(new FakeAccessible("x"), broken, new FakeAccessible("x"));
        Assert.Equal([@"push button ""x""", @"push button ""x""#2"], PathsOf(Finder().WithName("x"), root));
        Assert.Empty(PathsOf(Finder().WithName("inside"), root));
    }

    [Fact]
    public void VisibleOnly_ByDefault_SkipsInvisibleAndOffscreenSubtrees()
    {
        Assert.Equal([@"push button ""same""#2"], PathsOf(Finder().WithName("same"), WithHiddenParts()));
        Assert.Empty(PathsOf(Finder().WithName("hidden"), WithHiddenParts()));
        Assert.Empty(PathsOf(Finder().WithName("under"), WithHiddenParts()));
        Assert.Empty(PathsOf(Finder().WithName("away"), WithHiddenParts()));
    }

    [Fact]
    public void VisibleOnly_Off_SearchesEverythingUnderTheSamePaths()
    {
        Assert.Equal(
            [@"push button ""same""", @"push button ""same""#2"],
            PathsOf(Finder().VisibleOnly(false).WithName("same"), WithHiddenParts())
        );
        Assert.Equal(
            [@"push button ""hidden""/push button ""under"""],
            PathsOf(Finder().VisibleOnly(false).WithName("under"), WithHiddenParts())
        );
        Assert.Equal([@"push button ""away"""], PathsOf(Finder().VisibleOnly(false).WithName("away"), WithHiddenParts()));
    }

    [Fact]
    public void AnInvisibleStartElement_FindsNothingUnlessVisibleOnlyIsOff()
    {
        var root = new FakeAccessible("root", ElementRole.Client) { State = ElementState.Invisible }.Add(
            new FakeAccessible("child")
        );
        Assert.Empty(PathsOf(Finder().WithName("child"), root));
        Assert.Equal([@"push button ""child"""], PathsOf(Finder().VisibleOnly(false).WithName("child"), root));
    }

    [Theory]
    [InlineData(@"push button ""OK""#2")]
    [InlineData(@"push button ""Cancel""")]
    [InlineData("list")]
    [InlineData(@"list/list item ""a""#2")]
    public void WithPath_ReachesTheNamedElement(string path) => Assert.Equal(path, PathOf(Finder().WithPath(path), Dialog()));

    [Fact]
    public void WithPath_ChecksTheReachedElementFirst_ThenItsDescendants()
    {
        Assert.Equal(
            @"push button ""Cancel""",
            PathOf(Finder().WithPath(@"push button ""Cancel""").WithName("Cancel"), Dialog())
        );
        Assert.Equal(@"list/list item ""a""", PathOf(Finder().WithPath("list").WithName("a"), Dialog()));
        Assert.Equal(
            [@"list/list item ""a""", @"list/list item ""a""#2"],
            PathsOf(Finder().WithPath("list").WithRole(ElementRole.ListItem), Dialog())
        );
        Assert.Null(PathOf(Finder().WithPath(@"push button ""Cancel""").WithName("a"), Dialog()));
    }

    [Theory]
    [InlineData(@"push button ""Nope""")]
    [InlineData(@"push button ""OK""#3")]
    [InlineData(@"list/list item ""b""")]
    [InlineData(@"push button ""OK")]
    [InlineData("bogus role")]
    public void WithPath_ThatDoesNotResolveOrParse_FindsNothing(string path)
    {
        Assert.Null(PathOf(Finder().WithPath(path), Dialog()));
        Assert.Empty(PathsOf(Finder().WithPath(path).WithRole(ElementRole.ListItem), Dialog()));
    }

    [Fact]
    public void WithPath_Empty_IsTheRoot() => Assert.Equal("", PathOf(Finder().WithPath(""), Dialog()));

    [Fact]
    public void WithPath_ThroughAHiddenElement_FindsNothingUnlessVisibleOnlyIsOff()
    {
        const string path = @"push button ""hidden""/push button ""under""";
        Assert.Null(PathOf(Finder().WithPath(path), WithHiddenParts()));
        Assert.Equal(path, PathOf(Finder().VisibleOnly(false).WithPath(path), WithHiddenParts()));
    }

    [Fact]
    public void MaxDepth_StillBoundsTheSearch()
    {
        var root = new FakeAccessible("root", ElementRole.Client).Add(
            new FakeAccessible("one").Add(new FakeAccessible("two").Add(new FakeAccessible("deep")))
        );
        Assert.Null(PathOf(Finder().WithName("deep").MaxDepth(2), root));
        Assert.Equal(
            @"push button ""one""/push button ""two""/push button ""deep""",
            PathOf(Finder().WithName("deep").MaxDepth(3), root)
        );
    }

    [Fact]
    public void MaxDepth_CountsFromTheElementAPathReaches()
    {
        var root = new FakeAccessible("root", ElementRole.Client).Add(
            new FakeAccessible("one").Add(new FakeAccessible("two").Add(new FakeAccessible("deep")))
        );
        Assert.Null(PathOf(Finder().WithPath(@"push button ""one""").WithName("deep").MaxDepth(1), root));
        Assert.Equal(
            @"push button ""one""/push button ""two""/push button ""deep""",
            PathOf(Finder().WithPath(@"push button ""one""").WithName("deep").MaxDepth(2), root)
        );
    }

    [Fact]
    public void WithState_MatchesTheStateTheSearchReadOnce()
    {
        var stateReads = 0;
        var root = new FakeAccessible("root", ElementRole.Client).Add(
            new FakeAccessible("a") { State = ElementState.Focusable },
            new FakeAccessible("b") { State = ElementState.Focusable | ElementState.Focused, OnStateRead = () => stateReads++ },
            new FakeAccessible("c") { State = ElementState.Focusable }
        );
        Assert.Equal(@"push button ""b""", PathOf(Finder().WithState(ElementState.Focused), root));
        Assert.Equal(1, stateReads);
        Assert.Equal(
            [@"push button ""a""", @"push button ""b""", @"push button ""c"""],
            PathsOf(Finder().WithState(ElementState.Focusable), root)
        );
        Assert.Empty(PathsOf(Finder().WithState(ElementState.Selected), root));
    }

    [Fact]
    public void WithValue_StillReadsTheValue()
    {
        var root = new FakeAccessible("root", ElementRole.Client).Add(
            new FakeAccessible("f") { Value = "one" },
            new FakeAccessible("f") { Value = "two" }
        );
        Assert.Equal(@"push button ""f""#2", PathOf(Finder().WithValue("two"), root));
    }

    [Theory]
    [InlineData("state")]
    [InlineData("role")]
    [InlineData("children")]
    public void Cancellation_IsCheckedBetweenTheCallsIntoTheApplication(string where)
    {
        using var cts = new CancellationTokenSource();
        var visits = new List<string>();
        var target = new FakeAccessible("item-2")
        {
            Visits = visits,
            OnStateRead = () =>
            {
                if (where == "state")
                    cts.Cancel();
            },
            OnRoleRead = () =>
            {
                if (where == "role")
                    cts.Cancel();
            },
        };
        var root = new FakeAccessible("root", ElementRole.Client)
        {
            Visits = visits,
            OnChildRead = index =>
            {
                if (where == "children" && index == 3)
                    cts.Cancel();
            },
        }.Add(
            new FakeAccessible("item-0") { Visits = visits },
            new FakeAccessible("item-1") { Visits = visits },
            target,
            new FakeAccessible("item-3") { Visits = visits }
        );

        Assert.ThrowsAny<OperationCanceledException>(() => Finder().WithName("none").FindFrom(root.ToElement(), cts.Token));
        string[] expected = where == "children" ? ["root"] : ["root", "item-0", "item-1"];
        Assert.Equal(expected, visits);
        Assert.Equal(where == "children" ? 3 : 4, root.ChildReads);
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Theory]
    [InlineData("list state")]
    [InlineData("list children")]
    [InlineData("item role")]
    public void AWalkAlongAPath_CancelledPartway_StopsAndReleasesEverything(string where)
    {
        using var cts = new CancellationTokenSource();
        var visits = new List<string>();
        var list = new FakeAccessible("", ElementRole.List)
        {
            Visits = visits,
            OnStateRead = () =>
            {
                if (where == "list state")
                    cts.Cancel();
            },
            OnChildRead = index =>
            {
                if (where == "list children" && index == 1)
                    cts.Cancel();
            },
        }.Add(
            new FakeAccessible("a", ElementRole.ListItem) { Visits = visits },
            new FakeAccessible("a", ElementRole.ListItem)
            {
                Visits = visits,
                OnRoleRead = () =>
                {
                    if (where == "item role")
                        cts.Cancel();
                },
            }
        );
        var root = new FakeAccessible("root", ElementRole.Client) { Visits = visits }.Add(
            new FakeAccessible("OK") { Visits = visits },
            list
        );

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Finder().WithPath(@"list/list item ""a""#2").FindFrom(root.ToElement(), cts.Token)
        );
        string[] expected = where switch
        {
            "list state" => ["root", "OK"],
            "list children" => ["root", "OK", ""],
            _ => ["root", "OK", "", "a"],
        };
        Assert.Equal(expected, visits);
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void APreCancelledSearch_ReleasesTheRoot()
    {
        var root = Dialog();
        var cancelled = new CancellationToken(canceled: true);
        Assert.ThrowsAny<OperationCanceledException>(() => Finder().WithName("OK").FindFrom(root.ToElement(), cancelled));
        Assert.ThrowsAny<OperationCanceledException>(() => Finder().WithName("OK").FindAllFrom(root.ToElement(), cancelled));
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void AMatchingError_ReleasesEverything()
    {
        var root = Dialog();
        Assert.ThrowsAny<ArgumentException>(() => Finder().WithName("**r [").FindFrom(root.ToElement(), Token));
        Assert.ThrowsAny<ArgumentException>(() => Finder().WithName("**r [").FindAllFrom(root.ToElement(), Token));
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void ACancelledFindAll_ReleasesWhatItCollected()
    {
        using var cts = new CancellationTokenSource();
        var root = new FakeAccessible("root", ElementRole.Client).Add(
            new FakeAccessible("a"),
            new FakeAccessible("b") { OnNameRead = cts.Cancel },
            new FakeAccessible("c")
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            Finder().WithRole(ElementRole.PushButton).FindAllFrom(root.ToElement(), cts.Token)
        );
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }

    [Fact]
    public void ASearch_KeepsOnlyTheElementsItReturns()
    {
        var root = Dialog();
        var found = Finder().WithRole(ElementRole.ListItem).FindAllFrom(root.ToElement(), Token);
        Assert.Equal(2, found.Length);
        FakeAccessible.AssertReleased(root.SelfAndDescendants.Where(node => node.NodeName != "a"));
        foreach (var element in found)
            element.Dispose();
        using (var cancel = Finder().WithName("Cancel").FindFrom(root.ToElement(), Token))
        {
            Assert.NotNull(cancel);
            FakeAccessible.AssertReleased(root.SelfAndDescendants.Where(node => node.NodeName != "Cancel"));
        }
        FakeAccessible.AssertReleased(root.SelfAndDescendants);
    }
}
