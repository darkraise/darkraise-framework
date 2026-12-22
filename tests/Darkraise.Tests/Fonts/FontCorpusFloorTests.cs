using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// The fonts corpus keeps every case class and feature the font parsing plan promises (D12): each has at least one
/// case whose references are present, or for a W3C or malformed case its file and expectation.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class FontCorpusFloorTests
{
    private static readonly string[] Classes =
    [
        "truetype",
        "cff",
        "cid-cff",
        "cff2",
        "variable-truetype",
        "type1-pfb",
        "type1-pfa",
        "type1-stream",
        "bare-cff",
        "woff",
        "woff2",
        "ttc",
        "otc",
        "woff2-collection",
        "w3c-woff",
        "w3c-woff2",
        "synthetic",
        "malformed",
    ];

    private static readonly string[] Features =
    [
        "cmap-format-0",
        "cmap-format-2",
        "cmap-format-4",
        "cmap-format-6",
        "cmap-format-12",
        "cmap-format-13",
        "cmap-format-14",
        "cmap-symbol",
        "cmap-mac-roman-only",
        "cmap-no-best",
        "post-format-1",
        "post-format-2",
        "post-format-2.5",
        "post-format-3",
        "glyf-instructions",
        "glyf-composite",
        "glyf-composite-scaled",
        "glyf-composite-xy-scale",
        "glyf-composite-2x2",
        "glyf-composite-point-matching",
        "glyf-composite-nested",
        "glyf-use-my-metrics",
        "glyf-contour-all-off-curve",
        "cff-cid",
        "cff-fdselect",
        "cff-fd-matrix",
        "cff-local-subrs",
        "cff-global-subrs",
        "cff-encoding-StandardEncoding",
        "cff-encoding-custom",
        "cff-endchar-accent",
        "cff-op-flex",
        "cff-op-hflex",
        "cff-op-hflex1",
        "cff-op-flex1",
        "cff-op-hintmask",
        "cff-op-cntrmask",
        "cff-op-blend",
        "cff-op-vsindex",
        "cff2",
        "bare-cff",
        "type1-seac",
        "type1-flex",
        "type1-hint-replacement",
        "type1-subrs",
        "type1-div",
        "type1-encoding-standard",
        "type1-encoding-custom",
        "table-vhea",
        "table-vmtx",
        "table-VORG",
        "table-fvar",
        "table-avar",
        "avar-version-2",
        "table-gvar",
        "gvar-iup",
        "gvar-intermediate-region",
        "table-HVAR",
        "table-VVAR",
        "table-MVAR",
        "named-instances",
        "variation-locations",
        "woff",
        "woff2",
        "woff2-transform-glyf",
        "woff2-transform-loca",
        "woff2-transform-hmtx",
        "woff2-collection",
        "ttc",
        "otc",
        "collection",
        "small",
        "malformed-malformed",
        "malformed-unsupported",
        "malformed-limit",
        "malformed-warning",
        "malformed-stage-load",
        "malformed-stage-glyph",
    ];

    private static readonly string[] Tolerances = ["integer", "cff", "type1", "scaledComposite", "variation", "normalized"];

    [Fact]
    public void Every_promised_class_and_feature_has_a_case()
    {
        ConformanceGates gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        if (gates is ConformanceGates.Unknown unknown)
            Assert.Fail($"DARKRAISE_CONFORMANCE_GATES names an unknown gate: {unknown.Name}");
        if (gates is ConformanceGates.Only only && !only.Gates.Contains(AssetGate.Commit))
            Assert.Skip("gate commit not selected");

        string corpus = Path.Combine(VerificationAssets.LocateRoot(), "conformance", "fonts");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(corpus, "cases.json")));
        JsonElement root = document.RootElement;
        var problems = new List<string>();
        var pointers = new List<string>();

        foreach (string name in Tolerances)
            if (!root.GetProperty("tolerances").TryGetProperty(name, out _))
                problems.Add($"cases.json has no tolerance {name}");

        var classes = new HashSet<string>(StringComparer.Ordinal);
        var features = new HashSet<string>(StringComparer.Ordinal);
        var verdicts = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement row in root.GetProperty("cases").EnumerateArray())
        {
            string id = row.GetProperty("id").GetString()!;
            var files = new List<string> { row.GetProperty("file").GetString()! };
            bool hasFaces = row.TryGetProperty("faces", out JsonElement faces) && faces.GetArrayLength() > 0;
            bool hasExpectation = row.TryGetProperty("expect", out _);
            if (hasFaces == hasExpectation)
            {
                problems.Add($"{id}: a case names either references or an expectation");
                continue;
            }
            if (hasFaces)
                foreach (JsonElement face in faces.EnumerateArray())
                    files.Add(face.GetProperty("reference").GetString()!);

            bool present = true;
            foreach (string file in files)
            {
                string path = Path.Combine(corpus, file.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path))
                {
                    problems.Add($"{id}: {file} is missing");
                    present = false;
                }
                else if (IsLfsPointer(path))
                {
                    pointers.Add(file);
                    present = false;
                }
            }
            if (!present)
                continue;

            string caseClass = row.GetProperty("class").GetString()!;
            classes.Add(caseClass);
            foreach (JsonElement feature in row.GetProperty("features").EnumerateArray())
                features.Add(feature.GetString()!);
            if (caseClass.StartsWith("w3c-", StringComparison.Ordinal))
                verdicts.Add($"{caseClass}:{row.GetProperty("expect").GetString()}");
        }

        if (pointers.Count > 0)
        {
            if (gates is ConformanceGates.Only)
                problems.Add($"LFS object missing: {pointers.Count} files, such as {pointers[0]}");
            else
                Assert.Skip($"LFS object not fetched: {pointers.Count} files, such as {pointers[0]}");
        }
        foreach (string wanted in Classes)
            if (!classes.Contains(wanted))
                problems.Add($"no case of the class {wanted} with its references");
        foreach (string wanted in Features)
            if (!features.Contains(wanted))
                problems.Add($"no case exercises {wanted} with its references");
        foreach (string suite in new[] { "w3c-woff", "w3c-woff2" })
        foreach (string verdict in new[] { "accept", "refuse" })
            if (!verdicts.Contains($"{suite}:{verdict}"))
                problems.Add($"no {suite} file the suite expects a decoder to {verdict}");

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    private static bool IsLfsPointer(string path)
    {
        ReadOnlySpan<byte> pointer = "version https://git-lfs.github.com/spec/v1"u8;
        Span<byte> head = stackalloc byte[42];
        using FileStream stream = File.OpenRead(path);
        int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return head[..read].SequenceEqual(pointer);
    }
}
