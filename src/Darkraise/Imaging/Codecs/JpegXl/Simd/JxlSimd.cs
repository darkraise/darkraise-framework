using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.Simd;

// The vector width the JPEG XL kernels dispatch on: the detected one unless a test forces another on its thread. Every
// width gives the scalar path's samples bit for bit, as each kernel is one generic body over IJxlLane<T>.
internal static class JxlSimd
{
    // The widest lane: scratch sized for it serves every width.
    public const int MaxLanes = 8;

    [ThreadStatic]
    private static SimdWidth? _forced;

    public static SimdWidth Width => _forced ?? SimdSupport.Detected;

    public static IDisposable Force(SimdWidth width)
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
