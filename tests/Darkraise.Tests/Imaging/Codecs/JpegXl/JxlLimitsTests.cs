using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// A7 and D10: each cap refuses an input one past it with ImageLimitExceededException. Each row finds the smallest value
// of the cap at which a commit case still goes through every entry (DecodeFrames, DecodeExtraChannels, DecodePreview and,
// for a jbrd file, TryReconstructJpeg), then runs them with one less. The size caps are checked on the image, the preview
// and every frame's upsampled padded size while the file is read, so they refuse before any float plane is requested
// (seen through AllocationHook, which CodecBuffers and the decode budget report to); the decompressed-bytes cap refuses
// before any one request exceeds it.
public sealed class JxlLimitsTests
{
    public static TheoryData<string, string> Caps() =>
        new()
        {
            { nameof(DecodeLimits.MaxWidth), "synth-mc-rgb8" },
            { nameof(DecodeLimits.MaxHeight), "synth-mc-rgb8" },
            { nameof(DecodeLimits.MaxPixels), "synth-mc-rgb8" },
            { nameof(DecodeLimits.MaxWidth), "synth-upsampling-8" },
            { nameof(DecodeLimits.MaxPixels), "synth-upsampling-8" },
            { nameof(DecodeLimits.MaxHeight), "synth-crop-empty-canvas" },
            { nameof(DecodeLimits.MaxFrames), "synth-crop-empty-canvas" },
            { nameof(DecodeLimits.MaxFrames), "synth-lf-frame-2" },
            { nameof(DecodeLimits.MaxItems), "synth-jxlp" },
            { nameof(DecodeLimits.MaxMetadataBytes), "synth-brob" },
            { nameof(DecodeLimits.MaxMetadataBytes), "jbrd-icc" },
            { nameof(DecodeLimits.MaxMetadataBytes), "jbrd-exif" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "synth-vardct-groups" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "synth-mod-palette" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "synth-crop-empty-canvas" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "synth-lf-frame-2" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "jbrd-progressive" },
        };

    [Theory]
    [MemberData(nameof(Caps))]
    public void One_past_each_cap_is_refused(string cap, string caseId)
    {
        byte[] file = File(caseId);
        long smallest = SmallestDecoding(file, cap);
        var (error, largest) = Decode(file, With(cap, smallest - 1));
        Assert.True(
            error is ImageLimitExceededException,
            $"{cap} {smallest - 1}: {error?.GetType().Name ?? "decoded"}: {error?.Message}"
        );
        if (cap is nameof(DecodeLimits.MaxWidth) or nameof(DecodeLimits.MaxHeight) or nameof(DecodeLimits.MaxPixels))
        {
            ImageInfo info = new JpegXlCodec().Identify(
                ByteSource.FromMemory(file),
                DecodeLimits.Default,
                CancellationToken.None
            );
            long plane = 4L * info.Width * info.Height;
            Assert.True(largest < plane, $"a {largest}-byte request before the refusal; one float plane is {plane} bytes");
        }
        if (cap == nameof(DecodeLimits.MaxDecompressedBytes))
            Assert.True(largest <= smallest - 1, $"{cap}: a {largest}-byte request under a cap of {smallest - 1}");
    }

    // Identify and ReadInfo hold the file to the size, frame, box and metadata caps without decoding a group.
    [Theory]
    [InlineData(nameof(DecodeLimits.MaxWidth), "synth-upsampling-8")]
    [InlineData(nameof(DecodeLimits.MaxFrames), "synth-crop-empty-canvas")]
    [InlineData(nameof(DecodeLimits.MaxItems), "synth-jxlp")]
    [InlineData(nameof(DecodeLimits.MaxMetadataBytes), "synth-brob")]
    public void Identify_refuses_one_past_each_header_cap(string cap, string caseId)
    {
        byte[] file = File(caseId);
        long smallest = SmallestDecoding(file, cap);
        var codec = new JpegXlCodec();
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.Throws<ImageLimitExceededException>(() => codec.Identify(source, With(cap, smallest - 1), CancellationToken.None));
        Assert.Throws<ImageLimitExceededException>(() => codec.ReadInfo(source, With(cap, smallest - 1), CancellationToken.None));
        codec.Identify(source, With(cap, smallest), CancellationToken.None);
    }

    private static byte[] File(string id)
    {
        var (corpus, row) = JxlCorpus.Find(id);
        return corpus.Read(row, "input.jxl").Data!;
    }

    // The smallest value of the cap at which the file goes through every entry, by bisection from the default.
    private static long SmallestDecoding(byte[] file, string cap)
    {
        long high = Get(DecodeLimits.Default, cap);
        Assert.Null(Decode(file, With(cap, high)).Error);
        long low = 0;
        while (high - low > 1)
        {
            long middle = low + ((high - low) / 2);
            if (Decode(file, With(cap, middle)).Error is null)
                high = middle;
            else
                low = middle;
        }
        return high;
    }

    private static long Get(DecodeLimits limits, string cap) =>
        cap switch
        {
            nameof(DecodeLimits.MaxWidth) => limits.MaxWidth,
            nameof(DecodeLimits.MaxHeight) => limits.MaxHeight,
            nameof(DecodeLimits.MaxPixels) => limits.MaxPixels,
            nameof(DecodeLimits.MaxFrames) => limits.MaxFrames,
            nameof(DecodeLimits.MaxItems) => limits.MaxItems,
            nameof(DecodeLimits.MaxMetadataBytes) => limits.MaxMetadataBytes,
            _ => limits.MaxDecompressedBytes,
        };

    private static DecodeLimits With(string cap, long value) =>
        cap switch
        {
            nameof(DecodeLimits.MaxWidth) => DecodeLimits.Default with { MaxWidth = (int)value },
            nameof(DecodeLimits.MaxHeight) => DecodeLimits.Default with { MaxHeight = (int)value },
            nameof(DecodeLimits.MaxPixels) => DecodeLimits.Default with { MaxPixels = value },
            nameof(DecodeLimits.MaxFrames) => DecodeLimits.Default with { MaxFrames = (int)value },
            nameof(DecodeLimits.MaxItems) => DecodeLimits.Default with { MaxItems = (int)value },
            nameof(DecodeLimits.MaxMetadataBytes) => DecodeLimits.Default with { MaxMetadataBytes = value },
            _ => DecodeLimits.Default with { MaxDecompressedBytes = value },
        };

    // Every entry under the limits; the error it ended with and the largest single request.
    private static (Exception? Error, long Largest) Decode(byte[] file, DecodeLimits limits)
    {
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            var codec = new JpegXlCodec();
            using IByteSource source = ByteSource.FromMemory(file);
            var request = new DecodeRequest { Limits = limits };
            codec.DecodeFrames(source, request, new Frames(), CancellationToken.None);
            foreach (var channel in codec.DecodeExtraChannels(source, request, CancellationToken.None))
                channel.Dispose();
            using (var sink = new BufferSink())
                codec.DecodePreview(source, sink, limits, CancellationToken.None);
            using var jpeg = new MemoryStream();
            codec.TryReconstructJpeg(source, jpeg, limits, CancellationToken.None);
            return (null, largest);
        }
        catch (Exception e) when (e is FileFormatException)
        {
            return (e, largest);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    private sealed class Frames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new BufferSink();
    }
}
