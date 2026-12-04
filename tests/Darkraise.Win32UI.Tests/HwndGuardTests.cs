namespace Darkraise.Win32UI.Tests;

using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Controls;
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

// The seam test disarms the process-wide ban for a moment; no other test may build a control meanwhile.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HwndGuardCollectionDefinition
{
    public const string Name = "HwndGuard";
}

[Collection(HwndGuardCollectionDefinition.Name)]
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

    [Fact]
    public void The_public_seam_arms_a_disarmed_ban()
    {
        try
        {
            NativeWindow.DisallowHandleCreation = false;

            Control.DisallowHandleCreationForHostTest();

            Assert.True(NativeWindow.DisallowHandleCreation);
        }
        finally
        {
            NativeWindow.DisallowHandleCreation = true;
        }
    }
}
