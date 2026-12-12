using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Format;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubWriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise-epub-writer-" + Guid.NewGuid().ToString("N")
    );

    public EpubWriterTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void The_mimetype_entry_is_stored_first()
    {
        var path = Path.Combine(_directory, "book.epub");
        Book().Write(path);

        var memory = new MemoryStream();
        Book().Write(memory);

        var forwardOnlyTarget = new MemoryStream();
        using (var forwardOnly = new ForwardOnlyStream(forwardOnlyTarget))
        {
            Book().Write(forwardOnly);
        }

        (byte[] Bytes, bool Seekable)[] outputs =
        [
            (Book().Write(), true),
            (File.ReadAllBytes(path), true),
            (memory.ToArray(), true),
            (forwardOnlyTarget.ToArray(), false),
        ];

        foreach (var (bytes, seekable) in outputs)
        {
            Assert.Equal(new byte[] { 0x50, 0x4B, 0x03, 0x04 }, bytes[..4]);
            Assert.Equal(0, UInt16At(bytes, 8));
            Assert.Equal(8, UInt16At(bytes, 26));
            Assert.Equal(0, UInt16At(bytes, 28));
            Assert.Equal("mimetypeapplication/epub+zip", Encoding.ASCII.GetString(bytes, 30, 28));
            if (seekable)
            {
                Assert.Equal(0, UInt16At(bytes, 6));
            }

            using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            Assert.Equal("mimetype", archive.Entries[0].FullName);
            var chapter = Assert.Single(
                archive.Entries,
                e =>
                    e.FullName.EndsWith(".html", StringComparison.Ordinal)
                    || e.FullName.EndsWith(".xhtml", StringComparison.Ordinal)
            );
            Assert.True(chapter.CompressedLength < chapter.Length);
        }
    }

    [Fact]
    public void MakeCopy_copies_a_book_read_with_raised_limits()
    {
        var writer = Book();
        writer.AddFile("zeros.bin", new byte[1 << 20], EpubContentType.FontTruetype);
        var book = EpubReader.Read(writer.Write(), options: new EpubPackageOptions(MaxCompressionRatio: 100_000));

        var copy = EpubWriter.MakeCopy(book);

        var zeros = Assert.Single(copy.Resources.All, file => file.Href.EndsWith("zeros.bin", StringComparison.Ordinal));
        Assert.Equal(1_048_576, zeros.Content.Length);
    }

    private static EpubWriter Book()
    {
        var writer = new EpubWriter();
        writer.SetTitle("T");
        writer.AddChapter("One", "<html><body>" + new string('a', 10_000) + "</body></html>");
        return writer;
    }

    private static int UInt16At(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));

    private sealed class ForwardOnlyStream(MemoryStream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }
}
