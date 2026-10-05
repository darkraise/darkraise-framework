namespace Darkraise.Imaging.Ops.Paint.Inpainting;

/// <summary>
/// Stateless random numbers: every draw is a hash of where and when it is drawn, so the result cannot
/// depend on how work is split across threads (doc 05 §Determinism).
/// </summary>
internal static class InpaintHash
{
    internal static ulong Mix(ulong seed, int a, int b, int c, int d, int e)
    {
        ulong h = seed ^ 0x9E3779B97F4A7C15UL;
        h = Step(h, (uint)a);
        h = Step(h, (uint)b);
        h = Step(h, (uint)c);
        h = Step(h, (uint)d);
        return Step(h, (uint)e);
    }

    internal static int Range(ulong h, int lo, int hi) =>
        lo + (int)((h >> 33) % (ulong)(hi - lo + 1));

    private static ulong Step(ulong h, uint v)
    {
        h ^= v;
        h *= 0xBF58476D1CE4E5B9UL;
        h ^= h >> 31;
        h *= 0x94D049BB133111EBUL;
        return h ^ (h >> 29);
    }
}
