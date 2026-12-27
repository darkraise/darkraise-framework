using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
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
                    || (e.FullName.EndsWith(".xhtml", StringComparison.Ordinal) && e.Name != "nav.xhtml")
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

    [Fact]
    public void AddFile_with_a_media_type_writes_it_to_the_manifest_and_reads_back()
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var writer = Book();

        writer.AddFile("audio/track.mp3", bytes, "audio/mpeg");
        var output = writer.Write();

        Assert.Equal("audio/mpeg", ManifestMediaType(output, "audio/track.mp3"));
        var book = EpubReader.Read(output);
        var file = Assert.Single(book.Resources.Other, f => f.Href == "audio/track.mp3");
        Assert.Equal("audio/mpeg", file.MimeType);
        Assert.Equal(bytes, file.Content);
    }

    [Fact]
    public void AddFile_with_a_known_media_type_files_it_by_its_enum_value()
    {
        var bytes = Encoding.UTF8.GetBytes("p { color: red; }");
        var book = EpubReader.Read(Book().Write());
        var writer = new EpubWriter(book);

        writer.AddFile("styles/extra.css", bytes, "text/css");
        writer.AddFile("styles/upper.css", bytes, "Text/CSS");

        Assert.Contains(book.Resources.Css, f => f.Href == "styles/extra.css");
        Assert.Contains(book.Resources.Css, f => f.Href == "styles/upper.css");
        var output = writer.Write();
        Assert.Equal("text/css", ManifestMediaType(output, "styles/extra.css"));
        Assert.Equal("Text/CSS", ManifestMediaType(output, "styles/upper.css"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddFile_refuses_Other_naming_the_media_type_overload(bool text)
    {
        var writer = Book();

        var error = Assert.Throws<ArgumentException>(() =>
        {
            if (text)
            {
                writer.AddFile("data/x.bin", "abc", EpubContentType.Other);
            }
            else
            {
                writer.AddFile("data/x.bin", new byte[] { 1 }, EpubContentType.Other);
            }
        });

        Assert.Equal("type", error.ParamName);
        Assert.Contains("AddFile(string, byte[], string)", error.Message);
        Assert.Equal(ManifestItemCount(Book().Write()), ManifestItemCount(writer.Write()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("audio")]
    [InlineData("audio/")]
    [InlineData("/mpeg")]
    [InlineData("audio/mp/eg")]
    [InlineData("audio/ mpeg")]
    [InlineData("text/html;charset=utf-8")]
    public void AddFile_refuses_a_malformed_media_type(string? mediaType)
    {
        var writer = Book();

        ArgumentException error = mediaType is null
            ? Assert.Throws<ArgumentNullException>(() => writer.AddFile("data/x.bin", new byte[] { 1 }, mediaType!))
            : Assert.Throws<ArgumentException>(() => writer.AddFile("data/x.bin", new byte[] { 1 }, mediaType));

        Assert.Equal("mediaType", error.ParamName);
        Assert.Equal(ManifestItemCount(Book().Write()), ManifestItemCount(writer.Write()));
    }

    [Theory]
    [InlineData("application/x-dtbook+xml", 0, "other")]
    [InlineData("text/x-oeb1-document", 0, "other")]
    [InlineData("text/x-oeb1-css", 0, "other")]
    [InlineData(null, (int)EpubContentType.Dtbook, "other")]
    [InlineData(null, (int)EpubContentType.Oeb1Document, "other")]
    [InlineData(null, (int)EpubContentType.Oeb1Css, "other")]
    [InlineData("application/x-dtbncx+xml", 0, "ncx")]
    [InlineData("Application/X-DTBNCX+XML", 0, "ncx")]
    [InlineData(null, (int)EpubContentType.DtbookNcx, "ncx")]
    [InlineData(null, 0, "undefined")]
    public void AddFile_files_legacy_types_as_other_and_refuses_the_ncx(string? mediaType, int type, string outcome)
    {
        var bytes = new byte[] { 7, 8, 9 };
        var book = EpubReader.Read(Book().Write());
        var writer = new EpubWriter(book);
        var otherBefore = book.Resources.Other.Count;
        Action add = mediaType is null
            ? () => writer.AddFile("legacy/item.dat", bytes, (EpubContentType)type)
            : () => writer.AddFile("legacy/item.dat", bytes, mediaType);

        switch (outcome)
        {
            case "other":
                add();
                var file = Assert.Single(book.Resources.Other, f => f.Href == "legacy/item.dat");
                Assert.Equal(mediaType ?? MediaTypeOf((EpubContentType)type), file.MimeType);
                Assert.Equal(
                    mediaType ?? MediaTypeOf((EpubContentType)type),
                    ManifestMediaType(writer.Write(), "legacy/item.dat")
                );
                break;

            case "ncx":
                var refusal = Assert.Throws<ArgumentException>(add);
                Assert.Contains("the writer generates the NCX", refusal.Message);
                Assert.Equal(otherBefore, book.Resources.Other.Count);
                Assert.Null(ManifestMediaType(writer.Write(), "legacy/item.dat"));
                break;

            default:
                var outOfRange = Assert.Throws<ArgumentOutOfRangeException>(add);
                Assert.Equal("type", outOfRange.ParamName);
                Assert.Equal(otherBefore, book.Resources.Other.Count);
                break;
        }
    }

    private static string MediaTypeOf(EpubContentType type) =>
        type switch
        {
            EpubContentType.Dtbook => "application/x-dtbook+xml",
            EpubContentType.Oeb1Document => "text/x-oeb1-document",
            EpubContentType.Oeb1Css => "text/x-oeb1-css",
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

    private static XElement[] ManifestItems(byte[] epub)
    {
        using var archive = new ZipArchive(new MemoryStream(epub), ZipArchiveMode.Read);
        var opf = Assert.Single(archive.Entries, e => e.FullName.EndsWith(".opf", StringComparison.Ordinal));
        using var stream = opf.Open();
        return XDocument.Load(stream).Descendants().Where(e => e.Name.LocalName == "item").ToArray();
    }

    private static string? ManifestMediaType(byte[] epub, string href) =>
        (string?)ManifestItems(epub).SingleOrDefault(e => (string?)e.Attribute("href") == href)?.Attribute("media-type");

    private static int ManifestItemCount(byte[] epub) => ManifestItems(epub).Length;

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
