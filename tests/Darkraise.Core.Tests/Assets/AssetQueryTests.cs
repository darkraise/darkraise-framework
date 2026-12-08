using System.Diagnostics;
using System.Reflection;
using Darkraise.Assets;

namespace Darkraise.Tests.Assets;

public sealed class AssetQueryTests : IDisposable
{
    private readonly AssetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private async Task<AssetCatalog> ScanProjectAsync()
    {
        foreach (
            string path in (string[])
                [
                    "art/hero.png",
                    "art/Hero_Run.PNG",
                    "art/ui/button.svg",
                    "art2/other.png",
                    "models/hero.glb",
                    "sound/theme.ogg",
                    "sound/hero.txt",
                    "hero-notes.md",
                ]
        )
            _folder.WriteText(path, "text");
        return await AssetCatalog.ScanAsync(_folder.Root);
    }

    private static string[] Paths(AssetCatalog catalog, AssetQuery query) =>
        [.. catalog.Query(query).Select(e => e.RelativePath)];

    [Fact]
    public async Task Query_WithoutAFilter_ReturnsEveryEntryInNameOrder()
    {
        AssetCatalog catalog = await ScanProjectAsync();

        Assert.Equal(8, catalog.Entries.Count);
        Assert.Equal(catalog.Entries, catalog.Query(new AssetQuery()));
    }

    [Fact]
    public async Task Query_Kinds_KeepsThoseKinds()
    {
        AssetCatalog catalog = await ScanProjectAsync();

        Assert.Equal(
            ["models/hero.glb", "sound/theme.ogg"],
            Paths(catalog, new AssetQuery { Kinds = [AssetKind.Model, AssetKind.Audio] })
        );
        Assert.Equal(["hero-notes.md", "sound/hero.txt"], Paths(catalog, new AssetQuery { Kinds = [AssetKind.Other] }));
    }

    [Fact]
    public async Task Query_Extensions_MatchWithOrWithoutTheDot_IgnoringCase()
    {
        AssetCatalog catalog = await ScanProjectAsync();

        Assert.Equal(
            ["art/ui/button.svg", "art/hero.png", "art/Hero_Run.PNG", "art2/other.png"],
            Paths(catalog, new AssetQuery { Extensions = ["PNG", ".svg"] })
        );
    }

    [Theory]
    [InlineData("art")]
    [InlineData("art/")]
    [InlineData("ART")]
    public async Task Query_Folder_KeepsWhatIsUnderIt_AndNotASiblingWithTheSamePrefix(string folder)
    {
        AssetCatalog catalog = await ScanProjectAsync();

        Assert.Equal(
            ["art/ui/button.svg", "art/hero.png", "art/Hero_Run.PNG"],
            Paths(catalog, new AssetQuery { Folder = folder })
        );
    }

    [Theory]
    [InlineData("art/ui")]
    [InlineData("art\\ui\\")]
    public async Task Query_NestedFolder_TakesEitherSeparator(string folder)
    {
        AssetCatalog catalog = await ScanProjectAsync();

        Assert.Equal(["art/ui/button.svg"], Paths(catalog, new AssetQuery { Folder = folder }));
    }

    [Fact]
    public async Task Query_NameContains_SearchesTheFileNameOnly_IgnoringCase()
    {
        AssetCatalog catalog = await ScanProjectAsync();

        Assert.Equal(
            ["hero-notes.md", "models/hero.glb", "art/hero.png", "sound/hero.txt", "art/Hero_Run.PNG"],
            Paths(catalog, new AssetQuery { NameContains = "HERO" })
        );
        Assert.Empty(Paths(catalog, new AssetQuery { NameContains = "sound" }));
    }

    [Fact]
    public async Task Query_SeveralFilters_KeepWhatPassesAllOfThem()
    {
        AssetCatalog catalog = await ScanProjectAsync();

        var query = new AssetQuery
        {
            Kinds = [AssetKind.Image],
            Extensions = [".png"],
            Folder = "art",
            NameContains = "run",
        };

        Assert.Equal(["art/Hero_Run.PNG"], Paths(catalog, query));
    }

    [Theory]
    [InlineData(AssetSort.Name, false, "a.txt b.txt c.txt d.txt")]
    [InlineData(AssetSort.Name, true, "d.txt c.txt b.txt a.txt")]
    [InlineData(AssetSort.Size, false, "c.txt a.txt b.txt d.txt")]
    [InlineData(AssetSort.Size, true, "d.txt b.txt a.txt c.txt")]
    [InlineData(AssetSort.Date, false, "a.txt c.txt d.txt b.txt")]
    [InlineData(AssetSort.Date, true, "b.txt d.txt c.txt a.txt")]
    public async Task Query_Sort_OrdersByTheKey_ThenByName(AssetSort sort, bool descending, string expected)
    {
        DateTime start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Write("b.txt", length: 5, start.AddHours(3));
        Write("a.txt", length: 5, start.AddHours(1));
        Write("c.txt", length: 1, start.AddHours(2));
        Write("d.txt", length: 9, start.AddHours(2));
        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(expected.Split(' '), Paths(catalog, new AssetQuery { Sort = sort, Descending = descending }));
    }

