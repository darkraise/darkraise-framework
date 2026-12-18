using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// A7 and D11: a token cancelled at a check site stops the decode there. Each row decodes a case that reaches the site,
// cancels the token from the site's first check, and expects the next check, whichever site it is, to throw before the
// site runs again; a token cancelled before the call stops every entry at once. The rows cover each loop of D11: frames
// (and their headers), passes, LF groups, AC and modular groups, the rows of every modular stream, transform and render
// stage, the patch references and the rows patches are drawn on, the splines and the rows they are drawn on, and the JPEG
// writer's markers, MCU rows and 64 KiB of output, the last two on cafe, a one-scan 1280x1600 baseline JPEG. Rows from
// the nightly corpus skip where it is not materialized.
public sealed class JxlCancellationTests
{
    public static TheoryData<string, string, string> Sites() =>
        new()
        {
            { nameof(JxlCheckpoint.Box), "synth-jxlp", "frames" },
            { nameof(JxlCheckpoint.MetadataBox), "synth-brob", "frames" },
            { nameof(JxlCheckpoint.FrameHeader), "synth-crop-empty-canvas", "frames" },
            { nameof(JxlCheckpoint.Frame), "synth-crop-empty-canvas", "frames" },
            { nameof(JxlCheckpoint.LfGroup), "synth-lf-frame-2", "frames" },
            { nameof(JxlCheckpoint.Group), "synth-vardct-groups", "frames" },
            { nameof(JxlCheckpoint.Pass), "synth-lf-frame-2", "frames" },
            { nameof(JxlCheckpoint.AcMetadataRow), "synth-vardct-groups", "frames" },
            { nameof(JxlCheckpoint.AcBlockRow), "synth-vardct-groups", "frames" },
            { nameof(JxlCheckpoint.ModularRow), "synth-mc-groups", "frames" },
            { nameof(JxlCheckpoint.ModularToFloat), "synth-float16", "frames" },
            { nameof(JxlCheckpoint.Transform), "synth-crop-empty-canvas", "frames" },
            { nameof(JxlCheckpoint.Rct), "synth-mod-default", "frames" },
            { nameof(JxlCheckpoint.Palette), "synth-mod-palette", "frames" },
            { nameof(JxlCheckpoint.Squeeze), "synth-lf-frame-1", "frames" },
            { nameof(JxlCheckpoint.Gaborish), "synth-gaborish", "frames" },
            { nameof(JxlCheckpoint.Epf), "synth-epf-3", "frames" },
            { nameof(JxlCheckpoint.Upsampling), "synth-upsampling-2", "frames" },
            { nameof(JxlCheckpoint.ChromaUpsampling), "jbrd-422", "frames" },
            { nameof(JxlCheckpoint.YCbCr), "jbrd-baseline-420", "frames" },
            { nameof(JxlCheckpoint.Xyb), "synth-vardct-groups", "frames" },
            { nameof(JxlCheckpoint.FromLinear), "synth-enc-pq-xyb", "frames" },
            { nameof(JxlCheckpoint.Blending), "synth-crop-empty-canvas", "frames" },
            { nameof(JxlCheckpoint.OutputBand), "synth-mc-groups", "frames" },
            { nameof(JxlCheckpoint.ExtraChannelRow), "synth-depth-thermal", "extra" },
            { nameof(JxlCheckpoint.JpegData), "jbrd-exif", "jpeg" },
            { nameof(JxlCheckpoint.JpegMarker), "jbrd-progressive", "jpeg" },
            { nameof(JxlCheckpoint.JpegMcuRow), "jbrd-progressive", "jpeg" },
            { nameof(JxlCheckpoint.JpegMcuRow), "cafe", "jpeg" },
            { nameof(JxlCheckpoint.JpegBytes), "cafe", "jpeg" },
            { nameof(JxlCheckpoint.Noise), "noise", "frames" },
            { nameof(JxlCheckpoint.NoiseRow), "noise", "frames" },
            { nameof(JxlCheckpoint.Spot), "spot", "frames" },
            { nameof(JxlCheckpoint.PatchReference), "patches_lossless", "frames" },
            { nameof(JxlCheckpoint.PatchRow), "patches_lossless", "frames" },
            { nameof(JxlCheckpoint.SplineCurve), "animation_spline", "frames" },
            { nameof(JxlCheckpoint.SplineSegment), "animation_spline", "frames" },
            { nameof(JxlCheckpoint.SplineRow), "animation_spline", "frames" },
        };

