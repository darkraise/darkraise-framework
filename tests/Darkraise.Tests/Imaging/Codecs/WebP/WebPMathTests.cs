using System.Globalization;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// WebPMath against the pinned optimized-routines build of the encode reference: every call maths.log recorded, the
// special-case branches and a few ordinary arguments, all compared as IEEE 754 bits.
public sealed class WebPMathTests
{
    [Fact]
    public void Every_logged_call_matches()
    {
        string log = VerificationAssets.Path(Path.Combine("conformance", "webp-encode", "maths.log"));
        string[] lines = [.. File.ReadLines(log).Where(line => line.Length > 0)];
        string? first = null;
        int mismatches = 0;
        foreach (string line in lines)
        {
            string[] fields = line.Split(' ');
            (ulong expected, ulong actual) = fields[0] switch
            {
                "exp" when fields.Length == 4 => (Bits(fields[3]), Run("exp", Bits(fields[2]), 0)),
                "log" when fields.Length == 4 => (Bits(fields[3]), Run("log", Bits(fields[2]), 0)),
                "pow" when fields.Length == 5 => (Bits(fields[4]), Run("pow", Bits(fields[2]), Bits(fields[3]))),
                _ => throw new InvalidDataException($"maths.log line '{line}'"),
            };
            if (expected != actual)
            {
                mismatches++;
                first ??= $"{line} gives {actual:x16}";
            }
        }

        Assert.True(lines.Length > 0, "maths.log is empty");
        Assert.True(mismatches == 0, $"{mismatches} of {lines.Length} calls mismatch; first: {first}");
    }

    // The branches of exp.c, log.c and pow.c that handle zeros, infinities, NaN, overflow, underflow, subnormals and
    // negative bases; the expected bits are the C build's. A NaN result is compared as NaN only: its sign is the
    // processor's default NaN (negative on x86-64, positive on Arm64), which the C source does not choose.
    [Theory]
    [InlineData("exp", 0x0000000000000000UL, 0UL, 0x3ff0000000000000UL)]
    [InlineData("exp", 0x8000000000000000UL, 0UL, 0x3ff0000000000000UL)]
    [InlineData("exp", 0x7ff0000000000000UL, 0UL, 0x7ff0000000000000UL)]
    [InlineData("exp", 0xfff0000000000000UL, 0UL, 0x0000000000000000UL)]
    [InlineData("exp", 0x7ff8000000000000UL, 0UL, 0x7ff8000000000000UL)]
    [InlineData("exp", 0x40862e6666666666UL, 0UL, 0x7ff0000000000000UL)] // 709.8
    [InlineData("exp", 0xc08749999999999aUL, 0UL, 0x0000000000000000UL)] // -745.2
    [InlineData("log", 0x0000000000000000UL, 0UL, 0xfff0000000000000UL)]
    [InlineData("log", 0x8000000000000000UL, 0UL, 0xfff0000000000000UL)]
    [InlineData("log", 0xbff0000000000000UL, 0UL, 0xfff8000000000000UL)] // -1
    [InlineData("log", 0x7ff0000000000000UL, 0UL, 0x7ff0000000000000UL)]
    [InlineData("log", 0x7ff8000000000000UL, 0UL, 0x7ff8000000000000UL)]
    [InlineData("log", 0x0000000000000001UL, 0UL, 0xc0874385446d71c3UL)] // the smallest subnormal
    [InlineData("pow", 0x0000000000000000UL, 0xbff0000000000000UL, 0x7ff0000000000000UL)] // (0, -1)
    [InlineData("pow", 0x8000000000000000UL, 0xbff0000000000000UL, 0xfff0000000000000UL)] // (-0, -1)
    [InlineData("pow", 0xc020000000000000UL, 0x3fd5555555555555UL, 0xfff8000000000000UL)] // (-8, 1/3)
    [InlineData("pow", 0xc000000000000000UL, 0x4008000000000000UL, 0xc020000000000000UL)] // (-2, 3)
    [InlineData("pow", 0x3ff0000000000000UL, 0x7ff8000000000000UL, 0x3ff0000000000000UL)] // (1, NaN)
    [InlineData("pow", 0x7ff8000000000000UL, 0x0000000000000000UL, 0x3ff0000000000000UL)] // (NaN, 0)
    [InlineData("pow", 0x7ff0000000000000UL, 0xc000000000000000UL, 0x0000000000000000UL)] // (+inf, -2)
    public void Special_values(string function, ulong x, ulong y, ulong expected)
    {
        ulong actual = Run(function, x, y);
        if (double.IsNaN(BitConverter.UInt64BitsToDouble(expected)))
            Assert.True(double.IsNaN(BitConverter.UInt64BitsToDouble(actual)), $"{actual:x16} is not NaN");
        else
            Assert.Equal(
                expected.ToString("x16", CultureInfo.InvariantCulture),
                actual.ToString("x16", CultureInfo.InvariantCulture)
            );
    }

