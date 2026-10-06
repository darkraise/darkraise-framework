using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// What the canvas needs from one rendered frame. Mirrors ViewportFrameLease, which is sealed with an
/// internal constructor taking an engine-private FramePool and so cannot be built in app tests.
/// </summary>
public interface IFramePayload : IDisposable
{
    ReadOnlySpan<byte> PixelsBgra { get; }
    int Stride { get; }
    RectI DirtyRect { get; }
    bool IsPreviewQuality { get; }
    SelectionOutline? Selection { get; }
}
