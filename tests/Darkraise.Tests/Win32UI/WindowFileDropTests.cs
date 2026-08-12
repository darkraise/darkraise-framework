namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// The guard half of the file-drop API. Every test here is headless: this repository's convention is
/// that a window under test never calls Show()/CreateHandle (WindowMotionSettingsTests.cs:10), so no
/// HWND exists and RegisterDragDrop is never reached. The registration itself is proven against a real
/// window in darkfoto's Darkfoto.GuiVerify harness, which is the only place a real HWND exists.
/// </summary>
public class WindowFileDropTests
{
    [Fact]
    public void EnableFileDrop_BeforeTheWindowIsRealized_Throws()
    {
        using var window = new Window();

        // Registration needs a live HWND. Failing loudly here beats deferring the registration to
        // handle creation: darkfoto calls this from OnStarted, where the handle already exists, and a
        // deferred path would be speculative generality with no consumer and no way to test it.
        var ex = Assert.Throws<InvalidOperationException>(() => window.EnableFileDrop(new DropTargetStateMachine()));
        Assert.Contains("realized", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnableFileDrop_WithNoMachine_Throws()
    {
        using var window = new Window();

        Assert.Throws<ArgumentNullException>(() => window.EnableFileDrop(null!));
    }

    [Fact]
    public void DisableFileDrop_WithoutEnabling_IsANoOp()
    {
        using var window = new Window();

        // Reachable in production: a window torn down before anything enabled drop still runs the
        // teardown path, and that path calls this.
        window.DisableFileDrop();
        window.DisableFileDrop();
    }

    [Fact]
    public void DisableFileDrop_AfterAFailedEnable_IsStillANoOp()
    {
        using var window = new Window();
        Assert.Throws<InvalidOperationException>(() => window.EnableFileDrop(new DropTargetStateMachine()));

        // The failed enable must not have left half-initialized state behind — no stored machine, no
        // pointer to release.
        window.DisableFileDrop();
    }
}
