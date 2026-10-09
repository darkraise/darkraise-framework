namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

public class HIconFactoryTests
{
    [Fact]
    public void CreateHIcon_ValidBgra_ReturnsDestroyableHandle()
    {
        // 16x16 opaque white, premultiplied (a=255 so premultiplied == straight here).
        var bgra = new byte[16 * 16 * 4];
        for (int i = 0; i < 16 * 16; i++)
        {
            bgra[i * 4] = 255;
            bgra[i * 4 + 1] = 255;
            bgra[i * 4 + 2] = 255;
            bgra[i * 4 + 3] = 255;
        }

        var hIcon = HIconFactory.CreateHIcon(bgra, 16, 16);

        Assert.NotEqual(IntPtr.Zero, hIcon);
        Assert.True(NativeMethods.DestroyIcon(hIcon));
    }

    [Fact]
    public void CreateHIcon_BadSize_ReturnsZero()
    {
        Assert.Equal(IntPtr.Zero, HIconFactory.CreateHIcon([], 0, 0));
    }
}
