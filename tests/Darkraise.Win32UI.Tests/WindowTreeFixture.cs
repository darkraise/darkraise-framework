namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// A handle-less window that behaves like a shown one for invalidation: retained mode and
/// <c>OwnerWindow</c> are set before any child is added, or children stay non-visual and their
/// invalidations reach nothing.
/// </summary>
internal static class WindowTreeFixture
{
    internal static Window Create(int width = 800, int height = 600, bool layoutSize = true, bool withScheduler = false)
    {
        var window = new Window();
        window.SimulateHandleCreatedForTest();
        if (withScheduler)
            window.SetFrameSchedulerForTest(new FrameScheduler(window));
        if (layoutSize)
            window.SetLayoutClientSizeForTest(width, height);
        return window;
    }
}
