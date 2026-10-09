namespace Darkraise.Win32UI.Tests;

using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Regression for the Phase 6 capture-run stack overflow (gate-blocking): a live theme change while
/// a <see cref="Card"/> lives inside a <see cref="Transition"/> recursed until the stack overflowed.
///
/// Root cause: <see cref="Card.OnThemeChanged"/> called <c>RequestHostLayout()</c> BEFORE
/// <c>base.OnThemeChanged()</c>. <see cref="Control"/>'s theme-generation stamp is committed inside
/// <c>base.OnThemeChanged()</c>, so calling <c>RequestHostLayout()</c> first left the stamp stale
/// while it triggered a synchronous, re-entrant layout pass. That pass walked back through
/// <see cref="Transition.EnsureChildTree"/> → <c>ConfigureChild</c> → the <c>OwnerWindow</c> setter →
/// <c>SyncThemeIfStale</c>, which still saw the stale stamp and called <c>Card.OnThemeChanged()</c>
/// again — one stack frame deeper each pass, forever (bounded only by stack depth, ~107 frames
/// observed in the wild capture run before the process died).
/// </summary>
[Collection("ThemeManager")]
public class TransitionThemeRelayoutCycleTests
{
    public TransitionThemeRelayoutCycleTests() => ThemeManager.Initialize();

    // Re-arranges its single child synchronously on every PerformLayout — this is what lets
    // RequestHostLayout() (walking up from Card, through the visual-node Transition, to this
    // non-visual-node host) re-enter Transition.ArrangeOverride -> EnsureChildTree, exactly as
    // Window.PerformLayout -> FillChildren does for a live, HWND-backed Window during
    // Window.PropagateThemeChange. The call-count ceiling below is a TEST-ONLY safety net — a real
    // stack overflow is an uncatchable StackOverflowException that kills the test host outright, so
    // this turns "the cycle never terminates" into an ordinary, catchable assertion failure instead.
    // It is not a stand-in for the production fix, which is the theme-stamp ordering in Card.cs.
    private sealed class RelayoutSpyHost : ContainerControl
    {
        public int PerformLayoutCallCount;
        private const int Ceiling = 30;

        public override void PerformLayout()
        {
            if (++PerformLayoutCallCount > Ceiling)
                throw new InvalidOperationException(
                    $"PerformLayout re-entered more than {Ceiling} times — the relayout cycle did not terminate."
                );
            foreach (var child in Children)
                child.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        }
    }

    private static readonly FieldInfo ThemeGenerationField =
        typeof(Control).GetField("_themeGeneration", BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException("Control._themeGeneration field not found — has it been renamed?");

    [Fact]
    public void LiveThemeChange_CardInsideTransition_DoesNotRecurseIndefinitely()
    {
        var window = new Window();
        var card = new Card();
        var transition = new Transition { IsVisualNode = true, Child = card };
        var host = new RelayoutSpyHost();
        host.Add(transition);
        transition.OwnerWindow = window; // non-null: every EnsureChildTree() pass re-pushes this onto Card

        // Prime the tree: one legitimate arrange pass syncs geometry/OwnerWindow before the
        // "theme change" under test, mirroring the tree's steady state before a live theme flip.
        transition.ArrangeOverride(new Rectangle(0, 0, 400, 300));

        // Force Card's cached theme-generation stamp behind the live ThemeManager.Generation —
        // exactly the state a control is in mid-walk in Window.PropagateThemeChange, after
        // ThemeManager.SetTheme has bumped Generation but before the walk reaches this control.
        // Done via reflection (not ThemeManager.SetTheme) so this test cannot fire a real
        // TokensChanged broadcast: that event reaches every HWND-subscribed control process-wide,
        // and this suite is not isolated against leaked subscribers from unrelated tests sharing
        // the "ThemeManager" xUnit collection — a real SetTheme call here was observed to
        // occasionally flip unrelated tests (e.g. TextareaTests) under a full-suite run.
        int staleGeneration = (int)ThemeGenerationField.GetValue(card)! - 1;
        ThemeGenerationField.SetValue(card, staleGeneration);

        host.PerformLayoutCallCount = 0;

        // Simulates PropagateThemeChange reaching Card (or an earlier sibling's RequestHostLayout
        // re-entering the tree before Card's own turn arrives) — the exact trigger doesn't matter;
        // what matters is that Card.OnThemeChanged() runs while its own stamp is behind
        // ThemeManager.Generation.
        card.OnThemeChanged();

        Assert.True(
            host.PerformLayoutCallCount <= 2,
            $"Card.OnThemeChanged() re-entered layout {host.PerformLayoutCallCount} times — "
                + "the theme-generation stamp isn't committed before RequestHostLayout() fires."
        );
    }
}
