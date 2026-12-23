using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// Every row of conformance/jbig2 and conformance/jbig2-full through the default registry, under DecodeLimits.Default. A
// row's page hashes are those of PDFium's bitmap, which another witness gives too, or for the text-huffman-refine-* rows
// PDFium gets wrong of the source bitmap and poppler's; the tolerance is 0.
[Trait("Category", "Conformance")]
public sealed class Jbig2ConformanceTests
{
    // What a refused file may allocate, whatever sizes it declares.
    private const long RefusalBytes = 16 << 20;

    // Unoptimized code pays for each read of a constant table with objects of the runtime's own.
    private static readonly bool Optimized =
        typeof(Jbig2Codec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled != true;

    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    public static TheoryData<string> Files => Ids(Commit, row => row.Refuse is null && !row.Embedded);

    public static TheoryData<string> EmbeddedStreams => Ids(Commit, row => row.Embedded);

    public static TheoryData<string> Refusals => Ids(Commit, row => row.Refuse is not null);

    public static TheoryData<string> NightlyFiles => Ids(Nightly, _ => true);

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_page_of_a_file_equals_its_reference(string id)
    {
        Row row = Find(Commit, id);
        AssertPages(row, Case(row.File));
    }

    [Theory]
    [MemberData(nameof(EmbeddedStreams))]
    public void The_streams_of_a_PDF_image_equal_their_reference(string id)
    {
        Row row = Find(Commit, id);
        Jbig2Document document = row.Open();

        Jbig2Bitmap page = document.Decode(0, CancellationToken.None);

        RowPage expected = Assert.Single(row.Pages);
        Assert.Single(document.Pages);
        Assert.Equal((expected.Width, expected.Height, expected.Sha256), (page.Width, page.Height, Hash(page)));
    }

    // Two of these run until the page's budget ends; the others fail at once.
    [Theory]
    [MemberData(nameof(Refusals))]
    public void A_refused_file_fails_with_its_own_exception_and_little_memory(string id)
    {
        Row row = Find(Commit, id);
        using IByteSource source = ByteSource.FromMemory(Case(row.File));
        var sink = new PageSink();
        long before = GC.GetAllocatedBytesForCurrentThread();

        Exception? failure = Record.Exception(() => Registry.DecodeFrames(source, new DecodeRequest(), sink));

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Type expected = row.Refuse switch
        {
            "malformed" => typeof(MalformedFileException),
            "limit" => typeof(ImageLimitExceededException),
            _ => typeof(UnsupportedFormatException),
        };
        Assert.IsType(expected, failure);
        Assert.Empty(sink.Pages);
        if (Optimized)
        {
            Assert.InRange(allocated, 0, RefusalBytes);
        }
    }

    // The bounds hold in Release: 5 s for the two files that end with the budget, 1 s for the others.
    [Theory]
    [Trait("Category", "Timing")]
    [MemberData(nameof(Refusals))]
    public void A_refused_file_fails_in_time(string id)
    {
        Assert.SkipUnless(Optimized, "The bound holds for a Release build; this is a Debug build.");
        using IByteSource source = ByteSource.FromMemory(Case(Find(Commit, id).File));
        var watch = Stopwatch.StartNew();

        Assert.ThrowsAny<FileFormatException>(() => Registry.DecodeFrames(source, new DecodeRequest(), new PageSink()));

        TimeSpan bound = TimeSpan.FromSeconds(id.StartsWith("refuse-symbols-empty-", StringComparison.Ordinal) ? 5 : 1);
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, bound);
    }

    // Pages of the UBC suite and Apache PDFBox, whose licences are not stated: generate.py jbig2-full --materialize.
    [Theory]
    [MemberData(nameof(NightlyFiles))]
    public void Every_page_of_a_nightly_file_equals_its_reference(string id)
    {
        Row row = Find(Nightly, id);
        AssertPages(row, ReadNightly(row));
    }

    [Fact]
    public void The_corpora_hold_every_row() =>
        Assert.Equal((254, 13, 29, 45), (Files.Count, EmbeddedStreams.Count, Refusals.Count, NightlyFiles.Count));

    private static void AssertPages(Row row, byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        var sink = new PageSink();

        ImageInfo info = Registry.DecodeFrames(source, new DecodeRequest(), sink);

        Assert.Equal(row.Pages, sink.Pages);
        Assert.Equal(
            ("jbig2", row.Pages[0].Width, row.Pages[0].Height, PixelFormat.Gray8, 1, (int?)row.Pages.Length),
            (info.FormatId, info.Width, info.Height, info.PixelFormat, info.BitsPerSample, info.FrameCount)
        );
    }

    private static TheoryData<string> Ids(string corpus, Func<Row, bool> where) =>
        [.. Rows(corpus).Where(where).Select(row => row.Id)];

    private static Row Find(string corpus, string id) => Rows(corpus).Single(row => row.Id == id);

    private static byte[] ReadNightly(Row row)
    {
        ConformanceGates gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        if (gates is ConformanceGates.Unknown unknown)
        {
            Assert.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        }

        if (gates is ConformanceGates.Only only && !only.Gates.Contains(AssetGate.Nightly))
        {
            Assert.Skip("gate nightly not selected");
        }

        string path = VerificationAssets.Path($"conformance/{Nightly}/cases/{row.File}");
        if (!System.IO.File.Exists(path))
        {
            if (gates is ConformanceGates.Only)
            {
                Assert.Fail($"corpus not generated: {Nightly}/{row.File}");
            }

            Assert.Skip($"corpus not generated: {Nightly}");
        }

        byte[] file = System.IO.File.ReadAllBytes(path);
        Assert.Equal(row.FileSha256, Convert.ToHexStringLower(SHA256.HashData(file)));
        return file;
    }

    // Packs the gray rows of each page back to bits, 1 black, as the references are hashed.
    private sealed class PageSink : IFrameSink, IPixelSink
    {
        private IncrementalHash? _hash;
        private byte[] _packed = [];
        private int _width;
        private int _rowsLeft;

        public List<RowPage> Pages { get; } = [];

        public IPixelSink BeginFrame(int index, TimeSpan delay)
        {
            Assert.Equal((Pages.Count, TimeSpan.Zero), (index, delay));
            return this;
        }

        public void Begin(ImageHeader header)
        {
            Assert.Equal(PixelFormat.Gray8, header.Format);
            _width = header.Size.Width;
            _rowsLeft = header.Size.Height;
            _packed = new byte[(_width + 7) / 8];
            _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Pages.Add(new RowPage(_width, _rowsLeft, ""));
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Assert.Equal((0, Pages[^1].Height - _rowsLeft), (plane, y));
            for (int row = 0; row < rowCount; row++)
            {
                Array.Clear(_packed);
                ReadOnlySpan<byte> gray = rows.Slice(row * stride, _width);
                for (int x = 0; x < gray.Length; x++)
                {
                    if (gray[x] != 255)
                    {
                        Assert.Equal(0, gray[x]);
                        _packed[x >> 3] |= (byte)(0x80 >> (x & 7));
                    }
                }

                _hash!.AppendData(_packed);
            }

            _rowsLeft -= rowCount;
            if (_rowsLeft == 0)
            {
                Pages[^1] = Pages[^1] with { Sha256 = Convert.ToHexStringLower(_hash!.GetHashAndReset()) };
            }
        }
    }
}
