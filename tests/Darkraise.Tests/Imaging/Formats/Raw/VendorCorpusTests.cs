using System.Security.Cryptography;
using Darkraise.Imaging.Testing;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Formats.Raw;

public class VendorCorpusTests
{
    private const string Prefix = "raw-vendor-";

    public static TheoryData<string> Parts =>
        [
            .. Directory
                .GetDirectories(VerificationAssets.Path("conformance"), Prefix + "*")
                .Select(folder => Path.GetFileName(folder)[Prefix.Length..])
                .Where(part => part != "full"),
        ];

    // Every push fetches them.
    [Fact]
    public void The_cuts_of_all_parts_take_at_most_25_megabytes()
    {
        string root = VerificationAssets.Path("conformance");
        string[] folders = Directory.GetDirectories(root, Prefix + "*");

        Assert.InRange(
            folders.SelectMany(folder => Directory.GetFiles(folder, "*.cut", SearchOption.AllDirectories)).Sum(Length),
            1,
            25_000_000
        );

        static long Length(string file) => new FileInfo(file).Length;
    }

    // A decoder that is handed a zero where the camera wrote something would fail for the wrong reason.
    [Theory]
    [MemberData(nameof(Parts))]
    public void A_cut_gives_back_its_bytes_in_their_places(string part)
    {
        foreach (VendorCase item in VendorCase.Load(part))
        {
            using IByteSource source = item.Open();
            byte[] whole = new byte[source.Length];
            Assert.Equal(whole.Length, source.ReadAt(0, whole));

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach ((int offset, int length) in item.Ranges)
                hash.AppendData(whole, offset, length);
            Assert.Equal(item.Sha256, Convert.ToHexStringLower(hash.GetHashAndReset()));

            byte[] middle = new byte[4096];
            (int start, int count) = item.Ranges[^1];
            int from = Math.Max(0, start + count - middle.Length / 2);
            int read = source.ReadAt(from, middle);
            Assert.Equal(Math.Min(middle.Length, whole.Length - from), read);
            Assert.Equal(whole.AsSpan(from, read), middle.AsSpan(0, read));
        }
    }
}
