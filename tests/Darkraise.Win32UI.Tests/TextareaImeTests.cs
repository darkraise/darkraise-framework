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
    private const uint WmChar = 0x0102;
    private const uint WmSysKeyDown = 0x0104;
    private const uint WmUndo = 0x0304;
    private const uint EmUndo = 0x00C7;
    private const uint WsChild = 0x40000000;
    private const uint EsMultiline = 0x0004;
    private const uint EsAutoHScroll = 0x0080;
    private const uint EsAutoVScroll = 0x0040;
    private const uint EmSetSel = 0x00B1;
    private const uint EmLineIndex = 0x00BB;
    private const uint EmPosFromChar = 0x00D6;
    private const uint EmLineScroll = 0x00B6;
    private const uint EmGetFirstVisibleLine = 0x00CE;
    private static readonly IntPtr HwndMessage = new(-3);

    public TextareaImeTests() => ThemeManager.Initialize();

    private static IntPtr CreateParent() =>
        CreateWindowExW(0, "Static", null, 0, 0, 0, 0, 0, HwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

    // One line high, so EM_LINESCROLL can move the first visible line.
    private static IntPtr CreateEdit(IntPtr parent, string text = "alpha\r\nbeta\r\ngamma\r\ndelta", int height = 20) =>
        CreateWindowExW(
            0,
            "EDIT",
            text,
            WsChild | EsMultiline | EsAutoVScroll,
            0,
            0,
            300,
            height,
            parent,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero
        );

    // Tall enough to hold the caret's row: an EDIT answers EM_CHARFROMPOS with -1 for a point outside its client area.
    private static IntPtr CreateTallEdit(IntPtr parent, string text) => CreateEdit(parent, text, height: 100);

    // Where the EDIT places a character, which is where a shown EDIT puts its caret at that index.
    private static Darkraise.Win32UI.Core.POINT CaretAt(IntPtr edit, int index)
    {
        var packed = (int)SendMessageW(edit, EmPosFromChar, index, 0);
        return new Darkraise.Win32UI.Core.POINT((short)(packed & 0xFFFF), (short)(packed >> 16));
    }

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
            // A never-shown EDIT keeps its native caret at 0,0, so this passes because the moving end is index 0; the live
            // GetCaretPos path at any other moving end cannot be reached headlessly.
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

    [Fact]
    public void A_forward_selection_records_the_caret_at_its_higher_end()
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
            // The EDIT is never focused: its native caret would sit at 0,0, so the seam supplies the caret point.
            textarea.CaretPointForTest = CaretAt(edit, 3);

            var ctx = Paint(textarea);

            var alpha = Line(ctx, "alpha");
            var caret = Assert.IsType<RectangleF>(textarea.ImeCaretForTest);
            Assert.Equal(alpha.X + 3 * ThemeManager.Current.FontSizeMd * 0.6f, caret.X, 0.01);
        }
        finally
        {
            textarea?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    [Fact]
    public void A_backward_selection_ending_at_a_line_end_records_the_caret_there()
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
            // Anchor inside "beta" (index 9), caret moved back to the end of "alpha" (index 5).
            SendMessageW(edit, EmSetSel, 9, 5);
            textarea.CaretPointForTest = CaretAt(edit, 5);

            var ctx = Paint(textarea);

            var alpha = Line(ctx, "alpha");
            var caret = Assert.IsType<RectangleF>(textarea.ImeCaretForTest);
            Assert.Equal(alpha.Y, caret.Y, 0.01);
            Assert.Equal(alpha.X + 5 * ThemeManager.Current.FontSizeMd * 0.6f, caret.X, 0.01);
        }
        finally
        {
            textarea?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    [Fact]
    public void A_backward_selection_ending_at_a_soft_wrap_records_the_caret_on_the_wrapped_row()
    {
        var parent = IntPtr.Zero;
        var edit = IntPtr.Zero;
        Textarea? textarea = null;
        try
        {
            parent = CreateParent();
            Assert.NotEqual(IntPtr.Zero, parent);
            edit = CreateTallEdit(parent, string.Join(" ", Enumerable.Repeat("wrapword", 40)));
            Assert.NotEqual(IntPtr.Zero, edit);
            textarea = Attach(edit);
            var wrap = (int)SendMessageW(edit, EmLineIndex, 1, 0);
            var anchor = (int)SendMessageW(edit, EmLineIndex, 2, 0) + 1;
            Assert.True(wrap > 0 && anchor > wrap + 1, $"the text must wrap at least twice (wrap {wrap}, anchor {anchor})");
            // Anchor just inside the third row, caret moved back to the start of the second row.
            SendMessageW(edit, EmSetSel, anchor, wrap);
            textarea.CaretPointForTest = CaretAt(edit, wrap);

            var ctx = Paint(textarea);

            var secondRow = ctx.Texts[1];
            var caret = Assert.IsType<RectangleF>(textarea.ImeCaretForTest);
            Assert.Equal(secondRow.Y, caret.Y, 0.01);
            Assert.Equal(secondRow.X, caret.X, 0.01);
        }
        finally
        {
            textarea?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    [Fact]
    public void A_backward_selection_ending_at_the_end_of_the_row_before_a_soft_wrap_records_the_wrapped_index()
    {
        var parent = IntPtr.Zero;
        var edit = IntPtr.Zero;
        Textarea? textarea = null;
        try
        {
            parent = CreateParent();
            Assert.NotEqual(IntPtr.Zero, parent);
            edit = CreateTallEdit(parent, string.Join(" ", Enumerable.Repeat("wrapword", 40)));
            Assert.NotEqual(IntPtr.Zero, edit);
            textarea = Attach(edit);
            var wrap = (int)SendMessageW(edit, EmLineIndex, 1, 0);
            var anchor = (int)SendMessageW(edit, EmLineIndex, 2, 0) + 1;
            Assert.True(wrap > 0 && anchor > wrap + 1, $"the text must wrap at least twice (wrap {wrap}, anchor {anchor})");
            // Anchor just inside the third row, caret moved back with End to the end of the first row: the wrap index
            // drawn just past the row's trailing space instead of at the start of the next row.
            SendMessageW(edit, EmSetSel, anchor, wrap);
            var trailingSpace = CaretAt(edit, wrap - 1);
            var spaceWidth = CaretAt(edit, wrap + 9).X - CaretAt(edit, wrap + 8).X;
            Assert.True(spaceWidth > 0, $"a space must have a width (got {spaceWidth})");
            var rowEnd = new Darkraise.Win32UI.Core.POINT(trailingSpace.X + spaceWidth, trailingSpace.Y);
            Assert.NotEqual(CaretAt(edit, wrap), rowEnd);
            textarea.CaretPointForTest = rowEnd;

            var ctx = Paint(textarea);

            var secondRow = ctx.Texts[1];
            var caret = Assert.IsType<RectangleF>(textarea.ImeCaretForTest);
            Assert.Equal(secondRow.Y, caret.Y, 0.01);
            Assert.Equal(secondRow.X, caret.X, 0.01);
        }
        finally
        {
            textarea?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    // The EDIT is only made read-only by its style when it is created, so a live one has to be told of a change.
    [Fact]
    public void Turning_read_only_keeps_typing_out_of_a_live_edit_until_it_is_turned_back()
    {
        var parent = IntPtr.Zero;
        var edit = IntPtr.Zero;
        Textarea? textarea = null;
        try
        {
            parent = CreateParent();
            Assert.NotEqual(IntPtr.Zero, parent);
            edit = CreateEdit(parent, "alpha");
            Assert.NotEqual(IntPtr.Zero, edit);
            textarea = Attach(edit);

            textarea.IsReadOnly = true;
            Assert.Equal("alpha", TextAfterTyping(textarea, edit, 'x'));

            textarea.IsReadOnly = false;
            Assert.Equal("xalpha", TextAfterTyping(textarea, edit, 'x'));
        }
        finally
        {
            textarea?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    // Unlike a multi-line EDIT, a single-line one still carries out an undo while it is read-only.
    [Theory]
    [InlineData(WmSysKeyDown, 0x08, 0x20000001)] // Alt+Backspace
    [InlineData(WmUndo, 0, 0)]
    [InlineData(EmUndo, 0, 0)]
    public void Turning_read_only_keeps_an_undo_from_changing_a_single_line_edit(uint message, int wParam, int lParam)
    {
        var parent = IntPtr.Zero;
        var edit = IntPtr.Zero;
        TextBox? box = null;
        try
        {
            parent = CreateParent();
            Assert.NotEqual(IntPtr.Zero, parent);
            edit = CreateWindowExW(
                0,
                "EDIT",
                "alpha",
                WsChild | EsAutoHScroll,
                0,
                0,
                300,
                20,
                parent,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero
            );
            Assert.NotEqual(IntPtr.Zero, edit);
            box = new TextBox();
            box.AttachEditForTest(edit);
            Assert.Equal("xalpha", TextAfterTyping(box, edit, 'x'));
            SendMessageW(edit, message, wParam, lParam);
            box.SyncAndInvalidate();
            Assert.Equal("alpha", box.Text); // the undo that a field open for typing does

            Assert.Equal("yalpha", TextAfterTyping(box, edit, 'y'));
            box.IsReadOnly = true;
            SendMessageW(edit, message, wParam, lParam);
            box.SyncAndInvalidate();

            Assert.Equal("yalpha", box.Text);
        }
        finally
        {
            box?.AttachEditForTest(IntPtr.Zero);
            DestroyAndAssert(parent, edit);
        }
    }

    private static string TextAfterTyping(TextBox box, IntPtr edit, char character)
    {
        SendMessageW(edit, WmChar, character, 0);
        box.SyncAndInvalidate();
        return box.Text;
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
