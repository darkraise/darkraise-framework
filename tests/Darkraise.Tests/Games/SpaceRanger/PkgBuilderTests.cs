using Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class PkgBuilderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkgbuilder-" + Guid.NewGuid().ToString("N"));

    public PkgBuilderTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "DATA"));
        File.WriteAllBytes(Path.Combine(_root, "keep.gi"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(_root, "keep.gi.dfp"), [4, 5]);
        File.WriteAllBytes(Path.Combine(_root, "DATA", "inner.tex"), [6]);
        File.WriteAllBytes(Path.Combine(_root, "DATA", "inner.tex.dfp"), [7]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task BuildAsync_WithoutFilter_PacksEveryFile()
    {
        using var archive = await PkgBuilder.BuildAsync(_root, PkgPackOptions.Default, null, null, CancellationToken.None);

        Assert.Equal(["inner.tex", "inner.tex.dfp", "keep.gi", "keep.gi.dfp"], FileNames(archive.Root));
    }

    [Fact]
    public async Task BuildAsync_SkipsFilesTheIncludeFilterRejects()
    {
        var options = PkgPackOptions.Default with { Include = path => !path.EndsWith(".dfp", StringComparison.Ordinal) };
        var reports = new List<PkgPackProgress>();

        using var archive = await PkgBuilder.BuildAsync(_root, options, new SyncProgress(reports), null, CancellationToken.None);

        Assert.Equal(["inner.tex", "keep.gi"], FileNames(archive.Root));
        Assert.All(reports, r => Assert.Equal(2, r.FilesTotal));
        Assert.Equal(2, reports.Count);
    }

    [Fact]
    public async Task BuildAsync_PassesTheFullPathToTheFilter()
    {
        var seen = new List<string>();
        var options = PkgPackOptions.Default with
        {
            Include = path =>
            {
                seen.Add(path);
                return true;
            },
        };

        using var _ = await PkgBuilder.BuildAsync(_root, options, null, null, CancellationToken.None);

        Assert.Contains(Path.Combine(_root, "DATA", "inner.tex.dfp"), seen);
    }

    private static List<string> FileNames(PkgDirectory dir)
    {
        var names = new List<string>();
        foreach (var entry in dir.Entries)
        {
            if (entry.Subdirectory is { } sub)
                names.AddRange(FileNames(sub));
            else
                names.Add(entry.FullName);
        }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    private sealed class SyncProgress(List<PkgPackProgress> reports) : IProgress<PkgPackProgress>
    {
        public void Report(PkgPackProgress value) => reports.Add(value);
    }
}