    // Ordinary arguments and the scaled special cases (exp and pow near overflow and in the subnormal range, log near
    // 1 and of subnormals); maths.log records no exp call, so these are exp's bit-for-bit evidence.
    [Theory]
    [InlineData("exp", 0x3ff0000000000000UL, 0UL, 0x4005bf0a8b145769UL)]
    [InlineData("exp", 0xbff0000000000000UL, 0UL, 0x3fd78b56362cef38UL)]
    [InlineData("exp", 0x3fe0000000000000UL, 0UL, 0x3ffa61298e1e069cUL)]
    [InlineData("exp", 0x4059000000000000UL, 0UL, 0x48f3494a9b171bf5UL)]
    [InlineData("exp", 0x400c000000000000UL, 0UL, 0x40408ec721396bdbUL)]
    [InlineData("exp", 0xc028800000000000UL, 0UL, 0x3ed411fb0da07713UL)]
    [InlineData("exp", 0xbbc79ca10c924223UL, 0UL, 0x3ff0000000000000UL)]
    [InlineData("exp", 0x4086280000000000UL, 0UL, 0x7fdd422d2be5dc9bUL)]
    [InlineData("exp", 0x40862e3d70a3d70aUL, 0UL, 0x7fefe9ce5c4c52b4UL)]
    [InlineData("exp", 0xc085e00000000000UL, 0UL, 0x00d14f2b0fb9307fUL)]
    [InlineData("exp", 0xc086240000000000UL, 0UL, 0x000e6cf6d08897acUL)]
    [InlineData("exp", 0xc087200000000000UL, 0UL, 0x0000000000000055UL)]
    [InlineData("log", 0x3ff0000000000000UL, 0UL, 0x0000000000000000UL)]
    [InlineData("log", 0x4000000000000000UL, 0UL, 0x3fe62e42fefa39efUL)]
    [InlineData("log", 0x3fef0a3d70a3d70aUL, 0UL, 0xbf9f30b2d0091d8aUL)]
    [InlineData("log", 0x3ff07ae147ae147bUL, 0UL, 0x3f9e44a9a3bed66bUL)]
    [InlineData("log", 0x7e37e43c8800759cUL, 0UL, 0x4085963447f87fb5UL)]
    [InlineData("log", 0x3fb999999999999aUL, 0UL, 0xc0026bb1bbb55515UL)]
    [InlineData("log", 0x401e000000000000UL, 0UL, 0x40001e85798eb9a3UL)]
    [InlineData("log", 0x000123456789abcdUL, 0UL, 0xc0863851c6ee5d29UL)]
    [InlineData("log", 0x000012688b70e62bUL, 0UL, 0xc0864e69394d9508UL)]
    [InlineData("pow", 0x4000000000000000UL, 0x3fe0000000000000UL, 0x3ff6a09e667f3bcdUL)]
    [InlineData("pow", 0x3fd3333333333333UL, 0x4003333333333333UL, 0x3fac77e018c0c76fUL)]
    [InlineData("pow", 0xc008000000000000UL, 0x4010000000000000UL, 0x4054400000000000UL)]
    [InlineData("pow", 0xbff8000000000000UL, 0x4008000000000000UL, 0xc00b000000000000UL)]
    [InlineData("pow", 0x0000000000000005UL, 0x3fe0000000000000UL, 0x1e71e3779b97f4a8UL)]
    [InlineData("pow", 0x0000000123456789UL, 0x3fd0000000000000UL, 0x2fa75e97469d3e66UL)]
    [InlineData("pow", 0x4024000000000000UL, 0x4079000000000000UL, 0x7ff0000000000000UL)]
    [InlineData("pow", 0x4024000000000000UL, 0xc079000000000000UL, 0x0000000000000000UL)]
    [InlineData("pow", 0x4024000000000000UL, 0x4073433333333333UL, 0x7fec3647f1d600b6UL)]
    [InlineData("pow", 0x4000000000000000UL, 0xc090ca0000000000UL, 0x0000000000000001UL)]
    [InlineData("pow", 0x4000000000000000UL, 0xc090910000000000UL, 0x00000000000035d1UL)]
    [InlineData("pow", 0xc000000000000000UL, 0xc090cc0000000000UL, 0x8000000000000000UL)]
    [InlineData("pow", 0x3feff7ced916872bUL, 0x43abc16d674ec800UL, 0x0000000000000000UL)]
    [InlineData("pow", 0x3ff8000000000000UL, 0x3bc79ca10c924223UL, 0x3ff0000000000000UL)]
    public void Reference_values(string function, ulong x, ulong y, ulong expected)
    {
        Assert.Equal(
            expected.ToString("x16", CultureInfo.InvariantCulture),
            Run(function, x, y).ToString("x16", CultureInfo.InvariantCulture)
        );
    }

    private static ulong Run(string function, ulong x, ulong y)
    {
        double a = BitConverter.UInt64BitsToDouble(x);
        double result = function switch
        {
            "exp" => WebPMath.Exp(a),
            "log" => WebPMath.Log(a),
            "pow" => WebPMath.Pow(a, BitConverter.UInt64BitsToDouble(y)),
            _ => throw new ArgumentOutOfRangeException(nameof(function), function, null),
        };
        return BitConverter.DoubleToUInt64Bits(result);
    }

    private static ulong Bits(string hex) => ulong.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
