using System.IO;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopPresetSeedTests : IDisposable
{
    private readonly string _base = Path.Combine(
        Path.GetTempPath(),
        "darkraise-imaging-preset-seed",
        Guid.NewGuid().ToString("N")
    );

    private string Assets => Path.Combine(_base, "assets");
    private string Root => Path.Combine(_base, "root");

    public DevelopPresetSeedTests()
    {
        Directory.CreateDirectory(Assets);
        File.WriteAllText(
            Path.Combine(Assets, "Vivid.dfpreset"),
            "{\"schemaVersion\":1,\"name\":\"Vivid\",\"presence\":{\"vibrance\":28}}"
        );
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_base))
                Directory.Delete(_base, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [Fact]
    public void SeedFrom_OnAnAbsentRoot_CopiesTheStarters()
    {
        var store = new DevelopPresetStore(Root);

        Assert.True(store.SeedFrom(Assets));

        var only = Assert.Single(store.Scan().Presets);
        Assert.Equal("Vivid", only.Name);
    }

    // The behaviour a person expects from a folder seeded once: deleting an individual starter is
    // permanent, and only deleting the whole folder brings them back.
    [Fact]
    public void SeedFrom_OnAnExistingRoot_DoesNothing()
    {
        var store = new DevelopPresetStore(Root);
        store.SeedFrom(Assets);
        // Prove the first seed actually copied something before deleting it. Without this, a
        // SeedFrom that created Root but silently copied nothing (e.g. a wrong extension filter)
        // would make Delete a no-op and let both assertions below pass for the wrong reason.
        Assert.True(store.Exists("Vivid"));
        store.Delete("Vivid");

        Assert.False(store.SeedFrom(Assets));
        Assert.Empty(store.Scan().Presets);
    }

    [Fact]
    public void SeedFrom_WithNoAssetDirectory_DoesNotThrow()
    {
        Assert.False(new DevelopPresetStore(Root).SeedFrom(Path.Combine(_base, "missing")));
    }
}
