namespace Darkraise.Tests.Win32UI;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Graphics.Direct2D;

public class DWriteEllipsisTrimmingTests
{
    [Fact]
    public void ApplyEllipsisTrimming_OnARealTextFormat_PersistsCharacterTrimming()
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

        DWriteTextMeasurer.ApplyEllipsisTrimming(format);

        // Read the trimming back through the interface — a silent no-op (wrong struct field order,
        // a dropped SetTrimming call) would leave granularity at None instead of Character. Use
        // AllocHGlobal + PtrToStructure so the test needs no unsafe block.
        IntPtr trimmingPtr = Marshal.AllocHGlobal(Marshal.SizeOf<DWRITE_TRIMMING>());
        IntPtr sign = IntPtr.Zero;
        try
        {
            hr = format.GetTrimming(trimmingPtr, out sign);
            Assert.True(hr >= 0);

            var trimming = Marshal.PtrToStructure<DWRITE_TRIMMING>(trimmingPtr);
            Assert.Equal(DWRITE_TRIMMING_GRANULARITY.Character, trimming.Granularity);
            Assert.NotEqual(IntPtr.Zero, sign);
        }
        finally
        {
            if (sign != IntPtr.Zero)
                Marshal.Release(sign);
            Marshal.FreeHGlobal(trimmingPtr);
        }
    }
}
