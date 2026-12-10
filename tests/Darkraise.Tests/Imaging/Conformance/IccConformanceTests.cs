using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

// The colour engine against LittleCMS 2.19.1 over conformance/icc: every case goes through ColorTransform.Create, as
// a caller's would, and is held to the tolerance of the path the case names.
[Trait("Category", "Conformance")]
public sealed class IccConformanceTests
{
    private static readonly Lazy<IccCorpus> Corpus = new(IccCorpus.Load);

    private static readonly ConcurrentDictionary<string, ColorProfile> Profiles = new(StringComparer.Ordinal);

    // The fast8 classes of pair and their bounds as the owner ruled them on 2026-12-09 (spec §6 and A12), each the
    // engine's measured worst case over the class. A new class or a wider bound changes this table.
    private static readonly Dictionary<string, double> Fast8Classes = new(StringComparer.Ordinal)
    {
        ["tableTarget"] = 14,
        ["labSource"] = 4,
        ["tableSource"] = 7,
        ["absoluteWhitePoint"] = 4,
    };

    // The excluded cases have their own test (IccExcludedCaseTests).
    public static IEnumerable<TheoryDataRow<string>> Cases()
    {
        var excluded = Corpus.Value.Excluded.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        return Corpus.Value.Cases.Where(c => !excluded.Contains(c.Id)).Select(c => new TheoryDataRow<string>(c.Id));
    }

    public static IEnumerable<TheoryDataRow<string>> Malformed() =>
        Corpus.Value.Malformed.Select(m => new TheoryDataRow<string>(m.File));

    public static readonly TheoryData<string> BuiltIns = ["srgb", "adobe-rgb", "display-p3", "lab-d50"];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_case_is_within_its_tolerance(string id)
    {
        IccCase row = Corpus.Value.Cases.Single(c => c.Id == id);
        Apply(Corpus.Value.Availability(row));
        PixelFormat sourceFormat = IccCorpus.Format(row.SourceFormat);
        PixelFormat targetFormat = IccCorpus.Format(row.TargetFormat);

        var transform = ColorTransform.Create(
            Profile(row.Source),
            sourceFormat,
            Profile(row.Target),
            targetFormat,
            new ColorConversionOptions { Intent = row.Intent, BlackPointCompensation = row.BlackPointCompensation }
        );
        Assert.Equal(row.Path, transform.Path.ToString().ToLowerInvariant());

        byte[] source = SourceBytes(row, sourceFormat.SampleType);
        int pixels = source.Length / sourceFormat.BytesPerPixel(0);
        var result = new byte[pixels * targetFormat.BytesPerPixel(0)];
        transform.Transform(source, result, pixels);

        int channels = targetFormat.ChannelCount;
        double worst = 0;
        int at = 0;
        double got = 0,
            want = 0;
        if (targetFormat.SampleType == SampleType.Float32)
        {
            float[] expected = IccCorpus.ReadFloats(row.Expected);
            ReadOnlySpan<float> actual = MemoryMarshal.Cast<byte, float>(result);
            Assert.Equal(expected.Length, actual.Length);
            for (int i = 0; i < expected.Length; i++)
                Track(Math.Abs((double)actual[i] - expected[i]), i, actual[i], expected[i]);
        }
        else
        {
            ushort[] expected = IccCorpus.ReadExpected(row);
            Assert.Equal(expected.Length, pixels * channels);
            ReadOnlySpan<ushort> words = MemoryMarshal.Cast<byte, ushort>(result);
            for (int i = 0; i < expected.Length; i++)
            {
                // An 8-bit case is held to the 16-bit expected value rounded to 8 bits.
                int actual = targetFormat.SampleType == SampleType.UInt8 ? result[i] : words[i];
                int wanted = targetFormat.SampleType == SampleType.UInt8 ? (expected[i] + 128) / 257 : expected[i];
                Track(Math.Abs(actual - wanted), i, actual, wanted);
            }
        }

        string depth = targetFormat.SampleType switch
        {
            SampleType.UInt8 => "u8",
            SampleType.UInt16 => "u16",
            _ => "f32",
        };
        double tolerance = Corpus.Value.Tolerance(row.ToleranceRow, depth);
        Assert.True(
            worst <= tolerance,
            $"{id}: the worst error is {worst:G6} (allowed {tolerance:G6}) at sample {at / channels}, channel {at % channels}: "
                + $"got {got:G9}, LittleCMS {want:G9}"
        );

        void Track(double error, int index, double actual, double wanted)
        {
            // A NaN compares false with everything, so it is caught here and not by the tolerance.
            if (error > worst || double.IsNaN(error))
            {
                worst = double.IsNaN(error) ? double.PositiveInfinity : error;
                at = index;
                got = actual;
                want = wanted;
            }
        }
    }

