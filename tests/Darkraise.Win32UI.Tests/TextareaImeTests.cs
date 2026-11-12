using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// The one HWND-creating exception besides the Automation window tests (owner-approved 2026-10-21): no other test
// runs while these hold a window, and each test creates and destroys its own windows.
[CollectionDefinition("TextareaIme", DisableParallelization = true)]
public sealed class TextareaImeCollectionDefinition;

// Textarea computes its caret from a live EDIT, so these give it one: a multi-line EDIT under a message-only window
// (no visible window and no message pump needed, as CodeClipboardTests does for the clipboard), driven synchronously.
[Collection("TextareaIme")]
public sealed class TextareaImeTests
{
    private const float LineHeight = 20f;
    private const uint WsChild = 0x40000000;
    private const uint EsMultiline = 0x0004;
    private const uint EsAutoVScroll = 0x0040;
    private const uint EmSetSel = 0x00B1;
    private const uint EmLineScroll = 0x00B6;
    private const uint EmGetFirstVisibleLine = 0x00CE;
    private static readonly IntPtr HwndMessage = new(-3);

    public TextareaImeTests() => ThemeManager.Initialize();

    private static IntPtr CreateParent() =>
        CreateWindowExW(0, "Static", null, 0, 0, 0, 0, 0, HwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

    // One line high, so EM_LINESCROLL can move the first visible line.
    private static IntPtr CreateEdit(IntPtr parent) =>
        CreateWindowExW(
            0,
            "EDIT",
            "alpha\r\nbeta\r\ngamma\r\ndelta",
            WsChild | EsMultiline | EsAutoVScroll,
            0,
            0,
            300,
            20,
            parent,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero
        );

    private static Textarea Attach(IntPtr edit)
    {
        var textarea = new Textarea { LineHeightOverrideForTest = LineHeight };
        textarea.AttachEditForTest(edit);
        textarea.IsFocused = true;
        return textarea;
    }

    // Both destroys run before either assertion, so a failed child destroy cannot leak the parent. A zero handle
    // means its creation already failed the test's own assertion, so there is nothing to destroy.
    private static void DestroyAndAssert(IntPtr parent, IntPtr edit)
    {
        var editDestroyed = edit == IntPtr.Zero || DestroyWindow(edit);
        var parentDestroyed = parent == IntPtr.Zero || DestroyWindow(parent);
        Assert.True(editDestroyed);
        Assert.True(parentDestroyed);
    }

    private static RecordingDrawingContext Paint(Textarea textarea)
    {
        var ctx = new RecordingDrawingContext();
        textarea.OnPaintContent(ctx, new Rectangle(0, 0, 300, 100));
        return ctx;
    }

    private static RecordingDrawingContext.RecordedText Line(RecordingDrawingContext ctx, string text) =>
        Assert.Single(ctx.Texts, recorded => recorded.Text == text);

    private static bool PaintedCaret(RecordingDrawingContext ctx) =>
        ctx.Rects.Any(rect => rect.Op == "FillRectangle" && rect.W == 1.5f && rect.Color == ThemeManager.Current.Foreground);

    [Fact]
    public void A_focused_paint_records_and_paints_the_caret()
    {
        var parent = IntPtr.Zero;
        var edit = IntPtr.Zero;
        Textarea? textarea = null;
        try
        {
            parent = CreateParent();
            Assert.NotEqual(IntPtr.Zero, parent);
            edit = CreateEdit(parent);
            Assert.NotEqual(IntPtr.Zero, edit);
            textarea = Attach(edit);
            SendMessageW(edit, EmSetSel, 3, 3);

            var ctx = Paint(textarea);

            var alpha = Line(ctx, "alpha");
            var caret = Assert.IsType<RectangleF>(textarea.ImeCaretForTest);
            Assert.Equal(alpha.X + 3 * ThemeManager.Current.FontSizeMd * 0.6f, caret.X, 0.01);
            Assert.Equal(alpha.Y, caret.Y, 0.01);
            Assert.Equal(new SizeF(1.5f, LineHeight), new SizeF(caret.Width, caret.Height));
            Assert.True(PaintedCaret(ctx));
        }
        finally
        {
            textarea?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    [Fact]
    public void A_selection_records_the_caret_at_its_moving_end_but_paints_none()
    {
        var parent = IntPtr.Zero;
        var edit = IntPtr.Zero;
        Textarea? textarea = null;
        try
        {
            parent = CreateParent();
            Assert.NotEqual(IntPtr.Zero, parent);
            edit = CreateEdit(parent);
            Assert.NotEqual(IntPtr.Zero, edit);
            textarea = Attach(edit);
            SendMessageW(edit, EmSetSel, 0, 3);

            var ctx = Paint(textarea);

            var alpha = Line(ctx, "alpha");
            var caret = Assert.IsType<RectangleF>(textarea.ImeCaretForTest);
            Assert.Equal(alpha.X + 3 * ThemeManager.Current.FontSizeMd * 0.6f, caret.X, 0.01);
            Assert.False(PaintedCaret(ctx));
        }
        finally
        {
            textarea?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    [Fact]
    public void A_caret_scrolled_above_the_first_visible_line_records_nothing_new()
    {
        var parent = IntPtr.Zero;
        var edit = IntPtr.Zero;
        Textarea? textarea = null;
        try
        {
            parent = CreateParent();
            Assert.NotEqual(IntPtr.Zero, parent);
            edit = CreateEdit(parent);
            Assert.NotEqual(IntPtr.Zero, edit);
            textarea = Attach(edit);
            SendMessageW(edit, EmSetSel, 0, 0);
            Paint(textarea);
            var before = Assert.IsType<RectangleF>(textarea.ImeCaretForTest);

            SendMessageW(edit, EmLineScroll, 0, 2);
            var ctx = Paint(textarea);

            Assert.Equal(2, (int)SendMessageW(edit, EmGetFirstVisibleLine, 0, 0));
            Assert.Equal(before, textarea.ImeCaretForTest);
            Assert.False(PaintedCaret(ctx));
        }
        finally
        {
            textarea?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    [Fact]
    public void A_backward_selection_records_the_caret_at_its_moving_end()
    {
        var parent = IntPtr.Zero;
        var edit = IntPtr.Zero;
        Textarea? textarea = null;
        try
        {
            parent = CreateParent();
            Assert.NotEqual(IntPtr.Zero, parent);
            edit = CreateEdit(parent);
            Assert.NotEqual(IntPtr.Zero, edit);
            textarea = Attach(edit);
            SetFocus(edit);
            Assert.SkipUnless(
                GetFocus() == edit,
                "A message-only EDIT cannot take focus here, so a backward selection's moving end is unreachable headlessly."
            );
            // Anchor after "alp", caret moved back to the start of the line.
            SendMessageW(edit, EmSetSel, 3, 0);

            var ctx = Paint(textarea);

            var alpha = Line(ctx, "alpha");
            var caret = Assert.IsType<RectangleF>(textarea.ImeCaretForTest);
            Assert.Equal(alpha.X, caret.X, 0.01);
        }
        finally
        {
            textarea?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    private readonly record struct SizeF(float Width, float Height);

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();
}
