using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// The rows of conformance/tiff (gate commit) and conformance/tiff-full (gate nightly, generated). A nightly row runs
// when DARKRAISE_CONFORMANCE_GATES selects its gate and its file has been written; otherwise it is skipped, as
// ConformanceTests skips it.
internal static class TiffCorpus
{
    internal const string Commit = "tiff";
    internal const string Nightly = "tiff-full";

    private static readonly string[] DecodeTimeRefusals = ["refuse-cut-segment", "refuse-jpeg-malformed"];

    private static readonly Dictionary<string, Lazy<ConformanceManifest>> Manifests = new()
    {
        [Commit] = new(() => Load(Commit)),
        [Nightly] = new(() => Load(Nightly)),
    };

    private static readonly ConformanceGates Gates = ConformanceGates.Parse(
        Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES")
    );

    public static TheoryData<string, string> Rows(Func<ConformanceCase, bool> select)
    {
        TheoryData<string, string> rows = [];
        foreach (string set in (string[])[Commit, Nightly])
        foreach (ConformanceCase row in Manifests[set].Value.Cases.Where(select))
            rows.Add(set, row.Id);
        return rows;
    }

    // Refused when its data is read, not when page 0's tags are.
    public static bool RefusedAtDecode(ConformanceCase row) =>
        row.Outcome == "refuse" && row.Groups!.Any(DecodeTimeRefusals.Contains);

    public static ConformanceCase Case(string set, string id) => Manifests[set].Value.Cases.Single(c => c.Id == id);

    // The row's input, or a skip when the row does not run here.
    public static byte[] Input(string set, ConformanceCase row)
    {
        string path = PathOf(set, row.Input);
        if (set == Nightly)
        {
            Assert.SkipWhen(
                Gates is ConformanceGates.Only only && !only.Gates.Contains(AssetGate.Nightly),
                "DARKRAISE_CONFORMANCE_GATES does not select the nightly gate"
            );
            Assert.SkipUnless(
                File.Exists(path),
                $"{row.Input} is not written: python3 tools/conformance/generate.py tiff-full --materialize tests/assets/verification/conformance/tiff-full"
            );
        }

        return File.ReadAllBytes(path);
    }

    public static string PathOf(string set, string relative) =>
        VerificationAssets.Path(Path.Combine("conformance", set, relative));

    private static ConformanceManifest Load(string set) => ConformanceManifest.Load(PathOf(set, "manifest.json"));
}
