using System.Numerics;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>A one-pixel frame carrying a selection outline, and the 10 px square outline the chrome tests select.</summary>
internal static class SelectionFrames
{
    internal sealed class OutlinePayload(SelectionOutline outline) : IFramePayload
    {
        private readonly byte[] _pixels = new byte[4];

        public ReadOnlySpan<byte> PixelsBgra => _pixels;
        public int Stride => 4;
        public RectI DirtyRect => new(0, 0, 1, 1);
        public bool IsPreviewQuality => false;
        public SelectionOutline? Selection => outline;

        public void Dispose() { }
    }

    internal static SelectionOutline Square(ulong version) =>
        new(
            version,
            [new SelectionPolyline(new Vector2[] { new(0, 0), new(10, 0), new(10, 10), new(0, 10) }, IsClosed: true)],
            isTruncated: false
        );
}
