using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class PngCrcRepairTests
{
    private static byte[] Valid() => PngFixture.Encode(4, 4, 8, 6, false, PngFixture.Samples(4, 4, 8, 6));

    private static byte[] ImageData() => PngFixture.Zlib(PngFixture.Scanlines(4, 4, 8, 6, false, PngFixture.Samples(4, 4, 8, 6)));

    [Theory]
    [InlineData("valid")]
    [InlineData("corrupt IHDR CRC")]
    [InlineData("truncated last frame")]
    [InlineData("length 0xFFFFFFFF")]
    [InlineData("19 bytes")]
    public void Repair_edges(string row)
    {
        byte[] valid = Valid();
        byte[] input;
        byte[] expected;
        switch (row)
        {
            case "valid":
                input = valid;
                expected = valid;
                break;
            case "corrupt IHDR CRC":
                input = (byte[])valid.Clone();
                input[8 + 8 + 13] ^= 0xFF;
                expected = valid;
                break;
            case "truncated last frame":
            {
                byte[] idat = PngFixture.ChunkWithBadCrc("IDAT", ImageData());
                byte[] whole = PngFixture.File(PngFixture.Ihdr(4, 4, 8, 6), idat);
                input = whole[..^1];
                expected = input;
                break;
            }
            case "length 0xFFFFFFFF":
                input =
                [
                    .. PngFixture.Signature,
                    .. PngFixture.Ihdr(4, 4, 8, 6),
                    0xFF,
                    0xFF,
                    0xFF,
                    0xFF,
                    .. "IDAT"u8,
                    1,
                    2,
                    3,
                    4,
                    5,
                    6,
                    7,
                    8,
                ];
                expected = input;
                break;
            case "19 bytes":
                input = [.. PngFixture.Signature, 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0, 0, 0];
                expected = input;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(row));
        }
        byte[] before = (byte[])input.Clone();

        byte[] repaired = PngCrcRepair.Repair(input);

        Assert.Equal(expected, repaired);
        Assert.Equal(before, input);
    }
}
