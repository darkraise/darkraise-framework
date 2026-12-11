using System.Runtime.InteropServices;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

// The cases cases.json excludes from IccConformanceTests, held here to what their reason claims: the matrix path
// multiplies by the built-in Adobe RGB's own matrix, LittleCMS read the written file whose colourants are rounded to
// s15Fixed16, and the 2.2 power curve turns that difference into more than 257 at the two darkest samples.
[Trait("Category", "Conformance")]
public sealed class IccExcludedCaseTests
{
    private const double MatrixTolerance = 257;

    // The two samples (pixels of cases/samples/rgb.u16) over the matrix tolerance, the same in all eight cases.
    private static readonly int[] OverTolerance = [249, 332];

    private static readonly string[] Ids =
    [
        .. new[] { "perceptual", "relative", "saturation", "absolute" }.SelectMany(intent =>
            new[] { 0, 1 }.Select(bpc => $"compact-srgb-v4-to-builtin-adobe-rgb-{intent}-bpc{bpc}")
        ),
    ];

    [Fact]
    public void The_built_in_adobe_rgb_matrix_cases_miss_by_the_written_rounding()
    {
        IccCorpus corpus = IccCorpus.Load();
        Assert.Equal(Ids.Order(StringComparer.Ordinal), corpus.Excluded.Select(e => e.Id).Order(StringComparer.Ordinal));

        foreach (string id in Ids)
        {
            IccCase row = corpus.Cases.Single(c => c.Id == id);
            if (corpus.Availability(row) is ConformanceVerdict.Skip skip)
                Assert.Skip(skip.Reason);
            ColorProfile source = ColorProfile.Parse(IccCorpus.ReadFile(row.Source));
            ColorProfile target = ColorProfile.Parse(IccCorpus.ReadFile(row.Target));
            Assert.Same(ColorProfile.AdobeRgbCompatible, target);
            PixelFormat format = IccCorpus.Format(row.SourceFormat);
            var transform = ColorTransform.Create(
                source,
                format,
                target,
                IccCorpus.Format(row.TargetFormat),
                new ColorConversionOptions { Intent = row.Intent, BlackPointCompensation = row.BlackPointCompensation }
            );
            Assert.Equal("matrix", transform.Path.ToString().ToLowerInvariant());

            ushort[] samples = IccCorpus.ReadSamples(row);
            ushort[] expected = IccCorpus.ReadExpected(row);
            var output = new ushort[samples.Length];
            transform.Transform(
                MemoryMarshal.AsBytes(samples.AsSpan()),
                MemoryMarshal.AsBytes(output.AsSpan()),
                samples.Length / 3
            );

            // (2) Every other sample is within the matrix tolerance.
            int[] over =
            [
                .. Enumerable
                    .Range(0, samples.Length / 3)
                    .Where(pixel =>
                        Enumerable
                            .Range(0, 3)
                            .Any(c => Math.Abs(output[(pixel * 3) + c] - expected[(pixel * 3) + c]) > MatrixTolerance)
                    ),
            ];
            Assert.Equal(OverTolerance, over);

            Matrix3 matrixPath = target.RgbToXyz.Inverse().Multiply(source.RgbToXyz);
            double[] sourceToXyz = Elements(source.RgbToXyz);
            double[] unrounded = Inverse(Elements(Matrix3.AdobeRgbToXyz));
            double[] stored = Inverse(Multiply(Elements(Matrix3.BradfordD50ToD65), Elements(StoredColorants(row.Target))));
            foreach (int pixel in OverTolerance)
            {
                double[] linear =
                [
                    .. Enumerable
                        .Range(0, 3)
                        .Select(c => (double)Curve(source.Trc, c).ToLinear(samples[(pixel * 3) + c] / 65535f)),
                ];
                double[] xyz = Apply(sourceToXyz, linear);
                double[] unroundedDouble = Encode(Apply(unrounded, xyz));
                matrixPath.Apply((float)linear[0], (float)linear[1], (float)linear[2], out float r, out float g, out float b);
                double[] engine =
                [
                    .. new[] { r, g, b }.Select(v => (double)target.Trc.Red.FromLinear(Math.Clamp(v, 0f, 1f)) * 65535),
                ];
                double[] written = Encode(Apply(stored, xyz));
                for (int c = 0; c < 3; c++)
                {
                    int at = (pixel * 3) + c;
                    // (3) The engine is the matrix path's arithmetic on the unrounded matrix, in the single precision the
                    // path computes in (near black that cancellation moves a channel by up to 7 from double precision,
                    // still nearer the unrounded result than LittleCMS's), and no further than 400 off.
                    Assert.True(
                        Math.Abs(output[at] - engine[c]) <= 1,
                        $"{id} sample {pixel}.{c}: engine {output[at]}, arithmetic {engine[c]:F2}"
                    );
                    Assert.True(
                        Math.Abs(output[at] - unroundedDouble[c]) <= Math.Abs(output[at] - expected[at]),
                        $"{id} sample {pixel}.{c}: engine {output[at]}, unrounded in double precision {unroundedDouble[c]:F2}, LittleCMS {expected[at]}"
                    );
                    Assert.True(
                        Math.Abs(output[at] - expected[at]) <= 400,
                        $"{id} sample {pixel}.{c}: engine {output[at]}, LittleCMS {expected[at]}"
                    );
                    // (4) The same arithmetic on the colourants the file stores is within the tolerance of LittleCMS.
                    Assert.True(
                        Math.Abs(written[c] - expected[at]) <= MatrixTolerance,
                        $"{id} sample {pixel}.{c}: stored colourants give {written[c]:F2}, LittleCMS {expected[at]}"
                    );
                }
            }
        }
    }

