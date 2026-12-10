using System.IO.Compression;
using System.Text;
using Darkraise.Git.Objects;
using Darkraise.Helpers;

namespace Darkraise.Tests.Git;

public sealed class LooseObjectReaderTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Commits, nested trees, a binary blob and an annotated tag, all still loose.
    private async Task<string> LooseRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "src/app/main.txt", "first", "one");
        await File.WriteAllBytesAsync(
            Path.Combine(repository, "binary.bin"),
            Enumerable.Range(0, 256).Select(i => (byte)i).ToArray()
        );
        await _environment.GitAsync(repository, "add", "binary.bin");
        await _environment.CommitFileAsync(repository, "src/app/main.txt", "second\r\nline", "two");
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "release one");
        return repository;
    }

    private static string ObjectsDirectory(string repository) => Path.Combine(repository, ".git", "objects");

    [Fact]
    public async Task Every_loose_object_matches_git()
    {
        var repository = await LooseRepositoryAsync();
        Assert.Empty(Directory.GetFiles(Path.Combine(ObjectsDirectory(repository), "pack")));

        var count = await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => LooseObjectReader.TryRead(ObjectsDirectory(repository), sha)
        );

        // Two commits with their root, src and src/app trees, three blobs and the tag.
        Assert.Equal(12, count);
    }

    [Fact]
    public async Task A_missing_object_or_fanout_directory_returns_null()
    {
        var repository = await LooseRepositoryAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var sibling = head[..2] + new string(head[2] == '0' ? '1' : '0', 38);

        Assert.Null(LooseObjectReader.TryRead(ObjectsDirectory(repository), sibling));
        Assert.Null(LooseObjectReader.TryRead(Path.Combine(_environment.Root, "nowhere"), head));
    }

    private static void ReplaceLooseObject(string repository, string sha, byte[] fileContent)
    {
        var path = Path.Combine(ObjectsDirectory(repository), sha[..2], sha[2..]);
        File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllBytes(path, fileContent);
    }

    private static byte[] Deflate(string text) => Deflate(Encoding.ASCII.GetBytes(text));

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal))
            zlib.Write(data);
        return output.ToArray();
    }

    [Fact]
    public async Task A_loose_object_above_the_single_pass_limit_is_read_whole()
    {
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:binary.bin");
        var content = new byte[InflateBuffer.SinglePassLimit + 5];
        new Random(7).NextBytes(content);
        ReplaceLooseObject(repository, blob, Deflate([.. Encoding.ASCII.GetBytes($"blob {content.Length}\0"), .. content]));

        var loose = LooseObjectReader.TryRead(ObjectsDirectory(repository), blob);

        Assert.NotNull(loose);
        Assert.True(content.AsSpan().SequenceEqual(loose.Content.Span));
    }

    [Theory]
    [InlineData("blob 10\0short")]
    [InlineData("blob 2\0too long")]
    [InlineData("widget 5\0hello")]
    [InlineData("blob five\0hello")]
    [InlineData("no header at all")]
    [InlineData("blob 2147483647\0x")]
    public async Task A_corrupt_loose_object_is_invalid_data(string decompressed)
    {
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:binary.bin");
        ReplaceLooseObject(repository, blob, Deflate(decompressed));

        Assert.Throws<InvalidDataException>(() => LooseObjectReader.TryRead(ObjectsDirectory(repository), blob));
    }

    [Fact]
    public async Task A_corrupt_size_is_rejected_without_allocating_it()
    {
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:binary.bin");
        ReplaceLooseObject(repository, blob, Deflate("blob 1500000000\0abc"));
        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<InvalidDataException>(() => LooseObjectReader.TryRead(ObjectsDirectory(repository), blob));

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64 * 1024 * 1024);
    }

    [Fact]
    public async Task A_loose_object_that_is_not_zlib_is_invalid_data()
    {
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:binary.bin");
        ReplaceLooseObject(repository, blob, Encoding.ASCII.GetBytes("this is not compressed"));

        Assert.Throws<InvalidDataException>(() => LooseObjectReader.TryRead(ObjectsDirectory(repository), blob));
    }

    public void Dispose() => _environment.Dispose();
}
