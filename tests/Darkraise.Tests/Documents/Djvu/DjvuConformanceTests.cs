using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Documents.Djvu;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Documents.Djvu;

/// <summary>
/// The pages of <c>tools/conformance/djvu_generate.py</c> have the pixels and the text that DjVuLibre 3.5.28 gives them.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class DjvuConformanceTests
{
    private const string Asset = "conformance.djvu";
    private const string Archive = "cases/djvu.zip";

    private static readonly JsonElement s_samples = JsonDocument
        .Parse(File.ReadAllText(PathOf("cases.json")))
        .RootElement.GetProperty("samples");

    public static IEnumerable<TheoryDataRow<string>> Samples() =>
        s_samples.EnumerateObject().Select(one => new TheoryDataRow<string>(one.Name));

    [Theory]
    [MemberData(nameof(Samples))]
    public void Pages_look_and_read_as_in_DjVuLibre(string name)
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        using ZipArchive corpus = ZipFile.OpenRead(PathOf(Archive));
        string folder = name[..(name.LastIndexOf('/') + 1)];
        var options = new DjvuOptions { OpenFile = file => Unpack(corpus, folder + file) };
        using DjvuDocument document = DjvuDocument.Open(Unpack(corpus, name)!, options);

        JsonElement[] expected = [.. s_samples.GetProperty(name).EnumerateArray()];
        Assert.Equal(expected.Length, document.Pages.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            using PixelBuffer picture = document.Pages[i].Render(null, TestContext.Current.CancellationToken);

            Assert.Equal(expected[i].GetProperty("size").GetString(), $"{picture.Width} {picture.Height}");
            Assert.Equal(expected[i].GetProperty("text").GetString(), document.Pages[i].GetText().Text.Trim());
            Assert.Equal(expected[i].GetProperty("sha256").GetString(), HashOf(picture));
        }
    }

    private static string HashOf(PixelBuffer picture)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] colours = new byte[picture.Width * 3];
        for (int y = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> row = picture.GetRow(0, y);
            for (int x = 0; x < picture.Width; x++)
            {
                row.Slice(x * 4, 3).CopyTo(colours.AsSpan(x * 3));
                Assert.Equal(255, row[(x * 4) + 3]);
            }

            hash.AppendData(colours);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static IByteSource? Unpack(ZipArchive corpus, string name)
    {
        if (corpus.GetEntry(name) is not { } entry)
            return null;
        using Stream stream = entry.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return ByteSource.FromMemory(bytes.ToArray());
    }

    private static string PathOf(string file) => VerificationAssets.Path($"conformance/djvu/{file}");
}
