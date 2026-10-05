using System.IO;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopPresetStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "darkfoto-preset-tests",
        Guid.NewGuid().ToString("N")
    );

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        // Both, not just IOException: a recursive delete on Windows can also throw
        // UnauthorizedAccessException, which would fail an otherwise-passing test at dispose time.
        // v0.23 finding 7 recorded exactly this gap in the raw-reopen suite; do not narrow it.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static DevelopPreset Vivid() =>
        new()
        {
            Name = "Vivid",
            Tone = new() { Contrast = 20 },
            Presence = new() { Vibrance = 25, Saturation = 10 },
        };

    [Fact]
    public void SaveThenScan_ReturnsThePreset()
    {
        var store = new DevelopPresetStore(_root);
        store.Save(Vivid());

        var scan = store.Scan();

        Assert.Empty(scan.SkippedFiles);
        var only = Assert.Single(scan.Presets);
        Assert.Equal("Vivid", only.Name);
        Assert.Equal(20, only.Tone!.Contrast);
        Assert.Null(only.WhiteBalance);
    }

    [Fact]
    public void Scan_OnAMissingRoot_IsEmptyRatherThanThrowing()
    {
        var scan = new DevelopPresetStore(Path.Combine(_root, "nope")).Scan();

        Assert.Empty(scan.Presets);
        Assert.Empty(scan.SkippedFiles);
    }

    [Fact]
    public void Save_RefusesANameThatAlreadyExists()
    {
        var store = new DevelopPresetStore(_root);
        store.Save(Vivid());

        Assert.Throws<InvalidOperationException>(() => store.Save(Vivid()));
    }

    [Fact]
    public void NameError_RefusesIllegalCharactersAndNamesThem()
    {
        Assert.Null(DevelopPresetStore.NameError("Golden hour"));
        string? error = DevelopPresetStore.NameError("a/b");
        Assert.NotNull(error);
        Assert.Contains("/", error);
    }

    [Fact]
    public void NameError_RefusesEmptyAndWhitespace()
    {
        Assert.NotNull(DevelopPresetStore.NameError(""));
        Assert.NotNull(DevelopPresetStore.NameError("   "));
    }

    [Fact]
    public void Rename_MovesTheFileAndTheName()
    {
        var store = new DevelopPresetStore(_root);
        store.Save(Vivid());

        store.Rename("Vivid", "Punchy");

        var scan = store.Scan();
        var only = Assert.Single(scan.Presets);
        Assert.Equal("Punchy", only.Name);
        Assert.False(store.Exists("Vivid"));
    }

    [Fact]
    public void Delete_RemovesIt()
    {
        var store = new DevelopPresetStore(_root);
        store.Save(Vivid());

        store.Delete("Vivid");

        Assert.Empty(store.Scan().Presets);
    }

    // The whole point of one file per preset (decision D47): one bad file must not cost the set.
    [Fact]
    public void Scan_SkipsAMalformedFileAndStillLoadsItsSiblings()
    {
        var store = new DevelopPresetStore(_root);
        store.Save(Vivid());
        File.WriteAllText(Path.Combine(_root, "Broken.dfpreset"), "{ not json");

        var scan = store.Scan();

        Assert.Single(scan.Presets);
        Assert.Contains(scan.SkippedFiles, f => f.Contains("Broken"));
    }

    [Fact]
    public void Scan_SkipsAPresetFromAFutureSchemaRatherThanTruncatingIt()
    {
        var store = new DevelopPresetStore(_root);
        store.Save(Vivid());
        File.WriteAllText(
            Path.Combine(_root, "Future.dfpreset"),
            "{\"schemaVersion\":2,\"name\":\"Future\",\"tone\":{\"contrast\":5}}"
        );

        var scan = store.Scan();

        Assert.Single(scan.Presets);
        Assert.Contains(scan.SkippedFiles, f => f.Contains("Future"));
    }

    [Fact]
    public void Scan_SkipsAPresetCarryingAValueTheEngineWouldReject()
    {
        var store = new DevelopPresetStore(_root);
        Directory.CreateDirectory(_root);
        File.WriteAllText(
            Path.Combine(_root, "Wild.dfpreset"),
            "{\"schemaVersion\":1,\"name\":\"Wild\",\"tone\":{\"contrast\":900}}"
        );

        var scan = store.Scan();

        Assert.Empty(scan.Presets);
        Assert.Contains(scan.SkippedFiles, f => f.Contains("Wild"));
    }

    // Exposure moved out of the tone block into its own top-level slot, so its range check has to
    // still bite there — otherwise the move would have quietly removed a validation.
    [Fact]
    public void Scan_SkipsAPresetWhoseTopLevelExposureIsOutOfRange()
    {
        var store = new DevelopPresetStore(_root);
        Directory.CreateDirectory(_root);
        File.WriteAllText(
            Path.Combine(_root, "Hot.dfpreset"),
            "{\"schemaVersion\":1,\"name\":\"Hot\",\"exposureEv\":900}"
        );

        var scan = store.Scan();

        Assert.Empty(scan.Presets);
        Assert.Contains(scan.SkippedFiles, f => f.Contains("Hot"));
    }

    [Fact]
    public void Scan_OrdersByName()
    {
        var store = new DevelopPresetStore(_root);
        store.Save(Vivid() with { Name = "Zebra" });
        store.Save(Vivid() with { Name = "Alpha" });

        Assert.Equal(["Alpha", "Zebra"], store.Scan().Presets.Select(p => p.Name));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM3")]
    [InlineData("LPT9.txt")]
    [InlineData("Vivid.")]
    [InlineData("Vivid ")]
    public void ReservedOrTrailingNamesAreRefused(string name) =>
        Assert.NotNull(DevelopPresetStore.NameError(name));

    [Fact]
    public void RenamingOnlyTheCaseWorks()
    {
        var store = new DevelopPresetStore(_root);
        store.Save(Vivid());

        store.Rename("Vivid", "VIVID");

        var only = Assert.Single(store.Scan().Presets);
        Assert.Equal("VIVID", only.Name);
    }
}