    [Fact]
    public void The_fast8_classes_are_the_ruled_ones()
    {
        var rows = Corpus.Value.Tolerances.Where(t => t.Key.StartsWith("fast8:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(
            Fast8Classes.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"fast8:{c.Key} u8={c.Value}"),
            rows.OrderBy(r => r.Key, StringComparer.Ordinal)
                .Select(r => $"{r.Key} {string.Join(",", r.Value.Select(d => $"{d.Key}={d.Value}"))}")
        );
        Assert.DoesNotContain(
            Corpus.Value.Tolerances.Keys,
            key => key.Contains(':', StringComparison.Ordinal) && !key.StartsWith("fast8:", StringComparison.Ordinal)
        );
        Assert.Equal(2, Corpus.Value.Tolerance("fast8", "u8"));

        foreach (IccCase row in Corpus.Value.Cases)
        {
            if (row.Path != "fast8")
            {
                Assert.True(
                    row.Fast8Class is null,
                    $"{row.Id} takes the {row.Path} path and names the fast8 class {row.Fast8Class}"
                );
                continue;
            }
            Apply(Corpus.Value.Availability(row));
            Assert.True(
                ClassOf(row) == row.Fast8Class,
                $"{row.Id}: cases.json names the class {row.Fast8Class ?? "none"}, its profiles give {ClassOf(row) ?? "none"}"
            );
        }
    }

    // The rule icc_generate.py's fast8_class applies, from the engine's view of the two profiles: the first that holds.
    private static string? ClassOf(IccCase row)
    {
        ColorProfile source = Profile(row.Source);
        ColorProfile target = Profile(row.Target);
        if (Table(target))
            return "tableTarget";
        if (source.ColorSpace == ColorSpaceClass.Lab)
            return "labSource";
        if (Table(source))
            return "tableSource";
        if (
            row.Intent == RenderingIntent.AbsoluteColorimetric
            && IccLink.MediaWhitePoint(IccLink.DataOf(source)) != IccLink.MediaWhitePoint(IccLink.DataOf(target))
        )
            return "absoluteWhitePoint";
        return null;

        static bool Table(ColorProfile profile) => profile.ColorSpace != ColorSpaceClass.Gray && !profile.IsMatrixShaper;
    }

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Every_malformed_profile_raises_its_exception(string file)
    {
        IccMalformedProfile row = Corpus.Value.Malformed.Single(m => m.File == file);
        Apply(Corpus.Value.Availability(row.File));

        Exception? raised = Record.Exception(() => ColorProfile.Parse(IccCorpus.ReadFile(row.File)));

        Assert.True(raised is not null, $"{file} parsed; the list expects {row.Exception}");
        Assert.True(
            raised.GetType().Name == row.Exception,
            $"{file}: {raised.GetType().Name} ({raised.Message}), not {row.Exception}"
        );
    }

    [Fact]
    public void The_malformed_list_holds_every_class()
    {
        string[] names = [.. Corpus.Value.Malformed.Select(m => Path.GetFileNameWithoutExtension(m.File))];
        foreach (
            string needed in new[] { "truncated-", "offset-past-end", "oversized-grid", "wrong-channel-count", "abstract-lab" }
        )
            Assert.Contains(names, name => name.StartsWith(needed, StringComparison.Ordinal));
    }

    // LittleCMS produced the built-ins' cases from these files, so they must be what ToIcc() writes.
    [Theory]
    [MemberData(nameof(BuiltIns))]
    public void The_built_ins_are_the_committed_files(string name)
    {
        string file = $"cases/profiles/builtin-{name}.icc";
        Apply(Corpus.Value.Availability(file));
        ColorProfile profile = name switch
        {
            "srgb" => ColorProfile.SRgb,
            "adobe-rgb" => ColorProfile.AdobeRgbCompatible,
            "display-p3" => ColorProfile.DisplayP3,
            _ => ColorProfile.LabD50,
        };

        Assert.Equal(IccCorpus.ReadFile(file), profile.ToIcc().ToArray());
        Assert.Same(profile, ColorProfile.Parse(IccCorpus.ReadFile(file)));
    }

    private static ColorProfile Profile(string file) =>
        Profiles.GetOrAdd(file, static name => ColorProfile.Parse(IccCorpus.ReadFile(name)));

    // The samples in the source format: a 16-bit file as it is, its 8-bit form (every sample is a level times 257),
    // or the float file.
    private static byte[] SourceBytes(IccCase row, SampleType depth)
    {
        if (depth == SampleType.Float32)
            return MemoryMarshal.AsBytes(IccCorpus.ReadFloats(row.Samples).AsSpan()).ToArray();
        ushort[] samples = IccCorpus.ReadSamples(row);
        if (depth == SampleType.UInt16)
            return MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
        var bytes = new byte[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            Assert.Equal(0, samples[i] % 257);
            bytes[i] = (byte)(samples[i] / 257);
        }
        return bytes;
    }

    private static void Apply(ConformanceVerdict? verdict)
    {
        switch (verdict)
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }
}
