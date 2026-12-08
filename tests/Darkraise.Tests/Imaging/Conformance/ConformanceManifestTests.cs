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

    [Fact]
    public void Png_manifest_has_no_pending_mark()
    {
        var manifest = ConformanceManifest.Load(VerificationAssets.Path(Path.Combine("conformance", "png", "manifest.json")));

        Assert.All(manifest.Cases, row => Assert.Null(row.Pending));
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
    [InlineData("decode-with-frames-and-reference", "decode row a has both reference and frames")]
    [InlineData("missing-frame", "missing file conformance/fmt/references/a-1.pam")]
    [InlineData("refuse-with-frames", "refuse row b has a reference")]
    [InlineData("frames-without-delays", "frames row a lacks loopCount or delayTicks matching its frames")]
    [InlineData("oracle", "oracle must be \"generator\"")]
    [InlineData("generator-unlisted", "generatorOracle does not list a")]
    [InlineData("generator-stray", "generatorOracle lists zz, which is no generator-oracle case")]
    [InlineData("pixel-format", "pixelFormat Foo names no pixel format")]
    [InlineData("frame-sizes-count", "frameSizes of a has 1 entries for 2 frames")]
    [InlineData("exception-type", "case b: exception InvalidDataException is not a refusal's type")]
    [InlineData("exception-on-decode", "case a: exception MalformedFileException is not a refusal's type")]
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
            case "decode-with-frames-and-reference":
                a["frames"] = new JsonArray("references/a.pam");
                a["loopCount"] = 0;
                a["delayTicks"] = new JsonArray(0);
                break;
            case "missing-frame":
                a.Remove("reference");
                a["frames"] = new JsonArray("references/a.pam", "references/a-1.pam");
                a["loopCount"] = 0;
                a["delayTicks"] = new JsonArray(0, 0);
                break;
            case "refuse-with-frames":
                b["frames"] = new JsonArray("references/a.pam");
                break;
            case "frames-without-delays":
                a.Remove("reference");
                a["frames"] = new JsonArray("references/a.pam");
                break;
            case "oracle":
                a["oracle"] = "reference";
                break;
            case "generator-unlisted":
                a["oracle"] = "generator";
                break;
            case "generator-stray":
                Write(Path.Combine(Format, "source.json"), """{ "generatorOracle": [ { "id": "zz" } ] }""");
                break;
            case "exception-type":
                b["exception"] = "InvalidDataException";
                break;
            case "exception-on-decode":
                a["exception"] = "MalformedFileException";
                break;
            case "pixel-format":
                a["pixelFormat"] = "Foo";
                break;
            case "frame-sizes-count":
                a.Remove("reference");
                a["frames"] = new JsonArray("references/a.pam", "references/a-1.pam");
                a["frameSizes"] = new JsonArray(new JsonArray(1, 1));
                Write(Path.Combine(Format, "references", "a-1.pam"), "1");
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

    [Fact]
    public void Frames_name_their_references()
    {
        var manifest = Build();
        var a = manifest["cases"]!.AsArray()[0]!.AsObject();
        a.Remove("reference");
        a["frames"] = new JsonArray("references/a-0.pam", "references/a-1.pam");
        a["loopCount"] = 0;
        a["delayTicks"] = new JsonArray(1, 2);
        File.Delete(Path.Combine(Format, "references", "a.pam"));
        Write(Path.Combine(Format, "references", "a-0.pam"), "0");
        Write(Path.Combine(Format, "references", "a-1.pam"), "1");
        Write(Path.Combine(Format, "manifest.json"), manifest.ToJsonString());

        Assert.Empty(ConformanceManifestCheck.Check(Verification, Repository));
    }

    // An icon row: frames with their sizes and no animation, a generator-oracle case source.json lists.
    [Fact]
    public void Simple_format_fields_pass_when_well_formed()
    {
        var manifest = Build();
        var a = manifest["cases"]!.AsArray()[0]!.AsObject();
        a.Remove("reference");
        a["frames"] = new JsonArray("references/a.pam", "references/a-1.pam");
        a["frameSizes"] = new JsonArray(new JsonArray(2, 2), new JsonArray(1, 1));
        a["pixelFormat"] = "GrayFloat32";
        a["groups"] = new JsonArray("ico", "png");
        a["oracle"] = "generator";
        a["oracleCheck"] = "libpng";
        Write(Path.Combine(Format, "references", "a-1.pam"), "1");
        Write(Path.Combine(Format, "source.json"), """{ "generatorOracle": [ { "id": "a", "refusal": "x" } ] }""");
        Write(Path.Combine(Format, "manifest.json"), manifest.ToJsonString());

        Assert.Empty(ConformanceManifestCheck.Check(Verification, Repository));
    }

    [Fact]
    public void Generated_asset_allows_absent_files()
    {
        WriteAbsentFilesTree(storage: "generated");

        Assert.Empty(ConformanceManifestCheck.Check(Verification, Repository));
    }

    [Fact]
    public void Lfs_asset_still_requires_files()
    {
        WriteAbsentFilesTree(storage: "lfs");

        var problems = ConformanceManifestCheck.Check(Verification, Repository);

        Assert.Contains(problems, p => p.Contains("missing file conformance/x-full/cases/a.jpg", StringComparison.Ordinal));
    }

    [Fact]
    public void Register_accepts_generated_storage()
    {
        WriteRegister("conformance.x-full", storage: "generated", format: "x-full");

        var asset = AssetRegister.Load(Path.Combine(Verification, "register.json")).ById("conformance.x-full");

        Assert.Equal(AssetStorage.Generated, asset.Storage);
    }

    // A generated corpus keeps only manifest.json and source.json in git: the files it names are absent.
    private void WriteAbsentFilesTree(string storage)
    {
        WriteTolerances(depth: "16", id: "conformance/x-full");
        WriteRegister("conformance.x-full", storage, format: "x-full");
        string format = Path.Combine(Verification, "conformance", "x-full");
        Write(Path.Combine(format, "source.json"), "{}");
        var manifest = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["format"] = "x-full",
            ["toleranceId"] = "conformance/x-full",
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
                    ["input"] = "cases/a.jpg",
                    ["sha256"] = "0",
                    ["outcome"] = "decode",
                    ["reference"] = "references/a.pam",
                }
            ),
        };
        Write(Path.Combine(format, "manifest.json"), manifest.ToJsonString());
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

    private void WriteTolerances(string depth, string id = "conformance/fmt") =>
        Write(
            Path.Combine(Verification, "tolerances.json"),
            $$"""
            { "schemaVersion": 1, "rows": [ { "id": "{{id}}", "depth": {{depth}}, "basis": "native", "maxPerChannelDelta": 0 } ] }
            """
        );

    private void WriteRegister(string assetId, string storage = "lfs", string format = "fmt") =>
        Write(
            Path.Combine(Verification, "register.json"),
            $$"""
            {
              "schemaVersion": 1,
              "assets": [
                {
                  "id": "{{assetId}}", "kind": "corpus", "requirementIds": ["R9"], "owningDoc": "conformance/README.md",
                  "pathGlob": "conformance/{{format}}/**", "storage": "{{storage}}", "gate": "commit"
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
