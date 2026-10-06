using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Viewports;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

public sealed class FakeFramePayload(byte[] pixels, int stride, RectI dirty, bool preview = false)
    : IFramePayload
{
    public int DisposeCount { get; private set; }

    public ReadOnlySpan<byte> PixelsBgra => pixels;
    public int Stride => stride;
    public RectI DirtyRect => dirty;
    public bool IsPreviewQuality => preview;
    public SelectionOutline? Selection => null;

    public void Dispose() => DisposeCount++;
}

public sealed class FakeFrameSource : IFrameSource
{
    public event Action<IFramePayload>? FrameAvailable;

    public int UpdateCount { get; private set; }
    public int FullFrameCount { get; private set; }
    public int SuspendCount { get; private set; }
    public int ResumeCount { get; private set; }
    public ViewportSpec? LastSpec { get; private set; }

    public void Emit(IFramePayload payload) => FrameAvailable?.Invoke(payload);

    public void Update(in ViewportSpec spec)
    {
        UpdateCount++;
        LastSpec = spec;
    }

    public void RequestFullFrame() => FullFrameCount++;

    public void Suspend() => SuspendCount++;

    public void Resume() => ResumeCount++;
}
