using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

public sealed class AssetRegisterTests
{
    private static string WriteRegister(string dir)
    {
        Directory.CreateDirectory(Path.Combine(dir, "corpus", "format-roundtrip"));
        File.WriteAllText(Path.Combine(dir, "corpus", "format-roundtrip", "s.bin"), "x");
        var path = Path.Combine(dir, "register.json");
        File.WriteAllText(
            path,
            """
            {
              "schemaVersion": 1,
              "assets": [
                { "id": "corpus.format-roundtrip", "kind": "corpus", "requirementIds": ["NFR-13"],
                  "owningDoc": "10", "pathGlob": "corpus/format-roundtrip/*", "storage": "lfs", "gate": "nightly" },
                { "id": "tolerances", "kind": "table", "requirementIds": ["NFR-13"],
                  "owningDoc": "14", "pathGlob": "tolerances.json", "storage": "git", "gate": "commit" }
              ]
            }
            """
        );
        return path;
    }

    [Fact]
    public void CheckCompleteness_PassesWhenEveryGlobMatches()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"reg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "tolerances.json"), "{}");
        var reg = AssetRegister.Load(WriteRegister(dir));
        var result = reg.CheckCompleteness(dir);
        Directory.Delete(dir, recursive: true);
        Assert.True(result.Ok, string.Join("; ", result.Problems));
    }

    // A "**" glob (e.g. golden/blend-modes/**) walks recursively, so a file living only in a
    // nested subdirectory (ps-ref/) satisfies it — the Task-23 recursive-glob fix.
    [Fact]
    public void CheckCompleteness_RecursiveGlob_MatchesFilesInNestedSubdirs()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"reg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "golden", "blend-modes", "ps-ref"));
        File.WriteAllText(
            Path.Combine(dir, "golden", "blend-modes", "ps-ref", "Normal-8.png"),
            "x"
        );
        var path = Path.Combine(dir, "register.json");
        File.WriteAllText(
            path,
            """
            { "schemaVersion": 1, "assets": [
              { "id": "golden.blend-modes", "kind": "golden", "requirementIds": ["FR-DOC-04"],
                "owningDoc": "02", "pathGlob": "golden/blend-modes/**", "storage": "git", "gate": "commit" } ] }
            """
        );
        var result = AssetRegister.Load(path).CheckCompleteness(dir);
        Directory.Delete(dir, recursive: true);
        Assert.True(result.Ok, string.Join("; ", result.Problems));
    }

    // A single "*" glob stays top-level only: a file that exists solely in a nested subdirectory
    // must NOT satisfy it — the non-recursive behavior the Task-23 fix left unchanged.
    [Fact]
    public void CheckCompleteness_SingleStarGlob_DoesNotDescendIntoSubdirs()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"reg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "corpus", "psd", "nested"));
        File.WriteAllText(Path.Combine(dir, "corpus", "psd", "nested", "a.psd"), "x");
        var path = Path.Combine(dir, "register.json");
        File.WriteAllText(
            path,
            """
            { "schemaVersion": 1, "assets": [
              { "id": "corpus.psd", "kind": "corpus", "requirementIds": ["NFR-13"], "owningDoc": "10",
                "pathGlob": "corpus/psd/*", "storage": "lfs", "gate": "nightly" } ] }
            """
        );
        var result = AssetRegister.Load(path).CheckCompleteness(dir);
        Directory.Delete(dir, recursive: true);
        Assert.False(result.Ok);
        Assert.Contains(result.Problems, p => p.Contains("corpus/psd"));
    }

    [Fact]
    public void CheckCompleteness_FailsOnGlobWithNoFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"reg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "register.json");
        File.WriteAllText(
            path,
            """
            { "schemaVersion": 1, "assets": [
              { "id": "missing", "kind": "corpus", "requirementIds": ["NFR-13"], "owningDoc": "10",
                "pathGlob": "corpus/psd/*", "storage": "lfs", "gate": "nightly" } ] }
            """
        );
        var result = AssetRegister.Load(path).CheckCompleteness(dir);
        Directory.Delete(dir, recursive: true);
        Assert.False(result.Ok);
        Assert.Contains(result.Problems, p => p.Contains("corpus/psd"));
    }
}
