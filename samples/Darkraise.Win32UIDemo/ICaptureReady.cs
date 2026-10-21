namespace Darkraise.Win32UIDemo;

/// <summary>
/// A demo page whose picture arrives after the page is on screen, such as an image editor's canvas.
/// <see cref="CaptureHarness"/> finds it anywhere in the page's tree and waits for <see cref="WhenReadyAsync"/> before
/// the page's first capture.
/// </summary>
internal interface ICaptureReady
{
    /// <summary>Completes once the page shows what a capture of it should show.</summary>
    Task WhenReadyAsync();
}
