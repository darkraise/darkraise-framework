using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Dialog;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Tests.Automation.Dialog;

public class FontChooserLogFontTests
{
    // ShowFontChooser hands CHOOSEFONT a pinned LOGFONT, so a LOGFONT that cannot be pinned makes the chooser throw
    // before it opens.
    [Fact]
    public void ALogFontCanBePinnedForTheFontChooser()
    {
        var handle = GCHandle.Alloc(default(LOGFONT), GCHandleType.Pinned);
        try
        {
            Assert.NotEqual(IntPtr.Zero, handle.AddrOfPinnedObject());
        }
        finally
        {
            handle.Free();
        }
    }

    [Theory]
    [InlineData("Consolas", "Consolas")]
    [InlineData(null, "Segoe UI")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", "ABCDEFGHIJKLMNOPQRSTUVWXYZ01234")]
    public void TheFaceNameSurvivesThePinnedBuffer(string? requested, string expected)
    {
        var handle = GCHandle.Alloc(AutomationDialog.CreateInitialLogFont(requested, 12), GCHandleType.Pinned);
        try
        {
            var back = Marshal.PtrToStructure<LOGFONT>(handle.AddrOfPinnedObject());
            Assert.Equal(expected, AutomationDialog.FaceNameOf(back));
            Assert.Equal(-12, back.lfHeight);
        }
        finally
        {
            handle.Free();
        }
    }
}
