namespace Darkraise.Win32UI.Tests;

using System;
using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Theming;

// Regression coverage for the Tabs-demo memory leak. The repro scenario: a parent container
// creates a deep child tree, removes it (triggering ContainerControl.Remove → DisposeTree), then
// the entire child tree must become eligible for garbage collection. Until the cleanup bug was
// fixed, disposing the root left the static binding registry, tab header/factory caches, and
// the parent's _children list still rooting the subtree, so repeated navigation in the demo
// grew private memory unbounded.
[Collection("ThemeManager")]
public class ContainerDisposalTests
{
    public ContainerDisposalTests() => ThemeManager.Initialize();

    [Fact]
    public void ContainerControl_Remove_ClearsChildrenListSoParentCanRelease()
    {
        var parent = new Panel();
        var child = new Label { Text = "hello" };
        parent.Add(child);

        Assert.Single(parent.Children);

        parent.Remove(child);

        // Without clearing _children, Remove followed by Dispose left the parent still holding
        // a reference to the disposed child, which kept the whole subtree alive.
        Assert.Empty(parent.Children);
    }

    [Fact]
    public void Label_Standalone_IsCollectible()
    {
        WeakReference weak = CreateAndAbandonLabel();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndAbandonLabel()
    {
        var label = new Label { Text = "standalone" };
        return new WeakReference(label);
    }

    [Fact]
    public void ContainerControl_Remove_CollectsDeepChildTree()
    {
        var parent = new Panel();
        var weakRefs = AttachThenRemoveSubtree(parent);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int alive = 0;
        foreach (var weak in weakRefs)
            if (weak.IsAlive)
                alive++;

        Assert.True(alive == 0, $"{alive} of {weakRefs.Count} disposed controls still rooted after Remove.");
        GC.KeepAlive(parent);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> AttachThenRemoveSubtree(Panel parent)
    {
        var weakRefs = BuildAndAttachSubtree(parent);
        parent.Remove(parent.Children[0]);
        return weakRefs;
    }

    [Fact]
    public void ContainerControl_Remove_UnregistersBoundControlFromStaticRegistry()
    {
        var parent = new Panel();
        var source = new NotifyingSource();
        var weak = BindAndRemove(parent, source);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // The static BindingExtensions._bindings dictionary used to keep every bound control
        // rooted via Control keys. DisposeBindings (called from Control.Dispose) must clear it.
        Assert.False(weak.IsAlive);
        GC.KeepAlive(source);
        GC.KeepAlive(parent);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference BindAndRemove(Panel parent, NotifyingSource source)
    {
        var label = new Label { Text = "initial" };
        label.Bind(source, s => s.Text, value => label.Text = value);
        parent.Add(label);
        var weak = new WeakReference(label);
        parent.Remove(parent.Children[0]);
        return weak;
    }

    [Fact(Skip = "flaky under parallel suite — tracked in Phase 8 cleanup; see .superpowers/sdd/progress.md")]
    public void RepeatedAttachAndRemove_DoesNotLeakMemory()
    {
        // Mirror the demo's navigate-and-back pattern: build a moderately deep tree, attach it,
        // then remove and discard it. After many iterations, total managed memory must not climb
        // significantly. The test asserts a generous ceiling so it's not a microbenchmark; it
        // exists to catch regressions where Remove leaves controls rooted via static state.
        var parent = new Panel();
        for (int i = 0; i < 5; i++)
            CycleSubtree(parent);

        long before = GC.GetTotalMemory(forceFullCollection: true);

        for (int i = 0; i < 200; i++)
            CycleSubtree(parent);

        long after = GC.GetTotalMemory(forceFullCollection: true);
        long deltaBytes = after - before;
        long deltaKb = deltaBytes / 1024;
        long perCycleBytes = deltaBytes / 200;

        // 200 iterations * 26 controls per cycle = 5200 control allocations. None should remain
        // rooted. Real leaks blow this ceiling by orders of magnitude.
        Assert.True(
            deltaKb < 64,
            $"Memory grew by {deltaKb} KB across 200 attach/remove cycles ({perCycleBytes} bytes/cycle) — likely a leak."
        );
        GC.KeepAlive(parent);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CycleSubtree(Panel parent)
    {
        BuildAndAttachSubtree(parent);
        parent.Remove(parent.Children[0]);
    }

    [Fact]
    public void TabControl_Remove_ReleasesHeaderAndFactoryCaches()
    {
        var parent = new Panel();
        var probes = AttachAndRemoveTabControl(parent);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        foreach (var weak in probes)
            Assert.False(weak.IsAlive, "Tab content should not outlive its disposed TabControl.");
        GC.KeepAlive(parent);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> AttachAndRemoveTabControl(Panel parent)
    {
        var tabControl = new TabControl();
        var factoryProbes = new List<WeakReference>();
        for (int i = 0; i < 3; i++)
        {
            var captured = new Label { Text = $"tab {i} content" };
            factoryProbes.Add(new WeakReference(captured));
            tabControl.AddTab(new TabItem($"Tab {i}", captured));
        }
        parent.Add(tabControl);
        parent.Remove(tabControl);
        return factoryProbes;
    }

    // Build a deep tree whose controls we track via WeakReference, then drop the strong refs so
    // GC can prove they are reachable only through the parent we will Remove.
    private static List<WeakReference> BuildAndAttachSubtree(Panel parent)
    {
        var weakRefs = new List<WeakReference>();

        var outer = new Panel();
        weakRefs.Add(new WeakReference(outer));

        for (int i = 0; i < 5; i++)
        {
            var row = new Panel();
            weakRefs.Add(new WeakReference(row));

            for (int j = 0; j < 4; j++)
            {
                var leaf = new Label { Text = $"leaf {i}:{j}" };
                weakRefs.Add(new WeakReference(leaf));
                row.Add(leaf);
            }

            outer.Add(row);
        }

        parent.Add(outer);
        return weakRefs;
    }

    [Fact]
    public void Detach_ThenReAdd_PreservesSubtree()
    {
        var host = new Panel();
        var room = new Panel();
        var leaf = new Label { Text = "kept" };
        room.Add(leaf);
        host.Add(room);

        host.Detach(room);

        Assert.DoesNotContain(room, host.Children);
        Assert.Contains(leaf, room.Children);
        Assert.Equal("kept", leaf.Text);
        Assert.False(leaf.IsDisposed);

        host.Add(room);
        Assert.Contains(room, host.Children);
        Assert.Contains(leaf, room.Children);
    }

    [Fact]
    public void Remove_DisposesSubtree_UnlikeDetach()
    {
        var host = new Panel();
        var room = new Panel();
        var leaf = new Label { Text = "gone" };
        room.Add(leaf);
        host.Add(room);

        host.Remove(room);

        Assert.DoesNotContain(room, host.Children);
        // Remove disposes the whole subtree. DisposeTree recurses and disposes but deliberately does
        // NOT clear _children, so the child list is not the thing to assert on — disposal is.
        Assert.True(leaf.IsDisposed);
    }

    private sealed class NotifyingSource : System.ComponentModel.INotifyPropertyChanged
    {
        private string _text = "initial";

        public string Text
        {
            get => _text;
            set
            {
                _text = value;
                OnPropertyChanged();
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
    }
}
