using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Input;

/// <summary>
/// The clipboard with a window as its owner. Neither this collection nor "RealClipboard" runs beside another, so the two
/// never meet on the machine's clipboard.
/// </summary>
[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class ClipboardOwnerTests
{
    [Fact]
    public void TryGetText_OfTextItsOwnerNeverDelivers_Fails()
    {
        using var owner = new PumpedTestWindow(nameof(TryGetText_OfTextItsOwnerNeverDelivers_Fails));
        ClipboardTests.RoundTrip(() =>
        {
            // The owner only promises text (a null handle), and a plain window ignores the request for it.
            Assert.True(NativeMethods.OpenClipboard(owner.Handle));
            NativeMethods.EmptyClipboard();
            NativeMethods.SetClipboardData(NativeConstants.CF_UNICODETEXT, 0);
            NativeMethods.CloseClipboard();
            Assert.True(Clipboard.ContainsText());

            Assert.False(Clipboard.TryGetText(out var text));
            Assert.Null(text);
        });
    }
}
