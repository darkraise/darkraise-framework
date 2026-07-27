namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

/// <summary>
/// T-1.3: a popup HWND that resizes while open must resize its own <c>ID2D1HwndRenderTarget</c> too.
/// Until this fix only <see cref="Window"/> did, so a <see cref="Popover"/> whose content changes
/// height while open (CascadeSelect's Unfold drill) kept the surface it was created with and Direct2D
/// presented it SCALED — rows stretched on drill-in and squashed on the way back.
///
/// No HWND is created (the suite forbids it), so the real Direct2D call cannot be observed. What is
/// observable — and what actually regressed — is whether the WM_SIZE path asks for a resize at all,
/// and with which physical pixel extent. Each popup type exposes that as an internal seam. The visual
/// outcome is MANUAL-VERIFY (see the task report).
/// </summary>
[Collection("ThemeManager")]
public class PopupRenderTargetResizeTests
{
    public PopupRenderTargetResizeTests() => ThemeManager.Initialize();

    private static IntPtr Pack(int low, int high) => (IntPtr)(((long)high << 16) | ((long)low & 0xFFFF));

    private static void SendSize(Control control, int width, int height) =>
        control.HandleMessage(NativeConstants.WM_SIZE, IntPtr.Zero, Pack(width, height));

    // ── The resize actually reaches the render target ──
    //
    // The seams below record what WM_SIZE asked for, which proves the message is routed and the
    // extent unpacked — but not that anything acts on it. These pin the last link: the resizer must
    // invoke its resize delegate, which in each control is the D2D call. Deleting that invocation
    // fails here rather than passing silently while the reported bug returns.

    [Fact]
    public void Resizer_InvokesTheResizeDelegateWithTheUnpackedExtent()
    {
        (uint Width, uint Height)? got = null;
        var resizer = new PopupRenderTargetResizer((w, h) => got = (w, h));

        resizer.OnWmSize(Pack(320, 256));

        Assert.Equal((320u, 256u), got);
    }

    [Fact]
    public void Resizer_InvokesTheResizeDelegateOnEveryStepOfADrillAndBack()
    {
        var got = new List<uint>();
        var resizer = new PopupRenderTargetResizer((_, h) => got.Add(h));

        foreach (int h in new[] { 96, 256, 64 })
            resizer.OnWmSize(Pack(320, h));

        Assert.Equal(new uint[] { 96, 256, 64 }, got);
    }

    [Fact]
    public void Resizer_ResetForgetsTheRecordedRequests()
    {
        // The resizer outlives the HWND — a popover instance can be reopened — so the counts must
        // describe the CURRENT window rather than accumulating across a close.
        var resizer = new PopupRenderTargetResizer((_, _) => { });
        resizer.OnWmSize(Pack(320, 256));

        resizer.Reset();

        Assert.Equal(0, resizer.Count);
        Assert.Equal((0, 0), resizer.Last);
    }

    [Fact]
    public void Popover_TeardownResetsTheResizeSeam()
    {
        var popover = new Popover();
        SendSize(popover, 320, 256);

        popover.TeardownForTest();

        Assert.Equal(0, popover.RenderTargetResizesForTest);
    }

    // ── Popover: the reported bug ──

    [Fact]
    public void Popover_WmSize_RequestsRenderTargetResizeAtThePhysicalSize()
    {
        var popover = new Popover();

        SendSize(popover, 320, 256);

        Assert.Equal(1, popover.RenderTargetResizesForTest);
        Assert.Equal((320, 256), popover.LastRenderTargetResizeForTest);
    }

    [Fact]
    public void Popover_WmSize_RequestsRenderTargetResizeWhenThePopupSHRINKS()
    {
        // The half of the bug a grow-only path would leave alive: drilling BACK out of a 7-row level
        // into a 2-row level shrinks the HWND, and a too-large surface presents compressed.
        var popover = new Popover();

        SendSize(popover, 320, 64);

        Assert.Equal(1, popover.RenderTargetResizesForTest);
        Assert.Equal((320, 64), popover.LastRenderTargetResizeForTest);
    }

    [Fact]
    public void Popover_DrillInAndBack_ResizesInBothDirections()
    {
        // The measured CascadeSelect shape: the panel height sweeps up while drilling in and back
        // down on the way out. Every step must reach the render target, not just the growing ones.
        var popover = new Popover();
        var seen = new List<(int Width, int Height)>();

        foreach (int h in new[] { 96, 160, 224, 256, 224, 160, 96, 64 })
        {
            SendSize(popover, 320, h);
            seen.Add(popover.LastRenderTargetResizeForTest);
        }

        Assert.Equal(8, popover.RenderTargetResizesForTest);
        Assert.Equal(new[] { 96, 160, 224, 256, 224, 160, 96, 64 }, seen.ConvertAll(s => s.Height));
    }

    [Fact]
    public void Popover_WmSize_StillRunsTheBaseResizeHandling()
    {
        // The D2D resize is additive: WM_SIZE must still fall through to Control.HandleResize so the
        // popover's own extent and layout stay in sync.
        var popover = new Popover();

        SendSize(popover, 320, 256);

        Assert.Equal(320, popover.Width);
        Assert.Equal(256, popover.Height);
    }

    // ── MenuPopup / NotificationBanner: the same defect, closed pre-emptively ──

    [Fact]
    public void MenuPopup_WmSize_RequestsRenderTargetResize()
    {
        var popup = new MenuPopup([new MenuItem { Text = "A" }], null);

        SendSize(popup, 200, 120);

        Assert.Equal(1, popup.RenderTargetResizesForTest);
        Assert.Equal((200, 120), popup.LastRenderTargetResizeForTest);
    }

    [Fact]
    public void MenuPopup_WmSize_RequestsRenderTargetResizeWhenItSHRINKS()
    {
        var popup = new MenuPopup([new MenuItem { Text = "A" }], null);

        SendSize(popup, 200, 120);
        SendSize(popup, 200, 48);

        Assert.Equal(2, popup.RenderTargetResizesForTest);
        Assert.Equal((200, 48), popup.LastRenderTargetResizeForTest);
    }

    [Fact]
    public void NotificationBanner_WmSize_RequestsRenderTargetResize()
    {
        var banner = NotificationBanner.NewForTest();

        SendSize(banner, 360, 88);

        Assert.Equal(1, banner.RenderTargetResizesForTest);
        Assert.Equal((360, 88), banner.LastRenderTargetResizeForTest);
    }

    [Fact]
    public void NotificationBanner_WmSize_RequestsRenderTargetResizeWhenItSHRINKS()
    {
        var banner = NotificationBanner.NewForTest();

        SendSize(banner, 360, 88);
        SendSize(banner, 360, 44);

        Assert.Equal(2, banner.RenderTargetResizesForTest);
        Assert.Equal((360, 44), banner.LastRenderTargetResizeForTest);
    }
}
