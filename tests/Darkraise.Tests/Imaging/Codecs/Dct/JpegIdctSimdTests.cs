using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using Darkraise.Imaging.Codecs.Dct;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Dct;

public sealed class JpegIdctSimdTests
{
    [Fact]
    public void Vector_paths_equal_scalar()
    {
        var random = new Random(8);
        var coefficients = new short[64];
        var multipliers = new short[64];
        var scalar = new byte[8 * 10];
        var v128 = new byte[8 * 10];
        var v256 = new byte[8 * 10];
        var dispatched = new byte[8 * 10];
        for (int block = 0; block < 100_000 + 64; block++)
        {
            FillBlock(block, random, coefficients, multipliers);

            JpegIdct.Islow8x8Scalar(coefficients, multipliers, scalar, 10);
            JpegIdct.Islow8x8V128(coefficients, multipliers, v128, 10);
            JpegIdct.Islow8x8V256(coefficients, multipliers, v256, 10);
            JpegIdct.Islow8x8(coefficients, multipliers, dispatched, 10);

            Assert.Equal(scalar, v128);
            Assert.Equal(scalar, v256);
            Assert.Equal(scalar, dispatched);
        }
    }

    [Fact]
    public void Isa_helpers_match_their_fallbacks()
    {
        AssertIsa();
        var random = new Random(12);
        Span<short> left = stackalloc short[16];
        Span<short> right = stackalloc short[16];
        Span<byte> bytes = stackalloc byte[32];
        Span<byte> indices = stackalloc byte[32];
        for (int i = 0; i < 100_000; i++)
        {
            for (int k = 0; k < 16; k++)
            {
                left[k] = (short)random.Next(short.MinValue, short.MaxValue + 1);
                right[k] = (short)random.Next(short.MinValue, short.MaxValue + 1);
            }
            random.NextBytes(bytes);
            random.NextBytes(indices);

            var a128 = Vector128.Create<short>(left[..8]);
            var b128 = Vector128.Create<short>(right[..8]);
            var a256 = Vector256.Create<short>(left);
            var b256 = Vector256.Create<short>(right);
            Assert.Equal(SimdOps.MultiplyAddAdjacentPortable(a128, b128), SimdOps.MultiplyAddAdjacentIsa(a128, b128));
            Assert.Equal(SimdOps.MultiplyAddAdjacentPortable(a256, b256), SimdOps.MultiplyAddAdjacentIsa(a256, b256));

            var x128 = Vector128.Create<byte>(bytes[..16]);
            var i128 = Vector128.Create<byte>(indices[..16]);
            var x256 = Vector256.Create<byte>(bytes);
            var i256 = Vector256.Create<byte>(indices);
            Assert.Equal(SimdOps.ShufflePortable(x128, i128), SimdOps.ShuffleIsa(x128, i128));
            Assert.Equal(SimdOps.ShufflePortable(x256, i256), SimdOps.ShuffleIsa(x256, i256));
        }
    }

    // The helper tests assert the ISA instead of assuming it: a host without it fails rather than skips.
    private static void AssertIsa()
    {
        if (RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64)
        {
            Assert.True(Ssse3.IsSupported, "SSSE3 is not supported on this x64 host.");
            Assert.True(Avx2.IsSupported, "AVX2 is not supported on this x64 host.");
        }
        else if (RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64)
        {
            Assert.True(AdvSimd.IsSupported, "AdvSimd is not supported on this arm64 host.");
        }
    }

    // The first 64 blocks are the edge set; the rest are random coefficients at random multipliers.
    private static void FillBlock(int block, Random random, short[] coefficients, short[] multipliers)
    {
        int kind = block < 64 ? block / 8 : -1;
        for (int i = 0; i < 64; i++)
        {
            int sign = random.Next(2) == 0 ? 1 : -1;
            int q = random.Next(1, 256);
            (int c, int m) = kind switch
            {
                0 => (i == 0 ? random.Next(-2048, 2048) : 0, q),
                1 => (sign * 1023, 1 + (block % 8)),
                2 => (sign * 2047, 1 + (block % 8)),
                3 => (sign * random.Next(200, 401), random.Next(100, 256)),
                4 => (sign * 32767, 255),
                5 => (i == 0 ? sign * (5000 + (block % 8 * 3000)) : 0, 1 + (block % 4)),
                6 => (random.Next(4) == 0 ? random.Next(-2048, 2048) : 0, q),
                7 => (sign * random.Next(0, 32768), random.Next(1, 32768)),
                _ => (random.Next(3) == 0 ? 0 : random.Next(-1024, 1024) / (1 + random.Next(16)), random.Next(1, 256)),
            };
            coefficients[i] = (short)c;
            multipliers[i] = (short)m;
        }
    }
}
