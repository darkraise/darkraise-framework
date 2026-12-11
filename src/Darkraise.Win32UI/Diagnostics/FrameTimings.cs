namespace Darkraise.Win32UI.Diagnostics;

/// <summary>
/// What one painted frame of a window cost, as <c>Window.FrameTimed</c> reports it. Every duration is CPU wall time on
/// the UI thread, not GPU time.
/// </summary>
/// <param name="FrameNumber">1 for the first frame the window reported, and one more for each frame after it.</param>
/// <param name="Layout">
/// The wall time of the outermost layout passes run since the previous reported frame. It does not count a
/// <c>PerformLayout</c> override called directly, outside the counted entry points, nor work that is not a layout
/// pass, such as a scroll repositioning its children.
/// </param>
/// <param name="LayoutPasses">How many outermost layout passes <paramref name="Layout"/> adds up.</param>
/// <param name="Record"><see cref="TimeSpan.Zero"/> until the scene pipeline records a frame before it is painted.</param>
/// <param name="Paint">The time from <c>BeginDraw</c> to the start of <c>EndDraw</c>.</param>
/// <param name="Present">
/// The time of the <c>EndDraw</c> call, which includes Direct2D's command flush until presentation has a call of its
/// own.
/// </param>
/// <param name="IsPartial">True when the frame repainted a region of the client area and not the whole of it.</param>
public readonly record struct FrameTimings(
    long FrameNumber,
    TimeSpan Layout,
    int LayoutPasses,
    TimeSpan Record,
    TimeSpan Paint,
    TimeSpan Present,
    bool IsPartial
);
