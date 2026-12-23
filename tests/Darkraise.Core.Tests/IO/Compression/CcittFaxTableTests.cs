using System.Security.Cryptography;
using System.Text;
using Darkraise.IO.Compression;

namespace Darkraise.Tests.IO.Compression;

public sealed class CcittFaxTableTests
{
    // SHA-256 of each table of libtiff 4.7.1's tif_fax3sm.c, which its mkg3states prints byte for byte when run as
    // `mkg3states -b -c const`: the entries in order as State,Width,Param, joined by commas, no spaces or line breaks.
    [Fact]
    public void Each_table_equals_the_one_libtiff_generates()
    {
        Assert.Equal("e717dbf8f670d18ad61322f86261a2663c1afd4e1078857ca0886f06cf1121d4", Hash(CcittFaxTables.Main));
        Assert.Equal("fb97e50e35d874444a27a2a9f8ebb171d469141667006df80758d01ba0514ea5", Hash(CcittFaxTables.White));
        Assert.Equal("51fc31f7f669ce45637f7ef6c082daa8ad9e444d3ef25aef53e4868d6a078463", Hash(CcittFaxTables.Black));
    }

    [Fact]
    public void A_table_is_indexed_by_the_next_bits_least_significant_first()
    {
        // V0 is the 1-bit code 1 and an EOL starts with seven zeros; white run 0 is 00110101, black run 0 0000110111
        // and the 2560 make-up 000000011111, each written first bit lowest.
        Assert.Equal(new CcittFaxEntry(CcittFaxState.V0, 1, 0), CcittFaxTables.Main[0b1]);
        Assert.Equal(new CcittFaxEntry(CcittFaxState.Eol, 7, 0), CcittFaxTables.Main[0]);
        Assert.Equal(new CcittFaxEntry(CcittFaxState.TermW, 8, 0), CcittFaxTables.White[0b1010_1100]);
        Assert.Equal(new CcittFaxEntry(CcittFaxState.TermB, 10, 0), CcittFaxTables.Black[0b11_1011_0000]);
        Assert.Equal(new CcittFaxEntry(CcittFaxState.MakeUp, 12, 2560), CcittFaxTables.Black[0b1111_1000_0000]);
    }

    private static string Hash(ReadOnlySpan<CcittFaxEntry> table)
    {
        var text = new StringBuilder();
        foreach (CcittFaxEntry entry in table)
        {
            if (text.Length > 0)
                text.Append(',');
            text.Append((int)entry.State).Append(',').Append(entry.Width).Append(',').Append(entry.Param);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(text.ToString())));
    }
}
