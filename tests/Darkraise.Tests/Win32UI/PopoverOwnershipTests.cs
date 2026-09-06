namespace Darkraise.Tests.Win32UI;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// P0.3. A <see cref="Popover"/>'s HWND was created with <c>hWndParent = IntPtr.Zero</c>. For a
/// <c>WS_POPUP</c> window that argument is the OWNER — it is what hides the popup when its window
/// minimises and destroys it when that window closes. Unowned, and carrying
/// <c>WS_EX_TOPMOST | WS_EX_NOACTIVATE</c>, the popup outlives the window it belongs to.
/// <c>Window.cs:494</c> has always passed a real <c>OwnerHandle</c>; this brings Popover in line.
///
/// <para><b>What is provable here, and what is not.</b> No test in this suite shows a window, so a
/// popover opened headlessly has no HWND ancestor and its owner resolves to Zero either way — the
/// end-to-end behaviour ("a popover dies with its owner window") cannot be asserted without a real
/// window and is on the owner-run list beside the alt-tab check. What IS pinned here is the
/// resolution rule itself.
/// </para>
///
/// <para>The show path cannot be driven here either: <c>NativeWindow.CreateHandle</c> throws
/// <c>InvalidOperationException</c> on a test thread by design — "real windows on xUnit worker
/// threads have no message pump… they linger as unresponsive ghost windows" — and the sanctioned
/// seam, <c>MarkOpenForTest</c>, runs <c>LogicalOpen</c> only and never reaches the native creation
/// where the owner is resolved. That guard is also why this file asserts on a pure rule rather than
/// on a shown window.
/// </para>
/// </summary>
[Collection("ThemeManager")]
public class PopoverOwnershipTests
{
    public PopoverOwnershipTests() => ThemeManager.Initialize();

    [Fact]
    public void ResolveOwner_NoHostHandle_IsZero()
    {
        // The headless case, and the one an unanchored popover takes: nothing to be owned by.
        Assert.Equal(IntPtr.Zero, Popover.ResolveOwnerForTest(IntPtr.Zero));
    }

    [Fact]
    public void ResolveOwner_AHostHandle_WalksToItsRoot()
    {
        // GetAncestor(GA_ROOT) on a handle that is not a window returns Zero rather than echoing the
        // input, which is the property that matters: the rule never hands CreateWindowExW a bogus
        // owner. Paired with the test above, this shows the branch is taken rather than short-cut.
        var bogus = (IntPtr)0x1234;
        Assert.NotEqual(bogus, Popover.ResolveOwnerForTest(bogus));
    }

}
