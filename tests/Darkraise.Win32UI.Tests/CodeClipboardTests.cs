namespace Darkraise.Win32UI.Tests;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls.CodeHighlighting;

// The Windows clipboard is a single machine-global resource; a test writing to it in parallel would race
// every other test (and the user's own clipboard). This collection is marked non-parallel so nothing else
// in the assembly runs while the smoke below holds the clipboard.
[CollectionDefinition("RealClipboard", DisableParallelization = true)]
public class RealClipboardCollectionDefinition;

/// <summary>
/// One live smoke that the low-level <see cref="CodeClipboard"/> helper round-trips through the REAL
/// Windows clipboard when given a valid owner window — the fix for T-5.20, where a NULL owner made
/// <c>SetClipboardData</c> fail silently. All deterministic copy/cut/paste behaviour is covered without
/// the real clipboard through the injected <c>ClipboardSet</c>/<c>ClipboardGet</c> seam in
/// <see cref="Darkraise.Win32UI.Controls.CodeDisplay"/>'s tests.
/// </summary>
[Collection("RealClipboard")]
public class CodeClipboardTests
{
    private static readonly IntPtr HwndMessage = new(-3);

    [Fact]
    public void SetText_WithOwnerWindow_RoundTripsThroughRealClipboard()
    {
        IntPtr owner = CreateWindowExW(0, "Static", null, 0, 0, 0, 0, 0, HwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, owner); // a real, thread-owned owner is what makes the write succeed
        try
        {
            string text = "T-5.20 clipboard round-trip " + Guid.NewGuid();
            Assert.True(CodeClipboard.SetText(text, owner));
            Assert.Equal(text, CodeClipboard.GetText(owner));
        }
        finally
        {
            DestroyWindow(owner);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string? lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam
    );

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);
}
