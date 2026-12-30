using System.Text;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

public sealed class PamFileTests
{
    private static readonly byte[] TwoPixels =
    [
        0x12,
        0x34,
        0x00,
        0x00,
        0xFF,
        0xFF,
        0x00,
        0x01,
        0x00,
        0x02,
        0x00,
        0x03,
        0x00,
        0x04,
        0x00,
        0x05,
    ];

    private static string Header(
        string depth = "DEPTH 4",
        string maxval = "MAXVAL 65535",
        string tupltype = "TUPLTYPE RGB_ALPHA",
        bool endhdr = true
    ) => $"P7\nWIDTH 2\nHEIGHT 1\n{depth}\n{maxval}\n{tupltype}\n" + (endhdr ? "ENDHDR\n" : "");

    private static string WriteTemp(string header, byte[] samples)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pam_{Guid.NewGuid():N}.pam");
        File.WriteAllBytes(path, [.. Encoding.ASCII.GetBytes(header), .. samples]);
        return path;
    }

    // 8-bit ink is read as the 16-bit samples the runner compares.
    [Fact]
    public void Reads_an_8_bit_CMYK_file_as_16_bit_samples()
    {
        var path = WriteTemp(Header(maxval: "MAXVAL 255", tupltype: "TUPLTYPE CMYK"), [0x00, 0x01, 0x80, 0xFF, 0x12, 0, 0, 0]);
        try
        {
            var pam = PamFile.Read(path);
            Assert.Equal((2, 1, 4, BitDepth.Sixteen), (pam.Width, pam.Height, pam.Channels, pam.Depth));
            Assert.Equal(0x0000, pam.SampleAt(0, 0, 0));
            Assert.Equal(0x0101, pam.SampleAt(0, 0, 1));
            Assert.Equal(0x8080, pam.SampleAt(0, 0, 2));
            Assert.Equal(0xFFFF, pam.SampleAt(0, 0, 3));
            Assert.Equal(0x1212, pam.SampleAt(1, 0, 0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Reads_a_16_bit_RGB_ALPHA_file()
    {
        var path = WriteTemp(Header(), TwoPixels);
        try
        {
            var pam = PamFile.Read(path);
            Assert.Equal(2, pam.Width);
            Assert.Equal(1, pam.Height);
            Assert.Equal(4, pam.Channels);
            Assert.Equal(BitDepth.Sixteen, pam.Depth);
            Assert.Equal(0x1234, pam.SampleAt(0, 0, 0));
            Assert.Equal(0x0001, pam.SampleAt(0, 0, 3));
            Assert.Equal(0x0005, pam.SampleAt(1, 0, 3));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(255)]
    [InlineData(65535)]
    public void Reads_an_8_and_a_16_bit_LAB_file(int maxval)
    {
        int bytes = maxval > 255 ? 2 : 1;
        byte[] samples = [.. Enumerable.Range(1, 6 * bytes).Select(i => (byte)(i * 17))];
        var path = WriteTemp(Header(depth: "DEPTH 3", maxval: $"MAXVAL {maxval}", tupltype: "TUPLTYPE LAB"), samples);
        try
        {
            var pam = PamFile.Read(path, out string tuple);
            Assert.Equal("LAB", tuple);
            Assert.Equal((2, 1, 3), (pam.Width, pam.Height, pam.Channels));
            Assert.Equal(bytes == 2 ? BitDepth.Sixteen : BitDepth.Eight, pam.Depth);
            Assert.Equal(bytes == 2 ? (17 << 8) | 34 : 17, pam.SampleAt(0, 0, 0));
            Assert.Equal(bytes == 2 ? (187 << 8) | 204 : 102, pam.SampleAt(1, 0, 2));
        }
        finally
        {
            File.Delete(path);
        }
    }

    public static TheoryData<string, string> RefusedHeaders =>
        new()
        {
            { "depth", "DEPTH" },
            { "maxval", "MAXVAL" },
            { "tupltype", "TUPLTYPE" },
            { "endhdr", "ENDHDR" },
            { "short", "samples" },
        };

    [Theory]
    [MemberData(nameof(RefusedHeaders))]
    public void Refuses_a_header_it_does_not_read(string row, string field)
    {
        var header = row switch
        {
            "depth" => Header(depth: "DEPTH 3"),
            "maxval" => Header(maxval: "MAXVAL 255"),
            "tupltype" => Header(tupltype: "TUPLTYPE RGB"),
            "endhdr" => Header(endhdr: false),
            _ => Header(),
        };
        var samples = row == "short" ? TwoPixels[..^1] : TwoPixels;
        var path = WriteTemp(header, samples);
        try
        {
            var ex = Assert.Throws<InvalidDataException>(() => PamFile.Read(path));
            Assert.Contains(field, ex.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Native_is_a_tolerance_basis()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tol_{Guid.NewGuid():N}.json");
        File.WriteAllText(
            path,
            """
            {
              "schemaVersion": 1,
              "rows": [
                { "id": "conformance/x", "depth": 16, "basis": "native", "maxPerChannelDelta": 0, "meanDelta": 0 }
              ]
            }
            """
        );
        try
        {
            var table = ToleranceTable.Load(path);
            Assert.Equal(ReferenceBasis.Native, table.For("conformance", "x", BitDepth.Sixteen).Basis);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
