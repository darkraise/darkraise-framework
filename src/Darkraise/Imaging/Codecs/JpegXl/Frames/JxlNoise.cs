// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_noise.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// NoiseParams with DecodeNoise, and PrepareNoiseInput's random planes (xorshift128plus-inl.h).
internal sealed class JxlNoise
{
    public const int NumPoints = 8;
    private const float Precision = 1 << 10;

    private JxlNoise(float[] lut) => Lut = lut;

    // The noise strength at intensities 0, 1/6, ..., 7/6.
    public float[] Lut { get; }

    public bool HasAny => Lut.Any(value => MathF.Abs(value) > 1e-3f);

    public static JxlNoise Read(JxlBitReader reader)
    {
        float[] lut = new float[NumPoints];
        for (int i = 0; i < NumPoints; i++)
        {
            lut[i] = reader.ReadBits(10) / Precision;
        }

        return new JxlNoise(lut);
    }

    // PrepareNoiseInput over the whole frame: three width x height planes of floats in [1, 2), each groupDim square of
    // the upsampled frame drawn from its own generator, seeded with the frame's indices and the square's origin.
    public static float[][] RandomPlanes(
        int width,
        int height,
        int groupDim,
        JxlFrameIndex index,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        float[][] planes = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            planes[c] = budget.Allocate<float>((long)width * height, "noise plane");
        }

        Span<ulong> batch = stackalloc ulong[Xorshift128Plus.N];
        for (int y0 = 0; y0 < height; y0 += groupDim)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Noise, y0, cancellationToken);
            for (int x0 = 0; x0 < width; x0 += groupDim)
            {
                var rng = new Xorshift128Plus((uint)index.Visible, (uint)index.Nonvisible, (uint)x0, (uint)y0);
                int xsize = Math.Min(groupDim, width - x0);
                int ysize = Math.Min(groupDim, height - y0);
                foreach (float[] plane in planes)
                {
                    RandomImage(ref rng, batch, plane, width, x0, y0, xsize, ysize);
                }
            }
        }

        return planes;
    }

    // RandomImage: each row from whole batches of 16 floats, then one more batch for the rest of it.
    private static void RandomImage(
        ref Xorshift128Plus rng,
        Span<ulong> batch,
        float[] plane,
        int stride,
        int x0,
        int y0,
        int xsize,
        int ysize
    )
    {
        const int FloatsPerBatch = Xorshift128Plus.N * 2;
        for (int y = 0; y < ysize; y++)
        {
            int row = ((y0 + y) * stride) + x0;
            int x = 0;
            for (; x + FloatsPerBatch < xsize; x += FloatsPerBatch)
            {
                rng.Fill(batch);
                for (int i = 0; i < FloatsPerBatch; i++)
                {
                    plane[row + x + i] = BitsToFloat(batch, i);
                }
            }

            rng.Fill(batch);
            for (int i = 0; x < xsize; x++, i++)
            {
                plane[row + x] = BitsToFloat(batch, i);
            }
        }
    }

    // BitsToFloat: 1.0 and 23 random mantissa bits, from the batch read as little-endian 32-bit words.
    private static float BitsToFloat(ReadOnlySpan<ulong> batch, int i)
    {
        uint bits = (uint)(batch[i >> 1] >> (32 * (i & 1)));
        return BitConverter.UInt32BitsToSingle((bits >> 9) | 0x3F800000u);
    }

    private struct Xorshift128Plus
    {
        public const int N = 8;
        private Lanes _s0;
        private Lanes _s1;

        public Xorshift128Plus(uint seed1, uint seed2, uint seed3, uint seed4)
        {
            _s0[0] = SplitMix64((((ulong)seed1 << 32) + seed2) + 0x9E3779B97F4A7C15ul);
            _s1[0] = SplitMix64((((ulong)seed3 << 32) + seed4) + 0x9E3779B97F4A7C15ul);
            for (int i = 1; i < N; i++)
            {
                _s0[i] = SplitMix64(_s0[i - 1]);
                _s1[i] = SplitMix64(_s1[i - 1]);
            }
        }

        public void Fill(Span<ulong> randomBits)
        {
            for (int i = 0; i < N; i++)
            {
                ulong s1 = _s0[i];
                ulong s0 = _s1[i];
                randomBits[i] = s1 + s0;
                _s0[i] = s0;
                s1 ^= s1 << 23;
                s1 ^= s0 ^ (s1 >> 18) ^ (s0 >> 5);
                _s1[i] = s1;
            }
        }

        private static ulong SplitMix64(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ul;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBul;
            return z ^ (z >> 31);
        }

        [System.Runtime.CompilerServices.InlineArray(N)]
        private struct Lanes
        {
            private ulong _element;
        }
    }
}

// The frame's place in the codestream (dec_frame.cc's InitFrame): displayed frames counted from 1, and the frames
// since the last displayed one; the noise generators are seeded with both.
internal readonly record struct JxlFrameIndex(int Visible, int Nonvisible)
{
    public JxlFrameIndex Next(JxlFrameHeader header) =>
        !header.IsPreview
        && (header.IsLast || header.Duration > 0)
        && header.FrameType is JxlFrameType.Regular or JxlFrameType.SkipProgressive
            ? new JxlFrameIndex(Visible + 1, 0)
            : this with
            {
                Nonvisible = Nonvisible + 1,
            };
}
