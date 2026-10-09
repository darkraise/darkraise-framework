namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics.Direct2D;

public class OffscreenEndDrawTests
{
    [Theory]
    [InlineData(0, false)] // S_OK
    [InlineData(1, false)] // S_FALSE — a success code; treating it as failure would discard good renders
    [InlineData(unchecked((int)0x8899000C), true)] // D2DERR_RECREATE_TARGET
    [InlineData(unchecked((int)0x88990015), true)] // D2DERR_WRONG_RESOURCE_DOMAIN
    [InlineData(unchecked((int)0x80004005), true)] // E_FAIL
    public void RenderFailed_ClassifiesByHresultSign(int hr, bool expectedFailed)
    {
        Assert.Equal(expectedFailed, D2DErrors.RenderFailed(hr));
    }
}
