namespace Darkraise.Tests.Win32UI;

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
/// <para>These are CHARACTERISATION tests: they pin what the code does today, before Task 5 changes
/// it. Task 5 inverts <see cref="PlaceEdit_ZeroHeight_TodayPlacesAVisibleEditAtTheWindowOrigin"/>.</para>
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
    public void ShortHost_CardRectThrows_InsteadOfClampingTheBodyToZero()
    {
        // FOUND BY EXECUTING P0, and worse than the design predicted. The design expected a short
        // host to clamp the body to zero via `Max(bodyBottom - bodyTop, 0)`. It does not get that
        // far: `CardRect` computes `h` as
        //
        //     Math.Clamp(desiredH, headerH + footerReserve, maxH)      (ModalDialog.cs:755)
        //
        // where `headerH + footerReserve` is HeaderH 56 + FooterH 60 = 116 whenever a Footer is
        // present (`:701-702`, `:38-39`), and `maxH` shrinks with the host window (`:721`). Once the
        // host is short enough that maxH < 116, min exceeds max and Math.Clamp THROWS
        // ArgumentException — so every layout pass of an open dialog on a short window raises,
        // rather than producing a small card.
        // ArrangeOverride itself raises: Control.ArrangeOverride calls PerformLayout (Control.cs:1492),
        // so the throw escapes the arrange, not a later explicit layout call.
        var dialog = ShortDialogWithFooter(out _);

        var thrown = Assert.Throws<System.ArgumentException>(() => dialog.ArrangeOverride(new Rectangle(0, 0, 600, 120)));
        Assert.Contains("116", thrown.Message, System.StringComparison.Ordinal);

        // Paired positive: the SAME dialog on a host with room lays out without throwing and gives
        // its body real height, so the throw above is about the host size and not about this
        // fixture being malformed.
        var tall = ShortDialogWithFooter(out var tallBody);
        tall.ArrangeOverride(new Rectangle(0, 0, 600, 800));
        tall.PerformLayout(); // no throw
        Assert.True(tallBody.Width > 0); // the body was really arranged, not skipped
    }

    // SpacingSm is 8 and SpacingXs is 4, so the EDIT lands at (1 + 8, 1 + 4) = (9, 5).
    private const int InnerX = 9;
    private const int InnerY = 5;

    [Theory]
    [InlineData(70, 0)] // zero height, real width — the export-frames shape
    [InlineData(0, 24)] // zero width, real height
    [InlineData(0, 0)] // both — the 100 x 20 artefact
    public void PlaceEdit_ZeroHeight_TodayPlacesAVisibleEditAtTheWindowOrigin(int width, int height)
    {
        var placement = TextBox.PlaceEdit(width, height, hPadding: 8, vPadding: 4, borderWidth: 1);

        // TODAY'S BEHAVIOUR, which is the defect: a visible EDIT at a positive on-screen position,
        // normally proportioned because the non-positive dimension falls back to a default.
        Assert.True(placement.Visible);
        Assert.Equal(InnerX, placement.X);
        Assert.Equal(InnerY, placement.Y);
        Assert.True(placement.Width > 0);
        Assert.True(placement.Height > 0);
    }

    [Fact]
    public void PlaceEdit_TheDefaultsAreIndependent()
    {
        // The artefact is 100 x 20 only when BOTH dimensions are non-positive. A zero-width arrange
        // with a real height gives 100 x (height - 10), which is why it reads as a real text field
        // rather than as a glitch — the design said "100x20" flatly and that was wrong.
        Assert.Equal(new TextBox.EditPlacement(InnerX, InnerY, 100, 20, true), TextBox.PlaceEdit(0, 0, 8, 4, 1));
        Assert.Equal(new TextBox.EditPlacement(InnerX, InnerY, 100, 14, true), TextBox.PlaceEdit(0, 24, 8, 4, 1));
        Assert.Equal(new TextBox.EditPlacement(InnerX, InnerY, 52, 20, true), TextBox.PlaceEdit(70, 0, 8, 4, 1));
    }

    [Fact]
    public void PlaceEdit_ANormalArrangeIsUnaffected()
    {
        // Paired positive for the whole file: a properly arranged field keeps the ordinary inset
        // geometry, so Task 5's guard must change the non-positive cases and nothing else.
        Assert.Equal(new TextBox.EditPlacement(InnerX, InnerY, 102, 18, true), TextBox.PlaceEdit(120, 28, 8, 4, 1));
    }
}
