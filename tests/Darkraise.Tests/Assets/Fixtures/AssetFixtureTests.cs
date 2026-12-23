using Darkraise.Assets;
using Darkraise.Assets.Sweep;
using Darkraise.Imaging.Testing;
using AssetKind = Darkraise.Assets.AssetKind;

namespace Darkraise.Tests.Assets.Fixtures;

/// <summary>The committed asset fixtures of <c>tests/assets/verification/fixtures</c>.</summary>
public sealed class AssetFixtureTests
{
    // A larger file belongs to a corpus in Git LFS, not to the fixtures every checkout carries.
    private const long LargestFixture = 64 * 1024;

    private static readonly string Root = VerificationAssets.Path("fixtures");

    [Fact]
    public void Every_fixture_has_an_origin_and_a_licence() => Assert.Empty(FixtureTable.Check(Root));

    [Fact]
    public void Every_in_scope_format_has_a_fixture()
    {
        // Through the tool's own scan: a fixture in a folder it ignores, such as one named obj, would never be swept.
        var present = Manifest.Scan([Root], Manifest.DefaultIgnored).Roots[0].Totals.Select(total => total.Format).ToHashSet();

        string[] without = [.. SweepFormats.Ids.Where(format => !present.Contains(format))];
        Assert.Empty(without);
    }

    [Fact]
    public void Every_fixture_is_small()
    {
        string[] large =
        [
            .. FixtureTable.Files(Root).Where(file => new FileInfo(Path.Combine(Root, file)).Length > LargestFixture),
        ];

        Assert.Empty(large);
    }

    [Fact]
    public void Every_fixture_whose_format_has_a_reader_loads()
    {
        List<string> read = [];
        List<string> refused = [];
        foreach (string file in FixtureTable.Files(Root))
        {
            if (SweepFormats.FromPath(file) is not { } format || Readers.For(format) is not { } reader)
                continue;
            read.Add(file);
            try
            {
                reader(Path.Combine(Root, file));
            }
            catch (Exception exception)
            {
                refused.Add($"{file}: {exception.GetType().Name}: {exception.Message}");
            }
        }

        Assert.Empty(refused);
        Assert.NotEmpty(read);
    }

    [Fact]
    public async Task The_catalogue_names_every_fixtures_kind()
    {
        using AssetCatalog catalog = await AssetCatalog.ScanAsync(Root, TestContext.Current.CancellationToken);

        string[] misnamed =
        [
            .. catalog
                .Entries.Where(entry => entry.Kind != KindOf(SweepFormats.FromPath(entry.RelativePath)))
                .Select(entry => $"{entry.RelativePath}: {entry.Kind}"),
        ];

        Assert.Empty(misnamed);
        // The table itself is a file of the folder too.
        Assert.Equal(FixtureTable.Files(Root).Count + 1, catalog.Entries.Count);
    }

    private static AssetKind KindOf(string? format) =>
        format switch
        {
            "png" or "jpg" or "gif" or "bmp" or "dds" or "jbig2" or "svg" => AssetKind.Image,
            "gltf" or "glb" or "obj" or "fbx" => AssetKind.Model,
            "wav" or "ogg" or "mp3" => AssetKind.Audio,
            null => AssetKind.Other,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "A format without a kind."),
        };
}
