namespace Darkraise.Win32UI.Controls;

/// <summary>
/// An overlay container (dialog, drawer, sheet, popover, menu) that plays a composited enter
/// transition over its whole surface. Content inside one must not run its OWN entrance animation
/// at the same time — two independent motions on the same pixels read as the overlay coming apart.
/// State-driven and continuous motion (hover fades, spinners, skeletons) is unaffected and must
/// keep running; only "animate because I just appeared" arms consult this.
/// </summary>
internal interface IOverlayHost
{
    /// <summary>True while the overlay is playing its enter transition (not its leave).</summary>
    bool IsEnterInProgress { get; }
}
