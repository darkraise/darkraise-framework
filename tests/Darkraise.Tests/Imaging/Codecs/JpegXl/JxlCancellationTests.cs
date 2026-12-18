using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// A7 and D11: a token cancelled at a check site stops the decode there. Each row decodes a case that reaches the site,
// cancels the token from the site's first check, and expects the next check, whichever site it is, to throw before the
// site runs again; a token cancelled before the call stops every entry at once. The rows cover each loop of D11: frames
// (and their headers), passes, LF groups, AC and modular groups, 65,536 symbols of the ICC stream, the rows of every
// modular stream, transform and render stage, the patch references, every 256 patches read and drawn (300 on one line in
// synth-patches-line) and the rows patches are drawn on, the splines and the rows they are drawn on, and the JPEG writer's
// markers, MCU rows and 64 KiB of output, the last two on cafe, a one-scan 1280x1600 baseline JPEG. No encoder writes
// more than 255 splines or a spline 65,536 pixels long, so those two checks run on hand-built spline sections. Rows from
// the nightly corpus skip where it is not materialized.
public sealed class JxlCancellationTests
{
    public static TheoryData<string, string, string> Sites() =>
        new()
        {
            { nameof(JxlCheckpoint.Box), "synth-jxlp", "frames" },
            { nameof(JxlCheckpoint.MetadataBox), "synth-brob", "frames" },
            { nameof(JxlCheckpoint.GlobalSymbols), "cmyk_layers", "frames" },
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
            { nameof(JxlCheckpoint.PatchRead), "synth-patches-line", "frames" },
            { nameof(JxlCheckpoint.PatchRow), "patches_lossless", "frames" },
            { nameof(JxlCheckpoint.PatchDraw), "synth-patches-line", "frames" },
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

    // 600 splines of no control point: the check every 256 splines throws at the 512th once the 256th cancelled.
    [Fact]
    public void A_token_cancelled_while_splines_are_read_stops_there()
    {
        byte[] section = SplineSection(numSplinesMinusOne: 599, controlPoints: 0, deltaToken: 0);
        var seen = Cancelled(
            JxlCheckpoint.SplineRead,
            token => JxlSplines.Read(new JxlBitReader(section), 1 << 20, new JxlDecodeBudget(DecodeLimits.Default), token)
        );
        Assert.Equal([(JxlCheckpoint.SplineRead, 255L)], seen);
    }

    // One spline from (0, 0) through (16,000, 16,000) and (48,000, 48,000) to (96,000, 96,000), its deltas of deltas
    // all 16,000: about 135,800 points one pixel apart, checked every 65,536, so the check at 131,072 throws.
    [Fact]
    public void A_token_cancelled_while_spline_points_are_placed_stops_there()
    {
        byte[] section = SplineSection(numSplinesMinusOne: 0, controlPoints: 3, deltaToken: 2 * 16_000);
        var budget = new JxlDecodeBudget(DecodeLimits.Default);
        var splines = JxlSplines.Read(new JxlBitReader(section), 1 << 20, budget, CancellationToken.None);
        var seen = Cancelled(JxlCheckpoint.SplinePoint, token => splines.Prepare(1024, 1024, 0f, 0f, budget, token));
        Assert.Equal((JxlCheckpoint.SplinePoint, 65_536L), seen[^1]);
        Assert.DoesNotContain(seen, check => check.Checkpoint == JxlCheckpoint.SplineSegment);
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

    // Runs action under a token cancelled at site's first check and returns every check it saw; the action must end
    // with OperationCanceledException.
    private static List<(JxlCheckpoint Checkpoint, long Value)> Cancelled(JxlCheckpoint site, Action<CancellationToken> action)
    {
        var seen = new List<(JxlCheckpoint Checkpoint, long Value)>();
        using var cts = new CancellationTokenSource();
        JxlCheckpoints.Hook = (checkpoint, value) =>
        {
            seen.Add((checkpoint, value));
            if (checkpoint == site)
                cts.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => action(cts.Token));
        }
        finally
        {
            JxlCheckpoints.Hook = null;
        }

        return seen;
    }

    // A spline section (ISO/IEC 18181-1 C.4.4) whose every read of a context gives one value: no LZ77, a simple context
    // map sending the quantization adjustment, starting position and DCT contexts to cluster 0 (value 0), the spline
    // count to cluster 1, the control point count to cluster 2 and the control point deltas to cluster 3, and prefix
    // codes of one symbol each, which take no bits, with every token below 2^15 its own value. Every spline starts at
    // (0, 0) with all DCT coefficients 0.
    private static byte[] SplineSection(uint numSplinesMinusOne, uint controlPoints, uint deltaToken)
    {
        var writer = new Darkraise.Imaging.Metadata.Jxl.JxlBitWriter();
        writer.WriteBool(false);
        writer.WriteBool(true);
        writer.WriteBits(2, 2);
        foreach (uint cluster in new uint[] { 0, 0, 1, 2, 3, 0 })
            writer.WriteBits(cluster, 2);
        writer.WriteBool(true);
        uint[] values = [0, numSplinesMinusOne, controlPoints, deltaToken];
        foreach (uint _ in values)
            writer.WriteBits(15, 4);
        foreach (uint value in values)
        {
            writer.WriteBool(value != 0);
            if (value == 0)
                continue;
            int bits = 31 - System.Numerics.BitOperations.LeadingZeroCount(value);
            writer.WriteBits((uint)bits, 4);
            writer.WriteBits(value - (1u << bits), bits);
        }

        foreach (uint value in values.Where(value => value != 0))
        {
            writer.WriteBits(1, 2);
            writer.WriteBits(0, 2);
            writer.WriteBits(value, JxlBitReader.CeilLog2Nonzero(value + 1));
        }

        return writer.ToArray();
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
