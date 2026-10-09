namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// P0.1. The owner reported a bare text input at the window's top-left together with an editor that
/// took no input while the toolbar stayed live. The two share one arrange: <see cref="ModalDialog"/>
/// gives its body <c>Max(bodyBottom - bodyTop, 0)</c>, which clamps to zero on a short owner window
/// once a Footer is present, and <see cref="TextBox"/> creates its native EDIT on ANY arrange —
/// substituting a default 20px height when the arranged height is non-positive.
///
/// <para><c>ShortHost_NoLongerThrows…</c> covers a defect this sub-project found and fixed
/// in Task 6. The <c>PlaceEdit</c> facts below assert the POST-guard rule: an arrange
/// that cannot place the EDIT parks it offscreen and hidden instead of showing it at the origin.</para>
///
/// <para>The half of the design's hypothesis that blamed the <c>Content</c> setter does NOT hold:
/// <c>ModalDialog.PerformLayout</c> returns early on 0x0 bounds, so assigning Content to a
/// never-arranged dialog arranges nothing at all. The reachable path is the clamp below.</para>
///
/// <para>Nothing here shows a window. <c>TextBox.EnsureEditInRetainedMode</c> creates no EDIT unless
/// <c>OwnerWindow.Handle</c> is a real HWND, and no test in this suite calls <c>Show()</c> — so an
/// assertion about the native EDIT would hold whether or not the rule under test held. The rule is
/// pinned through <c>TextBox.PlaceEdit</c>, the pure decision, instead.</para>
/// </summary>
[Collection("ThemeManager")]
public class ModalDialogZeroHeightBodyTests
{
    public ModalDialogZeroHeightBodyTests() => ThemeManager.Initialize();

    // OwnerWindow is only ever set by Window.Show(), which a headless test must not call, so it is
    // assigned directly before Content — the pattern FocusScopeTests and KeyBubblingTests use.
    private static ModalDialog ShortDialogWithFooter(out Panel body)
    {
        var window = new Window { Width = 600, Height = 600 };
        var dialog = new ModalDialog { Title = "Export frames" };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        body = new Panel { Layout = new StackLayout(Orientation.Vertical, 10) };
        dialog.Content = body;
        dialog.Footer = new Panel();
        return dialog;
    }

    [Fact]
    public void ShortHost_NoLongerThrows_TheFloorWins()
    {
        // WAS a characterisation of a defect this sub-project found: CardRect computed
        //
        //     Math.Clamp(desiredH, headerH + footerReserve, maxH)
        //
        // where the floor is a fixed 116 with a Footer (HeaderH 56 + FooterH 60) and maxH shrinks
        // with the host. Once maxH fell below 116, min exceeded max and Math.Clamp raised
        // ArgumentException — out of ArrangeOverride, so on EVERY layout pass of an open dialog on a
        // short window. Task 6 makes the floor win instead.
        var dialog = ShortDialogWithFooter(out _);

        dialog.ArrangeOverride(new Rectangle(0, 0, 600, 120)); // no throw

        // Paired positive: a host with room still lays out and gives the body real width, so this
        // is not passing because layout stopped happening.
        var tall = ShortDialogWithFooter(out var tallBody);
        tall.ArrangeOverride(new Rectangle(0, 0, 600, 800));
        Assert.True(tallBody.Width > 0);
    }

    // SpacingSm is 8 and SpacingXs is 4, so a placeable EDIT lands at (1 + 8, 1 + 4) = (9, 5).
    private const int InnerX = 9;
    private const int InnerY = 5;

    // Where an unplaceable EDIT is parked. RepositionEditInWindow already uses -9999 for the
    // ordinary offscreen case; the guard reuses it rather than inventing a second convention.
    private const int Parked = -9999;

    [Theory]
    [InlineData(70, 0)] // zero height, real width — the export-frames shape
    [InlineData(0, 24)] // zero width, real height
    [InlineData(0, 0)] // both — what the design called "the 100 x 20 artefact"
    [InlineData(-4, 30)] // negative, not merely zero
    public void PlaceEdit_NonPositiveArrange_IsParkedAndHidden(int width, int height)
    {
        var placement = TextBox.PlaceEdit(width, height, hPadding: 8, vPadding: 4, borderWidth: 1);

        // The defect was a WS_VISIBLE EDIT at a positive on-screen position, normally proportioned
        // because the non-positive dimension fell back to a default. RepositionEditInWindow bails on
        // the same condition, so nothing ever moved it away again.
        Assert.False(placement.Visible);
        Assert.Equal(Parked, placement.X);
        Assert.Equal(Parked, placement.Y);
    }

    [Fact]
    public void PlaceEdit_ANormalArrangeIsUnaffected()
    {
        // Paired positive: the guard must change the non-positive cases and NOTHING else. A properly
        // arranged field keeps the ordinary inset geometry and stays visible.
        Assert.Equal(new TextBox.EditPlacement(InnerX, InnerY, 102, 18, true), TextBox.PlaceEdit(120, 28, 8, 4, 1));
    }

    [Fact]
    public void PlaceEdit_TheDefaultsStayIndependent()
    {
        // The size defaults are unchanged by the guard — only placement and visibility move. Keeping
        // them independent matters because the artefact was 100 x 20 only when BOTH dimensions were
        // non-positive; a zero-width arrange with real height gave 100 x (height - 10), which is why
        // it read as a real text field rather than a glitch. The design stated "100x20" flatly.
        Assert.Equal(100, TextBox.PlaceEdit(0, 0, 8, 4, 1).Width);
        Assert.Equal(20, TextBox.PlaceEdit(0, 0, 8, 4, 1).Height);
        Assert.Equal(14, TextBox.PlaceEdit(0, 24, 8, 4, 1).Height);
        Assert.Equal(52, TextBox.PlaceEdit(70, 0, 8, 4, 1).Width);
    }
}
