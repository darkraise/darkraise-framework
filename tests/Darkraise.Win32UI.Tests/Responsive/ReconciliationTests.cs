namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ReconciliationTests
{
    public ReconciliationTests() => ThemeManager.Initialize();

    /// <summary>
    /// Observes the reconcile DECISION rather than the deferred relayout itself: the real
    /// implementation defers through <c>MessageLoop.BeginInvoke</c>, which never runs headless.
    /// </summary>
    private sealed class Host : ContainerControl
    {
        public int Reconciles;

        public void Resolve(int width) => ResolveResponsive(width);

        protected override void OnResponsiveStateChangedLate() => Reconciles++;
    }

    private static Panel RuledChild()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    [Fact]
    public void FirstResolveDoesNotReconcile()
    {
        var host = new Host { IsVisualNode = true };
        host.Add(RuledChild());

        host.Resolve(900);

        Assert.Equal(0, host.Reconciles);
    }

    [Fact]
    public void SameBucketAcrossPassesDoesNotReconcile()
    {
        var host = new Host { IsVisualNode = true };
        host.Add(RuledChild());

        host.Resolve(900);
        host.Resolve(950); // same bucket (768) — nothing is written, nothing is stale

        Assert.Equal(0, host.Reconciles);
    }

    [Fact]
    public void ALaterBucketChangeReconcilesOnce()
    {
        var host = new Host { IsVisualNode = true };
        host.Add(RuledChild());

        host.Resolve(500); // bucket -1
        host.Resolve(900); // bucket 768 — the earlier pass was computed from stale sizes

        Assert.Equal(1, host.Reconciles);
    }

    [Fact]
    public void ReconcileDoesNotCascade()
    {
        var host = new Host { IsVisualNode = true };
        host.Add(RuledChild());

        host.Resolve(500);
        host.Resolve(900);
        host.Resolve(900); // the retry pass itself must not schedule another

        Assert.Equal(1, host.Reconciles);
    }

    [Fact]
    public void ResolvingWithNoRulesNeverReconciles()
    {
        var host = new Host { IsVisualNode = true };
        host.Add(new Panel { IsVisualNode = true });

        host.Resolve(500);
        host.Resolve(900);

        Assert.Equal(0, host.Reconciles);
    }
}
