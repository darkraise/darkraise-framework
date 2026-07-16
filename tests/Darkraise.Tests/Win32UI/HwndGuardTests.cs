namespace Darkraise.Tests.Win32UI;

using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Core;

/// <summary>
/// Arms <see cref="NativeWindow.DisallowHandleCreation"/> for the whole test assembly, before any
/// test runs. An audited run (2026-07-16, 6,354 tests) created zero windows through this path —
/// every control test already goes through the HWND-free seams; this keeps it that way.
/// </summary>
internal static class HwndGuard
{
    [ModuleInitializer]
    internal static void Arm() => NativeWindow.DisallowHandleCreation = true;
}

public class HwndGuardTests
{
    [Fact]
    public void Guard_IsArmedForTheWholeSuite()
    {
        Assert.True(NativeWindow.DisallowHandleCreation);
    }

    [Fact]
    public void CreateHandle_UnderTheGuard_ThrowsInsteadOfCreatingAWindow()
    {
        var window = new NativeWindow();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            window.CreateHandle("DarkraiseGuardProbe", null, 0, 0, 0, 0, 10, 10, IntPtr.Zero)
        );

        Assert.Contains("GUI harness", ex.Message);
        Assert.False(window.IsCreated);
    }
}
