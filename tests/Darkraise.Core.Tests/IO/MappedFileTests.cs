using Darkraise.IO;

namespace Darkraise.Tests.IO;

public sealed class MappedFileTests : IDisposable
{
    private readonly byte[] _payload = new byte[10_000];
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"darkraise-mappedfile-{Guid.NewGuid():N}.bin");

    public MappedFileTests()
    {
        new Random(3).NextBytes(_payload);
        File.WriteAllBytes(_path, _payload);
    }

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData("file")]
    [InlineData("memory")]
    public void Slice_GivesTheBytesAndNothingBeyondThem(string kind)
    {
        using MappedFile mapped = Open(kind);

        Assert.Equal(_payload.Length, mapped.Length);
        Assert.Equal(_payload, mapped.Slice(0, _payload.Length).ToArray());
        Assert.Equal(_payload[4097..4200], mapped.Slice(4097, 103).ToArray());
        Assert.Equal(0, mapped.Slice(_payload.Length, 0).Length);

        (long Offset, int Length)[] outside =
        [
            (-1, 1),
            (0, -1),
            (0, _payload.Length + 1),
            (_payload.Length, 1),
            (_payload.Length + 1L, 0),
            (long.MaxValue, int.MaxValue),
            (long.MinValue, 1),
        ];
        foreach ((long offset, int length) in outside)
            Assert.Throws<ArgumentOutOfRangeException>(() => mapped.Slice(offset, length).ToArray());
    }

    [Theory]
    [InlineData("file")]
    [InlineData("memory")]
    public void AfterDisposal_ASliceIsRefused(string kind)
    {
        MappedFile mapped = Open(kind);
        mapped.Dispose();
        mapped.Dispose();

        Assert.Throws<ObjectDisposedException>(() => mapped.Slice(0, 1).ToArray());
    }

    [Fact]
    public void Open_AnEmptyFileHasNoBytesAndAMissingOneThrows()
    {
        File.WriteAllBytes(_path, []);
        using MappedFile empty = MappedFile.Open(_path);

        Assert.Equal(0, empty.Length);
        Assert.Equal(0, empty.Slice(0, 0).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => empty.Slice(0, 1).ToArray());
        Assert.Throws<FileNotFoundException>(() => MappedFile.Open(_path + ".missing"));
    }

    private MappedFile Open(string kind) => kind == "file" ? MappedFile.Open(_path) : MappedFile.FromMemory(_payload);
}
