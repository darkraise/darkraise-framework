using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.Imaging.Formats.Raw.Samsung;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw;

public class WorkingMemoryTests
{
    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach (string part in (string[])["canon", "nikon-sony", "fujifilm", "compact", "medium", "legacy"])
            {
                foreach (VendorCase item in VendorCase.Load(part))
                    cases.Add(part, item.Id);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void What_a_reader_holds_beside_the_frame_counts_against_the_limit(string part, string id)
    {
        LaterFolder.SkipWithout(id);
        WorkingMemory.AssertCounted(Assert.Single(VendorCase.Load(part), item => item.Id == id));
    }

    [Fact]
    public void Panasonics_packets_take_as_many_threads_as_their_blocks_have_room_for()
    {
        const int Block = 0x4000;
        const int Width = 14;
        const int Height = 256;
        using IByteSource source = CameraStream.Source(new byte[Block]);
        using RawFrame frame = CameraStream.Frame(Width, Height);
        var blocks = new List<long>();
        AllocationHook.Requested = blocks.Add;
        try
        {
            PanasonicPackets.Decode(source, 0, 0, frame, Limited(frame, 3 * Block));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal([Block, Block, Block], blocks);
    }

    [Fact]
    public void Samsungs_table_of_rows_counts_against_the_limit()
    {
        const int Rows = 2;
        const int Needed = RawBitReader.WindowBytes + Rows * sizeof(uint);
        using IByteSource source = CameraStream.Source(new byte[64]);
        using RawFrame frame = CameraStream.Frame(16, Rows);

        Assert.IsType<ImageLimitExceededException>(Record.Exception(() => Decode(Needed - 1)));
        Assert.IsNotType<ImageLimitExceededException>(Record.Exception(() => Decode(Needed)));

        void Decode(long beside) =>
            SamsungRowTableDecoder.Decode(source, new RawStream(1, 60, 12), 4, frame, Limited(frame, beside));
    }

    private static RawDecodeContext Limited(RawFrame frame, long beside)
    {
        long bytes = 2L * frame.Width * frame.Height + beside;
        return CameraStream.Context(workers: 8, DecodeLimits.Default with { MaxDecompressedBytes = bytes });
    }
}
