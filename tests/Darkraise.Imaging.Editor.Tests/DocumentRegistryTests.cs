using System.Collections.Specialized;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class DocumentRegistryTests
{
    private static (EditorDocument Workspace, FakeDocumentSurface Surface, TrackingFrameSource Frames) New(string title)
    {
        var surface = new FakeDocumentSurface();
        var workspace = new EditorDocument(surface, title, post: a => a());
        var frames = (TrackingFrameSource)workspace.EnsureFrames(new SizeI(320, 240), MonitorProfileId.Default);
        return (workspace, surface, frames);
    }

    [Fact]
    public void Add_ActivatesTheNewWorkspace_AndDeactivatesThePrevious()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        var b = New("b.png");
        var activeChanges = 0;
        registry.ActiveChanged += (_, _) => activeChanges++;

        registry.Add(a.Workspace);
        registry.Add(b.Workspace);

        Assert.Equal([a.Workspace, b.Workspace], registry.Workspaces);
        Assert.Same(b.Workspace, registry.Active);
        Assert.Equal(2, activeChanges);
        // Only the active workspace renders. These are counters on the real
        // IFrameSource port, not booleans the test itself flipped.
        Assert.Equal(1, a.Frames.ResumeCount);
        Assert.Equal(2, a.Frames.SuspendCount); // one at creation, one on deactivation
        Assert.Equal(1, b.Frames.ResumeCount);
        Assert.Equal(1, b.Frames.SuspendCount);
    }

    /// <summary>
    /// A real port call (here, the new workspace's own frame source failing to resume) forces SetActive to throw
    /// from inside Add's own registration window, rather than from a contrived stand-in. This is the
    /// empty-registry case: there is no prior workspace for Active to fall back to, so the only correct
    /// post-state is Active == null, matching Workspaces being empty.
    /// </summary>
    [Fact]
    public void Add_WhenSetActiveThrows_LeavesNoWorkspaceBehind()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        var fault = new InvalidOperationException("resume failed");
        a.Frames.ResumeThrows = fault;

        var thrown = Assert.Throws<InvalidOperationException>(() => registry.Add(a.Workspace));

        Assert.Same(fault, thrown);
        Assert.Empty(registry.Workspaces);
        Assert.Null(registry.Active); // not the failed, unregistered workspace
    }

    /// <summary>
    /// The discriminating case: a prior workspace is already active when the second Add's own
    /// activation fails. The rollback must restore the PRIOR state, not merely clear it — Active has to
    /// still be the workspace that was genuinely showing before the failed Add started, and it must
    /// still be functionally active (never suspended, since SetActive's new ordering never touches the
    /// outgoing workspace until the incoming one's Activate() has already succeeded).
    /// </summary>
    [Fact]
    public void Add_WhenSetActiveThrows_WithAPriorActiveWorkspace_LeavesItActive()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        registry.Add(a.Workspace);
        var b = New("b.png");
        var fault = new InvalidOperationException("resume failed");
        b.Frames.ResumeThrows = fault;

        var thrown = Assert.Throws<InvalidOperationException>(() => registry.Add(b.Workspace));

        Assert.Same(fault, thrown);
        Assert.Equal([a.Workspace], registry.Workspaces);
        Assert.Same(a.Workspace, registry.Active);
        Assert.True(a.Workspace.IsActive);
        Assert.Equal(1, a.Frames.SuspendCount); // only the creation-time suspend; never deactivated
    }

    [Fact]
    public void SetActive_ToTheAlreadyActiveWorkspace_ChangesNothing()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        registry.Add(a.Workspace);
        var activeChanges = 0;
        registry.ActiveChanged += (_, _) => activeChanges++;

        registry.SetActive(a.Workspace);

        Assert.Equal(0, activeChanges);
        Assert.Equal(1, a.Frames.ResumeCount);
        Assert.Equal(1, a.Frames.FullFrameCount);
    }

    [Fact]
    public void SetActive_ToAnUnregisteredWorkspace_Throws()
    {
        var registry = new DocumentRegistry();
        var stray = New("stray.png");

        Assert.Throws<InvalidOperationException>(() => registry.SetActive(stray.Workspace));
    }

    [Fact]
    public async Task CloseAsync_OfAnInactiveWorkspace_LeavesTheActiveOneAlone()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        var b = New("b.png");
        var c = New("c.png");
        registry.Add(a.Workspace);
        registry.Add(b.Workspace);
        registry.Add(c.Workspace);
        var activeChanges = 0;
        registry.ActiveChanged += (_, _) => activeChanges++;

        await registry.CloseAsync(b.Workspace);

        Assert.Equal([a.Workspace, c.Workspace], registry.Workspaces);
        Assert.Same(c.Workspace, registry.Active);
        Assert.Equal(0, activeChanges);
        Assert.Equal(1, b.Surface.CloseCount);
        Assert.Equal(1, b.Frames.DisposeCount);
    }

    [Fact]
    public async Task CloseAsync_OfTheActiveWorkspace_PromotesTheNeighbour()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        var b = New("b.png");
        var c = New("c.png");
        registry.Add(a.Workspace);
        registry.Add(b.Workspace);
        registry.Add(c.Workspace);
        registry.SetActive(b.Workspace);

        await registry.CloseAsync(b.Workspace);

        // Active must name the promoted neighbour: clearing it here would leave a non-empty tab strip
        // with no canvas and no welcome view.
        Assert.Same(c.Workspace, registry.Active);
        Assert.True(c.Workspace.IsActive);
        Assert.Equal(1, b.Surface.CloseCount);
    }

    [Fact]
    public async Task CloseAsync_OfTheActiveLastWorkspace_PromotesThePrecedingOne()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        var b = New("b.png");
        var c = New("c.png");
        registry.Add(a.Workspace);
        registry.Add(b.Workspace);
        registry.Add(c.Workspace); // Add activates, so c is active and last

        await registry.CloseAsync(c.Workspace);

        // There is no tab to the right to slide in, so the promotion has to walk left instead.
        Assert.Same(b.Workspace, registry.Active);
        Assert.True(b.Workspace.IsActive);
        Assert.Equal([a.Workspace, b.Workspace], registry.Workspaces);
    }

    [Fact]
    public async Task CloseAsync_RepointsActive_BeforeTheCollectionChangeIsObservable()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        var b = New("b.png");
        registry.Add(a.Workspace);
        registry.Add(b.Workspace); // b is active
        var observed = new List<(EditorDocument? Active, bool Registered)>();
        ((INotifyCollectionChanged)registry.Workspaces).CollectionChanged += (_, _) =>
            observed.Add((registry.Active, registry.Active is { } w && registry.Workspaces.Contains(w)));

        await registry.CloseAsync(b.Workspace);

        // Every CollectionChanged handler may read Active. Removing first and repointing after
        // publishes a window in which Active names a workspace that is no longer in Workspaces.
        var seen = Assert.Single(observed);
        Assert.Same(a.Workspace, seen.Active);
        Assert.True(seen.Registered);
        Assert.True(a.Workspace.IsActive); // and the promotion has already taken effect
    }

    [Fact]
    public async Task CloseAsync_OfTheLastWorkspace_ClearsActive_BeforeTheCollectionChange()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        registry.Add(a.Workspace);
        var observed = new List<EditorDocument?>();
        var wasEmpty = false;
        ((INotifyCollectionChanged)registry.Workspaces).CollectionChanged += (_, _) =>
        {
            observed.Add(registry.Active);
            wasEmpty = registry.Workspaces.Count == 0;
        };

        await registry.CloseAsync(a.Workspace);

        Assert.Null(Assert.Single(observed));
        Assert.True(wasEmpty); // positive control: the handler really ran after the removal
        Assert.False(a.Workspace.IsActive);
    }

    [Fact]
    public async Task CloseAsync_RaisesActiveChanged_AfterTheRemovalHasBeenPublished()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        var b = New("b.png");
        registry.Add(a.Workspace);
        registry.Add(b.Workspace);
        var order = new List<string>();
        ((INotifyCollectionChanged)registry.Workspaces).CollectionChanged += (_, _) => order.Add("collection");
        registry.ActiveChanged += (_, _) => order.Add("active");

        await registry.CloseAsync(b.Workspace);

        // ActiveChanged is the correction signal: raising it while the closed workspace is still in
        // Workspaces would have consumers re-read a registry that has not finished changing.
        Assert.Equal(["collection", "active"], order);
    }

    [Fact]
    public async Task CloseAsync_OfTheLastWorkspace_ClearsActive_AndRaisesOnce()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        registry.Add(a.Workspace);
        var activeChanges = 0;
        registry.ActiveChanged += (_, _) => activeChanges++;

        await registry.CloseAsync(a.Workspace);

        Assert.Empty(registry.Workspaces);
        Assert.Null(registry.Active);
        Assert.Equal(1, activeChanges);
        Assert.Equal(1, a.Surface.CloseCount);
    }

    [Fact]
    public async Task CloseAsync_OfAnUnknownWorkspace_IsANoOp()
    {
        var registry = new DocumentRegistry();
        var a = New("a.png");
        var stray = New("stray.png");
        registry.Add(a.Workspace);

        await registry.CloseAsync(stray.Workspace);

        Assert.Single(registry.Workspaces);
        Assert.Same(a.Workspace, registry.Active);
        Assert.Equal(0, stray.Surface.CloseCount);
    }

    [Fact]
    public async Task NextUntitledTitle_NeverReusesANumber_AcrossCloses()
    {
        var registry = new DocumentRegistry();
        Assert.Equal("Untitled-1", registry.NextUntitledTitle());
        Assert.Equal("Untitled-2", registry.NextUntitledTitle());
        Assert.Equal("Untitled-3", registry.NextUntitledTitle());

        var a = New("Untitled-2");
        registry.Add(a.Workspace);
        await registry.CloseAsync(a.Workspace);

        // Deriving the number from Workspaces.Count would hand back "Untitled-1" and collide.
        Assert.Equal("Untitled-4", registry.NextUntitledTitle());
    }

    [Fact]
    public async Task CloseAwaitsTheHookBeforeTheSurfaceCloses()
    {
        var registry = new DocumentRegistry();
        var (ws, surface, _) = New("a");
        registry.Add(ws);
        registry.BeforeClose = async w =>
        {
            await Task.Yield();
            surface.Log.Add("hook");
        };

        await registry.CloseAsync(ws);

        Assert.True(surface.Log.IndexOf("hook") >= 0, "the hook never ran");
        Assert.True(surface.Log.IndexOf("hook") < surface.Log.IndexOf("close"));
    }

    [Fact]
    public async Task BeforeCloseAllRunsTheHookForEveryWorkspace()
    {
        var registry = new DocumentRegistry();
        registry.Add(New("a").Workspace);
        registry.Add(New("b").Workspace);
        var seen = new List<string>();
        registry.BeforeClose = w =>
        {
            seen.Add(w.DisplayTitle);
            return Task.CompletedTask;
        };

        await registry.BeforeCloseAllAsync();

        Assert.Equal(["a", "b"], seen);
    }
}
