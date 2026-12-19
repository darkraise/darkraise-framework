using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// The vector width the HEVC kernels dispatch on: the detected one unless a test forces another on its thread. Every
// width gives the scalar path's samples.
internal static class HevcSimd
{
    [ThreadStatic]
    private static SimdWidth? _forced;

    internal static SimdWidth Width => _forced ?? SimdSupport.Detected;

    internal static IDisposable Force(SimdWidth width)
    {
        SimdWidth? previous = _forced;
        _forced = width;
        return new Restore(previous);
    }

    private sealed class Restore(SimdWidth? previous) : IDisposable
    {
        public void Dispose() => _forced = previous;
    }
}
