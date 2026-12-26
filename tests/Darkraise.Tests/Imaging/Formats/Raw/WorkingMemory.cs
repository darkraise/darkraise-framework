using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.Imaging.Formats.Raw.Fujifilm;
using Darkraise.Imaging.Formats.Raw.Legacy;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.Imaging.Formats.Raw.Nikon;
using Darkraise.Imaging.Formats.Raw.Olympus;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.Imaging.Formats.Raw.Pentax;
using Darkraise.Imaging.Formats.Raw.Samsung;
using Darkraise.Imaging.Formats.Raw.Sony;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// What a reader holds beside its frame counts against MaxDecompressedBytes, whatever the number of threads.
internal static class WorkingMemory
{
    private const int Workers = 8;

    private static readonly IRawFormatReader[] s_readers =
    [
        new CanonCr2Reader(),
        new CanonCr3Reader(),
        new CanonCrwReader(),
        new EpsonErfReader(),
        new FujifilmRafReader(),
        new HasselbladReader(),
        new KodakReader(),
        new LeafMosReader(),
        new MinoltaMrwReader(),
        new NikonReader(),
        new OlympusOrfReader(),
        new PanasonicRw2Reader(),
        new PentaxPefReader(),
        new PhaseOneReader(),
        new SamsungSrwReader(),
        new SonyReader(),
    ];

    // The limit that one thread needs feeds as many threads as fit, and one byte less than it holds feeds none.
    // atOnce says what of its requests a decoder with one thread holds together, where it gives some back before the next.
    public static void AssertCounted(VendorCase item, Func<IReadOnlyList<long>, long>? atOnce = null)
    {
        // Some readers ask for a bit reader's window even where their decoder rents less.
        const int Window = RawBitReader.WindowBytes;
        using IByteSource source = item.Open();
        RawFileKind kind = RawSniffer.IdentifyRaw(source);
        IRawFormatReader reader = Assert.Single(s_readers, each => each.Kinds.Contains(kind));
        long frameBytes;
        long held;
        long needed;

        // A table that a decoder makes once for all files is there from now on.
        Read(1, DecodeLimits.Default.MaxDecompressedBytes, out _).Dispose();
        using (RawFrame alone = Read(1, DecodeLimits.Default.MaxDecompressedBytes, out List<long> requests))
        {
            frameBytes = 2L * alone.Width * alone.Height * alone.Channels;
            held = atOnce?.Invoke([.. requests.Skip(requests.IndexOf(frameBytes) + 1)]) ?? Beside(requests);
            needed = frameBytes + Math.Max(Beside(requests), Window);
            Assert.NotEqual(0, held);
        }

        using (RawFrame frame = Read(Workers, needed, out List<long> requests))
        {
            item.AssertSamples(frame);
            Assert.True(
                frameBytes + Beside(requests) <= needed,
                $"{item.Id}: {Beside(requests)} bytes beside a frame of {frameBytes} with a limit of {needed}."
            );
        }

        Assert.Throws<ImageLimitExceededException>(() => Read(Workers, frameBytes + held - 1, out _).Dispose());

        // What is asked for once the frame is there; before it, only what the file states of itself is read.
        long Beside(List<long> requests) => requests.Skip(requests.IndexOf(frameBytes) + 1).Sum();

        // The calling thread rents the buffers of every worker.
        RawFrame Read(int workers, long limit, out List<long> requests)
        {
            List<long> seen = [];
            requests = seen;
            AllocationHook.Requested = seen.Add;
            try
            {
                DecodeLimits limits = DecodeLimits.Default with { MaxDecompressedBytes = limit };
                return reader.ReadFrame(source, CameraStream.Context(workers, limits));
            }
            finally
            {
                AllocationHook.Requested = null;
            }
        }
    }
}
