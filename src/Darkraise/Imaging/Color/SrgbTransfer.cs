namespace Darkraise.Imaging.Color;

/// <summary>
/// The sRGB transfer, tabled. <c>CompiledDevelopPlan.Transform</c> evaluates it TWELVE times per pixel
/// and both directions bottom out in <c>MathF.Pow</c>. The tables stand in for those pows to within one
/// 16-bit LSB, which is what makes them a drop-in.
///
/// <para><b>They did not make develop.scrub faster on the machine it was measured on.</b> The table was
/// built on the hypothesis that the pows were the bulk of v0.18's scrub miss. Measured afterwards on the
/// project's non-reference VM, P99 moved from 78.2 ms to 76.2 ms — inside that box's own run-to-run
/// spread, so no measurable improvement. The cause is open: the pows may never have dominated there, or
/// they may have and something else now does. Neither is established, and the tables are not shown to be
/// ineffective either. docs/superpowers/specs 2026-08-31 §11 records both live explanations, the run
/// spread the "inside the noise" reading rests on, and what would settle which one holds.</para>
///
/// <para><b>The tables are parameter-independent, so they are built once for the process.</b> They
/// describe the transfer function and nothing else - no slider, no document, no depth reaches them.</para>
///
/// <para><b>Above 1.0 there is no table.</b> <see cref="Srgb.Encode"/> deliberately has no upper clamp:
/// exposure pushes linear values past white, the encoded result stays above 1.0, and the tone stage
/// divides by it. Clamping the domain would change how over-exposed pixels tone-map, so the tail
/// defers to the exact curve instead - same answer as before this type existed.</para>
/// </summary>
internal static class SrgbTransfer
{
    // Sizes are a CORRECTNESS parameter, not a taste one: encode's second derivative peaks at the
    // sRGB toe, so encode needs far more entries than decode. Worst per-function error over all 65536
    // 16-bit codes, against the exact curve, with one 16-bit LSB at 1.526e-5:
    //   decode  1024 -> 4.768e-7   2048 -> 2.980e-7 (already at the float floor)
    //   encode  4096 -> 1.628e-5 FAILS   8192 -> 7.220e-6   16384 -> 2.895e-6
    // Per-function accuracy is not the binding gate, though. Transform composes four evaluations and a
    // matrix pair, so the errors stack: end to end over the same sweep, encode 8192 lands 3 counts off
    // the exact pipeline against a budget of 1, and only 16384 gets inside it. Decode is not the driver
    // (4096/8192 was still 3 counts off), which is why it stays small. These are the smallest sizes
    // that pass both gates; cache footprint is the competing cost.
    internal const int DecodeSize = 1024;
    internal const int EncodeSize = 16384;

    // Test-only observability for "built once". Incremented by the builders, which the runtime runs at
    // most once each per process.
    internal static int BuildCount;

    internal static readonly float[] DecodeTable = Build(Srgb.Decode, DecodeSize);
    internal static readonly float[] EncodeTable = Build(Srgb.Encode, EncodeSize);

    // One extra entry so the interpolation below can read t[i + 1] without an end-of-table special
    // case. The extra entry is only half of what keeps that read in range: the `>= 1f` guards in
    // Decode/Encode are what bound i at size - 1 in the first place. Widening either guard reads off
    // the end -- it throws IndexOutOfRangeException rather than merely returning a wrong number, so do
    // not relax one on the strength of the +1.
    private static float[] Build(System.Func<float, float> f, int size)
    {
        System.Threading.Interlocked.Increment(ref BuildCount);
        var t = new float[size + 1];
        for (int i = 0; i <= size; i++)
            t[i] = f(i / (float)size);
        return t;
    }

    internal static float Decode(float e)
    {
        if (e <= 0f)
            return 0f;
        if (e >= 1f)
            return Srgb.Decode(e);
        float x = e * DecodeSize;
        int i = (int)x;
        return DecodeTable[i] + (DecodeTable[i + 1] - DecodeTable[i]) * (x - i);
    }

    internal static float Encode(float l)
    {
        if (l <= 0f)
            return 0f;
        if (l >= 1f)
            return Srgb.Encode(l); // the unclamped tail, exactly as before
        float x = l * EncodeSize;
        int i = (int)x;
        return EncodeTable[i] + (EncodeTable[i + 1] - EncodeTable[i]) * (x - i);
    }
}
