using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class ConformanceTests
{
    private static readonly ConformanceGates Gates = ConformanceGates.Parse(
        Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES")
    );
    private static readonly Lazy<VerificationAssets> Assets = new(VerificationAssets.Locate);
    private static readonly Lazy<SortedDictionary<string, ConformanceManifest>> Manifests = new(LoadManifests);

    // The default registry and the decoders it does not hold yet: a decode row no codec recognises fails.
    private static readonly CodecRegistry Registry = CodecRegistry
        .CreateDefault()
        .ToBuilder()
        .Add(new IcoCodec())
        .Add(new CurCodec())
        .Add(new TgaCodec())
        .Add(new PnmCodec())
        .Add(new QoiCodec())
        .Build();

    public static IEnumerable<TheoryDataRow<string, string>> Cases() =>
        Manifests.Value.SelectMany(m =>
            m.Value.Cases.Select(c => new TheoryDataRow<string, string>(m.Key, c.Id) { TestDisplayName = $"{m.Key}/{c.Id}" })
        );

    [Theory]
    [MemberData(nameof(Cases))]
    public void Case(string format, string id)
    {
        var row = Manifests.Value[format].Cases.First(c => c.Id == id);
        var gate = Assets.Value.Register.ById($"conformance.{format}").Gate;
        var verdict = ConformanceRunner.Evaluate(
            Registry,
            row,
            VerificationAssets.Path(Path.Combine("conformance", format)),
            Assets.Value.Tolerances,
            gate,
            Gates
        );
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

    private static SortedDictionary<string, ConformanceManifest> LoadManifests()
    {
        var manifests = new SortedDictionary<string, ConformanceManifest>(StringComparer.Ordinal);
        foreach (var directory in Directory.EnumerateDirectories(VerificationAssets.Path("conformance")))
        {
            string path = Path.Combine(directory, "manifest.json");
            if (File.Exists(path))
                manifests[Path.GetFileName(directory)] = ConformanceManifest.Load(path);
        }
        return manifests;
    }
}
