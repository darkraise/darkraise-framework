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
}
