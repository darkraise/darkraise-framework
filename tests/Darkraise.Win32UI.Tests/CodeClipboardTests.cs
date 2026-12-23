namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Tests.Automation.Input;

// The Windows clipboard is a single machine-global resource; a test writing to it in parallel would race
// every other test (and the user's own clipboard). This collection is marked non-parallel so nothing else
// in the assembly runs while the smokes below hold the clipboard.
[CollectionDefinition("RealClipboard", DisableParallelization = true)]
public class RealClipboardCollectionDefinition;

/// <summary>
/// Live smokes that the controls' <see cref="CodeClipboard"/> helper round-trips through the REAL Windows
/// clipboard (T-5.20: Ctrl+C in a code view wrote nothing), and that a control without a window leaves it
/// alone. All deterministic copy/cut/paste behaviour is covered without
/// the real clipboard through the injected <c>ClipboardSet</c>/<c>ClipboardGet</c> seam in
/// <see cref="Darkraise.Win32UI.Controls.CodeDisplay"/>'s tests.
/// </summary>
[Collection("RealClipboard")]
public class CodeClipboardTests
{
    // The clipboard is not opened with it, so it need not exist.
    private const nint Window = 1;

    [Fact]
    public void SetText_OfAControlInAWindow_RoundTripsThroughRealClipboard() =>
        ClipboardTests.RoundTrip(() =>
        {
            string text = "T-5.20 clipboard round-trip " + Guid.NewGuid();

            Assert.True(CodeClipboard.SetText(text, Window));

            Assert.Equal(text, CodeClipboard.GetText());
        });

    [Fact]
    public void SetText_OfAControlWithoutAWindow_LeavesTheClipboardAlone() =>
        ClipboardTests.RoundTrip(() =>
        {
            string kept = "kept " + Guid.NewGuid();
            Assert.True(CodeClipboard.SetText(kept, Window));

            Assert.False(CodeClipboard.SetText("replaced", 0));

            Assert.Equal(kept, CodeClipboard.GetText());
        });
}
