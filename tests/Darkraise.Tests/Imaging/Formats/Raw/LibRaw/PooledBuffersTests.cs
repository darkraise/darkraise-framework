using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Fujifilm;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.Imaging.Formats.Raw.Nikon;
using Darkraise.Imaging.Formats.Raw.Olympus;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

// A decoder that keeps a pooled buffer still gives the right picture, and every decode then allocates its buffers anew.
public class PooledBuffersTests
{
    private const int Workers = 3;

    private static readonly IReadOnlyList<VendorCase> s_cases = [.. VendorCase.Load("libraw"), .. VendorCase.Load("crx")];

    public static TheoryData<string> Cases => [.. s_cases.Select(item => item.Id)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_pooled_buffer_comes_back_wherever_the_file_ends(string id)
    {
        const int Places = 12;
        VendorCase item = s_cases.Single(each => each.Id == id);
        using IByteSource whole = item.Open();
        Action<IByteSource> decode = Decoder(item, whole);
        var source = new EndingSource(whole);

        using (var rentals = new PooledRentals())
        {
            decode(source);
            Assert.NotEqual(0, rentals.Count);
            Assert.Empty(rentals.Held);
        }

        int reads = source.Reads;
        int failures = 0;
        for (int place = 0; place < Places; place++)
        {
            var ending = new EndingSource(whole, reads * place / Places);
            using var rentals = new PooledRentals();
            Exception? failure = Record.Exception(() => decode(ending));

            Assert.True(failure is null or FileFormatException, $"After {ending.Reads} reads of {reads}: {failure}");
            Assert.True(
                rentals.Held.Length == 0,
                $"After {ending.Reads} reads of {reads}, held: {string.Join(", ", rentals.Held)}"
            );
            failures += failure is null || rentals.Count == 0 ? 0 : 1;
        }

        Assert.NotEqual(0, failures);
    }

    [Fact]
    public void The_buffer_of_a_quantizer_table_that_ends_early_comes_back()
    {
        using IByteSource whole = s_cases.Single(item => item.Id == "canon-powershot-sx70-hs--two-levels-table").Open();
        var file = CrxFile.Read(whole);
        byte[] bytes = new byte[whole.Length];
        whole.ReadAt(0, bytes);
        const int TableSize = 12;
        Span<byte> size = bytes.AsSpan((int)file.Stream.Offset + TableSize, sizeof(uint));
        Assert.Equal(75, BinaryPrimitives.ReadInt32BigEndian(size));
        BinaryPrimitives.WriteInt32BigEndian(size, 1);
        using IByteSource damaged = ByteSource.FromMemory(bytes);
        using var rentals = new PooledRentals();

        Assert.Throws<MalformedFileException>(() => file.Decode(damaged, 1));

        Assert.NotEqual(0, rentals.Count);
        Assert.Empty(rentals.Held);
    }

    private static Action<IByteSource> Decoder(VendorCase item, IByteSource whole)
    {
        if (item.Extension == ".cr3")
        {
            var file = CrxFile.Read(whole);
            return source => file.Decode(source, Workers).Dispose();
        }

        IRawFormatReader reader = item.Extension switch
        {
            ".raf" => new FujifilmRafReader(),
            ".rw2" => new PanasonicRw2Reader(),
            ".orf" => new OlympusOrfReader(),
            ".nef" => new NikonReader(),
            _ => new PhaseOneReader(),
        };
        return source => reader.ReadFrame(source, CameraStream.Context(Workers)).Dispose();
    }

    // Gives no byte after so many reads, although it states its whole length.
    private sealed class EndingSource(IByteSource source, int most = int.MaxValue) : IByteSource
    {
        private int _reads;

        public int Reads => _reads;

        public long Length => source.Length;

        public int ReadAt(long offset, Span<byte> buffer) =>
            Interlocked.Increment(ref _reads) > most ? 0 : source.ReadAt(offset, buffer);

        public void Dispose() { }
    }
}
