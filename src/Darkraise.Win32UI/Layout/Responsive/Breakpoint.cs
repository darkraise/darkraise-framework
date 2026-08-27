namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// Container-query breakpoints, in LOGICAL pixels. Backing values are the thresholds themselves,
/// so an arbitrary threshold is expressible as <c>(Breakpoint)900</c>.
/// </summary>
/// <remarks>
/// Mobile-first, as CSS and Tailwind resolve: a rule declared at a breakpoint applies when the query
/// width is greater than or equal to that value, and the authored value is the <see cref="Base"/> case.
/// <see cref="Xs"/> is not a Tailwind breakpoint; 480 is a common extension, included because desktop
/// container widths cluster below Tailwind's mobile-first floor more often than web viewports do.
/// </remarks>
public enum Breakpoint
{
    Base = 0,
    Xs = 480,
    Sm = 640,
    Md = 768,
    Lg = 1024,
    Xl = 1280,
    Xxl = 1536,
}
