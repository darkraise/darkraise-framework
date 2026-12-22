using Darkraise.Assets;

namespace Darkraise.Tests.Assets;

public sealed class UnityProjectTests : IDisposable
{
    private const string GuidA = "1cf065d6f8282d844a84eaf74257f814";
    private const string GuidB = "0123456789abcdef0123456789abcdef";

    private readonly AssetFolder _folder = new();
    private readonly AssetFolder _cache = new();
    private readonly List<AssetCatalog> _catalogs = [];

    public void Dispose()
    {
        foreach (AssetCatalog catalog in _catalogs)
            catalog.Dispose();
        _folder.Dispose();
        _cache.Dispose();
    }

    private AssetCatalogOptions Options() => new() { IndexPath = Path.Combine(_cache.Root, "assets.index") };

    private async Task<AssetCatalog> ScanAsync(AssetCatalogOptions? options = null)
    {
        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root, options ?? Options());
        _catalogs.Add(catalog);
        return catalog;
    }

    private void Project(string relativeRoot)
    {
        string prefix = relativeRoot.Length == 0 ? "" : relativeRoot + "/";
        _folder.WriteText(prefix + "ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 6000.0.0f1\n");
        Directory.CreateDirectory(_folder.PathOf(prefix + "Assets"));
    }

    private void Meta(string relativePath, string guid) =>
        _folder.WriteText(
            relativePath + ".meta",
            $"fileFormatVersion: 2\nguid: {guid}\nTextureImporter:\n  serializedVersion: 13\n"
        );

    private static IEnumerable<string> Names(AssetCatalog catalog) => catalog.Entries.Select(e => e.RelativePath);

    [Fact]
    public async Task A_folder_with_Assets_and_a_project_version_is_a_Unity_project_at_any_depth()
    {
        Project("");
        Project("games/nested");
        _folder.WriteText("half/ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 6000.0.0f1\n");

        AssetCatalog catalog = await ScanAsync();

        Assert.Equal(["", "games/nested"], catalog.UnityProjects);
    }

    [Fact]
    public async Task Unity_folders_are_skipped_only_directly_under_a_Unity_root()
    {
        Project("u");
        _folder.WriteFile("u/Library/a.png", 1);
        _folder.WriteFile("u/temp/b.png", 1);
        _folder.WriteFile("u/Logs/c.txt", 1);
        _folder.WriteFile("u/UserSettings/d.txt", 1);
        _folder.WriteFile("u/Assets/Library/e.png", 1);
        _folder.WriteFile("other/Library/f.png", 1);

        AssetCatalog catalog = await ScanAsync();

        Assert.Equal(["u/Assets/Library/e.png", "other/Library/f.png", "u/ProjectSettings/ProjectVersion.txt"], Names(catalog));
    }

    [Fact]
    public async Task UnityIgnoredFolderNames_replace_the_defaults()
    {
        Project("");
        _folder.WriteFile("Library/a.png", 1);
        _folder.WriteFile("Build/b.png", 1);

        AssetCatalog catalog = await ScanAsync(new AssetCatalogOptions { UnityIgnoredFolderNames = ["build"] });

        Assert.Equal(["Library/a.png", "ProjectSettings/ProjectVersion.txt"], Names(catalog));
    }

    [Fact]
    public async Task Meta_files_of_a_Unity_project_are_hidden_and_give_their_guid_to_the_asset_beside_them()
    {
        Project("");
        _folder.WriteFile("Assets/Art/a.png", 1);
        Meta("Assets/Art/a.png", GuidA);
        Meta("Assets/Art", GuidB);
        _folder.WriteFile("Assets/b.png", 1);
        _folder.WriteFile("loose/c.png", 1);

        AssetCatalog catalog = await ScanAsync();

        Assert.Equal(
            [("Assets/Art/a.png", GuidA), ("Assets/b.png", null), ("loose/c.png", null)],
            catalog
                .Entries.Where(e => e.RelativePath.EndsWith(".png", StringComparison.Ordinal))
                .Select(e => (e.RelativePath, e.UnityGuid))
        );
        Assert.DoesNotContain(catalog.Entries, e => e.RelativePath.EndsWith(".meta", StringComparison.Ordinal));
        Assert.Equal("Assets/Art/a.png", catalog.FindByGuid(GuidA)?.RelativePath);
        Assert.Equal("Assets/Art/a.png", catalog.FindByGuid(GuidA.ToUpperInvariant())?.RelativePath);
        Assert.Null(catalog.FindByGuid(GuidB));
    }

    [Fact]
    public async Task A_meta_file_outside_a_Unity_project_is_an_ordinary_file()
    {
        _folder.WriteFile("a.png", 1);
        Meta("a.png", GuidA);

        AssetCatalog catalog = await ScanAsync();

        Assert.Equal([("a.png", null), ("a.png.meta", null)], catalog.Entries.Select(e => (e.RelativePath, e.UnityGuid)));
        Assert.Equal(AssetKind.Other, catalog.Entries[1].Kind);
        Assert.Null(catalog.FindByGuid(GuidA));
        Assert.Empty(catalog.UnityProjects);
    }

    [Fact]
    public async Task A_malformed_meta_gives_no_guid_and_a_shared_guid_goes_to_the_first_path()
    {
        Project("");
        _folder.WriteFile("Assets/a.png", 1);
        _folder.WriteText("Assets/a.png.meta", "fileFormatVersion: 2\nguid: not-a-guid\n");
        _folder.WriteFile("Assets/z/b.png", 1);
        Meta("Assets/z/b.png", GuidB);
        _folder.WriteFile("Assets/c/b.png", 1);
        Meta("Assets/c/b.png", GuidB);

        AssetCatalog catalog = await ScanAsync();

        Assert.Null(catalog.Entries.Single(e => e.RelativePath == "Assets/a.png").UnityGuid);
        Assert.Equal("Assets/c/b.png", catalog.FindByGuid(GuidB)?.RelativePath);
    }

    [Fact]
    public async Task A_changed_or_removed_meta_changes_the_guid_of_its_asset()
    {
        Project("");
        _folder.WriteFile("Assets/a.png", 1);
        Meta("Assets/a.png", GuidA);
        AssetCatalog catalog = await ScanAsync();

        Meta("Assets/a.png", GuidB);
        File.SetLastWriteTimeUtc(_folder.PathOf("Assets/a.png.meta"), DateTime.UtcNow.AddMinutes(1));
        catalog.ApplyChanges([_folder.PathOf("Assets/a.png.meta")]);

        Assert.Equal(GuidB, catalog.Entries.Single(e => e.RelativePath == "Assets/a.png").UnityGuid);
        Assert.Null(catalog.FindByGuid(GuidA));

        File.Delete(_folder.PathOf("Assets/a.png.meta"));
        catalog.ApplyChanges([_folder.PathOf("Assets/a.png.meta")]);

        Assert.Null(catalog.Entries.Single(e => e.RelativePath == "Assets/a.png").UnityGuid);
        Assert.Null(catalog.FindByGuid(GuidB));
    }

    [Fact]
    public async Task The_index_keeps_the_guids_and_the_projects()
    {
        Project("");
        _folder.WriteFile("Assets/a.png", 1);
        Meta("Assets/a.png", GuidA);
        (await ScanAsync()).Dispose();

        AssetCatalog reopened = await AssetCatalog.OpenAsync(_folder.Root, Options());
        _catalogs.Add(reopened);

        Assert.Equal([""], reopened.UnityProjects);
        Assert.Equal("Assets/a.png", reopened.FindByGuid(GuidA)?.RelativePath);
        Assert.DoesNotContain(reopened.Entries, e => e.RelativePath.EndsWith(".meta", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_name_filter_that_is_a_guid_finds_its_asset()
    {
        Project("");
        _folder.WriteFile("Assets/a.png", 1);
        Meta("Assets/a.png", GuidA);
        _folder.WriteFile("Assets/b.png", 1);

        AssetCatalog catalog = await ScanAsync();

        Assert.Equal(
            ["Assets/a.png"],
            catalog.Query(new AssetQuery { NameContains = GuidA.ToUpperInvariant() }).Select(e => e.RelativePath)
        );
    }
}
