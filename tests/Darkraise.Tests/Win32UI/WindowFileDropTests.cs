namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// The guard half of the file-drop API. Every test here is headless: this repository's convention is
/// that a window under test never calls Show()/CreateHandle (WindowMotionSettingsTests.cs:10), so no
/// HWND exists and RegisterDragDrop is never reached. Proving the registration itself against a real
/// window is out of scope for this suite; that is a check darkfoto's Darkfoto.GuiVerify harness would
/// still need to add, since it is the only place this registration will be proven against darkfoto's window.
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

    [Fact]
    public void TeardownRevokesFileDrop_AndIsIdempotentAcrossCloseAndDestroy()
    {
        using var window = new Window();

        // No HWND in this suite, so nothing was registered — what is under test is that the teardown
        // path runs the revocation branch without throwing and leaves no state behind, twice, which is
        // the invariant every teardown here demands (see TeardownWindowResources).
        window.HandleMessage(NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        window.HandleMessage(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);

        Assert.False(window.HasFileDropForTest);
    }

    [Fact]
    public void DisableFileDrop_AfterTeardown_IsANoOp()
    {
        using var window = new Window();
        window.HandleMessage(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);

        window.DisableFileDrop();

        Assert.False(window.HasFileDropForTest);
    }
}
