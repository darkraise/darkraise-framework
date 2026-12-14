namespace Darkraise.Win32UI.Tests.SizeLayout;

using Darkraise.Win32UI.Controls;
using Xunit;

/// <summary>
/// The pending host layout request (K1). Every test is synchronous and calls
/// <see cref="PendingHostLayout.Request"/> directly; the public setters are wired in a later commit.
/// </summary>
public class PendingHostLayoutTests
{
    private static (CountingHost Host, Panel First, Panel Second) HostWithTwoChildren()
    {
        var host = new CountingHost();
        var first = new Panel();
        var second = new Panel();
        host.Add(first);
        host.Add(second);
        Assert.True(first.IsVisualNode);
        Assert.True(second.IsVisualNode);
        return (host, first, second);
    }

    private static (CountingHost Host, Panel Child) HostWithChild()
    {
        var host = new CountingHost();
        var child = new Panel();
        host.Add(child);
        Assert.True(child.IsVisualNode);
        return (host, child);
    }

    [Fact]
    public void Request_records_the_attached_host_once()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (host, first, second) = HostWithTwoChildren();
        int before = host.LayoutCount;

        PendingHostLayout.Request(first);
        PendingHostLayout.Request(second);
        PendingHostLayout.Request(first);

        Assert.Equal(1, scope.PendingCount);
        Assert.True(scope.IsPending(host));
        Assert.Equal(1, scope.ScheduledFlushes);
        Assert.Equal(3, PendingHostLayout.CountersForTest.Recorded);
        Assert.Equal(before, host.LayoutCount);
    }

    [Fact]
    public void Flush_lays_each_host_out_once_in_request_order()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var order = new List<string>();
        var (a, childA) = HostWithChild();
        var (b, childB) = HostWithChild();
        a.OnPass = () => order.Add("A");
        b.OnPass = () => order.Add("B");
        int beforeA = a.LayoutCount;
        int beforeB = b.LayoutCount;

        PendingHostLayout.Request(childB);
        PendingHostLayout.Request(childA);
        scope.Flush();

        Assert.Equal(beforeA + 1, a.LayoutCount);
        Assert.Equal(beforeB + 1, b.LayoutCount);
        Assert.Equal(["B", "A"], order);
        Assert.Equal(0, scope.PendingCount);
        Assert.Equal(2, PendingHostLayout.CountersForTest.Flushed);
    }

    [Fact]
    public void Request_with_no_host_or_an_unattached_parent_is_dropped()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var orphan = new Panel();
        var unattachedParent = new Panel();
        var child = new Panel();
        unattachedParent.Add(child);
        Assert.Equal(IntPtr.Zero, unattachedParent.Handle);
        Assert.Null(unattachedParent.OwnerWindow);

        PendingHostLayout.Request(orphan);
        PendingHostLayout.Request(child);

        Assert.Equal(0, scope.PendingCount);
        Assert.Equal(2, PendingHostLayout.CountersForTest.DroppedNoHost);
        Assert.Equal(0, PendingHostLayout.CountersForTest.Recorded);
    }

    [Fact]
    public void A_window_does_not_record_itself()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        window.ArrangeForHostTest(960, 640);

        PendingHostLayout.Request(window);

        Assert.Equal(0, scope.PendingCount);
        Assert.Equal(1, PendingHostLayout.CountersForTest.DroppedNoHost);

        var child = new CountingHost(window);
        window.Add(child);
        child.IsVisualNode = false;

        PendingHostLayout.Request(child);

        Assert.True(scope.IsPending(window));
        Assert.False(scope.IsPending(child));
    }

    [Fact]
    public void Request_while_resolving_responsive_is_dropped()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (_, child) = HostWithChild();

        Control.BeginResponsiveResolve();
        try
        {
            PendingHostLayout.Request(child);
        }
        finally
        {
            Control.EndResponsiveResolve();
        }

        Assert.Equal(0, scope.PendingCount);
        Assert.Equal(1, PendingHostLayout.CountersForTest.DroppedResolving);
    }

    [Fact]
    public void Without_a_scheduler_nothing_is_recorded()
    {
        PendingHostLayout.ResetCountersForTest();
        var (host, child) = HostWithChild();
        int before = host.LayoutCount;

        for (int i = 0; i < 1000; i++)
            PendingHostLayout.Request(child);

        var counters = PendingHostLayout.CountersForTest;
        Assert.Equal(1000, counters.DroppedNoScheduler);
        Assert.Equal(0, counters.Recorded);
        Assert.Equal(0, counters.Posted);

        using var scope = PendingHostLayout.InstallTestScheduler();
        Assert.Equal(0, scope.PendingCount);
        Assert.Equal(before, host.LayoutCount);
    }

    [Fact]
    public void A_throwing_pass_leaves_the_set_empty()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (a, childA) = HostWithChild();
        var (b, childB) = HostWithChild();
        var (c, childC) = HostWithChild();
        b.OnPass = () => throw new InvalidOperationException("pass failed");
        int beforeA = a.LayoutCount;
        int beforeC = c.LayoutCount;

        PendingHostLayout.Request(childA);
        PendingHostLayout.Request(childB);
        PendingHostLayout.Request(childC);
        int scheduled = scope.ScheduledFlushes;

        Assert.Throws<InvalidOperationException>(() => scope.Flush());

        Assert.Equal(beforeA + 1, a.LayoutCount);
        Assert.Equal(beforeC, c.LayoutCount);
        Assert.Equal(0, scope.PendingCount);

        PendingHostLayout.Request(childC);
        Assert.Equal(scheduled + 1, scope.ScheduledFlushes);
    }

    [Fact]
    public void A_disposed_host_is_skipped()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (host, child) = HostWithChild();
        PendingHostLayout.Request(child);
        Assert.True(scope.IsPending(host));
        host.Dispose();
        int before = host.LayoutCount;

        scope.Flush();

        Assert.Equal(before, host.LayoutCount);
        Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact]
    public void Hosts_recorded_during_a_flush_get_one_further_round()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (a, childA) = HostWithChild();
        var (b, childB) = HostWithChild();
        a.OnPass = () => PendingHostLayout.Request(childB);
        b.OnPass = () => PendingHostLayout.Request(childA);
        int beforeA = a.LayoutCount;
        int beforeB = b.LayoutCount;

        PendingHostLayout.Request(childA);
        scope.Flush();

        Assert.Equal(beforeA + 1, a.LayoutCount);
        Assert.Equal(beforeB + 1, b.LayoutCount);
        Assert.Equal(1, PendingHostLayout.CountersForTest.DroppedSecondRound);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact]
    public void Dispose_empties_the_set_and_zeroes_the_counters()
    {
        var (host, child) = HostWithChild();
        using (var scope = PendingHostLayout.InstallTestScheduler())
        {
            PendingHostLayout.Request(child);
            Assert.True(scope.IsPending(host));
            Assert.NotEqual(default, PendingHostLayout.CountersForTest);
        }

        Assert.Equal(default, PendingHostLayout.CountersForTest);
        using var next = PendingHostLayout.InstallTestScheduler();
        Assert.Equal(0, next.PendingCount);
        Assert.False(next.IsPending(host));
        Assert.Equal(default, PendingHostLayout.CountersForTest);
    }

    [Fact]
    public void Requests_and_flushes_allocate_nothing_after_warm_up()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (host, child) = HostWithChild();

        // Warm-up: grows the pending list and the flush buffer once.
        PendingHostLayout.Request(child);
        scope.Flush();
        PendingHostLayout.Request(child);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
            PendingHostLayout.Request(child);
        for (int i = 0; i < 1_000; i++)
        {
            PendingHostLayout.Request(child);
            scope.Flush();
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(before, after);
        Assert.True(host.LayoutCount >= 1_001);
    }

    /// <summary>Exposes the synchronous <c>RequestHostLayout</c> a setter calls today.</summary>
    private sealed class RequestingPanel : Panel
    {
        public void RequestNow() => RequestHostLayout();
    }

    private static (Window Window, Panel Child) ArrangedWindow()
    {
        var window = new Window();
        var child = new Panel();
        window.Add(child);
        window.ArrangeForHostTest(960, 640);
        return (window, child);
    }

    [Fact]
    public void RequestHostLayout_after_a_request_absorbs_it()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new CountingHost();
        var child = new RequestingPanel();
        host.Add(child);
        Assert.True(child.IsVisualNode);
        PendingHostLayout.Request(child);
        int before = host.LayoutCount;

        child.RequestNow();

        Assert.Equal(before + 1, host.LayoutCount);
        Assert.Equal(0, scope.PendingCount);
        scope.Flush();
        Assert.Equal(before + 1, host.LayoutCount);
    }

    [Fact]
    public void A_window_arrange_absorbs_it()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (window, child) = ArrangedWindow();
        using var counter = new PassCounter(window);
        PendingHostLayout.Request(child);
        Assert.True(scope.IsPending(window));

        window.ArrangeForHostTest(960, 640);
        _ = counter.Take();

        Assert.Equal(0, scope.PendingCount);
        scope.Flush();
        Assert.Equal(0, counter.Take());
    }

    [Fact]
    public void A_pass_on_the_base_PerformLayout_absorbs_it()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new BaseLayoutHost();
        var child = new Panel();
        host.Add(child);
        PendingHostLayout.Request(child);
        Assert.True(scope.IsPending(host));
        int flushed = PendingHostLayout.CountersForTest.Flushed;

        host.PerformLayout();

        Assert.False(scope.IsPending(host));
        Assert.Equal(0, scope.PendingCount);
        scope.Flush();
        Assert.Equal(flushed, PendingHostLayout.CountersForTest.Flushed);
    }

    [Fact]
    public void A_direct_PerformLayout_on_an_override_that_skips_base_clears_nothing()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (host, child) = HostWithChild();
        PendingHostLayout.Request(child);
        int before = host.LayoutCount;

        host.PerformLayout();

        Assert.True(scope.IsPending(host));
        Assert.Equal(before + 1, host.LayoutCount);
        scope.Flush();
        Assert.Equal(before + 2, host.LayoutCount);
    }

    [Fact]
    public void Add_and_Remove_on_a_recorded_host_absorb_it()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new BaseLayoutHost();
        var first = new Panel();
        host.Add(first);

        PendingHostLayout.Request(first);
        var second = new Panel();
        host.Add(second);
        Assert.Equal(0, scope.PendingCount);

        PendingHostLayout.Request(first);
        host.Remove(second);
        Assert.Equal(0, scope.PendingCount);

        // A host whose override skips the base: only the Add and Remove clearing points can absorb it.
        var (counting, child) = HostWithChild();
        PendingHostLayout.Request(child);
        var added = new Panel();
        counting.Add(added);
        Assert.False(scope.IsPending(counting));

        PendingHostLayout.Request(child);
        counting.Remove(added);
        Assert.False(scope.IsPending(counting));
    }

    [Fact]
    public void The_batch_end_pass_clears_a_request_made_inside_the_batch()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (host, child) = HostWithChild();
        int before = host.LayoutCount;

        Control.BatchHostLayouts(() =>
        {
            PendingHostLayout.Request(child);
            Control.LayoutHost(host);
        });

        Assert.Equal(before + 1, host.LayoutCount);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact]
    public void A_request_made_during_a_pass_of_its_host_starts_no_further_pass()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (host, child) = HostWithChild();
        host.OnPass = () => PendingHostLayout.Request(child);
        int before = host.LayoutCount;

        Control.LayoutHost(host);

        Assert.Equal(0, scope.PendingCount);
        Assert.Equal(before + 1, host.LayoutCount);
    }

    [Fact]
    public void A_visual_node_pass_reads_no_pending_state()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        var nested = new ContainerControl();
        for (int i = 0; i < 3; i++)
            nested.Add(new Panel());
        window.Add(nested);
        window.ArrangeForHostTest(960, 640);
        Assert.True(nested.IsVisualNode);
        Assert.All(nested.Children, c => Assert.True(c.IsVisualNode));
        PendingHostLayout.Request(nested.Children[0]);
        Assert.True(scope.IsPending(window));
        PendingHostLayout.ResetCountersForTest();

        nested.PerformLayout();

        Assert.Equal(0, PendingHostLayout.CountersForTest.ClearChecks);
        Assert.True(scope.IsPending(window));

        var positive = new BaseLayoutHost();
        positive.PerformLayout();
        Assert.Equal(1, PendingHostLayout.CountersForTest.ClearChecks);
    }

    [Fact]
    public void The_paint_entry_lays_the_window_out_in_its_own_frame()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        var label = new Label { Text = "Short" };
        window.Add(label);
        window.ArrangeForHostTest(960, 640);
        using var counter = new PassCounter(window);
        label.Text = "A label whose text is a good deal longer than it was";
        _ = counter.Take();

        PendingHostLayout.Request(label);
        Assert.True(scope.IsPending(window));

        window.FlushPendingLayoutBeforePaint();

        Assert.Equal(1, counter.Take());
        Assert.False(scope.IsPending(window));
        scope.Flush();
        Assert.Equal(0, counter.Take());
    }
}
