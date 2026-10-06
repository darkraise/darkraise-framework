using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Graphics;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

using Color = Darkraise.Win32UI.Graphics.Color;

public sealed class CropFrameOverlayTests
{
    [Fact]
    public void AFrameInsideTheCanvas_DimsFourBands_AndDrawsEightHandles()
    {
        var dc = new RecordingDrawingContext();
        CropFrameOverlay.Paint(dc, new RectD(0, 0, 100, 100), new RectD(20, 30, 50, 40));

        var dim = new Color(0, 0, 0, 128);
        Assert.Equal(4, dc.Fills.Count(f => f.Color == dim));
        Assert.Equal(8, dc.Fills.Count(f => f.Color == new Color(255, 255, 255)));
    }

    [Fact]
    public void AFrameCoveringTheCanvas_DimsNothing()
    {
        var dc = new RecordingDrawingContext();
        CropFrameOverlay.Paint(dc, new RectD(0, 0, 100, 100), new RectD(0, 0, 100, 100));
        Assert.DoesNotContain(dc.Fills, f => f.Color == new Color(0, 0, 0, 128));
    }
}
