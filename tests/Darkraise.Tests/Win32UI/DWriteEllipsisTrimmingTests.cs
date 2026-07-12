namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics.Direct2D;

public class DWriteEllipsisTrimmingTests
{
    [Fact]
    public void ApplyEllipsisTrimming_OnARealTextFormat_Succeeds()
    {
        int hr = D2DFactoryManager.DWriteFactory.CreateTextFormat(
            "Segoe UI",
            IntPtr.Zero,
            (int)DWRITE_FONT_WEIGHT.Normal,
            (int)DWRITE_FONT_STYLE.Normal,
            (int)DWRITE_FONT_STRETCH.Normal,
            14f,
            "en-us",
            out var format
        );
        Assert.True(hr >= 0);

        var ex = Record.Exception(() => DWriteTextMeasurer.ApplyEllipsisTrimming(format));
        Assert.Null(ex);
    }
}
