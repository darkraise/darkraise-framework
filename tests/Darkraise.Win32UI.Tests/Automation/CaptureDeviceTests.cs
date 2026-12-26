using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Rendering;

namespace Darkraise.Win32UI.Tests.Automation;

public sealed class CaptureDeviceTests
{
    const int Width = 61;
    const int Height = 47;
    const uint Black = 0xFF00_0000;

    [Fact]
    public void Read_TakesTheAskedPixels_AndMakesThemOpaque()
    {
        var pixels = Pixels();

        var picture = Read(pixels, new ClientCrop(new AutoRect(5, 7, 45, 37), 0, 0, 40, 30));

        Assert.Equal((40, 30), (picture.Width, picture.Height));
        for (var y = 0; y < 30; y++)
        for (var x = 0; x < 40; x++)
            Assert.Equal(pixels[((y + 7) * Width) + x + 5] | Black, picture[x, y]);
    }

    [Fact]
    public void Read_APartBeyondTheWindow_IsBlackThere()
    {
        var pixels = Pixels();

        var picture = Read(pixels, new ClientCrop(new AutoRect(0, 0, 10, 8), 3, 2, 20, 12));

        Assert.Equal((20, 12), (picture.Width, picture.Height));
        for (var y = 0; y < 12; y++)
        for (var x = 0; x < 20; x++)
        {
            var inside = x is >= 3 and < 13 && y is >= 2 and < 10;
            Assert.Equal(inside ? pixels[((y - 2) * Width) + x - 3] | Black : Black, picture[x, y]);
        }
    }

    [Fact]
    public void Read_NothingOfTheWindow_IsBlack()
    {
        var picture = Read(Pixels(), new ClientCrop(new AutoRect(80, 0, 61, 20), 0, 0, 5, 4));

        Assert.Equal((5, 4), (picture.Width, picture.Height));
        Assert.All(picture.Pixels, pixel => Assert.Equal(Black, pixel));
    }

    [Fact]
    public void Acquire_SharesOneDevice_UntilItsLastUserLetsGo()
    {
        var first = CaptureDevice.Acquire();
        var second = CaptureDevice.Acquire();
        Assert.Same(first, second);
        Assert.NotEqual(0, first.WinRtDevice);

        first.Release();
        var third = CaptureDevice.Acquire();
        Assert.Same(second, third);

        second.Release();
        third.Release();
        Assert.Equal(0, first.WinRtDevice);
        var next = CaptureDevice.Acquire();
        Assert.NotSame(first, next);
        next.Release();
    }

    [Fact]
    public void Acquire_AfterTheDriverTookTheDevice_MakesAnother_AndLeavesTheOldToItsUsers()
    {
        var lost = CaptureDevice.Acquire();
        lost.LostForTest = true;

        var next = CaptureDevice.Acquire();

        Assert.NotSame(lost, next);
        Assert.NotEqual(0, lost.WinRtDevice);
        lost.Release();
        Assert.Equal(0, lost.WinRtDevice);
        var shared = CaptureDevice.Acquire();
        Assert.Same(next, shared);
        shared.Release();
        next.Release();
    }

    // Neighbours differ in every channel, alpha included, so a shifted, padded or see-through copy shows.
    static uint[] Pixels()
    {
        var pixels = new uint[Width * Height];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = (uint)i * 0x9E37_79B1;
        return pixels;
    }

    static unsafe ImageData Read(uint[] pixels, ClientCrop crop)
    {
        var device = new CaptureDevice(Direct3DDriver.Warp);
        var description = new D3D11_TEXTURE2D_DESC
        {
            Width = Width,
            Height = Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = D3D11.FormatB8G8R8A8Unorm,
            SampleCount = 1,
            Usage = D3D11.UsageDefault,
            BindFlags = D3D11.BindShaderResource,
        };
        fixed (uint* data = pixels)
        {
            var initial = new D3D11_SUBRESOURCE_DATA { SysMem = data, SysMemPitch = Width * 4 };
            var texture = D3D11.CreateTexture2D(device.Direct3DDevice, description, &initial);
            try
            {
                return device.Read(texture, crop);
            }
            finally
            {
                Marshal.Release(texture);
                device.Release();
            }
        }
    }
}
