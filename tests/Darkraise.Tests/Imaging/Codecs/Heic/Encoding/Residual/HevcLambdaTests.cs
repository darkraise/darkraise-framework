using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;

public class HevcLambdaTests
{
    // The file holds what the reference encoder computed for each QP, as C's hexadecimal doubles: the multiplier and its
    // square root.
    [Fact]
    public void The_multipliers_are_the_reference_encoders_to_the_last_bit()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(HeicEncodeCorpus.PathOf("lambda.json")));
        Assert.Equal(52, document.RootElement.GetArrayLength());
        int qp = 0;
        foreach (JsonElement row in document.RootElement.EnumerateArray())
        {
            double lambda = HevcLambda.For(qp++);
            Assert.Equal(HexadecimalBits(row[0].GetString()!), BitConverter.DoubleToUInt64Bits(lambda));
            Assert.Equal(HexadecimalBits(row[1].GetString()!), BitConverter.DoubleToUInt64Bits(Math.Sqrt(lambda)));
        }
    }

    // "0x1.<13 digits>p<exponent>", a normal number.
    private static ulong HexadecimalBits(string text)
    {
        string[] parts = text["0x1.".Length..].Split('p');
        ulong fraction = ulong.Parse(parts[0].PadRight(13, '0'), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        int exponent = int.Parse(parts[1], CultureInfo.InvariantCulture);
        return ((ulong)(exponent + 1023) << 52) | fraction;
    }
}
