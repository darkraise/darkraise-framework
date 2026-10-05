using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Viewports;

public readonly record struct MonitorProfileId(string Name)
{
    public static MonitorProfileId Default => new("default"); // doc 03 owns monitor-profile semantics
}

public readonly record struct ViewportSpec(
    RectD DocumentRect,
    double Scale,
    SizeI OutputPixels,
    MonitorProfileId Monitor
);

internal delegate void FrameFiller(byte[] buffer, int stride, RectI region);