    [Fact]
    public async Task Query_SortByDimensions_OrdersByPixelCount_ThenByName()
    {
        _folder.WriteFile("wide.png", AssetFolder.EncodeImage("png", 8, 2));
        _folder.WriteFile("small.png", AssetFolder.EncodeImage("png", 2, 2));
        _folder.WriteFile("big.png", AssetFolder.EncodeImage("png", 4, 8));
        _folder.WriteFile("tall.png", AssetFolder.EncodeImage("png", 2, 8));
        _folder.WriteText("notes.txt", "no dimensions");
        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(
            ["notes.txt", "small.png", "tall.png", "wide.png", "big.png"],
            Paths(catalog, new AssetQuery { Sort = AssetSort.Dimensions })
        );
    }

    [Fact]
    public async Task Query_AfterARefresh_SeesTheNewEntries()
    {
        _folder.WriteFile("a.txt", 5);
        _folder.WriteFile("c.txt", 1);
        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);
        var bySize = new AssetQuery { Sort = AssetSort.Size };
        Assert.Equal(["c.txt", "a.txt"], Paths(catalog, bySize));
        _folder.WriteFile("b.txt", 3);

        await catalog.RefreshAsync();

        Assert.Equal(["c.txt", "b.txt", "a.txt"], Paths(catalog, bySize));
    }

    [Fact]
    [Trait("Category", "Timing")]
    public async Task Query_Over150000Entries_AnswersWithin50Milliseconds()
    {
        Assert.SkipWhen(
            typeof(AssetCatalog).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The 50 ms budget is measured in Release: run tools/test.sh --project core -c Release Query_Over150000"
        );
        const int count = 150_000;
        string[] extensions = [".png", ".svg", ".glb", ".ogg", ".txt"];
        AssetKind[] kinds = [AssetKind.Image, AssetKind.Image, AssetKind.Model, AssetKind.Audio, AssetKind.Other];
        DateTime start = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        string root = Path.GetFullPath(_folder.Root);
        var entries = new AssetEntry[count];
        for (int i = 0; i < count; i++)
        {
            string relativePath = $"dir{i % 300}/sub{i % 7}/asset_{i:D6}{extensions[i % 5]}";
            entries[i] = new AssetEntry(
                Path.Join(root, relativePath),
                relativePath,
                kinds[i % 5],
                (i * 7919L) % 1_000_000,
                start.AddSeconds((i * 104_729L) % 100_000_000)
            )
            {
                Width = ((i % 64) + 1) * 16,
                Height = (((i / 64) % 64) + 1) * 16,
            };
        }

        Array.Sort(entries, AssetOrder.ByName);
        string indexPath = Path.Combine(_folder.Root, "assets.index");
        AssetIndex.Write(indexPath, root, entries);
        var options = new AssetCatalogOptions { IndexPath = indexPath };
        AssetCatalog warmUp = await AssetCatalog.OpenAsync(root, options);
        AssetCatalog catalog = await AssetCatalog.OpenAsync(root, options);
        Assert.Equal(count, catalog.Entries.Count);

        AssetQuery[] queries =
        [
            new(),
            new() { Sort = AssetSort.Dimensions },
            new() { Sort = AssetSort.Date, Descending = true },
            new()
            {
                Kinds = [AssetKind.Image, AssetKind.Model],
                Sort = AssetSort.Size,
                Descending = true,
            },
            new() { NameContains = "_0499", Sort = AssetSort.Date },
            new() { Folder = "dir17/sub3", Sort = AssetSort.Dimensions },
            new() { Extensions = [".png", "ogg"], Descending = true },
            new()
            {
                Kinds = [AssetKind.Image],
                Extensions = [".svg"],
                Folder = "dir4",
                NameContains = "9",
                Sort = AssetSort.Size,
            },
        ];

        // Compiling the query's code is not the query's time: another catalogue of the same entries runs each one first.
        foreach (AssetQuery query in queries)
            warmUp.Query(query);

        // The measured catalogue has answered nothing yet, so the first use of a sort key, which builds the order every
        // later query walks, is timed too.
        List<string> timings = [];
        bool withinBudget = true;
        for (int i = 0; i < queries.Length; i++)
        {
            var watch = Stopwatch.StartNew();
            int results = catalog.Query(queries[i]).Count;
            watch.Stop();
            timings.Add($"query {i}: {watch.Elapsed.TotalMilliseconds:F1} ms, {results} results");
            withinBudget &= watch.Elapsed < TimeSpan.FromMilliseconds(50);
        }

        Assert.True(withinBudget, string.Join("; ", timings));
    }

    private void Write(string name, int length, DateTime lastWriteTimeUtc) =>
        File.SetLastWriteTimeUtc(_folder.WriteFile(name, length), lastWriteTimeUtc);
}
