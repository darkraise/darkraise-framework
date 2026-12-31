using System.Collections.Concurrent;
using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Tests.Conformance;
using Xunit;

namespace Darkraise.Tests.Graphics.Svg;

/// <summary>
/// The documents of resvg's tests come out as resvg draws them, or, where the reason in <c>cases.json</c> says why they do
/// not, as the approved picture shows them. A row is a folder of the corpus.
/// </summary>
/// <remarks>
/// <c>DARKRAISE_SVG_PICTURES</c> names a folder that takes the picture of every document that differs from resvg's, for
/// <c>tools/conformance/svg_generate.py</c>.
/// </remarks>
[Trait("Category", "Conformance")]
public sealed class SvgConformanceTests
{
    // The share of a picture's pixels, in percent, that may differ.
    private const double Tolerance = 0.2;

    public static IEnumerable<TheoryDataRow<string>> Folders() =>
        SvgCorpus.Folders.Keys.Order(StringComparer.Ordinal).Select(folder => new TheoryDataRow<string>(folder));

    [Theory]
    [MemberData(nameof(Folders))]
    public void Documents_come_out_as_their_pictures(string folder)
    {
        CorpusGate.SkipOrFail(SvgCorpus.Asset, SvgCorpus.Path, "cases/resvg.zip");
        SvgCorpus corpus = SvgCorpus.Instance;
        string[] names = [.. corpus.Names.Where(name => name[..name.LastIndexOf('/')] == folder)];
        Assert.Equal(SvgCorpus.Folders[folder], names.Length);
        string? output = Environment.GetEnvironmentVariable("DARKRAISE_SVG_PICTURES");
        var failures = new ConcurrentBag<string>();

        Parallel.ForEach(
            names,
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken },
            name =>
            {
                using PixelBuffer reference = corpus.GetReference(name);
                using PixelBuffer drawn = SvgPictures.Draw(
                    corpus.GetDocument(name),
                    reference.Width,
                    reference.Height,
                    corpus.Rasterizer,
                    TestContext.Current.CancellationToken
                );
                double share = SvgPictures.Compare(drawn, reference);
                if (share <= Tolerance)
                    return;
                if (output is not null)
                    SvgPictures.Save(drawn, Path.Combine(output, name + ".png"));
                if (SvgCorpus.Approved.ContainsKey(name))
                {
                    using PixelBuffer approved = corpus.GetApproved(name);
                    share = SvgPictures.Compare(drawn, approved);
                }

                if (share > Tolerance)
                    failures.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: {share:F3} % of the pixels differ"));
            }
        );

        Assert.True(failures.IsEmpty || output is not null, string.Join("\n", failures.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void Every_approved_picture_has_its_reason_and_every_reason_its_pictures()
    {
        CorpusGate.SkipOrFail(SvgCorpus.Asset, SvgCorpus.Path, "cases/resvg.zip");
        SvgCorpus corpus = SvgCorpus.Instance;

        Assert.All(SvgCorpus.Approved.Keys, name => Assert.True(corpus.HasApproved(name), name));
        Assert.Equal(SvgCorpus.Reasons.Keys.Order(), SvgCorpus.Approved.Values.Distinct().Order());
    }
}
