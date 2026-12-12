using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// rd-math.json: libaom's value at every RD site the all-intra speed-6 and speed-9 paths reach, with the tolerance the
// generator's site table states for it.
public sealed class Av1MathTests
{
    public static TheoryData<int> Cases => Av1Vectors.Indexes("rd-math");

    [Theory]
    [MemberData(nameof(Cases))]
    public void Matches_libaom_within_tolerance(int index)
    {
        JsonElement vector = Av1Vectors.Load("rd-math")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        string site = input.GetProperty("site").GetString()!;
        int tolerance = Av1Vectors.Tolerance("rd-math", site);

        switch (site)
        {
            case "rd-mult":
                AssertWithin(
                    output.GetProperty("value").GetInt64(),
                    Av1Math.RdMult(input.GetProperty("dc_q").GetInt32(), input.GetProperty("depth").GetInt32()),
                    tolerance
                );
                break;
            case "log-dc-q-square":
                int dcQ = input.GetProperty("dc_q").GetInt32();
                AssertUlps(output, Av1Math.Log1P((float)(dcQ * dcQ) / 256.0f), tolerance);
                break;
            case "log-source-variance":
                AssertUlps(output, Av1Math.Log1P((float)input.GetProperty("variance").GetUInt32()), tolerance);
                break;
            case "log-sub-block-variance":
                double actual = Av1Math.Log1P(input.GetProperty("variance").GetUInt32() / 16.0);
                ulong expected = output.GetProperty("bits").GetUInt64();
                long ulps = Math.Abs((long)(expected - BitConverter.DoubleToUInt64Bits(actual)));
                Assert.True(
                    ulps <= tolerance,
                    $"libaom {BitConverter.UInt64BitsToDouble(expected):R}, Av1Math {actual:R}: {ulps} ulps"
                );
                break;
            case "lapndz":
                (int rate, long distortion) = Av1Math.ModelRdFromVarLapndz(
                    input.GetProperty("var").GetInt64(),
                    input.GetProperty("n_log2").GetInt32(),
                    input.GetProperty("qstep").GetInt32()
                );
                AssertWithin(output.GetProperty("rate").GetInt64(), rate, tolerance);
                AssertWithin(output.GetProperty("dist").GetInt64(), distortion, tolerance);
                break;
            default:
                Assert.Fail($"rd-math.json names site '{site}', which this test does not know.");
                break;
        }
    }

    [Fact]
    public void Every_site_has_cases()
    {
        string[] sites =
        [
            .. Av1Vectors.Load("rd-math").Select(v => v.GetProperty("in").GetProperty("site").GetString()!).Distinct(),
        ];

        Assert.Equal(["rd-mult", "log-dc-q-square", "log-source-variance", "log-sub-block-variance", "lapndz"], sites);
    }

    private static void AssertWithin(long expected, long actual, int tolerance) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"libaom {expected}, Av1Math {actual}, tolerance {tolerance}");

    private static void AssertUlps(JsonElement output, float actual, int tolerance)
    {
        uint expected = output.GetProperty("bits").GetUInt32();
        long distance = Math.Abs(Ordered(expected) - Ordered(BitConverter.SingleToUInt32Bits(actual)));
        Assert.True(
            distance <= tolerance,
            $"libaom {BitConverter.UInt32BitsToSingle(expected):R} (0x{expected:X8}), Av1Math {actual:R}: {distance} ulps, tolerance {tolerance}"
        );
    }

    // IEEE bits mapped so that adjacent floats differ by one across zero.
    private static long Ordered(uint bits) => (bits & 0x8000_0000u) != 0 ? -(long)(bits & 0x7FFF_FFFFu) : bits;
}
