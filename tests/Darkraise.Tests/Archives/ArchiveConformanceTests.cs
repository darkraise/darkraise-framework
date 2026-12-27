using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Archives;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Archives;

/// <summary>
/// The archives of libarchive's and SharpCompress's tests hold the files that bsdtar, 7-Zip or unar unpacks from them, or,
/// where <c>cases.json</c> says why, others. <c>tools/conformance/archives_generate.py</c> packs the corpus.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class ArchiveConformanceTests
{
    private const string Asset = "conformance.archives";
    private const string Archive = "cases/archives.zip";

    private static readonly JsonElement s_cases = JsonDocument.Parse(File.ReadAllText(PathOf("cases.json"))).RootElement;
    private static readonly Dictionary<string, string> s_differences = s_cases
        .GetProperty("differences")
        .Deserialize<Dictionary<string, string>>()!;

    public static IEnumerable<TheoryDataRow<string>> Samples() =>
        s_cases.GetProperty("samples").EnumerateObject().Select(one => new TheoryDataRow<string>(one.Name));

    [Theory]
    [MemberData(nameof(Samples))]
    public void Archives_have_the_files_that_other_programs_unpack(string name)
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        JsonElement sample = s_cases.GetProperty("samples").GetProperty(name);
        string[] volumes = sample.TryGetProperty("volumes", out JsonElement parts) ? parts.Deserialize<string[]>()! : [name];
        var options = new ArchiveOptions
        {
            Password = sample.TryGetProperty("password", out JsonElement password) ? password.GetString() : null,
            NameEncoding = sample.TryGetProperty("encoding", out JsonElement encoding)
                ? CodePagesEncodingProvider.Instance.GetEncoding(
                    int.Parse(encoding.GetString()![2..], CultureInfo.InvariantCulture)
                )
                : null,
        };
        if (sample.TryGetProperty("isRefused", out _))
        {
            FileFormatException error = Assert.ThrowsAny<FileFormatException>(() => Read(volumes, options));
            Assert.True(error is UnsupportedFormatException or ArchivePasswordException, error.ToString());
            return;
        }

        Dictionary<string, string> expected = sample
            .GetProperty("files")
            .EnumerateObject()
            .ToDictionary(one => one.Name, one => $"{one.Value[0]} {one.Value[1]}");
        string? difference;
        try
        {
            Dictionary<string, string> actual = Read(volumes, options);
            string[] lines =
            [
                .. expected.Except(actual).Select(one => $"missing: {one}"),
                .. actual.Except(expected).Select(one => $"added: {one}"),
            ];
            difference = lines.Length == 0 ? null : string.Join("\n", lines);
        }
        catch (FileFormatException error)
        {
            difference = $"{error.GetType().Name}: {error.Message}";
        }

        Assert.True(difference is null != s_differences.ContainsKey(name), difference ?? "It agrees; take the difference out.");
    }

    [Fact]
    public void Every_difference_has_a_reason() =>
        Assert.All(
            s_differences,
            one =>
            {
                Assert.True(s_cases.GetProperty("samples").TryGetProperty(one.Key, out _), one.Key);
                Assert.NotEmpty(one.Value);
            }
        );

    private static Dictionary<string, string> Read(string[] volumes, ArchiveOptions options)
    {
        using ZipArchive corpus = ZipFile.OpenRead(PathOf(Archive));
        IByteSource[] sources = [.. volumes.Select(volume => ByteSource.FromMemory(Unpack(corpus, volume)))];
        using ArchiveFile archive = ArchiveFile.Open(sources, options);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ArchiveEntry entry in archive.Entries.Where(entry => entry.Kind == ArchiveEntryKind.File))
        {
            using Stream content = archive.OpenEntry(entry);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            byte[] buffer = new byte[1 << 16];
            long length = 0;
            for (int read; (read = content.Read(buffer)) > 0; length += read)
                hash.AppendData(buffer, 0, read);
            files[entry.Path] = $"{length} {Convert.ToHexStringLower(hash.GetHashAndReset())}";
        }

        return files;
    }

    private static byte[] Unpack(ZipArchive corpus, string name)
    {
        using Stream stream = corpus.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static string PathOf(string file) => VerificationAssets.Path($"conformance/archives/{file}");
}