    private static Matrix3 StoredColorants(string file) =>
        IccReader.Read(IccCorpus.ReadFile(file), ColorProfileLimits.Default, CancellationToken.None).Colorants
        ?? throw new InvalidDataException($"{file} has no colourants");

    private static ToneCurve Curve(ToneCurveSet curves, int channel) =>
        channel switch
        {
            0 => curves.Red,
            1 => curves.Green,
            _ => curves.Blue,
        };

    // Adobe RGB's 563/256 power curve, then the 16-bit level the matrix path stores.
    private static double[] Encode(double[] linear) =>
        [.. linear.Select(v => Math.Round(Math.Pow(Math.Clamp(v, 0, 1), 256.0 / 563.0) * 65535, MidpointRounding.ToEven))];

    // A matrix's elements, row major, read exactly by applying it to the unit vectors.
    private static double[] Elements(Matrix3 matrix)
    {
        var elements = new double[9];
        for (int column = 0; column < 3; column++)
        {
            matrix.Apply(column == 0 ? 1 : 0, column == 1 ? 1 : 0, column == 2 ? 1 : 0, out float x, out float y, out float z);
            elements[column] = x;
            elements[3 + column] = y;
            elements[6 + column] = z;
        }
        return elements;
    }

    private static double[] Apply(double[] m, double[] v) =>
        [
            (m[0] * v[0]) + (m[1] * v[1]) + (m[2] * v[2]),
            (m[3] * v[0]) + (m[4] * v[1]) + (m[5] * v[2]),
            (m[6] * v[0]) + (m[7] * v[1]) + (m[8] * v[2]),
        ];

    private static double[] Multiply(double[] a, double[] b)
    {
        var product = new double[9];
        for (int row = 0; row < 3; row++)
        for (int column = 0; column < 3; column++)
            product[(row * 3) + column] =
                (a[row * 3] * b[column]) + (a[(row * 3) + 1] * b[3 + column]) + (a[(row * 3) + 2] * b[6 + column]);
        return product;
    }

    private static double[] Inverse(double[] m)
    {
        double a = (m[4] * m[8]) - (m[5] * m[7]);
        double b = (m[5] * m[6]) - (m[3] * m[8]);
        double c = (m[3] * m[7]) - (m[4] * m[6]);
        double determinant = (m[0] * a) + (m[1] * b) + (m[2] * c);
        return
        [
            a / determinant,
            ((m[2] * m[7]) - (m[1] * m[8])) / determinant,
            ((m[1] * m[5]) - (m[2] * m[4])) / determinant,
            b / determinant,
            ((m[0] * m[8]) - (m[2] * m[6])) / determinant,
            ((m[2] * m[3]) - (m[0] * m[5])) / determinant,
            c / determinant,
            ((m[1] * m[6]) - (m[0] * m[7])) / determinant,
            ((m[0] * m[4]) - (m[1] * m[3])) / determinant,
        ];
    }
}
