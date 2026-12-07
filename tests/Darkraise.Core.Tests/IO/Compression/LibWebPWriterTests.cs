using System.Buffers;
using System.Text.Json;
using Darkraise.IO.Compression;

namespace Darkraise.Tests.IO.Compression;

// libwebp 1.6.0's VP8BitWriter and VP8LCreateHuffmanTree against libwebp-writers.json, which webp_encode_reference's
// --selftest-bitwriter (seeds 1-35) and --selftest-huffman (seeds 1-3) printed: each vector carries its inputs. The
// bit-writer seeds end on every nb_bits libwebp's finish can meet (-8 to 0), two of them with 0xff bytes held back.
public sealed class LibWebPWriterTests
{
    private static readonly JsonElement Vectors = Load();

    public static TheoryData<int> BitWriterVectors()
    {
        var data = new TheoryData<int>();
        for (int i = 0; i < Vectors.GetProperty("bitWriter").GetArrayLength(); i++)
            data.Add(i);
        return data;
    }

    public static TheoryData<int, int> HuffmanVectors()
    {
        var data = new TheoryData<int, int>();
        JsonElement seeds = Vectors.GetProperty("huffman");
        for (int s = 0; s < seeds.GetArrayLength(); s++)
        for (int c = 0; c < seeds[s].GetProperty("cases").GetArrayLength(); c++)
            data.Add(s, c);
        return data;
    }

    [Theory]
    [MemberData(nameof(BitWriterVectors))]
    public void Bit_writer_matches_libwebp(int vector)
    {
        JsonElement entry = Vectors.GetProperty("bitWriter")[vector];
        var output = new ArrayBufferWriter<byte>();
        var encoder = new BoolEncoder(output);
        foreach (JsonElement op in entry.GetProperty("ops").EnumerateArray())
        {
            switch (op[0].GetInt32())
            {
                case 0:
                    encoder.WriteBool(op[1].GetInt32() != 0, op[2].GetInt32());
                    break;
                case 1:
                    encoder.WriteLiteral(op[1].GetUInt32(), op[2].GetInt32());
                    break;
                default:
                    encoder.WriteSignedLibWebP(op[1].GetInt32(), op[2].GetInt32());
                    break;
            }
        }
        encoder.FinishLibWebP();

        Assert.Equal(Convert.FromHexString(entry.GetProperty("bytes").GetString()!), output.WrittenSpan.ToArray());
        Assert.Throws<InvalidOperationException>(() => encoder.WriteBool(false, 128));
    }

    [Theory]
    [MemberData(nameof(HuffmanVectors))]
    public void Huffman_lengths_and_codes_match_libwebp(int seed, int index)
    {
        JsonElement entry = Vectors.GetProperty("huffman")[seed].GetProperty("cases")[index];
        uint[] histogram = Numbers(entry, "histogram");
        uint[] before = [.. histogram];
        var lengths = new byte[histogram.Length];
        var codes = new ushort[histogram.Length];
        lengths.AsSpan().Fill(0xEE);
        codes.AsSpan().Fill(0xEEEE);

        HuffmanCodeBuilder.BuildLibWebP(histogram, entry.GetProperty("limit").GetInt32(), lengths, codes);

        Assert.Equal(Numbers(entry, "lengths").Select(v => (byte)v), lengths);
        Assert.Equal(Numbers(entry, "codes").Select(v => (ushort)v), codes);
        Assert.Equal(before, histogram);
    }

    // Every seed holds an all-zero histogram, a single symbol and, at both limits, a code the limit cuts.
    [Fact]
    public void Vectors_cover_the_edge_cases()
    {
        foreach (JsonElement seed in Vectors.GetProperty("huffman").EnumerateArray())
        {
            JsonElement[] cases = [.. seed.GetProperty("cases").EnumerateArray()];
            Assert.All(Numbers(cases[0], "histogram"), v => Assert.Equal(0u, v));
            Assert.Single(Numbers(cases[1], "histogram"), v => v != 0);
            foreach (JsonElement limited in cases[2..4])
                Assert.Equal((uint)limited.GetProperty("limit").GetInt32(), Numbers(limited, "lengths").Max());
            Assert.Equal([15, 7], cases[2..4].Select(c => c.GetProperty("limit").GetInt32()));
        }
        Assert.Contains(Vectors.GetProperty("bitWriter").EnumerateArray(), v => v.GetProperty("ops").GetArrayLength() == 0);
    }

    private static uint[] Numbers(JsonElement entry, string name) =>
        [.. entry.GetProperty(name).EnumerateArray().Select(v => v.GetUInt32())];

    private static JsonElement Load()
    {
        using Stream stream =
            typeof(LibWebPWriterTests).Assembly.GetManifestResourceStream("Darkraise.Tests.IO.Compression.libwebp-writers.json")
            ?? throw new InvalidOperationException("libwebp-writers.json is not embedded.");
        using JsonDocument document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }
}
