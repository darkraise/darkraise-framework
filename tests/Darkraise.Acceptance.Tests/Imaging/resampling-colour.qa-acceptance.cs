using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.AotTests;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Transforms;

// Acceptance QA tests for the resampling and colour spec (docs/dforge/specs/2026-12-08-resampling-colour-design.md),
// written from its Acceptance statements alone (A<n> -> a<n>_...). Expected values are literals computed by hand from
// the spec's formulas, or come from an independent double-precision reference written in this file. The internal seams
// used are the ones the statements name: the shared kernel table (A1, A24), the SIMD width override (A8) and
// CodecBuffers' rent hook (A6).
[Collection("VerificationHooks")]
public sealed class ResamplingColourQaAcceptanceTests
{
    // The conformance corpora are Git LFS objects: an unfetched checkout skips, or fails when a gate is selected, as
    // IccCorpus.Availability decides for the corpus tests.
    private static byte[] CorpusBytes(string path)
    {
        if (!File.Exists(path))
            UnfetchedCorpus(path);
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8))
            UnfetchedCorpus(path);
        return bytes;
    }

    private static void UnfetchedCorpus(string path)
    {
        string message = $"LFS object not fetched: {path}";
        if (Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES") is null)
            Assert.Skip(message);
        Assert.Fail(message);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------

    private static readonly ResampleFilter[] AllFilters =
    [
        ResampleFilter.Nearest,
        ResampleFilter.Box,
        ResampleFilter.Bilinear,
        ResampleFilter.Bicubic,
        ResampleFilter.Mitchell,
        ResampleFilter.Lanczos3,
    ];

    private static PixelFormat Fmt(
        ColorModel model,
        SampleType type,
        AlphaMode alpha = AlphaMode.None,
        ChannelOrder order = ChannelOrder.None,
        bool alphaFirst = false,
        bool inverted = false
    ) =>
        new(
            model,
            type,
            alpha,
            order == ChannelOrder.None && model == ColorModel.Rgb ? ChannelOrder.Rgb : order,
            alphaFirst,
            inverted: inverted
        );

    private static int SampleBytes(SampleType t) =>
        t switch
        {
            SampleType.UInt8 => 1,
            SampleType.Float32 => 4,
            _ => 2,
        };

    private static double ReadSample(PixelBuffer b, int x, int y, int channel)
    {
        PixelFormat f = b.Format;
        int sb = SampleBytes(f.SampleType);
        ReadOnlySpan<byte> row = b.GetRow(0, y);
        ReadOnlySpan<byte> s = row.Slice(((x * f.ChannelCount) + channel) * sb, sb);
        return f.SampleType switch
        {
            SampleType.UInt8 => s[0],
            SampleType.UInt16 => MemoryMarshal.Read<ushort>(s),
            SampleType.Float16 => (double)MemoryMarshal.Read<Half>(s),
            _ => MemoryMarshal.Read<float>(s),
        };
    }

    private static void WriteSample(PixelBuffer b, int x, int y, int channel, double v)
    {
        PixelFormat f = b.Format;
        int sb = SampleBytes(f.SampleType);
        Span<byte> row = b.GetRow(0, y);
        Span<byte> s = row.Slice(((x * f.ChannelCount) + channel) * sb, sb);
        switch (f.SampleType)
        {
            case SampleType.UInt8:
                s[0] = (byte)v;
                break;
            case SampleType.UInt16:
                MemoryMarshal.Write(s, (ushort)v);
                break;
            case SampleType.Float16:
                MemoryMarshal.Write(s, (Half)v);
                break;
            default:
                MemoryMarshal.Write(s, (float)v);
                break;
        }
    }

    private static PixelBuffer Build(PixelFormat f, int w, int h, Func<int, int, int, double> value)
    {
        PixelBuffer b = PixelBuffer.Allocate(w, h, f);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        for (int c = 0; c < f.ChannelCount; c++)
            WriteSample(b, x, y, c, value(x, y, c));
        return b;
    }

    private static byte[] Bytes(PixelBuffer b)
    {
        int stride = b.Format.MinStride(0, b.Width);
        byte[] all = new byte[stride * b.Height];
        for (int y = 0; y < b.Height; y++)
            b.GetRow(0, y)[..stride].CopyTo(all.AsSpan(y * stride));
        return all;
    }

    private sealed class CaptureSink : IPixelSink
    {
        public ImageHeader? Header;
        public int BeginCalls;
        public int WriteCalls;
        public int RowsWritten;
        public Action<int>? OnWrite;

        public void Begin(ImageHeader header)
        {
            Header = header;
            BeginCalls++;
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            WriteCalls++;
            RowsWritten += rowCount;
            OnWrite?.Invoke(WriteCalls);
        }
    }

    private static ImageHeader HeaderOf(PixelBuffer b, byte[]? icc = null, int orientation = 1) =>
        new(new SizeI(b.Width, b.Height), b.Format, orientation, icc, new RectI(0, 0, b.Width, b.Height));

    // Feeds a buffer's rows to a sink in bands of `band` rows.
    private static void Feed(IPixelSink sink, PixelBuffer b, int band, byte[]? icc = null, int orientation = 1)
    {
        sink.Begin(HeaderOf(b, icc, orientation));
        ReadOnlySpan<byte> all = b.GetPlane(0).Span;
        int stride = b.GetStride(0);
        for (int y = 0; y < b.Height; y += band)
        {
            int rows = Math.Min(band, b.Height - y);
            sink.WriteRows(0, y, rows, all.Slice(y * stride, ((rows - 1) * stride) + b.Format.MinStride(0, b.Width)), stride);
        }
    }

    private static PixelBuffer Noise(PixelFormat f, int w, int h, int seed)
    {
        var rnd = new Random(seed);
        return Build(
            f,
            w,
            h,
            (_, _, _) =>
                f.SampleType switch
                {
                    SampleType.UInt8 => rnd.Next(0, 256),
                    SampleType.UInt16 => rnd.Next(0, 65536),
                    _ => rnd.NextDouble(),
                }
        );
    }

    private static string CorpusDir(string name) => VerificationAssets.Path("conformance/" + name);

    // ---------------------------------------------------------------------------------------------------------
    // A1
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a1_kernel_values_and_radii_match_hand_computed_points()
    {
        const double eps = 1e-12;
        // Box: 1 inside, 0.5 at the edge, radius 0.5.
        Assert.Equal(0.5, ResampleKernel.Radius(ResampleFilter.Box));
        Assert.Equal(1.0, ResampleKernel.Evaluate(ResampleFilter.Box, 0.0), eps);
        Assert.Equal(1.0, ResampleKernel.Evaluate(ResampleFilter.Box, -0.4), eps);
        Assert.Equal(0.5, ResampleKernel.Evaluate(ResampleFilter.Box, 0.5), eps);
        Assert.Equal(0.0, ResampleKernel.Evaluate(ResampleFilter.Box, 0.6), eps);

        // Bilinear: 1 - |t|, radius 1.
        Assert.Equal(1.0, ResampleKernel.Radius(ResampleFilter.Bilinear));
        Assert.Equal(1.0, ResampleKernel.Evaluate(ResampleFilter.Bilinear, 0.0), eps);
        Assert.Equal(0.75, ResampleKernel.Evaluate(ResampleFilter.Bilinear, 0.25), eps);
        Assert.Equal(0.25, ResampleKernel.Evaluate(ResampleFilter.Bilinear, -0.75), eps);
        Assert.Equal(0.0, ResampleKernel.Evaluate(ResampleFilter.Bilinear, 1.0), eps);

        // Bicubic: Keys cubic, a = -0.5 (Catmull-Rom), radius 2.
        Assert.Equal(2.0, ResampleKernel.Radius(ResampleFilter.Bicubic));
        Assert.Equal(1.0, ResampleKernel.Evaluate(ResampleFilter.Bicubic, 0.0), eps);
        Assert.Equal(0.5625, ResampleKernel.Evaluate(ResampleFilter.Bicubic, 0.5), eps); // 1.5/8 - 2.5/4 + 1
        Assert.Equal(0.0, ResampleKernel.Evaluate(ResampleFilter.Bicubic, 1.0), eps);
        Assert.Equal(-0.0625, ResampleKernel.Evaluate(ResampleFilter.Bicubic, 1.5), eps);
        Assert.Equal(0.0, ResampleKernel.Evaluate(ResampleFilter.Bicubic, 2.0), eps);

        // Mitchell-Netravali, B = C = 1/3, radius 2.
        Assert.Equal(2.0, ResampleKernel.Radius(ResampleFilter.Mitchell));
        Assert.Equal(8.0 / 9.0, ResampleKernel.Evaluate(ResampleFilter.Mitchell, 0.0), eps);
        Assert.Equal(77.0 / 144.0, ResampleKernel.Evaluate(ResampleFilter.Mitchell, 0.5), eps);
        Assert.Equal(1.0 / 18.0, ResampleKernel.Evaluate(ResampleFilter.Mitchell, 1.0), eps);
        Assert.Equal(-5.0 / 144.0, ResampleKernel.Evaluate(ResampleFilter.Mitchell, 1.5), eps);
        Assert.Equal(0.0, ResampleKernel.Evaluate(ResampleFilter.Mitchell, 2.0), eps);

        // Lanczos3: sinc(t) sinc(t/3), radius 3.
        Assert.Equal(3.0, ResampleKernel.Radius(ResampleFilter.Lanczos3));
        Assert.Equal(1.0, ResampleKernel.Evaluate(ResampleFilter.Lanczos3, 0.0), eps);
        Assert.Equal(6.0 / (Math.PI * Math.PI), ResampleKernel.Evaluate(ResampleFilter.Lanczos3, 0.5), eps);
        Assert.Equal(0.0, ResampleKernel.Evaluate(ResampleFilter.Lanczos3, 1.0), eps);
        Assert.Equal(-4.0 / (3.0 * Math.PI * Math.PI), ResampleKernel.Evaluate(ResampleFilter.Lanczos3, 1.5), eps);
        Assert.Equal(0.0, ResampleKernel.Evaluate(ResampleFilter.Lanczos3, 3.0), eps);
    }

    [Fact]
    public void a1_hand_computed_one_dimensional_resizes()
    {
        PixelBuffer Row(params double[] v) => Build(Fmt(ColorModel.Gray, SampleType.Float32), v.Length, 1, (x, _, _) => v[x]);
        double[] Out(PixelBuffer b) => [.. Enumerable.Range(0, b.Width).Select(x => ReadSample(b, x, 0, 0))];
        var opt = (ResampleFilter f) => new ResampleOptions { Filter = f };

        // Bilinear 2x enlargement of 10 20 30 40: positions (i + 0.5) / 2 - 0.5, edge pixels clamped.
        double[] bilinearUp = Out(Resampler.Resize(Row(10, 20, 30, 40), new SizeI(8, 1), opt(ResampleFilter.Bilinear)));
        double[] expectedUp = [10, 12.5, 17.5, 22.5, 27.5, 32.5, 37.5, 40];
        for (int i = 0; i < 8; i++)
            Assert.Equal(expectedUp[i], bilinearUp[i], 1e-4);

        // Box 2:1 is the exact area average.
        double[] box = Out(Resampler.Resize(Row(10, 20, 30, 40), new SizeI(2, 1), opt(ResampleFilter.Box)));
        Assert.Equal(15.0, box[0], 1e-4);
        Assert.Equal(35.0, box[1], 1e-4);

        // Bilinear 2:1 (kernel stretched by 2): taps 2i-1..2i+2 with weights .125 .375 .375 .125, clamped at the edges.
        double[] down = Out(Resampler.Resize(Row(10, 20, 30, 40), new SizeI(2, 1), opt(ResampleFilter.Bilinear)));
        Assert.Equal((10 * 0.125) + (10 * 0.375) + (20 * 0.375) + (30 * 0.125), down[0], 1e-4);
        Assert.Equal((20 * 0.125) + (30 * 0.375) + (40 * 0.375) + (40 * 0.125), down[1], 1e-4);

        // Nearest takes floor((i + 0.5) * s).
        PixelBuffer nearestDown = Resampler.Resize(Row(10, 20, 30, 40, 50), new SizeI(2, 1), opt(ResampleFilter.Nearest));
        Assert.Equal([20.0, 40.0], Out(nearestDown));
        PixelBuffer nearestUp = Resampler.Resize(Row(10, 20, 30), new SizeI(7, 1), opt(ResampleFilter.Nearest));
        Assert.Equal([10.0, 10.0, 20.0, 20.0, 20.0, 30.0, 30.0], Out(nearestUp));
    }

    // The spec's section 3, evaluated in double precision with the formulas written out here.
    private static double RefKernel(ResampleFilter f, double t)
    {
        t = Math.Abs(t);
        switch (f)
        {
            case ResampleFilter.Box:
                return t < 0.5 ? 1
                    : t == 0.5 ? 0.5
                    : 0;
            case ResampleFilter.Bilinear:
                return t < 1 ? 1 - t : 0;
            case ResampleFilter.Bicubic:
                return t < 1 ? (1.5 * t * t * t) - (2.5 * t * t) + 1
                    : t < 2 ? (-0.5 * t * t * t) + (2.5 * t * t) - (4 * t) + 2
                    : 0;
            case ResampleFilter.Mitchell:
                return t < 1 ? ((7 * t * t * t) - (12 * t * t) + (16.0 / 3.0)) / 6
                    : t < 2 ? (((-7.0 / 3.0) * t * t * t) + (12 * t * t) - (20 * t) + (32.0 / 3.0)) / 6
                    : 0;
            default: // Lanczos3
                if (t == 0)
                    return 1;
                if (t >= 3)
                    return 0;
                double pt = Math.PI * t;
                return Math.Sin(pt) / pt * (Math.Sin(pt / 3) / (pt / 3));
        }
    }

    private static double RefRadius(ResampleFilter f) =>
        f switch
        {
            ResampleFilter.Box => 0.5,
            ResampleFilter.Bilinear => 1,
            ResampleFilter.Bicubic => 2,
            ResampleFilter.Mitchell => 2,
            _ => 3,
        };

    // weights[i] = (first tap, normalised weights) for output index i of an axis.
    private static (int First, double[] W)[] RefWeights(ResampleFilter f, int src, int dst)
    {
        double s = (double)src / dst;
        double scale = Math.Max(1.0, s);
        double radius = RefRadius(f) * scale;
        var result = new (int, double[])[dst];
        for (int i = 0; i < dst; i++)
        {
            double center = ((i + 0.5) * s) - 0.5;
            int first = (int)Math.Ceiling(center - radius);
            int last = (int)Math.Floor(center + radius);
            double[] w = new double[last - first + 1];
            double sum = 0;
            for (int k = first; k <= last; k++)
                sum += w[k - first] = RefKernel(f, (center - k) / scale);
            for (int j = 0; j < w.Length; j++)
                w[j] /= sum;
            result[i] = (first, w);
        }
        return result;
    }

    private static double Decode(double e) => e <= 0.04045 ? e / 12.92 : Math.Pow((e + 0.055) / 1.055, 2.4);

    private static double Encode(double l) => l <= 0.0031308 ? l * 12.92 : (1.055 * Math.Pow(l, 1 / 2.4)) - 0.055;

    // Reference resize of a float image: channels [0, colourChannels) are colour, the last one alpha when hasAlpha.
    private static double[,,] RefResize(
        double[,,] src,
        int sw,
        int sh,
        int dw,
        int dh,
        ResampleFilter f,
        bool hasAlpha,
        bool linear
    )
    {
        int ch = src.GetLength(2);
        int colours = hasAlpha ? ch - 1 : ch;
        var work = (double[,,])src.Clone();
        for (int y = 0; y < sh; y++)
        for (int x = 0; x < sw; x++)
        {
            double a = hasAlpha ? work[y, x, ch - 1] : 1;
            for (int c = 0; c < colours; c++)
            {
                double v = work[y, x, c];
                if (linear)
                    v = Decode(v);
                work[y, x, c] = v * a;
            }
        }
        var wx = RefWeights(f, sw, dw);
        var wy = RefWeights(f, sh, dh);
        var mid = new double[sh, dw, ch];
        for (int y = 0; y < sh; y++)
        for (int x = 0; x < dw; x++)
        for (int c = 0; c < ch; c++)
        {
            double acc = 0;
            for (int j = 0; j < wx[x].W.Length; j++)
                acc += wx[x].W[j] * work[y, Math.Clamp(wx[x].First + j, 0, sw - 1), c];
            mid[y, x, c] = acc;
        }
        var res = new double[dh, dw, ch];
        for (int y = 0; y < dh; y++)
        for (int x = 0; x < dw; x++)
        for (int c = 0; c < ch; c++)
        {
            double acc = 0;
            for (int j = 0; j < wy[y].W.Length; j++)
                acc += wy[y].W[j] * mid[Math.Clamp(wy[y].First + j, 0, sh - 1), x, c];
            res[y, x, c] = acc;
        }
        for (int y = 0; y < dh; y++)
        for (int x = 0; x < dw; x++)
        {
            double a = hasAlpha ? res[y, x, ch - 1] : 1;
            for (int c = 0; c < colours; c++)
            {
                double v = hasAlpha ? (a == 0 ? 0 : res[y, x, c] / a) : res[y, x, c];
                if (linear)
                    v = Encode(v);
                res[y, x, c] = v;
            }
        }
        return res;
    }

    public static IEnumerable<object[]> ReferenceCases()
    {
        ResampleFilter[] filters =
        [
            ResampleFilter.Box,
            ResampleFilter.Bilinear,
            ResampleFilter.Bicubic,
            ResampleFilter.Mitchell,
            ResampleFilter.Lanczos3,
        ];
        foreach (ResampleFilter f in filters)
        foreach (
            (int sw, int sh, int dw, int dh) in new[]
            {
                (23, 17, 9, 17),
                (13, 11, 31, 8),
                (20, 9, 1, 3),
                (1, 1, 5, 4),
                (31, 29, 12, 29),
            }
        )
            yield return [f, sw, sh, dw, dh];
    }

    [Theory]
    [MemberData(nameof(ReferenceCases))]
    public void a1_float_resize_matches_an_independent_reference(ResampleFilter filter, int sw, int sh, int dw, int dh)
    {
        // Gray (no alpha) and RGBA straight, both Float32, gamma space; then the same with linear light for the
        // non-overshooting filters, where the re-encode has no negative input.
        var rnd = new Random(1000 + sw);
        foreach (
            (PixelFormat fmt, bool hasAlpha) in new[]
            {
                (Fmt(ColorModel.Gray, SampleType.Float32), false),
                (PixelFormat.RgbaFloat, true),
            }
        )
        {
            int ch = fmt.ChannelCount;
            var src = new double[sh, sw, ch];
            for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
            for (int c = 0; c < ch; c++)
                src[y, x, c] = hasAlpha && c == ch - 1 ? 0.25 + (rnd.NextDouble() * 0.75) : rnd.NextDouble();
            using PixelBuffer input = Build(fmt, sw, sh, (x, y, c) => src[y, x, c]);
            foreach (bool linear in new[] { false, true })
            {
                if (linear && filter is ResampleFilter.Bicubic or ResampleFilter.Mitchell or ResampleFilter.Lanczos3)
                    continue;
                double[,,] expected = RefResize(src, sw, sh, dw, dh, filter, hasAlpha, linear);
                using PixelBuffer got = Resampler.Resize(
                    input,
                    new SizeI(dw, dh),
                    new ResampleOptions { Filter = filter, LinearLight = linear }
                );
                Assert.Equal(dw, got.Width);
                Assert.Equal(dh, got.Height);
                for (int y = 0; y < dh; y++)
                for (int x = 0; x < dw; x++)
                for (int c = 0; c < ch; c++)
                    Assert.True(
                        Math.Abs(expected[y, x, c] - ReadSample(got, x, y, c)) < 3e-5,
                        $"{filter} linear={linear} {fmt} {sw}x{sh}->{dw}x{dh} at ({x},{y},{c}): reference {expected[y, x, c]}, got {ReadSample(got, x, y, c)}"
                    );
            }
        }
    }

    private sealed record ResampleCase(
        string Id,
        string Source,
        ResampleFilter Filter,
        bool Linear,
        string Format,
        SizeI SourceSize,
        SizeI TargetSize,
        string Expected
    );

    private static (List<ResampleCase> Cases, HashSet<string> Excluded, JsonElement Tolerances) LoadResample()
    {
        using JsonDocument doc = JsonDocument.Parse(
            File.ReadAllText(System.IO.Path.Combine(CorpusDir("resample"), "cases.json"))
        );
        JsonElement root = doc.RootElement;
        var excluded = root.GetProperty("excluded").EnumerateArray().Select(e => e.GetProperty("id").GetString()!).ToHashSet();
        var cases = new List<ResampleCase>();
        foreach (JsonElement c in root.GetProperty("cases").EnumerateArray())
            cases.Add(
                new ResampleCase(
                    c.GetProperty("id").GetString()!,
                    c.GetProperty("source").GetString()!,
                    Enum.Parse<ResampleFilter>(c.GetProperty("filter").GetString()!),
                    c.GetProperty("linearLight").GetBoolean(),
                    c.GetProperty("format").GetString()!,
                    new SizeI(
                        c.GetProperty("sourceSize").GetProperty("width").GetInt32(),
                        c.GetProperty("sourceSize").GetProperty("height").GetInt32()
                    ),
                    new SizeI(
                        c.GetProperty("targetSize").GetProperty("width").GetInt32(),
                        c.GetProperty("targetSize").GetProperty("height").GetInt32()
                    ),
                    c.GetProperty("expected").GetString()!
                )
            );
        return (cases, excluded, root.GetProperty("tolerances").Clone());
    }

    private static PixelFormat CorpusFormat(string name) =>
        name switch
        {
            "gray8" => PixelFormat.Gray8,
            "rgb8" => PixelFormat.Rgb8,
            "rgba8" => PixelFormat.Rgba8,
            "rgba8p" => new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Rgb),
            "rgb16" => PixelFormat.Rgb16,
            "rgbaf32" => PixelFormat.RgbaFloat,
            _ => throw new InvalidOperationException(name),
        };

    private static PixelBuffer FromRaw(string path, PixelFormat f, SizeI size)
    {
        byte[] raw = CorpusBytes(path);
        PixelBuffer b = PixelBuffer.Allocate(size.Width, size.Height, f);
        int stride = f.MinStride(0, size.Width);
        Assert.Equal(stride * size.Height, raw.Length);
        for (int y = 0; y < size.Height; y++)
            raw.AsSpan(y * stride, stride).CopyTo(b.GetRow(0, y));
        return b;
    }

    [Fact]
    public void a1_every_non_excluded_resample_corpus_case_is_within_tolerance()
    {
        string dir = CorpusDir("resample");
        var (cases, excluded, tol) = LoadResample();
        Assert.True(cases.Count >= 500, "the corpus lists its cases");
        int compared = 0;
        var failures = new List<string>();
        foreach (ResampleCase c in cases)
        {
            if (excluded.Contains(c.Id))
                continue;
            PixelFormat f = CorpusFormat(c.Format);
            using PixelBuffer source = FromRaw(System.IO.Path.Combine(dir, c.Source), f, c.SourceSize);
            using PixelBuffer expected = FromRaw(System.IO.Path.Combine(dir, c.Expected), f, c.TargetSize);
            using PixelBuffer got = Resampler.Resize(
                source,
                c.TargetSize,
                new ResampleOptions { Filter = c.Filter, LinearLight = c.Linear }
            );
            double limit = tol.GetProperty(
                    f.SampleType switch
                    {
                        SampleType.UInt8 => "u8",
                        SampleType.UInt16 => "u16",
                        _ => "f32",
                    }
                )
                .GetDouble();
            double max = f.SampleType switch
            {
                SampleType.UInt8 => 255,
                SampleType.UInt16 => 65535,
                _ => 1,
            };
            bool straight = f.AlphaMode == AlphaMode.Straight;
            int ac = f.ChannelCount - 1;
            double worst = 0;
            for (int y = 0; y < c.TargetSize.Height; y++)
            for (int x = 0; x < c.TargetSize.Width; x++)
            {
                double ga = straight ? ReadSample(got, x, y, ac) / max : 1;
                double ea = straight ? ReadSample(expected, x, y, ac) / max : 1;
                for (int ch = 0; ch < f.ChannelCount; ch++)
                {
                    double g = ReadSample(got, x, y, ch);
                    double e = ReadSample(expected, x, y, ch);
                    if (straight && ch < ac)
                    {
                        g *= ga;
                        e *= ea;
                    }
                    worst = Math.Max(worst, Math.Abs(g - e));
                }
            }
            compared++;
            if (worst > limit)
                failures.Add($"{c.Id}: max error {worst} over {limit}");
        }
        Assert.True(compared >= 450, $"compared {compared} cases");
        Assert.True(
            failures.Count == 0,
            string.Join("\n", failures.Take(20)) + $"\n{failures.Count} of {compared} over tolerance"
        );
    }

    // ---------------------------------------------------------------------------------------------------------
    // A2
    // ---------------------------------------------------------------------------------------------------------

    private static IEnumerable<PixelFormat> AcceptedFormats(params SampleType[] types)
    {
        foreach (SampleType t in types)
        foreach (AlphaMode a in new[] { AlphaMode.None, AlphaMode.Straight, AlphaMode.Premultiplied })
        {
            yield return Fmt(ColorModel.Gray, t, a);
            foreach (ChannelOrder o in new[] { ChannelOrder.Rgb, ChannelOrder.Bgr })
            {
                yield return Fmt(ColorModel.Rgb, t, a, o);
                if (a != AlphaMode.None)
                    yield return Fmt(ColorModel.Rgb, t, a, o, alphaFirst: true);
            }
            yield return Fmt(ColorModel.Cmyk, t, a);
            yield return Fmt(ColorModel.Cmyk, t, a, inverted: true);
            yield return Fmt(ColorModel.Lab, t, a);
        }
    }

    private static double ConstantFor(PixelFormat f, int channel)
    {
        bool isAlpha = f.AlphaMode != AlphaMode.None && channel == (f.AlphaFirst ? 0 : f.ChannelCount - 1);
        double unit = isAlpha ? 0.7 : 0.15 + (0.1 * channel);
        return f.SampleType switch
        {
            SampleType.UInt8 => Math.Round(unit * 255),
            SampleType.UInt16 => Math.Round(unit * 65535),
            SampleType.Float16 => (double)(Half)unit,
            _ => (double)(float)unit,
        };
    }

    [Fact]
    public void a2_resize_to_the_same_size_returns_the_source_pixels_for_every_filter()
    {
        foreach (
            PixelFormat f in new[]
            {
                PixelFormat.Rgba8,
                PixelFormat.Gray16,
                PixelFormat.RgbaFloat,
                PixelFormat.Cmyk8,
                PixelFormat.Bgra16,
            }
        )
        {
            using PixelBuffer src = Noise(f, 19, 13, 7);
            foreach (ResampleFilter filter in AllFilters)
            foreach (bool linear in new[] { false, true })
            {
                if (linear && f.ColorModel == ColorModel.Cmyk)
                    continue;
                using PixelBuffer got = Resampler.Resize(
                    src,
                    new SizeI(19, 13),
                    new ResampleOptions { Filter = filter, LinearLight = linear }
                );
                Assert.Equal(Bytes(src), Bytes(got));
            }
        }
    }

    [Fact]
    public void a2_constant_images_stay_constant_for_every_integer_format_filter_and_scale()
    {
        var scales = new (int Sw, int Sh, int Dw, int Dh)[]
        {
            (16, 12, 8, 6),
            (15, 11, 4, 3),
            (7, 5, 17, 13),
            (10, 20, 5, 40),
            (9, 9, 1, 1),
            (1, 1, 6, 5),
        };
        int formats = 0;
        foreach (PixelFormat f in AcceptedFormats(SampleType.UInt8, SampleType.UInt16))
        {
            formats++;
            foreach (ResampleFilter filter in AllFilters)
            foreach ((int sw, int sh, int dw, int dh) in scales)
            {
                using PixelBuffer src = Build(f, sw, sh, (_, _, c) => ConstantFor(f, c));
                using PixelBuffer got = Resampler.Resize(src, new SizeI(dw, dh), new ResampleOptions { Filter = filter });
                for (int y = 0; y < dh; y++)
                for (int x = 0; x < dw; x++)
                for (int c = 0; c < f.ChannelCount; c++)
                    Assert.True(
                        ReadSample(got, x, y, c) == ConstantFor(f, c),
                        $"{f} {filter} {sw}x{sh}->{dw}x{dh}: channel {c} is {ReadSample(got, x, y, c)}, expected {ConstantFor(f, c)}"
                    );
            }
        }
        Assert.True(formats >= 40, $"{formats} formats covered");
    }

    [Fact]
    public void a2_constant_images_stay_within_1e5_for_float_formats()
    {
        var scales = new (int Sw, int Sh, int Dw, int Dh)[] { (16, 12, 8, 6), (15, 11, 4, 3), (7, 5, 17, 13), (9, 9, 1, 1) };
        foreach (PixelFormat f in AcceptedFormats(SampleType.Float16, SampleType.Float32))
        foreach (ResampleFilter filter in AllFilters)
        foreach ((int sw, int sh, int dw, int dh) in scales)
        {
            using PixelBuffer src = Build(f, sw, sh, (_, _, c) => ConstantFor(f, c));
            using PixelBuffer got = Resampler.Resize(src, new SizeI(dw, dh), new ResampleOptions { Filter = filter });
            for (int y = 0; y < dh; y++)
            for (int x = 0; x < dw; x++)
            for (int c = 0; c < f.ChannelCount; c++)
            {
                double e = ConstantFor(f, c);
                double g = ReadSample(got, x, y, c);
                // Float16 stores 11 bits of mantissa, so its own rounding of the result is held to 1e-3 relative.
                double rel = f.SampleType == SampleType.Float16 ? 1e-3 : 1e-5;
                Assert.True(
                    Math.Abs(g - e) <= rel * Math.Abs(e),
                    $"{f} {filter} {sw}x{sh}->{dw}x{dh}: channel {c} is {g}, expected {e}"
                );
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A3, A4
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a3_straight_alpha_colour_is_weighted_by_alpha()
    {
        // Left half transparent red, right half opaque blue.
        using PixelBuffer src = Build(
            PixelFormat.Rgba8,
            8,
            2,
            (x, _, c) => x < 4 ? new double[] { 255, 0, 0, 0 }[c] : new double[] { 0, 0, 255, 255 }[c]
        );
        using PixelBuffer got = Resampler.Resize(src, new SizeI(4, 2), new ResampleOptions { Filter = ResampleFilter.Bilinear });
        // Bilinear 2:1 taps (2i-1 .. 2i+2) weigh .125 .375 .375 .125: alpha 0, 32 (= .125), 223 (= .875), 255.
        double[] alpha = [0, 32, 223, 255];
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 4; x++)
        {
            Assert.Equal(0, ReadSample(got, x, y, 0));
            Assert.Equal(0, ReadSample(got, x, y, 1));
            Assert.True(Math.Abs(ReadSample(got, x, y, 3) - alpha[x]) <= 1, $"alpha at {x}: {ReadSample(got, x, y, 3)}");
            if (ReadSample(got, x, y, 3) == 0)
                Assert.Equal(0, ReadSample(got, x, y, 2));
            else
                Assert.True(ReadSample(got, x, y, 2) >= 254, $"blue at {x}: {ReadSample(got, x, y, 2)}");
        }
        Assert.Equal(0, ReadSample(got, 0, 0, 3));
    }

    [Fact]
    public void a4_checkerboard_halved_with_box_gives_128_and_188_in_linear_light()
    {
        foreach (int n in new[] { 8, 64 })
        {
            using PixelBuffer src = Build(PixelFormat.Gray8, n, n, (x, y, _) => ((x + y) & 1) == 0 ? 0 : 255);
            using PixelBuffer plain = Resampler.Resize(
                src,
                new SizeI(n / 2, n / 2),
                new ResampleOptions { Filter = ResampleFilter.Box }
            );
            using PixelBuffer linear = Resampler.Resize(
                src,
                new SizeI(n / 2, n / 2),
                new ResampleOptions { Filter = ResampleFilter.Box, LinearLight = true }
            );
            for (int y = 0; y < n / 2; y++)
            for (int x = 0; x < n / 2; x++)
            {
                Assert.Equal(128, ReadSample(plain, x, y, 0));
                Assert.Equal(188, ReadSample(linear, x, y, 0));
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A5
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a5_sink_equals_resize_for_every_row_chunking_and_passes_profile_and_orientation_on()
    {
        byte[] icc = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        var shapes = new (int Dw, int Dh)[] { (17, 20), (31, 53), (50, 130), (9, 7) };
        foreach (PixelFormat f in new[] { PixelFormat.Rgba8, PixelFormat.Gray16, PixelFormat.RgbaFloat })
        foreach (
            ResampleFilter filter in new[]
            {
                ResampleFilter.Bilinear,
                ResampleFilter.Lanczos3,
                ResampleFilter.Box,
                ResampleFilter.Nearest,
            }
        )
        foreach ((int dw, int dh) in shapes)
        {
            using PixelBuffer src = Noise(f, 31, 53, 99);
            var opt = new ResampleOptions { Filter = filter };
            using PixelBuffer whole = Resampler.Resize(src, new SizeI(dw, dh), opt);
            foreach (int band in new[] { 1, 7, src.Height })
            {
                using var buffer = new BufferSink();
                using var sink = new ResamplingSink(buffer, new SizeI(dw, dh), opt);
                Feed(sink, src, band, icc, 6);
                using PixelBuffer streamed = buffer.TakeBuffer();
                Assert.Equal(Bytes(whole), Bytes(streamed));
                Assert.Equal(icc, streamed.IccProfile);
                Assert.Equal(6, streamed.Orientation);
            }
        }

        // The header the inner sink sees.
        using PixelBuffer s = Noise(PixelFormat.Rgba8, 20, 20, 5);
        var capture = new CaptureSink();
        using var rs = new ResamplingSink(capture, new SizeI(7, 9), new ResampleOptions());
        Feed(rs, s, 20, icc, 3);
        Assert.Equal(1, capture.BeginCalls);
        Assert.Equal(new SizeI(7, 9), capture.Header!.Size);
        Assert.Equal(new RectI(0, 0, 7, 9), capture.Header.Extent);
        Assert.Equal(PixelFormat.Rgba8, capture.Header.Format);
        Assert.Equal(3, capture.Header.Orientation);
        Assert.Equal(icc, capture.Header.IccProfile);
        Assert.Equal(9, capture.RowsWritten);
    }

    // ---------------------------------------------------------------------------------------------------------
    // A6
    // ---------------------------------------------------------------------------------------------------------

    private static long RentedWhileResizing(int sw, int sh, int dw, int dh, ResampleFilter filter)
    {
        long total = 0;
        var inner = new CaptureSink();
        CodecBuffers.AcquiredForTests = n => total += n;
        try
        {
            using var sink = new ResamplingSink(inner, new SizeI(dw, dh), new ResampleOptions { Filter = filter });
            sink.Begin(new ImageHeader(new SizeI(sw, sh), PixelFormat.Rgba8, 1, null, new RectI(0, 0, sw, sh)));
            const int band = 32;
            byte[] rows = new byte[band * sw * 4];
            for (int i = 0; i < rows.Length; i++)
                rows[i] = (byte)(i * 31 >> 3);
            for (int y = 0; y < sh; y += band)
                sink.WriteRows(0, y, Math.Min(band, sh - y), rows, sw * 4);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }
        Assert.Equal(dh, inner.RowsWritten);
        return total;
    }

    [Fact]
    public void a6_streaming_a_16000_square_source_to_400_rents_under_8_mib()
    {
        long total = RentedWhileResizing(16000, 16000, 400, 400, ResampleFilter.Lanczos3);
        Assert.True(total < 8L * 1024 * 1024, $"rented {total} bytes");
        Assert.True(total > 0, "the hook saw the rents");
    }

    [Fact]
    public void a6_streaming_4000_by_16000_to_4000_by_4_rents_under_4_mib()
    {
        long total = RentedWhileResizing(4000, 16000, 4000, 4, ResampleFilter.Lanczos3);
        Assert.True(total < 4L * 1024 * 1024, $"rented {total} bytes");
        Assert.True(total > 0, "the hook saw the rents");
    }

    // ---------------------------------------------------------------------------------------------------------
    // A7
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a7_planar_formats_and_linear_light_on_cmyk_or_lab_are_refused_before_any_row()
    {
        using PixelBuffer planar = PixelBuffer.Allocate(16, 16, PixelFormat.YCbCr420Planar8);
        Assert.False(Resampler.Supports(PixelFormat.YCbCr420Planar8));
        Assert.Throws<NotSupportedException>(() => Resampler.Resize(planar, new SizeI(8, 8)));
        Assert.True(Resampler.Supports(PixelFormat.Rgba8));

        var lab = Fmt(ColorModel.Lab, SampleType.UInt8);
        foreach (PixelFormat f in new[] { PixelFormat.Cmyk8, PixelFormat.Cmyk16, lab })
        {
            using PixelBuffer src = Noise(f, 16, 16, 2);
            Assert.Throws<ArgumentException>(() =>
                Resampler.Resize(src, new SizeI(8, 8), new ResampleOptions { LinearLight = true })
            );
            // without linear light the same buffer resizes
            using PixelBuffer ok = Resampler.Resize(src, new SizeI(8, 8));
            Assert.Equal(8, ok.Width);
        }

        // The sink refuses in Begin with CodecUnavailableException, and no row reaches the inner sink.
        foreach (
            (PixelFormat f, bool linear) in new[]
            {
                (PixelFormat.YCbCr444Planar8, false),
                (PixelFormat.YCbCr420Planar8, false),
                (PixelFormat.Cmyk8, true),
                (lab, true),
                (Fmt(ColorModel.Lab, SampleType.Float32), true),
            }
        )
        {
            var inner = new CaptureSink();
            using var sink = new ResamplingSink(inner, new SizeI(8, 8), new ResampleOptions { LinearLight = linear });
            var header = new ImageHeader(new SizeI(16, 16), f, 1, null, new RectI(0, 0, 16, 16));
            Assert.Throws<CodecUnavailableException>(() => sink.Begin(header));
            Assert.Equal(0, inner.WriteCalls);
        }
    }

    [Fact]
    public void a7_a_token_cancelled_in_the_first_inner_write_stops_the_resize()
    {
        using var cts = new CancellationTokenSource();
        var inner = new CaptureSink { OnWrite = _ => cts.Cancel() };
        using var sink = new ResamplingSink(
            inner,
            new SizeI(8, 8),
            new ResampleOptions { Filter = ResampleFilter.Bilinear },
            cts.Token
        );
        using PixelBuffer src = Noise(PixelFormat.Rgba8, 8, 64, 3);
        sink.Begin(HeaderOf(src));
        byte[] all = Bytes(src);
        int stride = src.GetStride(0);
        Assert.Throws<OperationCanceledException>(() =>
        {
            for (int y = 0; y < src.Height; y++)
                sink.WriteRows(0, y, 1, all.AsSpan(y * stride, stride), stride);
        });
        Assert.Equal(1, inner.WriteCalls);

        // A token cancelled before the call stops Resize.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Resampler.Resize(src, new SizeI(4, 4), null, pre.Token));
    }

    // ---------------------------------------------------------------------------------------------------------
    // A8
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a8_scalar_128_and_256_bit_paths_give_identical_bytes_on_every_resample_corpus_case()
    {
        string dir = CorpusDir("resample");
        var (cases, _, _) = LoadResample();
        int compared = 0;
        try
        {
            foreach (ResampleCase c in cases)
            {
                if (c.Filter == ResampleFilter.Nearest)
                    continue;
                PixelFormat f = CorpusFormat(c.Format);
                using PixelBuffer source = FromRaw(System.IO.Path.Combine(dir, c.Source), f, c.SourceSize);
                var opt = new ResampleOptions { Filter = c.Filter, LinearLight = c.Linear };
                ResamplePasses.ForcedWidth = SimdWidth.Scalar;
                byte[] scalar = Bytes(Resampler.Resize(source, c.TargetSize, opt));
                ResamplePasses.ForcedWidth = SimdWidth.V128;
                byte[] v128 = Bytes(Resampler.Resize(source, c.TargetSize, opt));
                ResamplePasses.ForcedWidth = SimdWidth.V256;
                byte[] v256 = Bytes(Resampler.Resize(source, c.TargetSize, opt));
                Assert.True(scalar.AsSpan().SequenceEqual(v128), $"{c.Id}: V128 differs from scalar");
                Assert.True(scalar.AsSpan().SequenceEqual(v256), $"{c.Id}: V256 differs from scalar");
                compared++;
            }
        }
        finally
        {
            ResamplePasses.ForcedWidth = null;
        }
        Assert.True(compared >= 400, $"compared {compared} cases");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Colour helpers
    // ---------------------------------------------------------------------------------------------------------

    private static string IccDir => CorpusDir("icc");

    private static byte[] ProfileBytes(string relative) => CorpusBytes(System.IO.Path.Combine(IccDir, relative));

    private static byte[] CorpusProfile(string name) => ProfileBytes("cases/profiles/" + name);

    private static ColorProfile Corpus(string name) => ColorProfile.Parse(CorpusProfile(name));

    private static PixelFormat TokenFormat(string token)
    {
        SampleType type =
            token.EndsWith("f32", StringComparison.Ordinal) ? SampleType.Float32
            : token.EndsWith("16", StringComparison.Ordinal) ? SampleType.UInt16
            : SampleType.UInt8;
        string model =
            token.StartsWith("gray", StringComparison.Ordinal) ? "gray"
            : token.StartsWith("rgb", StringComparison.Ordinal) ? "rgb"
            : token.StartsWith("cmyk", StringComparison.Ordinal) ? "cmyk"
            : "lab";
        return model switch
        {
            "gray" => Fmt(ColorModel.Gray, type),
            "rgb" => Fmt(ColorModel.Rgb, type, AlphaMode.None, ChannelOrder.Rgb),
            "cmyk" => Fmt(ColorModel.Cmyk, type),
            _ => Fmt(ColorModel.Lab, type),
        };
    }

    private sealed record IccCase(
        string Id,
        string Source,
        string Target,
        RenderingIntent Intent,
        bool Bpc,
        string SourceFormat,
        string TargetFormat,
        string Path,
        string? Class,
        string Samples,
        string Expected
    );

    private static (
        List<IccCase> Cases,
        HashSet<string> Excluded,
        JsonElement Tolerances,
        List<(string File, string Exception)> Malformed
    ) LoadIcc()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(IccDir, "cases.json")));
        JsonElement root = doc.RootElement;
        var excluded = root.GetProperty("excluded").EnumerateArray().Select(e => e.GetProperty("id").GetString()!).ToHashSet();
        var cases = new List<IccCase>();
        foreach (JsonElement c in root.GetProperty("cases").EnumerateArray())
            cases.Add(
                new IccCase(
                    c.GetProperty("id").GetString()!,
                    c.GetProperty("source").GetString()!,
                    c.GetProperty("target").GetString()!,
                    Enum.Parse<RenderingIntent>(c.GetProperty("intent").GetString()!),
                    c.GetProperty("bpc").GetBoolean(),
                    c.GetProperty("sourceFormat").GetString()!,
                    c.GetProperty("targetFormat").GetString()!,
                    c.GetProperty("path").GetString()!,
                    c.TryGetProperty("fast8Class", out JsonElement k) ? k.GetString() : null,
                    c.GetProperty("samples").GetString()!,
                    c.GetProperty("expected").GetString()!
                )
            );
        var malformed = root.GetProperty("malformed")
            .EnumerateArray()
            .Select(m => (m.GetProperty("file").GetString()!, m.GetProperty("exception").GetString()!))
            .ToList();
        return (cases, excluded, root.GetProperty("tolerances").Clone(), malformed);
    }

    private static byte[] SamplesAs(string file, PixelFormat f)
    {
        byte[] raw = CorpusBytes(System.IO.Path.Combine(IccDir, file));
        if (f.SampleType == SampleType.UInt8)
        {
            var words = MemoryMarshal.Cast<byte, ushort>(raw);
            byte[] o = new byte[words.Length];
            for (int i = 0; i < o.Length; i++)
                o[i] = (byte)(words[i] / 257);
            return o;
        }
        return raw;
    }

    private static string ToleranceRow(IccCase c) => c.Class is { } k ? "fast8:" + k : c.Path;

    // ---------------------------------------------------------------------------------------------------------
    // A9
    // ---------------------------------------------------------------------------------------------------------

    private static IEnumerable<string> AllProfileFiles()
    {
        foreach (string f in Directory.GetFiles(System.IO.Path.Combine(IccDir, "cases/profiles"), "*.icc"))
            yield return f;
        foreach (string f in Directory.GetFiles(VerificationAssets.Path("icc"), "*.icc"))
            if (!System.IO.Path.GetFileName(f).StartsWith("bad-", StringComparison.Ordinal))
                yield return f;
    }

    private static string Sig(byte[] b, int at) => System.Text.Encoding.Latin1.GetString(b, at, 4);

    private static (string Sig, int Offset, int Size)[] TagTable(byte[] b)
    {
        int n = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(128));
        var tags = new (string, int, int)[n];
        for (int i = 0; i < n; i++)
            tags[i] = (
                Sig(b, 132 + (i * 12)),
                (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(136 + (i * 12))),
                (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(140 + (i * 12)))
            );
        return tags;
    }

    // The description by the ICC specification's own rules, read with no code of the library.
    private static string? SpecDescription(byte[] b)
    {
        foreach ((string sig, int off, int size) in TagTable(b))
        {
            if (sig != "desc" || off + size > b.Length || size < 12)
                continue;
            string type = Sig(b, off);
            if (type == "desc")
            {
                int count = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(off + 8));
                if (count <= 0 || 12 + count > size)
                    return null;
                return System.Text.Encoding.Latin1.GetString(b, off + 12, count).TrimEnd('\0');
            }
            if (type == "mluc")
            {
                int n = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(off + 8));
                if (n <= 0 || 16 + (n * 12) > size)
                    return null;
                int pick = -1;
                for (int i = 0; i < n; i++)
                {
                    string lang = System.Text.Encoding.ASCII.GetString(b, off + 16 + (i * 12), 4);
                    if (lang == "enUS")
                    {
                        pick = i;
                        break;
                    }
                    if (lang.StartsWith("en", StringComparison.Ordinal) && pick < 0)
                        pick = i;
                }
                if (pick < 0)
                    pick = 0;
                int len = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(off + 16 + (pick * 12) + 4));
                int start = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(off + 16 + (pick * 12) + 8));
                return System.Text.Encoding.BigEndianUnicode.GetString(b, off + start, len).TrimEnd('\0');
            }
        }
        return null;
    }

    [Fact]
    public void a9_parse_reports_the_header_and_description_of_every_corpus_profile_and_covers_every_kind()
    {
        var versions = new HashSet<int>();
        var classes = new HashSet<ProfileClass>();
        var spaces = new HashSet<ColorSpaceClass>();
        var tableTypes = new HashSet<string>();
        bool matrixRgb = false;
        int parsed = 0;
        foreach (string file in AllProfileFiles())
        {
            byte[] b = CorpusBytes(file);
            string name = System.IO.Path.GetFileName(file);
            ColorProfile p;
            try
            {
                p = ColorProfile.Parse(b);
            }
            catch (FileFormatException e)
            {
                Assert.Fail($"{name}: a corpus profile must parse, got {e.GetType().Name}: {e.Message}");
                return;
            }
            parsed++;
            if (name.StartsWith("builtin-", StringComparison.Ordinal))
                continue;
            Assert.Equal(b[8], p.Version.Major);
            Assert.Equal(b[9] >> 4, p.Version.Minor);
            versions.Add(p.Version.Major);
            ProfileClass cls = Sig(b, 12) switch
            {
                "scnr" => ProfileClass.Input,
                "mntr" => ProfileClass.Display,
                "prtr" => ProfileClass.Output,
                "spac" => ProfileClass.ColorSpace,
                var other => throw new InvalidOperationException($"{name}: class {other}"),
            };
            Assert.Equal(cls, p.ProfileClass);
            classes.Add(cls);
            ColorSpaceClass space = Sig(b, 16) switch
            {
                "GRAY" => ColorSpaceClass.Gray,
                "RGB " => ColorSpaceClass.Rgb,
                "CMYK" => ColorSpaceClass.Cmyk,
                "Lab " => ColorSpaceClass.Lab,
                "XYZ " => ColorSpaceClass.Xyz,
                var other => throw new InvalidOperationException($"{name}: space {other}"),
            };
            Assert.Equal(space, p.ColorSpace);
            spaces.Add(space);
            Assert.Equal(Sig(b, 20) == "Lab " ? ColorSpaceClass.Lab : ColorSpaceClass.Xyz, p.ConnectionSpace);
            Assert.Equal((RenderingIntent)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(64)), p.HeaderIntent);
            string? description = SpecDescription(b);
            // A description with a character outside ASCII is folded to Latin-1 by the reader (pinned by the
            // reader's own tests), so only ASCII descriptions are compared here.
            if (description is not null && description.All(ch => ch < 128))
                Assert.Equal(description, p.Description);
            var tags = TagTable(b);
            foreach ((string sig, int off, int size) in tags)
            {
                if (
                    off + 4 > b.Length
                    || !(sig.StartsWith("A2B", StringComparison.Ordinal) || sig.StartsWith("B2A", StringComparison.Ordinal))
                )
                    continue;
                tableTypes.Add(Sig(b, off));
            }
            if (space == ColorSpaceClass.Rgb && p.IsMatrixShaper)
                matrixRgb = true;
            Assert.Equal(
                space == ColorSpaceClass.Rgb && tags.Any(t => t.Sig == "rXYZ") && tags.Any(t => t.Sig == "bXYZ"),
                p.IsMatrixShaper
            );
        }
        Assert.True(parsed >= 50, $"{parsed} profiles parsed");
        Assert.Equal([2, 4], versions.OrderBy(v => v));
        Assert.Superset(
            new HashSet<ProfileClass> { ProfileClass.Input, ProfileClass.Display, ProfileClass.Output, ProfileClass.ColorSpace },
            classes
        );
        Assert.Superset(
            new HashSet<ColorSpaceClass>
            {
                ColorSpaceClass.Gray,
                ColorSpaceClass.Rgb,
                ColorSpaceClass.Cmyk,
                ColorSpaceClass.Lab,
                ColorSpaceClass.Xyz,
            },
            spaces
        );
        Assert.Superset(new HashSet<string> { "mft1", "mft2", "mAB ", "mBA " }, tableTypes);
        Assert.True(matrixRgb);
    }

    // The assertions of the pre-epic IccProfileReader tests, with Read replaced by Parse.
    private static ColorProfile ReadFixture(string name) => ColorProfile.Parse(IccFixtures.Bytes(name));

    [Fact]
    public void a9_reader_tests_hold_with_parse_srgb_and_gamma_primaries()
    {
        var srgb = ReadFixture("srgb.icc");
        Assert.Equal(ColorSpaceClass.Rgb, srgb.ColorSpace);
        foreach (float encoded in new[] { 0f, 0.02f, 0.25f, 0.5f, 0.75f, 1f })
            Assert.True(Math.Abs(Srgb.Decode(encoded) - srgb.Trc.Red.ToLinear(encoded)) < 0.001f);

        foreach (
            (string name, double gamma) in new[] { ("gamma-1.8.icc", 1.8), ("gamma-2.2.icc", 2.2), ("v2-gamma-2.2.icc", 2.2) }
        )
        foreach (float x in new[] { 0.1f, 0.5f, 0.9f })
            Assert.True(Math.Abs(Math.Pow(x, gamma) - ReadFixture(name).Trc.Green.ToLinear(x)) < 0.001);

        var profile = ReadFixture("gamma-2.2.icc");
        foreach ((float r, float g, float b) in ((float, float, float)[])[(1, 0, 0), (0, 1, 0), (0, 0, 1)])
        {
            profile.RgbToXyz.Apply(r, g, b, out float ax, out float ay, out float az);
            Matrix3.SRgbToXyz.Apply(r, g, b, out float ex, out float ey, out float ez);
            Assert.True(Math.Abs(ax - ex) < 0.003f && Math.Abs(ay - ey) < 0.003f && Math.Abs(az - ez) < 0.003f);
        }
    }

    [Fact]
    public void a9_reader_tests_hold_with_parse_gray_uses_ktrc_and_has_no_matrix()
    {
        var gray = ReadFixture("gray.icc");
        Assert.Equal(ColorSpaceClass.Gray, gray.ColorSpace);
        Assert.False(gray.IsMatrixShaper);
        Assert.NotNull(gray.GrayTrc);
        Assert.Throws<InvalidOperationException>(() => gray.RgbToXyz);
        Assert.Throws<InvalidOperationException>(() => gray.Trc);
    }

    [Theory]
    [InlineData("desc-multilang-us.icc", "Profile US")]
    [InlineData("desc-multilang-gb.icc", "Profile GB")]
    [InlineData("desc-multilang-none.icc", "Profil")]
    [InlineData("desc-empty.icc", "")]
    [InlineData("v2-srgb.icc", "sRGB built-in")]
    public void a9_reader_tests_hold_with_parse_descriptions(string name, string expected) =>
        Assert.Equal(expected, ReadFixture(name).Description);

    [Fact]
    public void a9_reader_tests_hold_with_parse_id_and_non_ascii_description()
    {
        var a = ReadFixture("srgb.icc");
        var b = ColorProfile.Parse(IccFixtures.Bytes("srgb.icc"));
        var c = ReadFixture("gamma-2.2.icc");
        Assert.Equal(a.Id, b.Id);
        Assert.NotEqual(a.Id, c.Id);
        Assert.StartsWith("icc:", a.Id.Name);
        Assert.Equal("Café profil ?", ReadFixture("desc-non-ascii.icc").Description.Replace('�', 'é'));
    }

    [Theory]
    [InlineData("bad-truncated.icc")]
    [InlineData("bad-magic.icc")]
    public void a9_reader_tests_hold_with_parse_an_unreadable_header_is_malformed(string name) =>
        Assert.Throws<MalformedFileException>(() => ReadFixture(name));

    [Fact]
    public void a9_reader_tests_hold_with_parse_too_many_tags_is_the_limit_exception_and_empty_is_malformed()
    {
        Assert.Throws<ImageLimitExceededException>(() => ReadFixture("bad-too-many-tags.icc"));
        Assert.Throws<MalformedFileException>(() => ColorProfile.Parse(ReadOnlyMemory<byte>.Empty));
        Assert.Throws<UnsupportedFormatException>(() => ReadFixture("bad-colorant-past-end.icc"));
        Assert.Throws<UnsupportedFormatException>(() => ReadFixture("bad-colorspace.icc"));
        foreach (string name in new[] { "bad-trc-past-end.icc", "bad-trc-zero-size.icc", "bad-curve-count.icc" })
            Assert.Same(SrgbToneCurve.Instance, ReadFixture(name).Trc.Red);
    }

    private static byte[] PatchTag(string fixture, string tag, params (int At, uint Value)[] patches)
    {
        byte[] bytes = IccFixtures.Bytes(fixture);
        foreach ((string sig, int off, _) in TagTable(bytes))
        {
            if (sig != tag)
                continue;
            foreach ((int at, uint value) in patches)
                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(off + at), value);
            return bytes;
        }
        throw new InvalidOperationException($"{fixture} has no {tag} tag.");
    }

    [Theory]
    [InlineData(0xFFFFFFFFu, 0xFFFFFFFFu)]
    [InlineData(0x80000000u, 0x80000000u)]
    [InlineData(0xFFFFFFFFu, 12u)]
    [InlineData(2u, 0xFFFFFFFFu)]
    public void a9_reader_tests_hold_with_parse_hostile_multilocalised_descriptions(uint count, uint recordSize) =>
        Assert.Equal(
            "Embedded ICC profile",
            ColorProfile.Parse(PatchTag("desc-multilang-us.icc", "desc", (8, count), (12, recordSize))).Description
        );

    [Fact]
    public void a9_reader_tests_hold_with_parse_hostile_text_description_and_negative_exponent()
    {
        Assert.Equal("Embedded ICC profile", ColorProfile.Parse(PatchTag("v2-srgb.icc", "desc", (8, 0xFFFFFFFFu))).Description);
        var ex = Assert.Throws<MalformedFileException>(() =>
            ColorProfile.Parse(PatchTag("para-type1.icc", "gTRC", (8, 0u), (12, 0xFFFF0000u)))
        );
        Assert.Contains("non-finite", ex.Message, StringComparison.Ordinal);
    }

    private static void AssertCurve(string name, Func<double, double> expected, double tolerance)
    {
        ToneCurve curve = ReadFixture(name).Trc.Green;
        foreach (float x in new[] { 0.01f, 0.1f, 0.25f, 0.5f, 0.75f, 0.9f, 1f })
            Assert.True(
                Math.Abs(expected(x) - curve.ToLinear(x)) < tolerance,
                $"{name} at {x}: expected {expected(x)}, got {curve.ToLinear(x)}"
            );
    }

    [Fact]
    public void a9_reader_tests_hold_with_parse_every_curve_type()
    {
        AssertCurve("para-type1.icc", x => Math.Pow((0.95 * x) + 0.05, 2.2), 0.002);
        AssertCurve("para-type2.icc", x => Math.Pow((0.95 * x) + 0.05, 2.2) + 0.01, 0.002);
        AssertCurve("para-type3.icc", x => Srgb.Decode((float)x), 0.002);
        AssertCurve("para-type4.icc", x => x >= 0.04045 ? Srgb.Decode((float)x) : (x / 12.92) + 0.001, 0.0004);
        AssertCurve("table-256.icc", x => x * x, 0.002);
        AssertCurve("v2-srgb.icc", x => Srgb.Decode((float)x), 0.002);
    }

    // ---------------------------------------------------------------------------------------------------------
    // A10
    // ---------------------------------------------------------------------------------------------------------

    private static Type ExceptionType(string name) =>
        name switch
        {
            "MalformedFileException" => typeof(MalformedFileException),
            "UnsupportedFormatException" => typeof(UnsupportedFormatException),
            "ImageLimitExceededException" => typeof(ImageLimitExceededException),
            _ => throw new InvalidOperationException(name),
        };

    [Fact]
    public void a10_every_profile_of_the_malformed_list_fails_with_the_type_the_list_names()
    {
        var (_, _, _, malformed) = LoadIcc();
        Assert.True(malformed.Count >= 10);
        foreach ((string file, string exception) in malformed)
        {
            byte[] bytes = ProfileBytes(file);
            Exception? thrown = Record.Exception(() => ColorProfile.Parse(bytes));
            Assert.True(
                thrown is not null && thrown.GetType() == ExceptionType(exception),
                $"{file}: expected {exception}, got {thrown?.GetType().Name ?? "no exception"}"
            );
        }
    }

    [Fact]
    public void a10_unsupported_classes_versions_and_colour_spaces_fail_with_unsupported_format()
    {
        byte[] baseProfile = CorpusProfile("rgb-v2-gamma.icc");
        byte[] WithAscii(int at, string text)
        {
            byte[] c = (byte[])baseProfile.Clone();
            System.Text.Encoding.ASCII.GetBytes(text).CopyTo(c, at);
            return c;
        }
        foreach (string cls in new[] { "link", "abst", "nmcl" })
            Assert.Throws<UnsupportedFormatException>(() => ColorProfile.Parse(WithAscii(12, cls)));
        foreach (byte major in new byte[] { 0, 1, 3, 5, 9 })
        {
            byte[] c = (byte[])baseProfile.Clone();
            c[8] = major;
            Assert.Throws<UnsupportedFormatException>(() => ColorProfile.Parse(c));
        }
        foreach (string space in new[] { "YCbr", "HSV ", "HLS ", "Luv ", "3CLR", "5CLR", "CMY ", "Yxy ", "1CLR" })
            Assert.Throws<UnsupportedFormatException>(() => ColorProfile.Parse(WithAscii(16, space)));
    }

    [Fact]
    public void a10_limits_fail_with_the_limit_exception_before_anything_is_allocated_for_the_profile()
    {
        byte[] profile = CorpusProfile("rgb-lut16.icc"); // 177,888 bytes
        int tagCount = TagTable(profile).Length;
        Assert.True(tagCount >= 3);
        Parse(profile, new ColorProfileLimits { MaxProfileBytes = profile.Length - 1 });
        Parse(profile, new ColorProfileLimits { MaxProfileBytes = 100 });
        Parse(profile, new ColorProfileLimits { MaxTags = tagCount - 1 });
        // Within the limits it parses.
        Assert.NotNull(
            ColorProfile.Parse(profile, new ColorProfileLimits { MaxProfileBytes = profile.Length, MaxTags = tagCount })
        );

        // A tag count of four billion in a small profile: no table is sized from it.
        byte[] hostile = (byte[])CorpusProfile("rgb-v2-gamma.icc").Clone();
        BinaryPrimitives.WriteUInt32BigEndian(hostile.AsSpan(128), 0xFFFFFFF0u);
        Parse(hostile, null);

        static void Parse(byte[] bytes, ColorProfileLimits? limits)
        {
            Record.Exception(() => ColorProfile.Parse(bytes, limits ?? ColorProfileLimits.Default)); // warm up the paths
            long before = GC.GetAllocatedBytesForCurrentThread();
            Exception? e = Record.Exception(() => ColorProfile.Parse(bytes, limits));
            long used = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.IsType<ImageLimitExceededException>(e);
            Assert.True(used < 32 * 1024, $"{used} bytes allocated before the refusal");
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A11
    // ---------------------------------------------------------------------------------------------------------

    private static PixelFormat Wide(ColorSpaceClass space) =>
        space switch
        {
            ColorSpaceClass.Gray => Fmt(ColorModel.Gray, SampleType.UInt16),
            ColorSpaceClass.Cmyk => Fmt(ColorModel.Cmyk, SampleType.UInt16),
            ColorSpaceClass.Lab => Fmt(ColorModel.Lab, SampleType.UInt16),
            _ => Fmt(ColorModel.Rgb, SampleType.UInt16, AlphaMode.None, ChannelOrder.Rgb),
        };

    // Parse, then build both transforms with 16-bit formats and convert a few pixels. Returns the elapsed time and
    // the bytes this thread allocated, or throws what escaped.
    private static (TimeSpan Elapsed, long Allocated) ExerciseProfile(byte[] bytes)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        try
        {
            ColorProfile p = ColorProfile.Parse(bytes);
            PixelFormat device = Wide(p.ColorSpace);
            PixelFormat rgb = Wide(ColorSpaceClass.Rgb);
            byte[] pixels = new byte[device.BytesPerPixel(0) * 4];
            byte[] outRgb = new byte[rgb.BytesPerPixel(0) * 4];
            byte[] back = new byte[device.BytesPerPixel(0) * 4];
            foreach (RenderingIntent intent in new[] { RenderingIntent.Perceptual, RenderingIntent.RelativeColorimetric })
            {
                var options = new ColorConversionOptions { Intent = intent };
                try
                {
                    ColorTransform.Create(p, device, ColorProfile.SRgb, rgb, options).Transform(pixels, outRgb, 4);
                }
                catch (FileFormatException) { }
                try
                {
                    ColorTransform.Create(ColorProfile.SRgb, rgb, p, device, options).Transform(outRgb, back, 4);
                }
                catch (FileFormatException) { }
            }
        }
        catch (FileFormatException) { }
        clock.Stop();
        return (clock.Elapsed, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private const long FixedTableBytes = 8L * 1024 * 1024;

    [Fact]
    public void a11_every_truncation_of_every_small_corpus_profile_is_a_result_or_a_file_format_exception()
    {
        var profiles = AllProfileFiles()
            .Where(f => !System.IO.Path.GetFileName(f).StartsWith("builtin-", StringComparison.Ordinal))
            .Select(f => (Name: System.IO.Path.GetFileName(f), Bytes: CorpusBytes(f)))
            .Where(p => p.Bytes.Length <= 65536)
            .ToList();
        Assert.True(profiles.Count >= 25);
        long calls = 0;
        long worstTicks = 0;
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        foreach ((string name, byte[] full) in profiles)
        {
            Parallel.For(
                0,
                full.Length,
                new ParallelOptions { MaxDegreeOfParallelism = 4 },
                length =>
                {
                    byte[] cut = full.AsSpan(0, length).ToArray();
                    try
                    {
                        (TimeSpan elapsed, long allocated) = ExerciseProfile(cut);
                        Interlocked.Increment(ref calls);
                        long ticks = elapsed.Ticks;
                        long seen;
                        while (ticks > (seen = Interlocked.Read(ref worstTicks)))
                            Interlocked.CompareExchange(ref worstTicks, ticks, seen);
                        if (elapsed > TimeSpan.FromSeconds(10))
                            failures.Add($"{name} cut to {length}: {elapsed.TotalSeconds:F1} s");
                        if (allocated > (4L * length) + FixedTableBytes)
                            failures.Add($"{name} cut to {length}: allocated {allocated}");
                    }
                    catch (Exception e)
                    {
                        failures.Add($"{name} cut to {length}: {e.GetType().Name}: {e.Message}");
                    }
                }
            );
        }
        Assert.True(calls > 50_000, $"{calls} truncations");
        Assert.True(failures.IsEmpty, string.Join("\n", failures.Take(20)) + $"\n{failures.Count} failures of {calls}");
    }

    [Theory]
    [InlineData("rgb-v2-gamma.icc")]
    [InlineData("compact-cgats001-v2-micro.icc")]
    public void a11_every_single_byte_corruption_of_the_first_512_bytes_is_a_result_or_a_file_format_exception(string file)
    {
        byte[] full = CorpusProfile(file);
        int span = Math.Min(512, full.Length);
        long calls = 0;
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(
            0,
            span,
            new ParallelOptions { MaxDegreeOfParallelism = 4 },
            at =>
            {
                for (int value = 0; value < 256; value++)
                {
                    if (value == full[at])
                        continue;
                    byte[] corrupted = (byte[])full.Clone();
                    corrupted[at] = (byte)value;
                    try
                    {
                        (TimeSpan elapsed, long allocated) = ExerciseProfile(corrupted);
                        Interlocked.Increment(ref calls);
                        if (elapsed > TimeSpan.FromSeconds(10))
                            failures.Add($"{file} byte {at}={value}: {elapsed.TotalSeconds:F1} s");
                        if (allocated > (4L * full.Length) + FixedTableBytes)
                            failures.Add($"{file} byte {at}={value}: allocated {allocated}");
                    }
                    catch (Exception e)
                    {
                        failures.Add($"{file} byte {at}={value}: {e.GetType().Name}: {e.Message}");
                    }
                }
            }
        );
        Assert.True(calls >= span * 255L - 255, $"{calls} corruptions");
        Assert.True(failures.IsEmpty, string.Join("\n", failures.Take(20)) + $"\n{failures.Count} failures of {calls}");
    }

    // ---------------------------------------------------------------------------------------------------------
    // A12, A13, A15 (the corpus)
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a12_the_corpus_states_the_specs_tolerances_and_classes()
    {
        var (_, _, tol, _) = LoadIcc();
        Assert.Equal(32, tol.GetProperty("precise").GetProperty("u16").GetDouble());
        Assert.Equal(0.0005, tol.GetProperty("precise").GetProperty("f32").GetDouble());
        Assert.Equal(1, tol.GetProperty("matrix").GetProperty("u8").GetDouble());
        Assert.Equal(257, tol.GetProperty("matrix").GetProperty("u16").GetDouble());
        Assert.Equal(2, tol.GetProperty("fast8").GetProperty("u8").GetDouble());
        Assert.Equal(14, tol.GetProperty("fast8:tableTarget").GetProperty("u8").GetDouble());
        Assert.Equal(4, tol.GetProperty("fast8:labSource").GetProperty("u8").GetDouble());
        Assert.Equal(7, tol.GetProperty("fast8:tableSource").GetProperty("u8").GetDouble());
        Assert.Equal(4, tol.GetProperty("fast8:absoluteWhitePoint").GetProperty("u8").GetDouble());
    }

    private static double ToleranceFor(string row, PixelFormat f)
    {
        // The spec's own figures, not the corpus's.
        return (row, f.SampleType) switch
        {
            ("precise", SampleType.UInt16) => 32,
            ("precise", SampleType.Float32) => 0.0005,
            ("matrix", SampleType.UInt8) => 1,
            ("matrix", SampleType.UInt16) => 257,
            ("fast8", SampleType.UInt8) => 2,
            ("fast8:tableTarget", SampleType.UInt8) => 14,
            ("fast8:labSource", SampleType.UInt8) => 4,
            ("fast8:tableSource", SampleType.UInt8) => 7,
            ("fast8:absoluteWhitePoint", SampleType.UInt8) => 4,
            _ => throw new InvalidOperationException($"{row} {f}"),
        };
    }

    private static string ClassOf(ColorProfile source, ColorProfile target, RenderingIntent intent)
    {
        bool Table(ColorProfile p) => p.ColorSpace != ColorSpaceClass.Gray && !p.IsMatrixShaper;
        if (Table(target))
            return "tableTarget";
        if (source.ColorSpace == ColorSpaceClass.Lab)
            return "labSource";
        if (Table(source))
            return "tableSource";
        return intent == RenderingIntent.AbsoluteColorimetric ? "absoluteWhitePoint?" : "";
    }

    private static (double Worst, string? Problem) RunIccCase(IccCase c, Dictionary<string, ColorProfile> profiles)
    {
        ColorProfile source = profiles[c.Source];
        ColorProfile target = profiles[c.Target];
        PixelFormat sf = TokenFormat(c.SourceFormat);
        PixelFormat tf = TokenFormat(c.TargetFormat);
        var options = new ColorConversionOptions { Intent = c.Intent, BlackPointCompensation = c.Bpc };
        ColorTransform t = ColorTransform.Create(source, sf, target, tf, options);
        string expectedPath = c.Path switch
        {
            "matrix" => "Matrix",
            "fast8" => "Fast8",
            _ => "Precise",
        };
        if (t.Path.ToString() != expectedPath)
            return (0, $"{c.Id}: the case names the {expectedPath} path, the transform took {t.Path}");

        byte[] input = SamplesAs(c.Samples, sf);
        int count = input.Length / sf.BytesPerPixel(0);
        byte[] output = new byte[count * tf.BytesPerPixel(0)];
        t.Transform(input, output, count);

        byte[] raw = CorpusBytes(System.IO.Path.Combine(IccDir, c.Expected));
        double worst = 0;
        if (tf.SampleType == SampleType.Float32)
        {
            var got = MemoryMarshal.Cast<byte, float>(output);
            var exp = MemoryMarshal.Cast<byte, float>(raw);
            if (got.Length != exp.Length)
                return (0, $"{c.Id}: {got.Length} samples, expected {exp.Length}");
            for (int i = 0; i < got.Length; i++)
                worst = Math.Max(worst, Math.Abs(got[i] - exp[i]));
        }
        else
        {
            var exp = MemoryMarshal.Cast<byte, ushort>(raw);
            if (output.Length / (tf.SampleType == SampleType.UInt8 ? 1 : 2) != exp.Length)
                return (0, $"{c.Id}: size {output.Length}, expected {exp.Length} samples");
            if (tf.SampleType == SampleType.UInt8)
            {
                for (int i = 0; i < exp.Length; i++)
                    worst = Math.Max(worst, Math.Abs(output[i] - ((exp[i] + 128) / 257)));
            }
            else
            {
                var got = MemoryMarshal.Cast<byte, ushort>(output);
                for (int i = 0; i < exp.Length; i++)
                    worst = Math.Max(worst, Math.Abs(got[i] - exp[i]));
            }
        }
        double limit = ToleranceFor(ToleranceRow(c), tf);
        return (worst, worst > limit ? $"{c.Id}: max error {worst} over {limit}" : null);
    }

    private static Dictionary<string, ColorProfile> LoadProfiles(IEnumerable<IccCase> cases)
    {
        var profiles = new Dictionary<string, ColorProfile>();
        foreach (string file in cases.SelectMany(c => new[] { c.Source, c.Target }).Distinct())
            profiles[file] = ColorProfile.Parse(ProfileBytes(file));
        return profiles;
    }

    private static List<string> RunIccCorpus(Func<IccCase, bool> filter, out int ran)
    {
        var (cases, excluded, _, _) = LoadIcc();
        var selected = cases.Where(c => !excluded.Contains(c.Id) && filter(c)).ToList();
        var profiles = LoadProfiles(selected);
        var problems = new System.Collections.Concurrent.ConcurrentBag<string>();
        int done = 0;
        Parallel.ForEach(
            selected,
            new ParallelOptions { MaxDegreeOfParallelism = 4 },
            c =>
            {
                try
                {
                    (_, string? problem) = RunIccCase(c, profiles);
                    if (problem is not null)
                        problems.Add(problem);
                }
                catch (Exception e)
                {
                    problems.Add($"{c.Id}: {e.GetType().Name}: {e.Message}");
                }
                Interlocked.Increment(ref done);
            }
        );
        ran = done;
        return [.. problems.OrderBy(p => p, StringComparer.Ordinal)];
    }

    [Fact]
    public void a12_every_precise_and_matrix_case_of_the_icc_corpus_is_within_its_tolerance()
    {
        List<string> problems = RunIccCorpus(c => c.Path != "fast8", out int ran);
        Assert.True(ran >= 400, $"{ran} cases ran");
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(25)) + $"\n{problems.Count} of {ran} cases failed");
    }

    [Fact]
    public void a12_every_fast_8_bit_case_of_the_icc_corpus_is_within_its_tolerance_or_class_bound()
    {
        List<string> problems = RunIccCorpus(c => c.Path == "fast8", out int ran);
        Assert.True(ran >= 200, $"{ran} cases ran");
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(25)) + $"\n{problems.Count} of {ran} cases failed");
    }

    [Fact]
    public void a12_each_fast_8_bit_case_is_in_the_class_its_profiles_name()
    {
        var (cases, _, _, _) = LoadIcc();
        var profiles = LoadProfiles(cases);
        foreach (IccCase c in cases.Where(c => c.Path == "fast8"))
        {
            string rule = ClassOf(profiles[c.Source], profiles[c.Target], c.Intent);
            if (rule == "")
                Assert.True(c.Class is null, $"{c.Id}: plain two-level case labelled {c.Class}");
            else if (rule == "absoluteWhitePoint?")
                Assert.True(c.Class is null or "absoluteWhitePoint", $"{c.Id}: {c.Class}");
            else
                Assert.True(c.Class == rule, $"{c.Id}: profiles name {rule}, case says {c.Class}");
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A13
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a13_default_options_are_relative_colorimetric_with_black_point_compensation()
    {
        var defaults = new ColorConversionOptions();
        Assert.Equal(RenderingIntent.RelativeColorimetric, defaults.Intent);
        Assert.True(defaults.BlackPointCompensation);

        ColorProfile cmyk = Corpus("cmyk-lut16.icc");
        ColorProfile srgb = ColorProfile.SRgb;
        PixelFormat cf = Fmt(ColorModel.Cmyk, SampleType.UInt16);
        PixelFormat rf = Fmt(ColorModel.Rgb, SampleType.UInt16, AlphaMode.None, ChannelOrder.Rgb);
        byte[] pixels = SamplesAs("cases/samples/cmyk-slice.u16", cf);
        int n = pixels.Length / 8;
        byte[] Run(ColorConversionOptions? o)
        {
            byte[] result = new byte[n * 6];
            ColorTransform.Create(cmyk, cf, srgb, rf, o).Transform(pixels, result, n);
            return result;
        }
        byte[] viaNull = Run(null);
        Assert.Equal(viaNull, Run(new ColorConversionOptions()));
        Assert.Equal(
            viaNull,
            Run(new ColorConversionOptions { Intent = RenderingIntent.RelativeColorimetric, BlackPointCompensation = true })
        );
        Assert.NotEqual(viaNull, Run(new ColorConversionOptions { BlackPointCompensation = false }));
        Assert.NotEqual(viaNull, Run(new ColorConversionOptions { Intent = RenderingIntent.Perceptual }));
        Assert.NotEqual(viaNull, Run(new ColorConversionOptions { Intent = RenderingIntent.AbsoluteColorimetric }));
    }

    [Fact]
    public void a13_the_corpus_holds_every_intent_with_compensation_on_and_off()
    {
        var (cases, _, _, _) = LoadIcc();
        foreach (RenderingIntent intent in Enum.GetValues<RenderingIntent>())
        foreach (bool bpc in new[] { false, true })
            Assert.True(cases.Count(c => c.Intent == intent && c.Bpc == bpc && c.Path != "matrix") >= 5, $"{intent} bpc={bpc}");
    }

    // ---------------------------------------------------------------------------------------------------------
    // A15
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a15_rgb_to_cmyk_cmyk_to_rgb_and_rgb_to_gray_are_in_the_corpus_and_run_through_a_table_and_a_gray_profile()
    {
        var (cases, excluded, _, _) = LoadIcc();
        bool Has(string sf, string tf, Func<ColorProfile, ColorProfile, bool> profiles)
        {
            var map = LoadProfiles(cases);
            return cases.Any(c =>
                !excluded.Contains(c.Id)
                && c.SourceFormat.StartsWith(sf, StringComparison.Ordinal)
                && c.TargetFormat.StartsWith(tf, StringComparison.Ordinal)
                && profiles(map[c.Source], map[c.Target])
            );
        }
        Assert.True(Has("rgb", "cmyk", (s, t) => !t.IsMatrixShaper && t.ColorSpace == ColorSpaceClass.Cmyk));
        Assert.True(Has("cmyk", "rgb", (s, t) => s.ColorSpace == ColorSpaceClass.Cmyk));
        Assert.True(Has("rgb", "gray", (s, t) => t.ColorSpace == ColorSpaceClass.Gray));
        // The cases themselves run (and are held to their tolerances) in the a12 tests above; here the cmyk and gray
        // ones are run alone so a failure names this statement.
        List<string> problems = RunIccCorpus(
            c =>
                c.TargetFormat.StartsWith("cmyk", StringComparison.Ordinal)
                || c.SourceFormat.StartsWith("cmyk", StringComparison.Ordinal)
                || c.TargetFormat.StartsWith("gray", StringComparison.Ordinal),
            out int ran
        );
        Assert.True(ran >= 100, $"{ran}");
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(20)));
    }

    [Fact]
    public void a15_a_profile_with_no_path_for_a_side_throws_unsupported_and_can_be_source_and_target_predict_it()
    {
        // The corpus's table-based input-class profiles hold an A2B table but no B2A one, so they cannot be a target.
        PixelFormat Rgb16 = Wide(ColorSpaceClass.Rgb);
        int seen = 0;
        foreach (
            string file in AllProfileFiles()
                .Where(f => !System.IO.Path.GetFileName(f).StartsWith("builtin-", StringComparison.Ordinal))
        )
        {
            ColorProfile p;
            try
            {
                p = ColorProfile.Parse(CorpusBytes(file));
            }
            catch (FileFormatException)
            {
                continue;
            }
            PixelFormat device = Wide(p.ColorSpace);
            foreach (RenderingIntent intent in Enum.GetValues<RenderingIntent>())
            {
                var options = new ColorConversionOptions { Intent = intent };
                bool asSource =
                    Record.Exception(() => ColorTransform.Create(p, device, ColorProfile.SRgb, Rgb16, options)) is null;
                bool asTarget =
                    Record.Exception(() => ColorTransform.Create(ColorProfile.SRgb, Rgb16, p, device, options)) is null;
                Assert.Equal(p.CanBeSource(intent), asSource);
                Assert.Equal(p.CanBeTarget(intent), asTarget);
                if (!asTarget)
                {
                    seen++;
                    Assert.IsType<UnsupportedFormatException>(
                        Record.Exception(() => ColorTransform.Create(ColorProfile.SRgb, Rgb16, p, device, options))
                    );
                }
                if (!asSource)
                    Assert.IsType<UnsupportedFormatException>(
                        Record.Exception(() => ColorTransform.Create(p, device, ColorProfile.SRgb, Rgb16, options))
                    );
            }
        }
        Assert.True(seen > 0, "the corpus holds a profile that cannot be a target");
    }

    // ---------------------------------------------------------------------------------------------------------
    // A14
    // ---------------------------------------------------------------------------------------------------------

    private static readonly SampleType[] AllSampleTypes =
    [
        SampleType.UInt8,
        SampleType.UInt16,
        SampleType.Float16,
        SampleType.Float32,
    ];

    private static ColorProfile ProfileOf(ColorModel model) =>
        model switch
        {
            ColorModel.Gray => Corpus("gray-v4.icc"),
            ColorModel.Cmyk => Corpus("cmyk-lut8.icc"),
            ColorModel.Lab => ColorProfile.LabD50,
            _ => ColorProfile.AdobeRgbCompatible,
        };

    private static IEnumerable<PixelFormat> FormatsOfModel(ColorModel model, SampleType type)
    {
        foreach (AlphaMode a in new[] { AlphaMode.None, AlphaMode.Straight, AlphaMode.Premultiplied })
            switch (model)
            {
                case ColorModel.Gray:
                    yield return Fmt(ColorModel.Gray, type, a);
                    break;
                case ColorModel.Rgb:
                    foreach (ChannelOrder o in new[] { ChannelOrder.Rgb, ChannelOrder.Bgr })
                    {
                        yield return Fmt(ColorModel.Rgb, type, a, o);
                        if (a != AlphaMode.None)
                            yield return Fmt(ColorModel.Rgb, type, a, o, alphaFirst: true);
                    }
                    break;
                case ColorModel.Cmyk:
                    yield return Fmt(ColorModel.Cmyk, type, a);
                    yield return Fmt(ColorModel.Cmyk, type, a, inverted: true);
                    break;
                default:
                    yield return Fmt(ColorModel.Lab, type, a);
                    break;
            }
    }

    // The logical value of every colour component of a pixel, in natural units (0..1; Lab as L, a, b), and its alpha.
    private static (double[] Colour, double Alpha) Logical(PixelFormat f, byte[] pixel)
    {
        int sb = SampleBytes(f.SampleType);
        double Raw(int ch)
        {
            ReadOnlySpan<byte> s = pixel.AsSpan(ch * sb, sb);
            return f.SampleType switch
            {
                SampleType.UInt8 => s[0],
                SampleType.UInt16 => MemoryMarshal.Read<ushort>(s),
                SampleType.Float16 => (double)MemoryMarshal.Read<Half>(s),
                _ => MemoryMarshal.Read<float>(s),
            };
        }
        double Unit(int ch) =>
            f.SampleType switch
            {
                SampleType.UInt8 => Raw(ch) / 255,
                SampleType.UInt16 => Raw(ch) / 65535,
                _ => Raw(ch),
            };
        bool hasAlpha = f.AlphaMode != AlphaMode.None;
        int first = f.AlphaFirst ? 1 : 0;
        double alpha = hasAlpha ? Unit(f.AlphaFirst ? 0 : f.ChannelCount - 1) : 1;
        switch (f.ColorModel)
        {
            case ColorModel.Gray:
                return ([Unit(0)], alpha);
            case ColorModel.Rgb:
                double c0 = Unit(first),
                    c1 = Unit(first + 1),
                    c2 = Unit(first + 2);
                return (f.ChannelOrder == ChannelOrder.Bgr ? [c2, c1, c0] : [c0, c1, c2], alpha);
            case ColorModel.Cmyk:
                double[] ink = [Unit(0), Unit(1), Unit(2), Unit(3)];
                return (f.Inverted ? [.. ink.Select(v => 1 - v)] : ink, alpha);
            default:
                if (f.SampleType == SampleType.UInt8)
                    return ([Raw(0) * 100 / 255, Raw(1) - 128, Raw(2) - 128], alpha);
                if (f.SampleType == SampleType.UInt16)
                    return ([Raw(0) * 100 / 65535, (Raw(1) / 257) - 128, (Raw(2) / 257) - 128], alpha);
                return ([Raw(0), Raw(1), Raw(2)], alpha);
        }
    }

    // Writes one pixel from logical values.
    private static byte[] Encode(PixelFormat f, double[] colour, double alpha)
    {
        int sb = SampleBytes(f.SampleType);
        byte[] pixel = new byte[f.ChannelCount * sb];
        void Put(int ch, double unitOrNatural, double max)
        {
            Span<byte> s = pixel.AsSpan(ch * sb, sb);
            switch (f.SampleType)
            {
                case SampleType.UInt8:
                    s[0] = (byte)Math.Round(unitOrNatural * max);
                    break;
                case SampleType.UInt16:
                    MemoryMarshal.Write(s, (ushort)Math.Round(unitOrNatural * max));
                    break;
                case SampleType.Float16:
                    MemoryMarshal.Write(s, (Half)unitOrNatural);
                    break;
                default:
                    MemoryMarshal.Write(s, (float)unitOrNatural);
                    break;
            }
        }
        double top = f.SampleType == SampleType.UInt8 ? 255 : 65535;
        int first = f.AlphaFirst ? 1 : 0;
        switch (f.ColorModel)
        {
            case ColorModel.Gray:
                Put(0, colour[0], top);
                break;
            case ColorModel.Rgb:
                for (int i = 0; i < 3; i++)
                    Put(first + i, f.ChannelOrder == ChannelOrder.Bgr ? colour[2 - i] : colour[i], top);
                break;
            case ColorModel.Cmyk:
                for (int i = 0; i < 4; i++)
                    Put(i, f.Inverted ? 1 - colour[i] : colour[i], top);
                break;
            default:
                if (f.SampleType == SampleType.Float16 || f.SampleType == SampleType.Float32)
                {
                    for (int i = 0; i < 3; i++)
                        Put(i, colour[i], 1);
                }
                else
                {
                    double lScale = top / 100;
                    Put(0, colour[0], lScale);
                    double ab = f.SampleType == SampleType.UInt8 ? 1 : 257;
                    Put(1, colour[1] + 128, ab);
                    Put(2, colour[2] + 128, ab);
                }
                break;
        }
        if (f.AlphaMode != AlphaMode.None)
            Put(f.AlphaFirst ? 0 : f.ChannelCount - 1, alpha, top);
        return pixel;
    }

    private static double[] TestColour(ColorModel model) =>
        model switch
        {
            ColorModel.Gray => [0.4],
            ColorModel.Rgb => [0.8, 0.4, 0.2],
            ColorModel.Cmyk => [0.2, 0.4, 0.6, 0.2],
            _ => [50.196078, 20, -30],
        };

    private static double Tolerance(ColorModel model, SampleType a, SampleType b)
    {
        bool half = a == SampleType.Float16 || b == SampleType.Float16;
        bool eight = a == SampleType.UInt8 || b == SampleType.UInt8;
        double unit =
            half ? 0.004
            : eight ? 0.008
            : 0.001;
        return model == ColorModel.Lab ? unit * 120 : unit;
    }

    [Fact]
    public void a14_every_interleaved_format_converts_to_and_from_every_model_with_the_same_colour()
    {
        ColorModel[] models = [ColorModel.Gray, ColorModel.Rgb, ColorModel.Cmyk, ColorModel.Lab];
        int formats = 0;
        foreach (ColorModel model in models)
        {
            ColorProfile device = ProfileOf(model);
            double[] colour = TestColour(model);
            PixelFormat rgbRef = Fmt(ColorModel.Rgb, SampleType.Float32, AlphaMode.None, ChannelOrder.Rgb);
            PixelFormat modelRef = Fmt(model, SampleType.Float32);
            // The reference: the colour in the model's float format to float sRGB, and the reverse.
            byte[] refIn = Encode(modelRef, colour, 1);
            byte[] refOut = new byte[12];
            ColorTransform.Create(device, modelRef, ColorProfile.SRgb, rgbRef).Transform(refIn, refOut, 1);
            double[] expectedRgb = Logical(rgbRef, refOut).Colour;

            double[] srgbColour = [0.55, 0.35, 0.8];
            byte[] refSrc = Encode(rgbRef, srgbColour, 1);
            byte[] refDev = new byte[modelRef.BytesPerPixel(0)];
            ColorTransform.Create(ColorProfile.SRgb, rgbRef, device, modelRef).Transform(refSrc, refDev, 1);
            double[] expectedDevice = Logical(modelRef, refDev).Colour;

            foreach (SampleType type in AllSampleTypes)
            foreach (PixelFormat f in FormatsOfModel(model, type))
            {
                formats++;
                // Source side: this format to float sRGB, opaque.
                byte[] px = Encode(f, colour, 1);
                byte[] outRgb = new byte[12];
                ColorTransform.Create(device, f, ColorProfile.SRgb, rgbRef).Transform(px, outRgb, 1);
                double[] got = Logical(rgbRef, outRgb).Colour;
                double tol = Tolerance(model, type, SampleType.Float32) * (model == ColorModel.Cmyk ? 3 : 1);
                for (int i = 0; i < 3; i++)
                    Assert.True(
                        Math.Abs(got[i] - expectedRgb[i]) <= tol + (model == ColorModel.Lab ? 0.01 : 0),
                        $"{f} as source: component {i} is {got[i]}, expected {expectedRgb[i]}"
                    );

                // Target side: float sRGB to this format, then read back.
                byte[] dev = new byte[f.BytesPerPixel(0)];
                ColorTransform.Create(ColorProfile.SRgb, rgbRef, device, f).Transform(refSrc, dev, 1);
                (double[] colourBack, double alphaBack) = Logical(f, dev);
                for (int i = 0; i < colourBack.Length; i++)
                    Assert.True(
                        Math.Abs(colourBack[i] - expectedDevice[i])
                            <= tol * (model == ColorModel.Lab ? 1 : 1) + (model == ColorModel.Cmyk ? 0.02 : 0),
                        $"{f} as target: component {i} is {colourBack[i]}, expected {expectedDevice[i]}"
                    );
                // A source without alpha gives the maximum.
                if (f.AlphaMode != AlphaMode.None)
                    Assert.True(Math.Abs(alphaBack - 1) < 1e-3, $"{f}: alpha {alphaBack}");
            }
        }
        Assert.True(formats >= 4 * 20, $"{formats} formats");
    }

    [Fact]
    public void a14_alpha_is_carried_as_the_formats_say()
    {
        ColorProfile adobe = ColorProfile.AdobeRgbCompatible;
        PixelFormat plain = PixelFormat.Rgba16;
        PixelFormat premult16 = Fmt(ColorModel.Rgb, SampleType.UInt16, AlphaMode.Premultiplied, ChannelOrder.Rgb);
        PixelFormat premult8 = Fmt(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Rgb);
        PixelFormat opaque = PixelFormat.Rgb16;
        double[] colour = [0.8, 0.4, 0.2];

        // Straight 8-bit source, alpha 128: the target's alpha is the source's scaled to its depth.
        byte[] straight = Encode(PixelFormat.Rgba8, colour, 128.0 / 255);
        byte[] opaqueIn = Encode(PixelFormat.Rgb8, colour, 1);
        byte[] reference = new byte[6];
        ColorTransform.Create(adobe, PixelFormat.Rgb8, ColorProfile.SRgb, opaque).Transform(opaqueIn, reference, 1);
        double[] refColour = Logical(opaque, reference).Colour;

        byte[] toStraight = new byte[8];
        ColorTransform.Create(adobe, PixelFormat.Rgba8, ColorProfile.SRgb, plain).Transform(straight, toStraight, 1);
        (double[] c1, double a1) = Logical(plain, toStraight);
        Assert.Equal(128 * 257, (int)Math.Round(a1 * 65535));
        for (int i = 0; i < 3; i++)
            Assert.True(Math.Abs(c1[i] - refColour[i]) < 0.002, $"straight to straight: {c1[i]} vs {refColour[i]}");

        // Straight to premultiplied: the colour is multiplied by the alpha after the conversion.
        byte[] toPremult = new byte[8];
        ColorTransform.Create(adobe, PixelFormat.Rgba8, ColorProfile.SRgb, premult16).Transform(straight, toPremult, 1);
        (double[] c2, double a2) = Logical(premult16, toPremult);
        Assert.Equal(128 * 257, (int)Math.Round(a2 * 65535));
        for (int i = 0; i < 3; i++)
            Assert.True(
                Math.Abs(c2[i] - (refColour[i] * 128.0 / 255)) < 0.002,
                $"straight to premultiplied: {c2[i]} vs {refColour[i] * 128 / 255}"
            );

        // Premultiplied source: the colour is divided by the alpha before the conversion.
        byte[] premultIn = Encode(premult8, [colour[0] * 128 / 255, colour[1] * 128 / 255, colour[2] * 128 / 255], 128.0 / 255);
        byte[] fromPremult = new byte[8];
        ColorTransform.Create(adobe, premult8, ColorProfile.SRgb, plain).Transform(premultIn, fromPremult, 1);
        (double[] c3, double a3) = Logical(plain, fromPremult);
        Assert.Equal(128 * 257, (int)Math.Round(a3 * 65535));
        for (int i = 0; i < 3; i++)
            Assert.True(Math.Abs(c3[i] - refColour[i]) < 0.01, $"premultiplied to straight: {c3[i]} vs {refColour[i]}");

        // A pixel of alpha 0 has colour 0 after a premultiplied source.
        byte[] zero = new byte[4];
        byte[] zeroOut = new byte[8];
        ColorTransform.Create(adobe, premult8, ColorProfile.SRgb, plain).Transform(zero, zeroOut, 1);
        Assert.Equal(new byte[8], zeroOut);

        // No alpha in: the maximum out. No alpha out: the channels are the colour alone.
        byte[] toAlpha = new byte[8];
        ColorTransform.Create(adobe, PixelFormat.Rgb8, ColorProfile.SRgb, plain).Transform(opaqueIn, toAlpha, 1);
        Assert.Equal(65535, (int)Math.Round(Logical(plain, toAlpha).Alpha * 65535));
        byte[] dropped = new byte[6];
        ColorTransform.Create(adobe, PixelFormat.Rgba8, ColorProfile.SRgb, opaque).Transform(straight, dropped, 1);
        for (int i = 0; i < 3; i++)
            Assert.True(Math.Abs(Logical(opaque, dropped).Colour[i] - refColour[i]) < 0.002);
    }

    [Fact]
    public void a14_a_format_whose_colour_model_does_not_match_its_profile_throws_argument_exception_naming_both()
    {
        var rgb = ColorProfile.SRgb;
        var gray = Corpus("gray-v4.icc");
        var lab = ColorProfile.LabD50;
        var cmyk = Corpus("cmyk-lut8.icc");
        var cases = new (ColorProfile Profile, PixelFormat Format, string FormatWord, string ProfileWord)[]
        {
            (rgb, PixelFormat.Cmyk8, "Cmyk", "Rgb"),
            (rgb, PixelFormat.Gray8, "Gray", "Rgb"),
            (rgb, Fmt(ColorModel.Lab, SampleType.UInt8), "Lab", "Rgb"),
            (gray, PixelFormat.Rgb8, "Rgb", "Gray"),
            (lab, PixelFormat.Rgb8, "Rgb", "Lab"),
            (cmyk, PixelFormat.Rgba8, "Rgba8", "Cmyk"),
        };
        foreach ((ColorProfile profile, PixelFormat format, string formatWord, string profileWord) in cases)
        {
            ColorProfile other = profile.ColorSpace == ColorSpaceClass.Rgb ? gray : rgb;
            PixelFormat otherFormat = profile.ColorSpace == ColorSpaceClass.Rgb ? PixelFormat.Gray8 : PixelFormat.Rgb8;
            ArgumentException asSource = Assert.Throws<ArgumentException>(() =>
                ColorTransform.Create(profile, format, other, otherFormat)
            );
            ArgumentException asTarget = Assert.Throws<ArgumentException>(() =>
                ColorTransform.Create(other, otherFormat, profile, format)
            );
            foreach (ArgumentException e in new[] { asSource, asTarget })
            {
                Assert.Contains(formatWord, e.Message, StringComparison.OrdinalIgnoreCase);
                Assert.Contains(profileWord, e.Message, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A16
    // ---------------------------------------------------------------------------------------------------------

    private static byte[] JpegFile(string name) => CorpusBytes(VerificationAssets.Path("conformance/jpeg/cases/" + name));

    private static void AssertSameBuffer(PixelBuffer expected, PixelBuffer actual, string what)
    {
        Assert.Equal(expected.Format, actual.Format);
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        Assert.True(Bytes(expected).AsSpan().SequenceEqual(Bytes(actual)), $"{what}: pixels differ");
    }

    [Theory]
    [InlineData("photo-huff-base-420-q90.jpg", "compact-adobe-compat-v2.icc")]
    [InlineData("photo-huff-base-420-q90.jpg", "builtin-adobe-rgb.icc")]
    [InlineData("synthetic-huff-base-cmyk-app14-q90.jpg", "cmyk-lut8.icc")]
    [InlineData("synthetic-huff-base-ycck-app14-q90.jpg", "cmyk-lutab.icc")]
    [InlineData("synthetic-huff-base-cmyk-noapp14-q90.jpg", "cmyk-lut16.icc")]
    public void a16_decode_to_profile_gives_the_pixels_colour_transform_gives_for_the_plain_decode(
        string jpeg,
        string profileFile
    )
    {
        byte[] icc = CorpusProfile(profileFile);
        byte[] file = JpegIccFixture.WithProfile(JpegFile(jpeg), icc);
        CodecRegistry registry = CodecRegistry.CreateDefault();
        IByteSource source = ByteSource.FromMemory(file);

        using PixelBuffer plain = registry.DecodeToBuffer(source);
        Assert.Equal(icc, plain.IccProfile);
        ColorProfile embedded = ColorProfile.Parse(icc);
        PixelFormat targetFormat = Fmt(ColorModel.Rgb, plain.Format.SampleType, AlphaMode.None, ChannelOrder.Rgb);
        using PixelBuffer expected = PixelBuffer.Allocate(plain.Width, plain.Height, targetFormat);
        ColorTransform transform = ColorTransform.Create(embedded, plain.Format, ColorProfile.SRgb, targetFormat);
        for (int y = 0; y < plain.Height; y++)
            transform.Transform(plain.GetRow(0, y), expected.GetRow(0, y), plain.Width);

        using PixelBuffer viaDecode = registry.DecodeToProfile(source, ColorProfile.SRgb, out ColorConversionOutcome outcome);
        Assert.Equal(ColorConversionOutcome.Converted, outcome);
        Assert.Null(viaDecode.IccProfile);
        AssertSameBuffer(expected, viaDecode, "DecodeToProfile");

        using PixelBuffer viaConvert = ColorConverter.Convert(
            plain,
            ColorProfile.SRgb,
            out ColorConversionOutcome convertOutcome
        );
        Assert.Equal(ColorConversionOutcome.Converted, convertOutcome);
        Assert.Null(viaConvert.IccProfile);
        AssertSameBuffer(expected, viaConvert, "ColorConverter.Convert");

        // The conversion actually changed the pixels (it is not a copy).
        Assert.False(Bytes(plain).AsSpan().SequenceEqual(Bytes(viaDecode)) && plain.Format == viaDecode.Format);
    }

    // ---------------------------------------------------------------------------------------------------------
    // A18
    // ---------------------------------------------------------------------------------------------------------

    private static (PixelBuffer Result, ColorConversionOutcome Outcome, string? Reason, ImageHeader? Header) RunSink(
        PixelBuffer source,
        byte[]? icc,
        ColorProfile target,
        ColorConversionOptions? options = null
    )
    {
        var capture = new BufferHeaderSink();
        var sink = new ColorConvertingSink(capture, target, options);
        Feed(sink, source, 3, icc);
        return (capture.Buffer.TakeBuffer(), sink.Outcome, sink.IgnoredProfileReason, capture.Header);
    }

    private sealed class BufferHeaderSink : IPixelSink, IDisposable
    {
        public readonly BufferSink Buffer = new();
        public ImageHeader? Header;

        public void Begin(ImageHeader header)
        {
            Header = header;
            Buffer.Begin(header);
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
            Buffer.WriteRows(plane, y, rowCount, rows, stride);

        public void Dispose() => Buffer.Dispose();
    }

    [Fact]
    public void a18_outcomes_for_each_kind_of_embedded_profile()
    {
        PixelBuffer rgb = Noise(PixelFormat.Rgb8, 9, 7, 1);
        byte[] bytesOfRgb = Bytes(rgb);
        ColorProfile srgb = ColorProfile.SRgb;

        // No profile: AssumedDefault, the pixels pass as sRGB, no reason.
        (PixelBuffer r0, ColorConversionOutcome o0, string? reason0, ImageHeader? h0) = RunSink(rgb, null, srgb);
        Assert.Equal(ColorConversionOutcome.AssumedDefault, o0);
        Assert.Null(reason0);
        Assert.Null(h0!.IccProfile);
        Assert.Equal(bytesOfRgb, Bytes(r0));

        // Ignored profiles: the outcome, a reason, and the same pixels as for no profile.
        var tinyBytes = new ColorConversionOptions { Limits = new ColorProfileLimits { MaxProfileBytes = 100 } };
        var fewTags = new ColorConversionOptions { Limits = new ColorProfileLimits { MaxTags = 2 } };
        var ignored = new (string What, byte[] Icc, ColorConversionOptions? Options, PixelBuffer Pixels)[]
        {
            ("malformed", ProfileBytes("cases/malformed/truncated-header.icc"), null, rgb),
            ("bad signature", ProfileBytes("cases/malformed/missing-signature.icc"), null, rgb),
            ("over MaxProfileBytes", CorpusProfile("rgb-v2-gamma.icc"), tinyBytes, rgb),
            ("over MaxTags", CorpusProfile("rgb-v2-gamma.icc"), fewTags, rgb),
            ("device link", ProfileBytes("cases/malformed/device-link-class.icc"), null, rgb),
            ("version 5", ProfileBytes("cases/malformed/version-5.icc"), null, rgb),
            ("abstract", ProfileBytes("cases/malformed/abstract-lab.icc"), null, rgb),
            ("gray profile on rgb pixels", CorpusProfile("gray-v4.icc"), null, rgb),
            ("rgb profile on gray pixels", CorpusProfile("rgb-v2-gamma.icc"), null, Noise(PixelFormat.Gray8, 9, 7, 2)),
            ("cmyk profile on rgb pixels", CorpusProfile("cmyk-lut8.icc"), null, rgb),
        };
        foreach ((string what, byte[] icc, ColorConversionOptions? options, PixelBuffer pixels) in ignored)
        {
            (PixelBuffer result, ColorConversionOutcome outcome, string? reason, _) = RunSink(pixels, icc, srgb, options);
            Assert.True(outcome == ColorConversionOutcome.ProfileIgnored, $"{what}: {outcome}");
            Assert.False(string.IsNullOrEmpty(reason), $"{what}: no reason");
            // gray pixels widen to RGB, so only the RGB cases compare bytes
            if (pixels.Format == PixelFormat.Rgb8)
                Assert.Equal(bytesOfRgb, Bytes(result));
        }

        // CMYK pixels without a usable profile: FormulaCmyk, whatever the profile problem is.
        PixelBuffer cmyk = Noise(PixelFormat.Cmyk8, 9, 7, 3);
        foreach (
            (byte[]? icc, bool reasonExpected) in new[]
            {
                ((byte[]?)null, false),
                (ProfileBytes("cases/malformed/truncated-header.icc"), true),
                (CorpusProfile("rgb-v2-gamma.icc"), true),
            }
        )
        {
            (PixelBuffer result, ColorConversionOutcome outcome, string? reason, _) = RunSink(cmyk, icc, srgb);
            Assert.Equal(ColorConversionOutcome.FormulaCmyk, outcome);
            Assert.Equal(reasonExpected, reason is not null);

            // For an sRGB target the output is PixelConverter's.
            PixelFormat outFormat = PixelFormat.Rgb8;
            Assert.Equal(outFormat, result.Format);
            byte[] formula = new byte[9 * 7 * 3];
            PixelConverter.ConvertRows(
                PixelFormat.Cmyk8,
                cmyk.GetPlane(0).Span,
                cmyk.GetStride(0),
                outFormat,
                formula,
                9 * 3,
                9,
                7
            );
            Assert.Equal(formula, Bytes(result));

            // For another target that output, converted from sRGB.
            (PixelBuffer toAdobe, ColorConversionOutcome o2, _, _) = RunSink(cmyk, icc, ColorProfile.AdobeRgbCompatible);
            Assert.Equal(ColorConversionOutcome.FormulaCmyk, o2);
            byte[] expected = new byte[formula.Length];
            ColorTransform
                .Create(srgb, PixelFormat.Rgb8, ColorProfile.AdobeRgbCompatible, PixelFormat.Rgb8)
                .Transform(formula, expected, 9 * 7);
            Assert.Equal(expected, Bytes(toAdobe));
        }

        // A host's default CMYK profile is a usable profile.
        (_, ColorConversionOutcome withDefault, _, _) = RunSink(
            cmyk,
            null,
            srgb,
            new ColorConversionOptions { DefaultCmykProfile = Corpus("cmyk-lut8.icc") }
        );
        Assert.Equal(ColorConversionOutcome.AssumedDefault, withDefault);

        // The same id: AlreadyInTarget, rows untouched. Any other id converts.
        PixelBuffer p3 = Noise(PixelFormat.Rgba8, 9, 7, 4);
        (PixelBuffer same, ColorConversionOutcome oSame, string? rSame, ImageHeader? hSame) = RunSink(
            p3,
            ColorProfile.DisplayP3.ToIcc().ToArray(),
            ColorProfile.DisplayP3
        );
        Assert.Equal(ColorConversionOutcome.AlreadyInTarget, oSame);
        Assert.Null(rSame);
        Assert.Equal(Bytes(p3), Bytes(same));
        Assert.Equal(ColorProfile.DisplayP3.ToIcc().ToArray(), hSame!.IccProfile);
        (_, ColorConversionOutcome oSrgbSame, _, ImageHeader? hSrgb) = RunSink(
            p3,
            ColorProfile.SRgb.ToIcc().ToArray(),
            ColorProfile.SRgb
        );
        Assert.Equal(ColorConversionOutcome.AlreadyInTarget, oSrgbSame);
        Assert.Null(hSrgb!.IccProfile);
        (PixelBuffer sameFile, ColorConversionOutcome oFile, _, _) = RunSink(
            p3,
            CorpusProfile("compact-srgb-v4.icc"),
            Corpus("compact-srgb-v4.icc")
        );
        Assert.Equal(ColorConversionOutcome.AlreadyInTarget, oFile);
        Assert.Equal(Bytes(p3), Bytes(sameFile));
        foreach (string other in new[] { "icc-srgb2014.icc", "compact-adobe-compat-v2.icc", "rgb-v2-gamma.icc" })
        {
            (_, ColorConversionOutcome oOther, string? rOther, _) = RunSink(p3, CorpusProfile(other), ColorProfile.SRgb);
            Assert.Equal(ColorConversionOutcome.Converted, oOther);
            Assert.Null(rOther);
        }
    }

    [Fact]
    public void a18_the_out_overloads_return_the_value_the_sink_reports_and_strict_profiles_throw()
    {
        PixelBuffer rgb = Noise(PixelFormat.Rgb8, 9, 7, 1);
        PixelBuffer cmyk = Noise(PixelFormat.Cmyk8, 9, 7, 3);
        var tiny = new ColorConversionOptions { Limits = new ColorProfileLimits { MaxProfileBytes = 100 } };
        var few = new ColorConversionOptions { Limits = new ColorProfileLimits { MaxTags = 2 } };
        var scenarios = new (
            PixelBuffer Pixels,
            byte[]? Icc,
            ColorConversionOptions? Options,
            ColorProfile Target,
            Type? Strict
        )[]
        {
            (rgb, null, null, ColorProfile.SRgb, null),
            (rgb, ProfileBytes("cases/malformed/truncated-header.icc"), null, ColorProfile.SRgb, typeof(MalformedFileException)),
            (rgb, ProfileBytes("cases/malformed/missing-signature.icc"), null, ColorProfile.SRgb, typeof(MalformedFileException)),
            (rgb, CorpusProfile("rgb-v2-gamma.icc"), tiny, ColorProfile.SRgb, typeof(ImageLimitExceededException)),
            (rgb, CorpusProfile("rgb-v2-gamma.icc"), few, ColorProfile.SRgb, typeof(ImageLimitExceededException)),
            (
                rgb,
                ProfileBytes("cases/malformed/device-link-class.icc"),
                null,
                ColorProfile.SRgb,
                typeof(UnsupportedFormatException)
            ),
            (rgb, ProfileBytes("cases/malformed/version-5.icc"), null, ColorProfile.SRgb, typeof(UnsupportedFormatException)),
            (rgb, CorpusProfile("gray-v4.icc"), null, ColorProfile.SRgb, typeof(UnsupportedFormatException)),
            (cmyk, CorpusProfile("rgb-v2-gamma.icc"), null, ColorProfile.SRgb, typeof(UnsupportedFormatException)),
            (
                cmyk,
                ProfileBytes("cases/malformed/truncated-header.icc"),
                null,
                ColorProfile.AdobeRgbCompatible,
                typeof(MalformedFileException)
            ),
            (cmyk, null, null, ColorProfile.SRgb, null),
            (rgb, CorpusProfile("compact-adobe-compat-v2.icc"), null, ColorProfile.SRgb, null),
            (rgb, ColorProfile.SRgb.ToIcc().ToArray(), null, ColorProfile.SRgb, null),
        };
        foreach (
            (PixelBuffer pixels, byte[]? icc, ColorConversionOptions? options, ColorProfile target, Type? strict) in scenarios
        )
        {
            pixels.IccProfile = icc;
            (_, ColorConversionOutcome expected, _, _) = RunSink(pixels, icc, target, options);

            using PixelBuffer viaConvert = ColorConverter.Convert(pixels, target, out ColorConversionOutcome outcome, options);
            Assert.Equal(expected, outcome);
            using PixelBuffer viaConvertPlain = ColorConverter.Convert(pixels, target, options);
            AssertSameBuffer(viaConvert, viaConvertPlain, "Convert overloads");

            // DecodeToProfile through a PNG file carrying the same profile.
            byte[] png =
                pixels.Format == PixelFormat.Cmyk8
                    ? (
                        icc is null
                            ? JpegFile("synthetic-huff-base-cmyk-app14-q90.jpg")
                            : JpegIccFixture.WithProfile(JpegFile("synthetic-huff-base-cmyk-app14-q90.jpg"), icc)
                    )
                    : (
                        icc is null
                            ? PngIccFixture.WithProfile(pixels, ReadOnlySpan<byte>.Empty)
                            : PngIccFixture.WithProfile(pixels, icc)
                    );
            CodecRegistry registry = CodecRegistry.CreateDefault();
            IByteSource source = ByteSource.FromMemory(png);
            {
                using PixelBuffer viaDecode = registry.DecodeToProfile(
                    source,
                    target,
                    out ColorConversionOutcome decodeOutcome,
                    null,
                    options
                );
                Assert.Equal(expected, decodeOutcome);
                using PixelBuffer viaDecodePlain = registry.DecodeToProfile(source, target, null, options);
                AssertSameBuffer(viaDecode, viaDecodePlain, "DecodeToProfile overloads");
            }

            var strictOptions = (options ?? new ColorConversionOptions()) with { StrictProfiles = true };
            if (strict is null)
            {
                using PixelBuffer ok = ColorConverter.Convert(
                    pixels,
                    target,
                    out ColorConversionOutcome strictOutcome,
                    strictOptions
                );
                Assert.Equal(expected, strictOutcome);
            }
            else
            {
                Exception? e = Record.Exception(() => ColorConverter.Convert(pixels, target, strictOptions));
                Assert.True(
                    e is not null && e.GetType() == strict,
                    $"strict {expected}: expected {strict.Name}, got {e?.GetType().Name ?? "none"}"
                );
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A19
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a19_to_icc_of_the_built_ins_is_stable_parses_back_to_the_built_in_and_matches_the_files_the_reference_read()
    {
        (ColorProfile Profile, string File)[] builtIns =
        [
            (ColorProfile.SRgb, "builtin-srgb.icc"),
            (ColorProfile.AdobeRgbCompatible, "builtin-adobe-rgb.icc"),
            (ColorProfile.DisplayP3, "builtin-display-p3.icc"),
            (ColorProfile.LabD50, "builtin-lab-d50.icc"),
        ];
        foreach ((ColorProfile profile, string file) in builtIns)
        {
            byte[] first = profile.ToIcc().ToArray();
            Assert.True(first.Length >= 128);
            for (int i = 0; i < 5; i++)
                Assert.Equal(first, profile.ToIcc().ToArray());
            ColorProfile back = ColorProfile.Parse(first);
            Assert.Same(profile, back);
            Assert.Equal(profile.Id, back.Id);
            Assert.True(back.IccBytes.IsEmpty);
            // The corpus's copy is what LittleCMS read; the engine writes those same bytes now.
            Assert.Equal(CorpusProfile(file), first);
            // A v4 profile of the colour space the built-in has.
            Assert.Equal(4, first[8]);
            Assert.Equal(profile.ColorSpace == ColorSpaceClass.Lab ? "Lab " : "RGB ", Sig(first, 16));
        }
        // A fresh read of the bytes in another instance still returns the built-in.
        Assert.Same(ColorProfile.DisplayP3, ColorProfile.Parse(CorpusProfile("builtin-display-p3.icc").AsMemory()));

        // A parsed profile returns its original bytes.
        foreach (
            string name in new[]
            {
                "rgb-v2-gamma.icc",
                "cmyk-lut8.icc",
                "gray-v4.icc",
                "compact-adobe-compat-v2.icc",
                "lab-v2.icc",
            }
        )
        {
            byte[] original = CorpusProfile(name);
            ColorProfile parsed = ColorProfile.Parse(original);
            Assert.Equal(original, parsed.ToIcc().ToArray());
            Assert.Equal(original, parsed.IccBytes.ToArray());
        }
    }

    [Fact]
    public void a19_a_second_process_style_fresh_build_of_the_bytes_is_identical_across_threads()
    {
        byte[][] results = new byte[16][];
        Parallel.For(0, results.Length, i => results[i] = ColorProfile.DisplayP3.ToIcc().ToArray());
        foreach (byte[] r in results)
            Assert.Equal(results[0], r);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Engine helpers
    // ---------------------------------------------------------------------------------------------------------

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine(CodecRegistry? codecs = null) =>
        TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = codecs,
            }
        );

    private static string TempFile(string extension, byte[] content)
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"darkraise-qa-{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, content);
        return path;
    }

    private static byte[] SurfaceBytes(TileSurface s)
    {
        int w = s.Size.Width,
            h = s.Size.Height,
            bpp = s.Format.BytesPerPixel,
            ts = TileFormat.TileSize;
        var outb = new byte[w * h * bpp];
        var (tilesX, tilesY) = TileMath.TileCount(s.Size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var ti = new TileIndex(tx, ty);
            int baseX = tx * ts,
                baseY = ty * ts;
            int cols = Math.Min(ts, w - baseX),
                rows = Math.Min(ts, h - baseY);
            if (s.TryGetUniform(ti, out ulong v))
            {
                byte[] uniform = BitConverter.GetBytes(v);
                for (int py = 0; py < rows; py++)
                for (int px = 0; px < cols; px++)
                for (int k = 0; k < bpp; k++)
                    outb[((((baseY + py) * w) + baseX + px) * bpp) + k] = uniform[k];
                continue;
            }
            using var lease = s.ReadTile(ti);
            var pixels = lease.Pixels;
            for (int py = 0; py < rows; py++)
            for (int px = 0; px < cols; px++)
            for (int k = 0; k < bpp; k++)
                outb[((((baseY + py) * w) + baseX + px) * bpp) + k] = pixels[((((py * ts) + px)) * bpp) + k];
        }
        return outb;
    }

    private static PixelBuffer GrayTestImage(int w, int h) =>
        Build(PixelFormat.Gray8, w, h, (x, y, _) => ((x * 9) + (y * 5)) % 256);

    private static PixelBuffer RgbTestImage(int w, int h) =>
        Build(PixelFormat.Rgb8, w, h, (x, y, c) => (((x * 7) + (y * 13) + (c * 60)) * 5) % 256);

    private static byte[] PngOf(PixelBuffer pixels, byte[]? icc)
    {
        pixels.IccProfile = icc;
        using var ms = new MemoryStream();
        CodecRegistry
            .CreateDefault()
            .Encode(
                "png",
                [new EncodeFrame(pixels)],
                ms,
                new EncoderOptions { Metadata = icc is null ? null : new ImageMetadata(IccProfile: icc) }
            );
        return ms.ToArray();
    }

    // ---------------------------------------------------------------------------------------------------------
    // A20
    // ---------------------------------------------------------------------------------------------------------

    private static (string Name, string Extension, byte[] File, byte[] Profile)[] ConvertingFiles() =>
        [
            (
                "CMYK JPEG with a table profile",
                ".jpg",
                JpegIccFixture.WithProfile(JpegFile("synthetic-huff-base-cmyk-app14-q90.jpg"), CorpusProfile("cmyk-lut8.icc")),
                CorpusProfile("cmyk-lut8.icc")
            ),
            (
                "gray PNG with a gray profile",
                ".png",
                PngOf(GrayTestImage(33, 21), CorpusProfile("gray-v4.icc")),
                CorpusProfile("gray-v4.icc")
            ),
            (
                "RGB PNG with a table profile",
                ".png",
                PngOf(RgbTestImage(33, 21), CorpusProfile("rgb-lut8.icc")),
                CorpusProfile("rgb-lut8.icc")
            ),
        ];

    [Fact]
    public async Task a20_open_converts_through_the_profile_into_srgb_and_warns_once()
    {
        foreach ((string name, string extension, byte[] file, byte[] profileBytes) in ConvertingFiles())
        {
            string path = TempFile(extension, file);
            try
            {
                await using EngineRuntime engine = NewEngine();
                OpenResult opened = await engine.Documents.OpenAsync(path, ct: Ct);
                Assert.True(
                    opened.Document.CurrentRevision.Profile == ColorProfileId.SRgb,
                    $"{name}: tagged {opened.Document.CurrentRevision.Profile}"
                );
                ImportWarning warning = Assert.Single(opened.Warnings, w => w.Kind == ImportWarningKind.ProfileConverted);
                Assert.False(string.IsNullOrWhiteSpace(warning.Message));
                Assert.Single(opened.Warnings);

                // The pixels are the plain decode converted through the profile.
                using PixelBuffer plain = CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromMemory(file));
                ColorProfile profile = ColorProfile.Parse(profileBytes);
                PixelFormat wanted = Fmt(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Rgb);
                ColorTransform transform = ColorTransform.Create(profile, plain.Format, ColorProfile.SRgb, wanted);
                byte[] expected = new byte[plain.Width * plain.Height * 4];
                for (int y = 0; y < plain.Height; y++)
                    transform.Transform(plain.GetRow(0, y), expected.AsSpan(y * plain.Width * 4, plain.Width * 4), plain.Width);
                FlattenedImage flat = engine.Export.FlattenToRgba8(opened.Document.CurrentRevision, Ct);
                Assert.Equal(new SizeI(plain.Width, plain.Height), flat.Size);
                int worst = 0;
                for (int i = 0; i < expected.Length; i++)
                    worst = Math.Max(worst, Math.Abs(expected[i] - flat.Rgba[i]));
                Assert.True(worst <= 1, $"{name}: opened pixels differ from the converted decode by {worst}");

                // Place: the same warning and the same pixels.
                using PlacedSourceResult placed = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);
                Assert.Single(placed.Warnings, w => w.Kind == ImportWarningKind.ProfileConverted);
                byte[] placedBytes = SurfaceBytes(placed.Surface);
                for (int i = 0; i < placedBytes.Length; i += 4)
                {
                    Assert.True(Math.Abs(placedBytes[i + 2] - expected[i]) <= 1, $"{name}: placed R at {i / 4}");
                    Assert.True(Math.Abs(placedBytes[i + 1] - expected[i + 1]) <= 1, $"{name}: placed G at {i / 4}");
                    Assert.True(Math.Abs(placedBytes[i] - expected[i + 2]) <= 1, $"{name}: placed B at {i / 4}");
                }
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task a20_a_matrix_profile_is_kept_as_the_working_profile()
    {
        byte[] icc = IccFixtures.Bytes("gamma-2.2.icc");
        byte[] png = PngOf(RgbTestImage(33, 21), icc);
        string path = TempFile(".png", png);
        try
        {
            await using EngineRuntime engine = NewEngine();
            OpenResult opened = await engine.Documents.OpenAsync(path, ct: Ct);
            ColorProfileId id = opened.Document.CurrentRevision.Profile;
            Assert.NotEqual(ColorProfileId.SRgb, id);
            Assert.True(engine.Color.TryGetProfile(id, out ColorProfile? registered));
            Assert.Equal(icc, registered.IccBytes.ToArray());
            Assert.DoesNotContain(opened.Warnings, w => w.Kind == ImportWarningKind.ProfileConverted);
            // The pixels are as stored.
            using PixelBuffer plain = CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromMemory(png));
            using PlacedSourceResult placed = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);
            Assert.DoesNotContain(placed.Warnings, w => w.Kind == ImportWarningKind.ProfileConverted);
            byte[] surface = SurfaceBytes(placed.Surface);
            for (int y = 0; y < plain.Height; y++)
            for (int x = 0; x < plain.Width; x++)
            {
                Assert.Equal(ReadSample(plain, x, y, 0), surface[(((y * plain.Width) + x) * 4) + 2]);
                Assert.Equal(ReadSample(plain, x, y, 2), surface[((y * plain.Width) + x) * 4]);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A23
    // ---------------------------------------------------------------------------------------------------------

    private static DocumentRevision PatternedRevision(ColorProfileId profile)
    {
        var size = new SizeI(96, 64);
        var store = TileStore.CreateForTests(1L << 30);
        var baseSurface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x < size.Width; x++)
        {
            int o = ((y * 256) + x) * 4;
            span[o] = (byte)(x * 255 / (size.Width - 1));
            span[o + 1] = (byte)(y * 255 / (size.Height - 1));
            span[o + 2] = (byte)((x * 7) + (y * 13));
            span[o + 3] = 255;
        }
        var surface = writer.Complete(out var delta);
        var layer = new RasterLayer(TestDocs.Common(1, "A"), surface, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        DocumentRevision revision = DocumentRevision.CreateInitial(new RevisionId(0), size, 72.0, ColorDepth.Bpc8, profile, root);
        delta.ReleaseAfters();
        delta.Dispose();
        return revision;
    }

    private static readonly (string Format, FormatOptions Options)[] CarryingFormats =
    [
        ("jpeg", new JpegOptions(85, ChromaSubsampling.Y444)),
        ("png", new PngOptions(PixelDepthOption.Bpc8, Alpha: false)),
        ("webp", new WebPOptions(Lossless: true, Quality: 100)),
        ("gif", new GifOptions(Dither: false)),
    ];

    private static async Task<byte[]?> ExportedProfile(
        EngineRuntime engine,
        DocumentRevision revision,
        string format,
        FormatOptions options,
        MetadataPolicy policy,
        ExportColorMode mode,
        List<OperationWarning>? warnings = null
    )
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"darkraise-qa-export-{Guid.NewGuid():N}.{format}");
        try
        {
            ExportResult result = await engine.Export.ExportAsync(
                revision,
                path,
                new ExportSettings(format, options, null, policy, mode),
                null,
                Ct
            );
            warnings?.AddRange(result.Warnings);
            using IByteSource written = ByteSource.FromFile(path);
            return engine.Codecs.Identify(written).IccProfile;
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task a23_keep_working_profile_writes_the_documents_profile_under_every_metadata_policy()
    {
        await using EngineRuntime engine = NewEngine();
        ColorProfile embedded = engine.Color.RegisterProfile(IccTestProfiles.SRgbPrimariesWithGamma(2.6));
        foreach (
            (ColorProfile profile, string label) in new[]
            {
                (ColorProfile.DisplayP3, "Display P3"),
                (embedded, "embedded matrix profile"),
            }
        )
        {
            DocumentRevision revision = PatternedRevision(profile.Id);
            try
            {
                foreach ((string format, FormatOptions options) in CarryingFormats)
                foreach (MetadataPolicy policy in new[] { MetadataPolicy.Preserve, MetadataPolicy.StripAll })
                {
                    var warnings = new List<OperationWarning>();
                    byte[]? icc = await ExportedProfile(
                        engine,
                        revision,
                        format,
                        options,
                        policy,
                        ExportColorMode.KeepWorkingProfile,
                        warnings
                    );
                    Assert.True(icc is not null, $"{label} {format} {policy}: no profile written");
                    ColorProfile back = ColorProfile.Parse(icc);
                    Assert.True(back.Id == profile.Id, $"{label} {format} {policy}: wrote {back.Id}, expected {profile.Id}");
                    Assert.Empty(warnings);
                }
                foreach ((string format, FormatOptions options) in CarryingFormats)
                foreach (MetadataPolicy policy in new[] { MetadataPolicy.Preserve, MetadataPolicy.StripAll })
                    Assert.True(
                        await ExportedProfile(engine, revision, format, options, policy, ExportColorMode.ConvertToSRgb) is null,
                        $"{label} {format} {policy}: ConvertToSRgb wrote a profile"
                    );
            }
            finally
            {
                revision.Release();
            }
        }

        // A document whose profile id resolves to nothing is exported without a profile.
        DocumentRevision lost = PatternedRevision(new ColorProfileId("icc:does-not-resolve"));
        try
        {
            foreach ((string format, FormatOptions options) in CarryingFormats)
                Assert.True(
                    await ExportedProfile(
                        engine,
                        lost,
                        format,
                        options,
                        MetadataPolicy.Preserve,
                        ExportColorMode.KeepWorkingProfile
                    )
                        is null,
                    format
                );
        }
        finally
        {
            lost.Release();
        }
    }

    // A codec that carries everything but a profile, standing in for TIFF through WIC, which the Windows suite holds.
    private sealed class NoProfileJpeg : IImageCodec
    {
        private readonly JpegCodec _inner = new();

        public ImageFormatInfo Format => _inner.Format;

        public CodecCapabilities Capabilities => _inner.Capabilities;

        public IReadOnlyList<PixelFormat> EncodeFormats => _inner.EncodeFormats;

        public MetadataSupport MetadataSupport => MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc;

        public int SniffLength => _inner.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _inner.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _inner.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => _inner.Decode(source, request, sink, cancellationToken);

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => _inner.Encode(frames, output, options, cancellationToken);
    }

    [Fact]
    public async Task a23_a_codec_that_cannot_carry_the_profile_writes_the_file_and_reports_one_warning()
    {
        CodecRegistry registry = new CodecRegistryBuilder().Add(new NoProfileJpeg(), CodecPriority.Default + 100).Build();
        await using EngineRuntime engine = NewEngine(registry);
        DocumentRevision revision = PatternedRevision(ColorProfile.DisplayP3.Id);
        try
        {
            var warnings = new List<OperationWarning>();
            byte[]? icc = await ExportedProfile(
                engine,
                revision,
                "jpeg",
                new JpegOptions(85, ChromaSubsampling.Y444),
                MetadataPolicy.Preserve,
                ExportColorMode.KeepWorkingProfile,
                warnings
            );
            Assert.Null(icc);
            Assert.Single(warnings);
            // An sRGB export reports nothing.
            var none = new List<OperationWarning>();
            DocumentRevision srgb = PatternedRevision(ColorProfileId.SRgb);
            try
            {
                await ExportedProfile(
                    engine,
                    srgb,
                    "jpeg",
                    new JpegOptions(85, ChromaSubsampling.Y444),
                    MetadataPolicy.Preserve,
                    ExportColorMode.KeepWorkingProfile,
                    none
                );
            }
            finally
            {
                srgb.Release();
            }
            Assert.Empty(none);
        }
        finally
        {
            revision.Release();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A24
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a24_the_tile_resampler_kernels_are_the_shared_tables_values_for_all_six_filters()
    {
        foreach (ResampleFilter f in AllFilters)
        {
            Assert.Equal(ResampleKernel.Radius(f), ResampleKernels.Radius(f));
            for (double t = -3.5; t <= 3.5; t += 0.0625)
                Assert.Equal(ResampleKernel.Evaluate(f, t), ResampleKernels.Evaluate(f, t));
        }
        // Nearest keeps what the engine always returned for it: radius 0 and the triangle's value.
        Assert.Equal(0.0, ResampleKernels.Radius(ResampleFilter.Nearest));
        Assert.Equal(0.75, ResampleKernels.Evaluate(ResampleFilter.Nearest, 0.25), 1e-12);
        Assert.Equal(0.0, ResampleKernels.Evaluate(ResampleFilter.Nearest, 1.0), 1e-12);
        // The tile resampler's weights for Box and Mitchell are the normalised kernel samples.
        foreach (ResampleFilter f in new[] { ResampleFilter.Box, ResampleFilter.Mitchell })
        {
            var weights = new double[32];
            (int start, int count) = ResampleKernels.BuildWeights(f, 7.5, 2.0, weights);
            double[] expected = Enumerable.Range(start, count).Select(k => RefKernel(f, (7.5 - k) / 2.0)).ToArray();
            double sum = expected.Sum();
            for (int i = 0; i < count; i++)
                Assert.Equal(expected[i] / sum, weights[i], 1e-12);
        }
    }

    [Theory]
    [InlineData(ResampleFilter.Box)]
    [InlineData(ResampleFilter.Mitchell)]
    public async Task a24_box_and_mitchell_resize_a_layer_with_the_shared_kernel_weights(ResampleFilter filter)
    {
        const int source = 16;
        PixelBuffer image = Build(
            PixelFormat.Rgb8,
            source,
            source,
            (x, y, c) => ((x * 53) + (y * 29) + (c * 71) + ((x * y) % 7 * 11)) % 256
        );
        byte[] png = PngOf(image, null);
        string path = TempFile(".png", png);
        try
        {
            await using EngineRuntime engine = NewEngine();
            OpenResult opened = await engine.Documents.OpenAsync(path, ct: Ct);
            CommandResult result = await opened.Document.ExecuteAsync(new ResizeImageCommand(new SizeI(8, 8), filter), null, Ct);
            Assert.True(result.Succeeded, result.Failure?.Message);
            var layer = Assert.IsType<RasterLayer>(opened.Document.CurrentRevision.Root.Children[0]);
            byte[] got = SurfaceBytes(layer.Surface);

            var src = new double[source, source, 3];
            for (int y = 0; y < source; y++)
            for (int x = 0; x < source; x++)
            for (int c = 0; c < 3; c++)
                src[y, x, c] = ReadSample(image, x, y, c) / 255.0;
            double[,,] expected = RefResize(src, source, source, 8, 8, filter, false, false);
            // Output pixels whose whole kernel support is inside the source (the engine's edge rule differs outside).
            int lo = filter == ResampleFilter.Box ? 0 : 2;
            int hi = filter == ResampleFilter.Box ? 7 : 5;
            for (int y = lo; y <= hi; y++)
            for (int x = lo; x <= hi; x++)
            for (int c = 0; c < 3; c++)
            {
                int bgra =
                    c == 0 ? 2
                    : c == 1 ? 1
                    : 0;
                int value = got[(((y * 8) + x) * 4) + bgra];
                int want = (int)Math.Round(Math.Clamp(expected[y, x, c], 0, 1) * 255);
                Assert.True(
                    Math.Abs(value - want) <= 1,
                    $"{filter} pixel ({x},{y}) channel {c}: got {value}, shared-kernel weights give {want}"
                );
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A25
    // ---------------------------------------------------------------------------------------------------------

    private static readonly System.Reflection.Assembly Core = typeof(ImagingException).Assembly;

    private static IEnumerable<Type> SignatureTypes(Type type)
    {
        const System.Reflection.BindingFlags all =
            System.Reflection.BindingFlags.DeclaredOnly
            | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Static;
        if (type.BaseType is { } b)
            yield return b;
        foreach (Type i in type.GetInterfaces())
            yield return i;
        foreach (var f in type.GetFields(all))
            yield return f.FieldType;
        foreach (var m in type.GetMethods(all))
        {
            yield return m.ReturnType;
            foreach (var p in m.GetParameters())
                yield return p.ParameterType;
        }
        foreach (var c in type.GetConstructors(all))
        foreach (var p in c.GetParameters())
            yield return p.ParameterType;
        foreach (var p in type.GetProperties(all))
            yield return p.PropertyType;
    }

    private static HashSet<Type> ReferencesOf(Type type)
    {
        var found = new HashSet<Type>(IlTypeReferences.Of(type));
        foreach (Type t in SignatureTypes(type))
            IlTypeReferences.Add(t, found);
        return found;
    }

    private static bool InNs(Type t, string ns) =>
        t.Namespace == ns || (t.Namespace?.StartsWith(ns + ".", StringComparison.Ordinal) ?? false);

    private static readonly string[] DocumentModelNamespaces =
    [
        "Darkraise.Imaging.Documents",
        "Darkraise.Imaging.Tiles",
        "Darkraise.Imaging.Compositing",
        "Darkraise.Imaging.History",
        "Darkraise.Imaging.Formats",
        "Darkraise.Imaging.Transforms",
        "Darkraise.Imaging.Develop",
    ];

    private static readonly string[] EngineRuntimeTypes =
    [
        "Darkraise.Imaging.EngineRuntime",
        "Darkraise.Imaging.EngineOptions",
        "Darkraise.Imaging.EngineInfo",
        "Darkraise.Imaging.ImagingProcess",
        "Darkraise.Imaging.ApplicationPaths",
    ];

    [Fact]
    public void a25_resampling_and_colour_do_not_reference_the_document_model_and_the_module_does_not_reference_them()
    {
        Type[] resampling = [.. Core.GetTypes().Where(t => InNs(t, "Darkraise.Imaging.Resampling"))];
        Type[] colour = [.. Core.GetTypes().Where(t => InNs(t, "Darkraise.Imaging.Color"))];
        Type[] module =
        [
            .. Core.GetTypes()
                .Where(t =>
                    t.Namespace is "Darkraise.IO" or "Darkraise.Imaging.Pixels"
                    || InNs(t, "Darkraise.IO")
                    || InNs(t, "Darkraise.Imaging.Codecs")
                ),
        ];
        Assert.True(
            resampling.Length >= 5 && colour.Length >= 15 && module.Length >= 100,
            $"{resampling.Length} {colour.Length} {module.Length} types"
        );

        var problems = new List<string>();
        foreach (Type type in resampling.Concat(colour))
        foreach (Type referenced in ReferencesOf(type))
        {
            if (referenced.Assembly != Core)
                continue;
            if (DocumentModelNamespaces.Any(ns => InNs(referenced, ns)) || EngineRuntimeTypes.Contains(referenced.FullName))
                problems.Add($"{type.FullName} -> {referenced.FullName} (document model or engine runtime)");
        }
        foreach (Type type in module)
        foreach (Type referenced in ReferencesOf(type))
        {
            if (referenced.Assembly != Core)
                continue;
            if (InNs(referenced, "Darkraise.Imaging.Resampling") || InNs(referenced, "Darkraise.Imaging.Color"))
                problems.Add($"{type.FullName} -> {referenced.FullName} (module reaches resampling or colour)");
        }
        foreach (Type type in colour)
        foreach (Type referenced in ReferencesOf(type))
            if (InNs(referenced, "Darkraise.Imaging.Resampling"))
                problems.Add($"{type.FullName} -> {referenced.FullName} (colour reaches resampling)");
        foreach (Type type in resampling)
        foreach (Type referenced in ReferencesOf(type))
            if (InNs(referenced, "Darkraise.Imaging.Color") && referenced.Name is not ("Srgb" or "SrgbTransfer"))
                problems.Add($"{type.FullName} -> {referenced.FullName} (resampling reaches more than Srgb and SrgbTransfer)");
        Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct().Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void a25_the_check_catches_a_reference_to_the_document_model()
    {
        // The scan finds a body reference and a signature reference to a document-model type.
        Assert.Contains(typeof(Darkraise.Imaging.Documents.DocumentLimits), ReferencesOf(typeof(BodyProbe)));
        Assert.Contains(typeof(Darkraise.Imaging.Tiles.TileStore), ReferencesOf(typeof(SignatureProbe)));
    }

    private static class BodyProbe
    {
        public static void Use() => Darkraise.Imaging.Documents.DocumentLimits.Validate(new SizeI(1, 1));
    }

    private static class SignatureProbe
    {
        public static Darkraise.Imaging.Tiles.TileStore? Field { get; set; }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Repository files
    // ---------------------------------------------------------------------------------------------------------

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (
                File.Exists(System.IO.Path.Combine(dir, "Darkraise Framework.slnx"))
                && Directory.Exists(System.IO.Path.Combine(dir, "src", "Darkraise", "Imaging"))
            )
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new InvalidOperationException("the repository root was not found above " + AppContext.BaseDirectory);
    }

    private static string RepoFile(params string[] parts) => System.IO.Path.Combine([RepoRoot(), .. parts]);

    // ---------------------------------------------------------------------------------------------------------
    // A27
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a27_the_icc_profile_target_is_registered_and_its_seeds_reach_a_transform()
    {
        FuzzTarget? target = FuzzTargets.Find("icc-profile");
        Assert.NotNull(target);
        Assert.False(target.SelfTest);
        string register = File.ReadAllText(RepoFile("tests", "assets", "verification", "register.json"));
        Assert.Contains("\"fuzz.icc-profile\"", register, StringComparison.Ordinal);
        Assert.Contains(FuzzTargets.All, t => t.Id == "icc-profile");

        string store = RepoFile("tests", "assets", "verification", "fuzz", "icc-profile");
        string[] seeds =
        [
            .. new[] { "seeds", "corpus" }
                .Select(d => System.IO.Path.Combine(store, d))
                .Where(Directory.Exists)
                .SelectMany(Directory.GetFiles),
        ];
        Assert.True(seeds.Length >= 5, $"{seeds.Length} seed files");
        int reached = 0;
        int parsed = 0;
        var seen = new List<string>();
        IccProfileTarget.RunHook = (kind, _) =>
        {
            if (kind == "transform")
                reached++;
        };
        try
        {
            foreach (string seed in seeds)
            {
                int before = reached;
                try
                {
                    target.Run(File.ReadAllBytes(seed), new FuzzContext(CancellationToken.None));
                    parsed++;
                }
                catch (Exception e) when (target.Expected!(e)) { }
                if (reached > before)
                    seen.Add(System.IO.Path.GetFileName(seed));
            }
        }
        finally
        {
            IccProfileTarget.RunHook = null;
        }
        Assert.True(parsed >= 3, $"{parsed} seeds parse");
        Assert.True(seen.Count >= 3, $"{seen.Count} seeds reach a transform: {string.Join(", ", seen)}");
    }

    // ---------------------------------------------------------------------------------------------------------
    // A29
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a29_the_check_app_holds_resampling_colour_and_both_passes_and_they_pass_here()
    {
        IReadOnlyList<Check> all = CheckRegistry.All;
        Check[] resampling = [.. all.Where(c => c.Module.Contains("Resampling", StringComparison.Ordinal))];
        Check[] colour =
        [
            .. all.Where(c =>
                c.Module.Contains("Color", StringComparison.Ordinal) && !c.Module.Contains("Resampling", StringComparison.Ordinal)
            ),
        ];
        Assert.Contains(
            resampling,
            c => c.Module == "Imaging/Resampling" && !c.Name.StartsWith("simd ", StringComparison.Ordinal)
        );
        Assert.Contains(resampling, c => c.Name.Contains("ResamplePasses.Horizontal", StringComparison.Ordinal));
        Assert.Contains(resampling, c => c.Name.Contains("ResamplePasses.Vertical", StringComparison.Ordinal));
        Assert.Contains(colour, c => c.Module == "Imaging/Color");
        foreach (Check check in resampling.Concat(colour))
        {
            using var context = new CheckContext();
            check.Run(context);
        }
        // "At every width": the horizontal and vertical checks compare scalar, 128-bit and 256-bit on this host.
        string source = File.ReadAllText(RepoFile("tests", "Darkraise.AotTests", "Modules", "SimdChecks.Resampling.cs"));
        foreach (
            string width in new[]
            {
                "HorizontalScalar",
                "HorizontalV128",
                "HorizontalV256",
                "VerticalScalar",
                "VerticalV128",
                "VerticalV256",
            }
        )
            Assert.Contains(width, source, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------------------
    // A30
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a30_both_folders_make_cs1591_an_error_and_every_public_member_has_documentation()
    {
        foreach (string folder in new[] { "Resampling", "Color" })
        {
            string config = File.ReadAllText(RepoFile("src", "Darkraise", "Imaging", folder, ".editorconfig"));
            Assert.Matches(@"dotnet_diagnostic\.CS1591\.severity\s*=\s*error", config);
        }

        string xmlPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Darkraise.xml");
        Assert.True(File.Exists(xmlPath), "the core assembly's documentation file is next to the tests");
        var documented = System
            .Xml.Linq.XDocument.Load(xmlPath)
            .Descendants("member")
            .Where(m => (m.Attribute("name")?.Value ?? "").Contains("Darkraise.Imaging.", StringComparison.Ordinal))
            .ToDictionary(
                m => m.Attribute("name")!.Value,
                m => (m.Element("summary")?.Value.Trim().Length > 0) || m.Element("inheritdoc") is not null
            );

        var missing = new List<string>();
        int checkedTypes = 0;
        const System.Reflection.BindingFlags members =
            System.Reflection.BindingFlags.DeclaredOnly
            | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Static;
        foreach (
            Type type in Core.GetExportedTypes()
                .Where(t => InNs(t, "Darkraise.Imaging.Resampling") || InNs(t, "Darkraise.Imaging.Color"))
        )
        {
            checkedTypes++;
            string typeId = "T:" + type.FullName!.Replace('+', '.');
            if (!documented.TryGetValue(typeId, out bool typeOk) || !typeOk)
                missing.Add(typeId);
            foreach (System.Reflection.MemberInfo member in type.GetMembers(members))
            {
                if (member is System.Reflection.MethodInfo { IsSpecialName: true } || member is Type)
                    continue;
                if (
                    member is System.Reflection.MethodInfo m
                    && (
                        m.Name
                        is "Deconstruct"
                            or "PrintMembers"
                            or "Equals"
                            or "GetHashCode"
                            or "ToString"
                            or "GetType"
                            or "<Clone>$"
                    )
                )
                    continue;
                if (member is System.Reflection.ConstructorInfo c && c.IsStatic)
                    continue;
                char kind = member switch
                {
                    System.Reflection.PropertyInfo => 'P',
                    System.Reflection.FieldInfo => 'F',
                    System.Reflection.MethodInfo => 'M',
                    System.Reflection.ConstructorInfo => 'M',
                    System.Reflection.EventInfo => 'E',
                    _ => '?',
                };
                string name = member is System.Reflection.ConstructorInfo ? "#ctor" : member.Name;
                string prefix = $"{kind}:{type.FullName!.Replace('+', '.')}.{name}";
                bool isRecordCopyMember =
                    type.GetMethod("<Clone>$") is not null
                    && member is System.Reflection.ConstructorInfo { IsPublic: true } rc
                    && rc.GetParameters().Length == 1
                    && rc.GetParameters()[0].ParameterType == type;
                if (
                    isRecordCopyMember
                    || (member is System.Reflection.FieldInfo { IsLiteral: false, FieldType: var ft } && type.IsEnum)
                )
                    continue;
                if (
                    !documented.Any(d => (d.Key == prefix || d.Key.StartsWith(prefix + "(", StringComparison.Ordinal)) && d.Value)
                )
                    missing.Add(prefix);
            }
        }
        Assert.True(checkedTypes >= 20, $"{checkedTypes} public types");
        Assert.True(missing.Count == 0, string.Join("\n", missing.Distinct().Take(30)) + $"\n{missing.Count} undocumented");
    }

    private static string NormaliseSample(IEnumerable<string> lines) =>
        string.Join("\n", lines.Select(l => l.Trim()).Where(l => l.Length > 0));

    [Theory]
    [InlineData("## Resampling", "resampling")]
    [InlineData("## Colour management", "colour")]
    public void a30_the_readme_sample_equals_the_marked_test_body(string heading, string marker)
    {
        string[] readme = File.ReadAllLines(RepoFile("src", "Darkraise", "Imaging", "README.md"));
        int h = Array.FindIndex(readme, l => l.TrimEnd() == heading);
        Assert.True(h >= 0, $"README has no {heading}");
        int open = Array.FindIndex(readme, h + 1, l => l.TrimStart().StartsWith("```csharp", StringComparison.Ordinal));
        int next = Array.FindIndex(readme, h + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
        Assert.True(open > h && (next < 0 || open < next), $"{heading} holds a csharp sample");
        int close = Array.FindIndex(readme, open + 1, l => l.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string sample = NormaliseSample(readme[(open + 1)..close]);

        bool equal = false;
        foreach (string file in Directory.GetFiles(RepoFile("tests", "Darkraise.Tests"), "*.cs", SearchOption.AllDirectories))
        {
            if (
                file.EndsWith(".acceptance.cs", StringComparison.Ordinal)
                || file.Contains(
                    System.IO.Path.DirectorySeparatorChar + "bin" + System.IO.Path.DirectorySeparatorChar,
                    StringComparison.Ordinal
                )
                || file.Contains(
                    System.IO.Path.DirectorySeparatorChar + "obj" + System.IO.Path.DirectorySeparatorChar,
                    StringComparison.Ordinal
                )
            )
                continue;
            string[] lines = File.ReadAllLines(file);
            int start = Array.FindIndex(lines, l => l.Trim() == "// README:" + marker);
            if (start < 0)
                continue;
            int end = Array.FindIndex(lines, start + 1, l => l.Trim() == "// README:end");
            Assert.True(end > start, $"{file}: README:{marker} is not closed");
            if (NormaliseSample(lines[(start + 1)..end]) == sample)
                equal = true;
        }
        Assert.True(equal, $"no test body between // README:{marker} and // README:end equals the README's {heading} sample");
    }

    // ---------------------------------------------------------------------------------------------------------
    // A31
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a31_files_adapted_from_little_cms_open_with_the_origin_header_and_the_notices_name_it()
    {
        string folder = RepoFile("src", "Darkraise", "Imaging", "Color", "Icc");
        // The numerics §12 names: interpolation, intent linking, black point detection.
        foreach (string name in new[] { "IccLut.cs", "IccLink.cs", "IccBlackPoint.cs" })
        {
            string[] head = File.ReadLines(System.IO.Path.Combine(folder, name)).Take(5).ToArray();
            Assert.StartsWith(
                "// Origin: https://github.com/mm2/Little-CMS/blob/lcms2.19.1/src/",
                head[0],
                StringComparison.Ordinal
            );
            Assert.Contains("Little CMS 2.19.1", head[1], StringComparison.Ordinal);
            Assert.Contains("MIT", head[2], StringComparison.Ordinal);
            Assert.Contains("Owner attestation", head[3], StringComparison.Ordinal);
        }
        int withHeader = 0;
        foreach (string file in Directory.GetFiles(folder, "*.cs"))
        {
            string first = File.ReadLines(file).First();
            if (first.StartsWith("// Origin:", StringComparison.Ordinal))
            {
                withHeader++;
                Assert.Contains("Little-CMS", first, StringComparison.Ordinal);
            }
        }
        Assert.True(withHeader >= 3, $"{withHeader} files with an Origin header");

        string notices = File.ReadAllText(RepoFile("THIRD-PARTY-NOTICES.md"));
        Assert.Contains("Little CMS", notices, StringComparison.Ordinal);
        Assert.Contains("2.19.1", notices, StringComparison.Ordinal);
        int at = notices.IndexOf("## Little CMS", StringComparison.Ordinal);
        Assert.True(at >= 0);
        string section = notices[at..];
        Assert.Contains("MIT License", section, StringComparison.Ordinal);
        Assert.Contains("Permission is hereby granted", section, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------------------
    // A32
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task a32_assign_and_convert_to_a_table_based_rgb_gray_or_cmyk_profile_are_refused()
    {
        await using EngineRuntime engine = NewEngine();
        ColorProfile[] refused =
        [
            Corpus("rgb-lut8.icc"),
            Corpus("rgb-lut16.icc"),
            Corpus("rgb-lutab.icc"),
            Corpus("gray-v4.icc"),
            Corpus("cmyk-lut8.icc"),
        ];
        foreach (ColorProfile profile in refused)
        {
            Document doc = await engine.Documents.CreateAsync(
                new SizeI(32, 16),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.Color(0xFF336699),
                Ct
            );
            CommandResult assign = await doc.ExecuteAsync(new AssignProfileCommand(profile), null, Ct);
            Assert.False(assign.Succeeded, $"Assign accepted {profile.Description}");
            CommandResult convert = await doc.ExecuteAsync(new ConvertToProfileCommand(profile), null, Ct);
            Assert.False(convert.Succeeded, $"Convert accepted {profile.Description}");
            Assert.Equal(ColorProfileId.SRgb, doc.CurrentRevision.Profile);
        }
        // A matrix profile is still accepted.
        Document ok = await engine.Documents.CreateAsync(
            new SizeI(32, 16),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        Assert.True((await ok.ExecuteAsync(new AssignProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct)).Succeeded);
    }

    [Fact]
    public void a32_the_colour_engine_refuses_to_register_a_table_based_rgb_gray_or_cmyk_profile()
    {
        var engine = new ColorEngine();
        foreach (
            string name in new[]
            {
                "rgb-lut8.icc",
                "rgb-lut16.icc",
                "rgb-lutab.icc",
                "gray-v4.icc",
                "gray-v2.icc",
                "cmyk-lut8.icc",
                "cmyk-lutab.icc",
                "lab-v4.icc",
            }
        )
        {
            byte[] bytes = CorpusProfile(name);
            Assert.Throws<UnsupportedFormatException>(() => engine.RegisterProfile(bytes));
            Assert.False(engine.TryGetProfile(ColorProfile.Parse(bytes).Id, out _), name);
        }
        ColorProfile matrix = engine.RegisterProfile(CorpusProfile("compact-adobe-compat-v2.icc"));
        Assert.True(engine.TryGetProfile(matrix.Id, out _));
    }

    [Fact]
    public void a32_rgb_to_xyz_and_trc_of_a_profile_that_is_not_matrix_tone_curve_rgb_throw_invalid_operation()
    {
        foreach (
            ColorProfile profile in new[]
            {
                Corpus("rgb-lut8.icc"),
                Corpus("rgb-lutab.icc"),
                Corpus("gray-v4.icc"),
                Corpus("cmyk-lut8.icc"),
                Corpus("lab-v4.icc"),
                ColorProfile.LabD50,
            }
        )
        {
            Assert.False(profile.IsMatrixShaper, profile.Description);
            Assert.Throws<InvalidOperationException>(() => profile.RgbToXyz);
            Assert.Throws<InvalidOperationException>(() => profile.Trc);
        }
        foreach (
            ColorProfile profile in new[] { ColorProfile.SRgb, ColorProfile.DisplayP3, Corpus("compact-adobe-compat-v2.icc") }
        )
        {
            Assert.True(profile.IsMatrixShaper);
            _ = profile.RgbToXyz;
            _ = profile.Trc;
        }
    }

    // Replaces the profile entry of a saved .dfp with other bytes.
    private static void ReplaceProfileEntry(string dfp, byte[] bytes)
    {
        using var zip = System.IO.Compression.ZipFile.Open(dfp, System.IO.Compression.ZipArchiveMode.Update);
        var entry = Assert.Single(zip.Entries, e => e.FullName.StartsWith("profiles/", StringComparison.Ordinal));
        string name = entry.FullName;
        entry.Delete();
        var replacement = zip.CreateEntry(name);
        using Stream s = replacement.Open();
        s.Write(bytes);
    }

    [Fact]
    public async Task a32_a_dfp_holding_a_table_based_or_gray_or_cmyk_profile_opens_with_the_profile_unregistered_and_falls_back_to_srgb()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"darkraise-qa-{Guid.NewGuid():N}.dfp");
        try
        {
            ColorProfileId saved;
            byte[] raw;
            await using (EngineRuntime engine = NewEngine())
            {
                Document doc = await engine.Documents.CreateAsync(
                    new SizeI(32, 24),
                    72,
                    ColorDepth.Bpc8,
                    ColorProfileId.SRgb,
                    BackgroundFill.Color(0xFF3366CC),
                    Ct
                );
                ColorProfile embedded = engine.Color.RegisterProfile(IccTestProfiles.SRgbPrimariesWithGamma(2.6));
                Assert.True((await doc.ExecuteAsync(new AssignProfileCommand(embedded), null, Ct)).Succeeded);
                saved = doc.CurrentRevision.Profile;
                raw = SurfaceBytes(Assert.IsType<RasterLayer>(doc.CurrentRevision.Root.Children[0]).Surface);
                await engine.Documents.SaveAsync(doc, path, ct: Ct);
            }
            byte[] original = File.ReadAllBytes(path);

            // Control: the matrix profile comes back, registered, and the canvas converts through it.
            await using (EngineRuntime control = NewEngine())
            {
                OpenResult opened = await control.Documents.OpenAsync(path, ct: Ct);
                Assert.True(control.Color.TryGetProfile(saved, out _));
                FlattenedImage flat = control.Export.FlattenToRgba8(opened.Document.CurrentRevision, Ct);
                Assert.False(SameAsRaw(flat, raw), "the control's profile has no effect on the flattened pixels");
            }

            foreach (
                (string name, byte[] replacement) in new (string, byte[])[]
                {
                    ("table rgb", CorpusProfile("rgb-lut8.icc")),
                    ("gray", CorpusProfile("gray-v4.icc")),
                    ("cmyk", CorpusProfile("cmyk-lut8.icc")),
                    ("unparseable", new byte[300]),
                }
            )
            {
                File.WriteAllBytes(path, original);
                ReplaceProfileEntry(path, replacement);
                await using EngineRuntime engine = NewEngine();
                OpenResult opened = await engine.Documents.OpenAsync(path, ct: Ct);
                ColorProfileId id = opened.Document.CurrentRevision.Profile;
                Assert.False(engine.Color.TryGetProfile(id, out _), $"{name}: the profile was registered");
                FlattenedImage flat = engine.Export.FlattenToRgba8(opened.Document.CurrentRevision, Ct);
                Assert.True(SameAsRaw(flat, raw), $"{name}: the transforms did not fall back to sRGB");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static bool SameAsRaw(FlattenedImage flat, byte[] bgra)
    {
        for (int i = 0; i < bgra.Length; i += 4)
            if (
                flat.Rgba[i] != bgra[i + 2]
                || flat.Rgba[i + 1] != bgra[i + 1]
                || flat.Rgba[i + 2] != bgra[i]
                || flat.Rgba[i + 3] != bgra[i + 3]
            )
                return false;
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------
    // A17: decoding is what it was before the epic
    // ---------------------------------------------------------------------------------------------------------

    // One line per fixture: the decoded format, size, orientation, profile and pixels hashed, or the exception type.
    private static string DecodeDigest(CodecRegistry registry, string path)
    {
        try
        {
            using PixelBuffer b = registry.DecodeToBuffer(
                ByteSource.FromFile(path),
                extensionHint: System.IO.Path.GetExtension(path)
            );
            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(
                System.Security.Cryptography.HashAlgorithmName.SHA256
            );
            sha.AppendData(System.Text.Encoding.ASCII.GetBytes($"{b.Format}|{b.Width}|{b.Height}|{b.Orientation}|"));
            sha.AppendData(b.IccProfile ?? []);
            sha.AppendData([0xFF]);
            int stride = b.Format.MinStride(0, b.Width);
            for (int p = 0; p < b.Format.PlaneCount; p++)
            {
                int ps = b.Format.MinStride(p, b.Width);
                var size = b.Format.PlaneSize(p, b.Width, b.Height);
                for (int y = 0; y < size.Height; y++)
                    sha.AppendData(b.GetRow(p, y)[..ps]);
            }
            return Convert.ToHexStringLower(sha.GetHashAndReset())[..24];
        }
        catch (Exception e)
        {
            return "ERR:" + e.GetType().Name;
        }
    }

    private static IEnumerable<string> DecodeFixtures()
    {
        string root = VerificationAssets.Path("conformance");
        foreach (string dir in Directory.GetDirectories(root).Order(StringComparer.Ordinal))
        {
            string name = System.IO.Path.GetFileName(dir);
            if (name is "icc" or "resample" || name.EndsWith("-encode", StringComparison.Ordinal))
                continue;
            string cases = System.IO.Path.Combine(dir, "cases");
            if (!Directory.Exists(cases))
                continue;
            foreach (string file in Directory.GetFiles(cases).Order(StringComparer.Ordinal))
            {
                using FileStream s = File.OpenRead(file);
                byte[] head = new byte[24];
                int n = s.Read(head, 0, head.Length);
                if (head.AsSpan(0, n).StartsWith("version https://git"u8))
                    UnfetchedCorpus(file);
                yield return file;
            }
        }
    }

    [Fact]
    public void a17_decoding_every_fixture_returns_the_bytes_it_returned_before_the_epic()
    {
        // The digests were recorded by running DecodeDigest over the fixtures at the epic's merge base.
        string root = VerificationAssets.Path("conformance");
        var baseline = File.ReadAllLines(
                RepoFile("tests", "Darkraise.Tests", "Imaging", "resampling-colour.qa-acceptance.decode-baseline.txt")
            )
            .Select(l => l.Split(' '))
            .ToDictionary(p => p[0], p => p[1]);
        CodecRegistry registry = CodecRegistry.CreateDefault();
        var current = new Dictionary<string, string>();
        foreach (string file in DecodeFixtures())
            current[System.IO.Path.GetRelativePath(root, file).Replace('\\', '/')] = DecodeDigest(registry, file);
        Assert.True(baseline.Count >= 1000, $"{baseline.Count} fixtures in the baseline");
        // The merge base had no cases directory for the suite corpora (bmp-suite, jpeg-full, qoi-suite, webp-suite), so
        // only the fixtures it had are compared.
        Assert.Empty(baseline.Keys.Except(current.Keys));
        var differing = baseline
            .Where(kv => current[kv.Key] != kv.Value)
            .Select(kv => $"{kv.Key}: {kv.Value} -> {current[kv.Key]}")
            .ToList();
        Assert.True(
            differing.Count == 0,
            string.Join("\n", differing.Take(20)) + $"\n{differing.Count} of {baseline.Count} differ"
        );
    }

    [Fact]
    public void a17_decode_and_decode_to_buffer_agree_and_never_convert_colour()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        byte[] icc = CorpusProfile("compact-adobe-compat-v2.icc");
        byte[] file = JpegIccFixture.WithProfile(JpegFile("photo-huff-base-420-q90.jpg"), icc);
        using PixelBuffer viaBuffer = registry.DecodeToBuffer(ByteSource.FromMemory(file));
        using var sink = new BufferSink();
        registry.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink);
        using PixelBuffer viaSink = sink.TakeBuffer();
        AssertSameBuffer(viaBuffer, viaSink, "Decode vs DecodeToBuffer");
        Assert.Equal(icc, viaBuffer.IccProfile);
        Assert.Equal(icc, viaSink.IccProfile);
        // The stored pixels are the plain decode of the same file without the profile.
        using PixelBuffer without = registry.DecodeToBuffer(ByteSource.FromMemory(JpegFile("photo-huff-base-420-q90.jpg")));
        AssertSameBuffer(without, viaBuffer, "profile or not");
    }

    // ---------------------------------------------------------------------------------------------------------
    // A21 and A22: what an sRGB document exports to, and presets written before the epic
    // ---------------------------------------------------------------------------------------------------------

    // The SHA-256 of each export of ExportBaselineTests.Patterned() (an sRGB document), as the engine wrote it at the
    // epic's merge base: the values were confirmed there by running the same exports on that commit.
    private static readonly (string Name, string Format, FormatOptions Options, string Sha256)[] SrgbExportPins =
    [
        (
            "jpeg-q90-420",
            "jpeg",
            new JpegOptions(90, ChromaSubsampling.Y420),
            "59a2fcfa3628cf7bcadc2cc8609481c1a3d91f7385974c2217ad50bc79709d68"
        ),
        (
            "jpeg-q75-444",
            "jpeg",
            new JpegOptions(75, ChromaSubsampling.Y444),
            "7a88042c8ed8193fc5fe92f3edcea47f77411ba71404ff1eca55a04d5a61fc10"
        ),
        (
            "png-8-alpha",
            "png",
            new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
            "618f44ce774a86605480eb773fedabde96d99f92bebd4107b48b5b2512abc162"
        ),
        (
            "png-8-opaque",
            "png",
            new PngOptions(PixelDepthOption.Bpc8, Alpha: false),
            "509f3d798e7d6ad55afb630a6f56ec9212c2a5221398d0243a987fb78a46d73f"
        ),
        (
            "png-16-alpha",
            "png",
            new PngOptions(PixelDepthOption.Bpc16, Alpha: true),
            "46d4d9f9f686770f30defc537b5d0299cbf9796ee5386de8f3f663a0ce247a72"
        ),
        (
            "webp-lossless",
            "webp",
            new WebPOptions(Lossless: true, Quality: 100),
            "53419351b29bba1bc8b59ac14938ff024ee4f4cd52aa6f70df099761140a5d42"
        ),
        (
            "webp-q80",
            "webp",
            new WebPOptions(Lossless: false, Quality: 80),
            "5a024ff473d17d6704e0447a9ae137f6d468ea50d8137f1be0fd696c83863f34"
        ),
        ("gif", "gif", new GifOptions(Dither: false), "ab063b51469630074357a907c38eabb09b12d87ecdd3a7909117b31fe7e9c9aa"),
        ("gif-dither", "gif", new GifOptions(Dither: true), "6f880966bbcbe9c15b377248891184a3c00f312d67fdb6331e6e2c8155564835"),
    ];

    [Fact]
    public async Task a21_an_srgb_documents_export_bytes_are_those_of_the_merge_base_for_every_format()
    {
        await using EngineRuntime engine = NewEngine();
        DocumentRevision revision = ExportBaselineTests.Patterned();
        var problems = new List<string>();
        try
        {
            foreach ((string name, string format, FormatOptions options, string sha256) in SrgbExportPins)
            foreach (MetadataPolicy policy in new[] { MetadataPolicy.Preserve, MetadataPolicy.StripAll })
            foreach (ExportColorMode mode in new[] { ExportColorMode.KeepWorkingProfile, ExportColorMode.ConvertToSRgb })
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"darkraise-qa-{Guid.NewGuid():N}.{format}");
                try
                {
                    ExportResult result = await engine.Export.ExportAsync(
                        revision,
                        path,
                        new ExportSettings(format, options, null, policy, mode),
                        null,
                        Ct
                    );
                    string actual = Convert.ToHexStringLower(
                        System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(path, Ct))
                    );
                    if (actual != sha256)
                        problems.Add($"{name} {policy} {mode}: {actual}");
                    if (result.Warnings.Length != 0)
                        problems.Add($"{name} {policy} {mode}: {result.Warnings.Length} warnings");
                }
                finally
                {
                    File.Delete(path);
                }
            }
        }
        finally
        {
            revision.Release();
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.Equal(9, SrgbExportPins.Length);
    }

    // Presets as written before the epic, which named each filter by its name.
    private static string PresetNamingFilter(string filter) =>
        $$$"""{"presets":[{"name":"resized","settings":{"format":"png","options":{"kind":"png","depth":"Bpc8","alpha":true},"resize":{"axis":"LongEdge","value":40,"filter":"{{{filter}}}"},"metadata":"StripAll","colorMode":"KeepWorkingProfile"}}]}""";

    // The SHA-256 of the PNG each of those presets exports: the merge base's, but for the border of an opaque picture,
    // which all filters but Nearest used to make see-through (Lanczos3 uses the platform's sine and was recorded on Linux).
    private static readonly (string Filter, string Sha256)[] OldPresetPins =
    [
        ("Nearest", "73b028f2d479cf143ab4c6ac54b151299c74e4c7554ca44200420219ee984c7f"),
        ("Bilinear", "8784762dd82edbcdb888093eb138995219a033ec2d298b4bd1e77d305daa1d11"),
        ("Bicubic", "43fe1cac5e81cb5c46b9651f06916dcf177090e7664131ecddda5f50a54d2509"),
        ("Lanczos3", "e73b294f88e6ed25c7a84f6d8055879e932fbaccc32b78b08fe5ca36d214d92a"),
    ];

    [Fact]
    public async Task a22_presets_written_before_the_epic_load_with_the_same_filter_and_export_the_same_bytes()
    {
        await using EngineRuntime engine = NewEngine();
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"darkraise-qa-presets-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        DocumentRevision revision = ExportBaselineTests.Patterned();
        try
        {
            foreach ((string filter, string sha256) in OldPresetPins)
            {
                string presets = System.IO.Path.Combine(dir, "export-presets.json");
                File.WriteAllText(presets, PresetNamingFilter(filter));
                ExportPreset preset = Assert.Single(new ExportPresetStore(presets).Load());
                Assert.Equal(filter, preset.Settings.Resize!.Filter.ToString());
                Assert.Equal((ResizeAxis.LongEdge, 40.0), (preset.Settings.Resize.Axis, preset.Settings.Resize.Value));
                string path = System.IO.Path.Combine(dir, filter + ".png");
                await engine.Export.ExportAsync(revision, path, preset.Settings, null, Ct);
                if (filter == "Lanczos3" && !OperatingSystem.IsLinux())
                    continue;
                Assert.Equal(
                    sha256,
                    Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(path, Ct)))
                );
            }

            foreach (ResampleFilter filter in new[] { ResampleFilter.Box, ResampleFilter.Mitchell })
            {
                string presets = System.IO.Path.Combine(dir, $"{filter}.json");
                var store = new ExportPresetStore(presets);
                var preset = new ExportPreset(
                    filter.ToString(),
                    new ExportSettings(
                        "png",
                        new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                        new ResizeOnExport(ResizeAxis.LongEdge, 40, filter),
                        MetadataPolicy.StripAll,
                        ExportColorMode.KeepWorkingProfile
                    )
                );
                store.Save([preset]);
                Assert.Contains($"\"filter\":\"{filter}\"", File.ReadAllText(presets), StringComparison.Ordinal);
                Assert.Equal(preset, Assert.Single(new ExportPresetStore(presets).Load()));
                // and a Box or Mitchell export runs and differs from every other filter's
                string path = System.IO.Path.Combine(dir, $"{filter}.png");
                await engine.Export.ExportAsync(revision, path, preset.Settings, null, Ct);
                Assert.DoesNotContain(
                    OldPresetPins,
                    p =>
                        p.Sha256
                        == Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))
                );
            }
        }
        finally
        {
            revision.Release();
            Directory.Delete(dir, recursive: true);
        }
    }
}
