using Darkraise.Graphics.Rasterization;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Tests.Graphics;

/// <summary>Collects coverage into an image of the clip.</summary>
internal sealed class CoverageImage(RectI clip) : ICoverageSink
{
    internal byte[] Pixels { get; } = new byte[clip.Width * clip.Height];

    private int _lastRow = int.MinValue;

    public void Row(int x, int y, ReadOnlySpan<byte> coverage)
    {
        Assert.True(y > _lastRow, "rows come from the top, each once");
        _lastRow = y;
        coverage.CopyTo(Pixels.AsSpan(((y - clip.Y) * clip.Width) + x - clip.X, clip.Width - (x - clip.X)));
    }
}
