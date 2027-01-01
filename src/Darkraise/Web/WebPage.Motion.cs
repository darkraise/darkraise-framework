using Darkraise.Css.Motion;
using Darkraise.Css.Selectors;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// The clock of the page's CSS animations and transitions: each update moves it to the host's time once a frame of it is
// due, fires the events that raises, and leaves the styles that follow to the layout.
public sealed partial class WebPage
{
    private void SetMotion(Load page)
    {
        if (page.Styles.RunsMotion != (_options.RunsAnimations && !_prefersReducedMotion))
            page.Styles.Motion = !page.Styles.RunsMotion
                ? new StyleMotion { StartsTransitions = ReferenceEquals(_current, page) && _frame is not null }
                : null;
    }

    private void MoveAnimations(Load page)
    {
        double now = _host.Now.TotalMilliseconds;
        if (page.Styles.Motion is not { } motion || motion.NextFrame is not { } next || now < next)
            return;
        page.Styles.MoveTo(now);
        foreach (MotionEvent e in motion.TakeEvents())
            page.Scripting?.Dom.Queue(
                e.Element,
                e.IsTransition ? EventInterface.Transition : EventInterface.Animation,
                e.Type,
                bubbles: true,
                (e.IsTransition ? "propertyName" : "animationName", e.Name),
                ("elapsedTime", e.Elapsed),
                ("pseudoElement", NameOf(e.Pseudo))
            );
    }

    internal static string NameOf(CssPseudoElement pseudo) =>
        pseudo switch
        {
            CssPseudoElement.None => "",
            CssPseudoElement.Before => "::before",
            CssPseudoElement.After => "::after",
            CssPseudoElement.Marker => "::marker",
            CssPseudoElement.Placeholder => "::placeholder",
            CssPseudoElement.Backdrop => "::backdrop",
            CssPseudoElement.FirstLetter => "::first-letter",
            _ => "::file-selector-button",
        };

    // A frame is never due before its time by the rounding of a time to ticks.
    private static TimeSpan? DueOf(StyleMotion? motion) =>
        motion?.NextFrame is { } next ? TimeSpan.FromTicks((long)Math.Ceiling(next * TimeSpan.TicksPerMillisecond)) : null;
}
