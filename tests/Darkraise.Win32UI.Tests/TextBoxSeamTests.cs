namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class TextBoxSeamTests
{
    public TextBoxSeamTests() => ThemeManager.Initialize();

    private sealed class ProbeBox : TextBox
    {
        public uint Style => BuildEditStyle();
        public bool Multi => IsMultiline;
    }

    private const uint ES_MULTILINE = 0x0004;
    private const uint ES_AUTOHSCROLL = 0x0080;

    [Fact]
    public void TextBox_default_is_single_line_autohscroll()
    {
        var box = new ProbeBox();
        Assert.False(box.Multi);
        Assert.Equal(0u, box.Style & ES_MULTILINE);
        Assert.Equal(ES_AUTOHSCROLL, box.Style & ES_AUTOHSCROLL);
    }

    [Theory]
    // single-line: Enter always submits, regardless of modifiers
    [InlineData(false, false, false, false, true)]
    [InlineData(false, true, true, false, true)]
    // default multi-line (SubmitOnEnter=false): only Ctrl+Enter submits
    [InlineData(true, false, false, false, false)]
    [InlineData(true, false, false, true, true)]
    [InlineData(true, false, true, false, false)]
    // chat multi-line (SubmitOnEnter=true): Enter submits, Shift+Enter does not
    [InlineData(true, true, false, false, true)]
    [InlineData(true, true, true, false, false)]
    public void EnterSubmits_truth_table(bool multiline, bool submitOnEnter, bool shift, bool ctrl, bool expected) =>
        Assert.Equal(expected, TextBox.EnterSubmits(multiline, submitOnEnter, shift, ctrl));

    [Fact]
    public void ShowClearButton_defaults_off() => Assert.False(new TextBox().ShowClearButton);

    [Theory]
    [InlineData(true, "hi", false, true)] // shown: enabled, has text, editable
    [InlineData(false, "hi", false, false)] // off
    [InlineData(true, "", false, false)] // empty
    [InlineData(true, "hi", true, false)] // read-only
    public void ClearButtonVisible_reflects_state(bool show, string text, bool readOnly, bool expected)
    {
        var box = new TextBox
        {
            ShowClearButton = show,
            Text = text,
            IsReadOnly = readOnly,
        };
        Assert.Equal(expected, box.ClearButtonVisible);
    }

    [Fact]
    public void IsReadOnly_repaints_when_it_changes_so_the_clear_button_goes_and_comes_back()
    {
        var box = new TextBox { ShowClearButton = true, Text = "hi" };
        int paints = box.InvalidateCountForTest;

        box.IsReadOnly = true;
        Assert.Equal(paints + 1, box.InvalidateCountForTest);

        box.IsReadOnly = true;
        Assert.Equal(paints + 1, box.InvalidateCountForTest);

        box.IsReadOnly = false;
        Assert.Equal(paints + 2, box.InvalidateCountForTest);
    }

    [Fact]
    public void Clicking_clear_empties_text_and_fires_TextChanged()
    {
        var box = new TextBox { ShowClearButton = true, Text = "hello" };
        string? fired = null;
        box.TextChanged += t => fired = t;
        box.ClickClearForTest();
        Assert.Equal("", box.Text);
        Assert.Equal("", fired);
    }

    [Fact]
    public void Well_FillsSurfaceSunken_NotPageBackground()
    {
        var box = new TextBox();
        Assert.Equal(ThemeManager.Current.SurfaceSunken, box.CurrentBoxStyle.Background);
    }

    [Fact]
    public void WM_CTLCOLOREDIT_PaintsOffscreenEditWithSurfaceSunken()
    {
        // The EDIT is offscreen, so WM_CTLCOLOREDIT never reaches the screen — but it must still
        // agree with the D2D-painted well (ComputeBoxStyle) to avoid a flash if it briefly becomes
        // visible during focus transitions. SetBkColor returns the DC's *previous* background color,
        // so calling it again after the handler reads back exactly what the handler set.
        var box = new TextBox();
        var hdc = NativeMethods.CreateCompatibleDC(IntPtr.Zero);
        try
        {
            box.HandleMessage(NativeConstants.WM_CTLCOLOREDIT, hdc, IntPtr.Zero);
            uint appliedBkColor = NativeMethods.SetBkColor(hdc, 0);
            Assert.Equal((uint)ThemeManager.Current.SurfaceSunken.ToColorRef(), appliedBkColor);
        }
        finally
        {
            NativeMethods.DeleteDC(hdc);
        }
    }

    [Fact]
    public void WM_CTLCOLOREDIT_InlineHost_PaintsSurfaceRaised()
    {
        // An inline-hosted EDIT is VISIBLE, resting on whatever plate its host paints — its
        // interior must be the SurfaceRaised fill, not the offscreen SurfaceSunken.
        var box = new TextBox { InlineHost = true };
        var hdc = NativeMethods.CreateCompatibleDC(IntPtr.Zero);
        try
        {
            box.HandleMessage(NativeConstants.WM_CTLCOLOREDIT, hdc, IntPtr.Zero);
            uint appliedBkColor = NativeMethods.SetBkColor(hdc, 0);
            Assert.Equal((uint)ThemeManager.Current.SurfaceRaised.ToColorRef(), appliedBkColor);
        }
        finally
        {
            NativeMethods.DeleteDC(hdc);
        }
    }

    // ── TI-5: selection paints TextSelectionFill behind a single text-run (no substring redraw) ──

    private static TextBox MakeFocusedSelection(string text, int start, int end)
    {
        var box = new TextBox
        {
            Text = text,
            Width = 200,
            Height = 32,
        };
        box.OnGotFocus();
        box.SelectionOverrideForTest = (start, end);
        return box;
    }

    /// <summary>
    /// The band behind selected TEXT uses TextSelectionFill, not the SelectionFill that tints a whole
    /// row. A thin band a few pixels tall behind individual characters needs far more weight than a
    /// large item rectangle does, and at the item token's 14% it was close to invisible on a dark
    /// surface. Still not a solid Primary, which would swallow the glyphs painted over it.
    /// </summary>
    [Fact]
    public void Selection_PaintsTextSelectionFill_NotSolidPrimaryOrTheItemFill()
    {
        var box = MakeFocusedSelection("Hello World", 2, 5);

        var ctx = new RecordingDrawingContext();
        box.OnPaintContent(ctx, new Rectangle(0, 0, 200, 32));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.TextSelectionFill);
        Assert.DoesNotContain(ctx.Rects, r => r.Color == tokens.SelectionFill);
        Assert.DoesNotContain(ctx.Rects, r => r.Color == tokens.Primary.Base);
    }

    [Fact]
    public void Selection_FillIsAPlainRectangle_NoRoundedCornerLiteral()
    {
        var box = MakeFocusedSelection("Hello World", 2, 5);

        var ctx = new RecordingDrawingContext();
        box.OnPaintContent(ctx, new Rectangle(0, 0, 200, 32));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect");
    }

    [Fact]
    public void Selection_DrawsTextExactlyOnce_NoSubstringRedraw()
    {
        var box = MakeFocusedSelection("Hello World", 2, 5);

        var ctx = new RecordingDrawingContext();
        box.OnPaintContent(ctx, new Rectangle(0, 0, 200, 32));

        var text = Assert.Single(ctx.Texts); // one text-run for the whole field, not text+redrawn-substring
        Assert.Equal("Hello World", text.Text);
        Assert.Equal(ThemeManager.Current.Foreground, text.Color);
        Assert.DoesNotContain(ctx.Texts, t => t.Color == ThemeManager.Current.Primary.Foreground);
    }

    // ── Phase 7.4 (TI-3) seam extensions: PasteInterceptor + GetSelectionRange + typed-text simulation ──

    [Fact]
    public void PasteInterceptor_DefaultsNull_ZeroBehaviorChange()
    {
        Assert.Null(new TextBox().PasteInterceptor);
    }

    [Fact]
    public void GetSelectionRange_UsesOverride_WhenSet()
    {
        var box = new TextBox { SelectionOverrideForTest = (2, 5) };
        Assert.Equal((2, 5), box.GetSelectionRange());
    }

    [Fact]
    public void GetSelectionRange_NoOverride_NoLiveEdit_ReturnsZero()
    {
        var box = new TextBox();
        Assert.Equal((0, 0), box.GetSelectionRange());
    }

    // ── T-2.3: Select() caret/selection API — pending-apply creation-order seam ──

    [Fact]
    public void Select_BeforeHandleCreation_QueuesPendingSelection()
    {
        var box = new TextBox { Text = "hello" };
        box.Select(5, 0);
        Assert.Equal((5, 5), box.PendingSelectionForTest);
    }

    [Theory]
    [InlineData(10, 0, 5, 5)] // start past text length clamps to the end
    [InlineData(-3, 0, 0, 0)] // negative start clamps to zero
    public void Select_ClampsToTextLength(int start, int length, int expectedStart, int expectedEnd)
    {
        var box = new TextBox { Text = "hello" }; // length 5
        box.Select(start, length);
        Assert.Equal((expectedStart, expectedEnd), box.PendingSelectionForTest);
    }

    [Fact]
    public void Select_CaretToEnd_IsZeroLengthSelectionAtTextLength()
    {
        var box = new TextBox { Text = "hello world" };
        box.Select(box.Text.Length, 0);
        Assert.Equal((11, 11), box.PendingSelectionForTest);
    }

    // ── Fix round 1: negative length normalises rather than losing the selection (IMPORTANT-2) ──

    [Fact]
    public void Select_NegativeLength_NormalisesAroundTheClampedStart()
    {
        // start clamps first (10 -> 5 on a 5-char value), THEN length walks back 3 from that
        // clamped start — the WinForms TextBoxBase.Select precedent this signature matches.
        var box = new TextBox { Text = "hello" };
        box.Select(10, -3);
        Assert.Equal((2, 5), box.PendingSelectionForTest);
    }

    [Fact]
    public void Select_NegativeLength_PastZero_ClampsTheWalkedBackEnd()
    {
        var box = new TextBox { Text = "hello" };
        box.Select(2, -10);
        Assert.Equal((0, 2), box.PendingSelectionForTest);
    }

    // ── Fix round 1: multiline CRLF translation (IMPORTANT-1) ──

    [Fact]
    public void Select_Textarea_CaretToEnd_TranslatesLfIndexToNativeCrlfIndex()
    {
        // "line1\nline2\nline3" is 17 chars over 2 LF newlines; the native EDIT buffer stores
        // "line1\r\nline2\r\nline3" (19 chars, CRLF) — Select(Text.Length, 0) must land on the
        // EDIT's real end (19), not two characters short at the LF-space length (17).
        var box = new Textarea { Text = "line1\nline2\nline3" };
        Assert.Equal(17, box.Text.Length);

        box.Select(box.Text.Length, 0);

        Assert.Equal((19, 19), box.PendingSelectionForTest);
    }

    [Fact]
    public void Select_Textarea_MidText_TranslatesOnlyPrecedingNewlines()
    {
        // Index 7 in LF space ("line1\nl|ine2...") has ONE preceding newline, so it becomes native
        // index 8; a single-line TextBox at the same LF index has no newlines to add.
        var box = new Textarea { Text = "line1\nline2\nline3" };
        box.Select(7, 0);
        Assert.Equal((8, 8), box.PendingSelectionForTest);
    }

    [Fact]
    public void Select_Textarea_PreExistingCrlf_DoesNotDoubleCountTheNewline()
    {
        // The Text setter stores its value verbatim — only SyncTextFromEdit normalises CRLF -> LF,
        // and only coming FROM a live EDIT — so a bound model string (a file read, a DB column) can
        // reach _text already CRLF (round-2 review). ToCrlf leaves an already-canonical "a\r\nb"
        // untouched (Replace CRLF->LF then LF->CRLF round-trips to the same 4 chars), so the native
        // buffer is exactly _text here: counting the pre-existing \n as if it still needed expanding
        // overshoots by one.
        var box = new Textarea();
        box.Text = "a\r\nb";
        Assert.Equal(4, box.Text.Length);

        box.Select(3, 0); // LF-space index of 'b'

        Assert.Equal((3, 3), box.PendingSelectionForTest); // 'b' sits at native index 3, not 4
    }

    [Fact]
    public void Select_Textarea_MixedCrlfAndLf_CountsOnlyTheBareNewline()
    {
        // "a\r\nb\nc": the first \n is already paired with a preceding \r (no extra native char);
        // the second \n is bare and IS expanded to \r\n by ToCrlf (+1). Native buffer becomes
        // "a\r\nb\r\nc" = 7 chars.
        var box = new Textarea();
        box.Text = "a\r\nb\nc";
        Assert.Equal(6, box.Text.Length);

        box.Select(box.Text.Length, 0); // caret-to-end

        Assert.Equal((7, 7), box.PendingSelectionForTest);
    }

    [Fact]
    public void Select_SingleLine_NoTranslation_EvenIfTextContainedNoNewlines()
    {
        var box = new TextBox { Text = "hello world" };
        box.Select(5, 0);
        Assert.Equal((5, 5), box.PendingSelectionForTest); // unchanged: no newlines, no translation
    }

    // ── Fix round 1: a queued selection does not survive EDIT teardown (MINOR-4) ──

    [Fact]
    public void Select_ThenDispose_ClearsPendingSelection()
    {
        var box = new TextBox { Text = "hello" };
        box.Select(3, 0);
        Assert.NotNull(box.PendingSelectionForTest);

        box.Dispose();

        Assert.Null(box.PendingSelectionForTest);
    }

    [Fact]
    public void SimulateTypedTextForTest_SetsTextAndFiresTextChanged()
    {
        var box = new TextBox();
        string? fired = null;
        box.TextChanged += t => fired = t;

        box.SimulateTypedTextForTest("a,b");

        Assert.Equal("a,b", box.Text);
        Assert.Equal("a,b", fired);
    }

    // ── §6/TI-6: any-focus = BorderFocus border only; the halo is keyboard-only ──

    [Fact]
    public void PointerFocus_RecolorsBorder_NoRing()
    {
        var box = new TextBox();
        box.IsFocused = true; // pointer focus: IsFocusVisible stays false
        Assert.Equal(ThemeManager.Current.Primary.Base, box.CurrentBoxStyle.BorderColor);
        Assert.Null(box.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void KeyboardFocus_AddsHalo_DestructiveWhileInvalid()
    {
        var t = ThemeManager.Current;
        var box = new TextBox();
        box.IsFocused = true;
        box.IsFocusVisible = true;

        var ring = box.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
        Assert.Equal(ThemeTokens.FocusHaloWidth, ring.Value.Width);
        Assert.Null(ring.Value.InnerColor); // the field's own border is the 1px outline

        box.HasError = true;
        ring = box.CurrentBoxStyle.FocusRing;
        Assert.Equal(t.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
    }
}
