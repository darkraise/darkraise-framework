using System.Text.Json.Nodes;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class ConformanceManifestTests : IDisposable
{
    private const string Register = "docs/dforge/registers/r.md";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"conformance_check_{Guid.NewGuid():N}");
    private string Verification => Path.Combine(_dir, "verification");
    private string Repository => Path.Combine(_dir, "repository");
    private string Format => Path.Combine(Verification, "conformance", "fmt");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Every_manifest_is_well_formed()
    {
        string root = VerificationAssets.LocateRoot();
        string repository = Path.GetFullPath(Path.Combine(root, "..", "..", ".."));
        Assert.Empty(ConformanceManifestCheck.Check(root, repository));
    }

    [Theory]
    [InlineData("schema", "schemaVersion")]
    [InlineData("duplicate", "duplicate id a")]
    [InlineData("missing", "missing file conformance/fmt/cases/b.png")]
    [InlineData("unnamed", "unnamed file conformance/fmt/references/stray.pam")]
    [InlineData("decode-without-reference", "decode row a has no reference")]
    [InlineData("refuse-with-reference", "refuse row b has a reference")]
    [InlineData("tolerance", "no depth-16 tolerance row conformance/fmt")]
    [InlineData("register", "no register asset conformance.fmt")]
    [InlineData("pending-form", "bad pending r.md#1")]
    [InlineData("pending-outside", "bad pending docs/other/r.md#1")]
    [InlineData("pending-file", "bad pending docs/dforge/registers/gone.md#1")]
    [InlineData("pending-row", "bad pending docs/dforge/registers/r.md#2")]
    [InlineData("pending-nested", "bad pending docs/dforge/registers/sub/r.md#1")]
    [InlineData("pending-extension", "bad pending docs/dforge/registers/r.txt#1")]
    [InlineData("pending-row-not-a-number", "bad pending docs/dforge/registers/r.md#x")]
    [InlineData("unparseable", "conformance/fmt/manifest.json: ")]
    [InlineData("missing-field", "missing cases[].sha256")]
    public void Manifest_guard_catches(string violation, string expected)
    {
        var manifest = Build();
        var cases = manifest["cases"]!.AsArray();
        var a = cases[0]!.AsObject();
        var b = cases[1]!.AsObject();
        switch (violation)
        {
            case "schema":
                manifest["schemaVersion"] = 2;
                break;
            case "duplicate":
                cases.Add(a.DeepClone());
                break;
            case "missing":
                File.Delete(Path.Combine(Format, "cases", "b.png"));
                break;
            case "unnamed":
                File.WriteAllText(Path.Combine(Format, "references", "stray.pam"), "x");
                break;
            case "decode-without-reference":
                a.Remove("reference");
                File.Delete(Path.Combine(Format, "references", "a.pam"));
                break;
            case "refuse-with-reference":
                b["reference"] = "references/a.pam";
                break;
            case "tolerance":
                WriteTolerances(depth: "8");
                break;
            case "register":
                WriteRegister("conformance.other");
                break;
            case "pending-form":
                b["pending"] = "r.md#1";
                break;
            case "pending-outside":
                Write(Path.Combine(Repository, "docs", "other", "r.md"), "| 1 | row |\n");
                b["pending"] = "docs/other/r.md#1";
                break;
            case "pending-file":
                b["pending"] = "docs/dforge/registers/gone.md#1";
                break;
            case "pending-row":
                b["pending"] = $"{Register}#2";
                break;
            case "pending-nested":
                Write(Path.Combine(Repository, "docs", "dforge", "registers", "sub", "r.md"), "| 1 | row |\n");
                b["pending"] = "docs/dforge/registers/sub/r.md#1";
                break;
            case "pending-extension":
                Write(Path.Combine(Repository, "docs", "dforge", "registers", "r.txt"), "| 1 | row |\n");
                b["pending"] = "docs/dforge/registers/r.txt#1";
                break;
            case "pending-row-not-a-number":
                Write(Path.Combine(Repository, "docs", "dforge", "registers", "r.md"), "| 1 | row |\n| x | row |\n");
                b["pending"] = $"{Register}#x";
                break;
            case "unparseable":
            case "missing-field":
                a.Remove("sha256");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(violation), violation, null);
        }
        Write(
            Path.Combine(Format, "manifest.json"),
            violation == "unparseable" ? "{ \"schemaVersion\": 1," : manifest.ToJsonString()
        );

        var problems = ConformanceManifestCheck.Check(Verification, Repository);

        Assert.NotEmpty(problems);
        Assert.All(problems, p => Assert.Contains(expected, p, StringComparison.Ordinal));
    }

    // A tree the check accepts: one decode row with its reference, one refuse row with a valid pending mark.
    private JsonObject Build()
    {
        Write(Path.Combine(Format, "cases", "a.png"), "a");
        Write(Path.Combine(Format, "cases", "b.png"), "b");
        Write(Path.Combine(Format, "references", "a.pam"), "a");
        Write(Path.Combine(Repository, "docs", "dforge", "registers", "r.md"), "| # | Item |\n|---|---|\n| 1 | row |\n");
        WriteTolerances(depth: "16");
        WriteRegister("conformance.fmt");
        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["format"] = "fmt",
            ["toleranceId"] = "conformance/fmt",
            ["reference"] = new JsonObject
            {
                ["library"] = "lib",
                ["version"] = "1",
                ["compiler"] = "cc",
                ["os"] = "os",
                ["canonical"] = "rgba16",
            },
            ["cases"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = "a",
                    ["input"] = "cases/a.png",
                    ["sha256"] = "0",
                    ["outcome"] = "decode",
                    ["reference"] = "references/a.pam",
                },
                new JsonObject
                {
                    ["id"] = "b",
                    ["input"] = "cases/b.png",
                    ["sha256"] = "0",
                    ["outcome"] = "refuse",
                    ["referenceMessage"] = "refused",
                    ["pending"] = $"{Register}#1",
                }
            ),
        };
    }

    private void WriteTolerances(string depth) =>
        Write(
            Path.Combine(Verification, "tolerances.json"),
            $$"""
            { "schemaVersion": 1, "rows": [ { "id": "conformance/fmt", "depth": {{depth}}, "basis": "native", "maxPerChannelDelta": 0 } ] }
            """
        );

    private void WriteRegister(string assetId) =>
        Write(
            Path.Combine(Verification, "register.json"),
            $$"""
            {
              "schemaVersion": 1,
              "assets": [
                {
                  "id": "{{assetId}}", "kind": "corpus", "requirementIds": ["R9"], "owningDoc": "conformance/README.md",
                  "pathGlob": "conformance/fmt/**", "storage": "lfs", "gate": "commit"
                }
              ]
            }
            """
        );

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