    [Theory]
    [MemberData(nameof(Sites))]
    public void A_token_cancelled_at_a_site_stops_the_decode_there(string site, string caseId, string entry)
    {
        var (corpus, row) = JxlCorpus.Find(caseId);
        var input = corpus.Read(row, "input.jxl");
        if (input.Data is null)
            Assert.Skip(input.SkipReason!);

        var seen = new List<string>();
        Exception? error = null;
        using var cts = new CancellationTokenSource();
        JxlCheckpoints.Hook = (checkpoint, _) =>
        {
            seen.Add(checkpoint.ToString());
            if (checkpoint.ToString() == site)
                cts.Cancel();
        };
        try
        {
            Run(input.Data, entry, cts.Token);
        }
        catch (Exception e)
        {
            error = e;
        }
        finally
        {
            JxlCheckpoints.Hook = null;
        }

        int first = seen.IndexOf(site);
        Assert.True(first >= 0, $"{site} never fired on {caseId}: {error?.GetType().Name}");
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.True(
            first == seen.Count - 1,
            $"{site}: {seen.Count - 1 - first} checks ran after the token was cancelled: {string.Join(", ", seen.Skip(first + 1))}"
        );
    }

    // The jbrd box's segments are inflated one by one, each after a JpegData check: a token cancelled at the second
    // segment's check stops the rebuild before any later check.
    [Fact]
    public void A_token_cancelled_between_jbrd_segments_stops_the_rebuild()
    {
        var (corpus, row) = JxlCorpus.Find("jbrd-exif");
        byte[] file = corpus.Read(row, "input.jxl").Data!;
        var seen = new List<(JxlCheckpoint Checkpoint, long Value)>();
        Exception? error = null;
        using var cts = new CancellationTokenSource();
        JxlCheckpoints.Hook = (checkpoint, value) =>
        {
            seen.Add((checkpoint, value));
            if (checkpoint == JxlCheckpoint.JpegData && value == 2)
                cts.Cancel();
        };
        try
        {
            Run(file, "jpeg", cts.Token);
        }
        catch (Exception e)
        {
            error = e;
        }
        finally
        {
            JxlCheckpoints.Hook = null;
        }

        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Equal((JxlCheckpoint.JpegData, 2L), seen[^1]);
    }

    [Fact]
    public void A_token_cancelled_before_the_call_stops_every_entry()
    {
        var (corpus, row) = JxlCorpus.Find("jbrd-exif");
        byte[] file = corpus.Read(row, "input.jxl").Data!;
        var codec = new JpegXlCodec();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.ThrowsAny<OperationCanceledException>(() => codec.Identify(source, DecodeLimits.Default, cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => codec.ReadInfo(source, DecodeLimits.Default, cts.Token));
        using (var sink = new BufferSink())
            Assert.ThrowsAny<OperationCanceledException>(() => codec.Decode(source, new DecodeRequest(), sink, cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            codec.DecodeFrames(source, new DecodeRequest(), new Frames(), cts.Token)
        );
        Assert.ThrowsAny<OperationCanceledException>(() => codec.DecodeExtraChannels(source, new DecodeRequest(), cts.Token));
        using (var sink = new BufferSink())
            Assert.ThrowsAny<OperationCanceledException>(() =>
                codec.DecodePreview(source, sink, DecodeLimits.Default, cts.Token)
            );
        using var output = new MemoryStream();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            codec.TryReconstructJpeg(source, output, DecodeLimits.Default, cts.Token)
        );
        Assert.Equal(0, output.Length);
    }

    private static void Run(byte[] file, string entry, CancellationToken cancellationToken)
    {
        var codec = new JpegXlCodec();
        using IByteSource source = ByteSource.FromMemory(file);
        switch (entry)
        {
            case "frames":
                codec.DecodeFrames(source, new DecodeRequest(), new Frames(), cancellationToken);
                break;
            case "extra":
                foreach (var channel in codec.DecodeExtraChannels(source, new DecodeRequest(), cancellationToken))
                    channel.Dispose();
                break;
            default:
                using (var output = new MemoryStream())
                {
                    codec.TryReconstructJpeg(source, output, DecodeLimits.Default, cancellationToken);
                    Assert.Equal(0, output.Length);
                }
                break;
        }
    }

    private sealed class Frames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new BufferSink();
    }
}
