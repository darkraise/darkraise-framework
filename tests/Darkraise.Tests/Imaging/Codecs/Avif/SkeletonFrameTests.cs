using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Tests.Serving;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

[Collection(ServingMemoryGroup.Name)]
public sealed class SkeletonFrameTests
{
    public static TheoryData<int> TxbCases => Av1Vectors.Indexes("txb");

    [Theory]
    [MemberData(nameof(TxbCases))]
    public void Coefficient_writer_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("txb")[index];
        JsonElement input = vector.GetProperty("in");
        int qIndex = input.GetProperty("qindex").GetInt32();
        int[] coeffs = [.. input.GetProperty("coeffs").EnumerateArray().Select(c => c.GetInt32())];
        var contexts = new EntropyContexts
        {
            Plane = input.GetProperty("plane").GetInt32(),
            SkipContext = input.GetProperty("skip_ctx").GetInt32(),
            DcSignContext = input.GetProperty("dc_sign_ctx").GetInt32(),
            IntraDirection = 0,
            BaseQIndex = qIndex,
        };
        var writer = new RangeEncoder();

        CoefficientWriter.Write(
            writer,
            DefaultCdfs.Create(qIndex),
            TxSize.Tx8x8,
            TxType.DctDct,
            coeffs,
            input.GetProperty("eob").GetInt32(),
            ref contexts
        );

        JsonElement output = vector.GetProperty("out");
        Assert.Equal(output.GetProperty("bytes").GetString(), Convert.ToHexStringLower(writer.Finish()));
        Assert.Equal(output.GetProperty("entropy_ctx").GetInt32(), contexts.Context);
    }

    [Fact]
    public void Reconstruction_is_deterministic()
    {
        Av1EncodeSettings settings = Settings(Av1ChromaLayout.Y420);
        Av1Picture picture = Pattern(64, 48, Av1ChromaLayout.Y420);

        AvifEncodeResult first = AvifCodec.EncodeForTest(picture, settings, CancellationToken.None);
        AvifEncodeResult second = AvifCodec.EncodeForTest(picture, settings, CancellationToken.None);

        Assert.Equal(first.File, second.File);
        Av1Picture a = Assert.Single(first.Colour);
        Av1Picture b = Assert.Single(second.Colour);
        Assert.Equal(a.Y.Samples, b.Y.Samples);
        Assert.Equal(a.U!.Samples, b.U!.Samples);
        Assert.Equal(a.V!.Samples, b.V!.Samples);
        Assert.Null(first.Alpha);
        Assert.Contains(a.Y.Samples, s => s != 128);
    }

    [Theory]
    [InlineData("Mono")]
    [InlineData("Y420")]
    [InlineData("Y444")]
    public void Flat_picture_reconstructs_flat(string layoutName)
    {
        Av1ChromaLayout layout = Enum.Parse<Av1ChromaLayout>(layoutName);
        Av1Picture picture = Flat(64, 48, layout, 128);

        Av1Picture reconstruction = Assert.Single(
            AvifCodec.EncodeForTest(picture, Settings(layout), CancellationToken.None).Colour
        );

        Assert.All(reconstruction.Y.Samples, s => Assert.Equal(128, s));
        if (layout != Av1ChromaLayout.Mono)
        {
            Assert.All(reconstruction.U!.Samples, s => Assert.Equal(128, s));
            Assert.All(reconstruction.V!.Samples, s => Assert.Equal(128, s));
        }
    }

    [Fact]
    public void Frame_buffers_are_reported_to_the_allocation_hook()
    {
        Av1Picture picture = Pattern(256, 256, Av1ChromaLayout.Mono);
        long requested = 0;
        AllocationHook.Requested = bytes => Interlocked.Add(ref requested, bytes);
        try
        {
            AvifCodec.EncodeForTest(picture, Settings(Av1ChromaLayout.Mono), CancellationToken.None);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.True(requested >= 256L * 256 * 2 * 3, $"the encoder reported {requested} bytes");
    }

    [Fact]
    public void Cancellation_stops_the_encode()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            AvifCodec.EncodeForTest(Pattern(64, 64, Av1ChromaLayout.Mono), Settings(Av1ChromaLayout.Mono), cancelled.Token)
        );
    }

    private static Av1EncodeSettings Settings(Av1ChromaLayout layout) =>
        new() { BaseQIndex = AvifCodec.SkeletonQIndex, Layout = layout };

    private static Av1Picture Flat(int width, int height, Av1ChromaLayout layout, ushort value)
    {
        Av1Picture picture = Pattern(width, height, layout);
        foreach (Av1Plane? plane in new[] { picture.Y, picture.U, picture.V })
            plane?.Samples.AsSpan().Fill(value);
        return picture;
    }

    // A gradient with hashed noise, so that blocks carry both small and large coefficients.
    private static Av1Picture Pattern(int width, int height, Av1ChromaLayout layout)
    {
        (int subX, int subY) = layout switch
        {
            Av1ChromaLayout.Y420 => (1, 1),
            Av1ChromaLayout.Y422 => (1, 0),
            _ => (0, 0),
        };

        Av1Plane Plane(int index, int w, int h)
        {
            var plane = new Av1Plane(w, h, 8);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)((index + 1) * 83492791);
                    int value = ((x * 4) + (y * 2) + (index * 64)) % 256 + (int)(hash >> 27) - 16;
                    plane.Samples[y * w + x] = (ushort)Math.Clamp(value, 0, 255);
                }
            }

            return plane;
        }

        if (layout == Av1ChromaLayout.Mono)
            return new Av1Picture(Plane(0, width, height), null, null, layout);
        int cw = (width + subX) >> subX;
        int ch = (height + subY) >> subY;
        return new Av1Picture(Plane(0, width, height), Plane(1, cw, ch), Plane(2, cw, ch), layout);
    }
}
