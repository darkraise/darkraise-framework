using System.Text;
using Darkraise.Documents.Epub;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubArchiveTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise-epub-archive-" + Guid.NewGuid().ToString("N")
    );

    public EpubArchiveTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void A_file_can_be_open_more_than_once()
    {
        var path = Path.Combine(_directory, "book.epub");
        File.WriteAllBytes(path, EpubPackageFixture.Create());

        using var first = new EpubArchive(path);
        using var second = new EpubArchive(path);
        using var third = new EpubArchive(path);
        using var package = EpubPackage.Open(path);
        EpubReader.Read(path);
    }

    [Fact]
    public void A_file_that_is_not_an_archive_is_closed_again()
    {
        var path = Path.Combine(_directory, "not-a-zip.epub");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes("not a zip"));

        Assert.Throws<InvalidDataException>(() => new EpubArchive(path));
        File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
        File.Delete(path);
    }

    [Fact]
    public void A_refused_stream_is_disposed_unless_left_open()
    {
        var closed = new MemoryStream(Encoding.ASCII.GetBytes("not a zip"));
        Assert.Throws<InvalidDataException>(() => new EpubArchive(closed, leaveOpen: false));
        Assert.False(closed.CanRead);

        var open = new MemoryStream(Encoding.ASCII.GetBytes("not a zip"));
        Assert.Throws<InvalidDataException>(() => new EpubArchive(open, leaveOpen: true));
        Assert.True(open.CanRead);

        var exception = Assert.Throws<ArgumentNullException>(() => new EpubArchive((byte[])null!));
        Assert.Equal("epubData", exception.ParamName);

        exception = Assert.Throws<ArgumentNullException>(() => new EpubArchive((Stream)null!, leaveOpen: false));
        Assert.Equal("stream", exception.ParamName);
    }
}
