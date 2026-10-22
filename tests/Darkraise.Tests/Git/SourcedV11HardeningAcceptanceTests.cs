using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class SourcedV11HardeningAcceptanceTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task A11_entry_ends_on_a_pack_with_a_rev_file_never_build_the_sorted_offsets()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        await _environment.GitAsync(repository, "-c", "pack.writeReverseIndex=true", "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        Assert.True(File.Exists(Path.ChangeExtension(indexPath, ".rev")));
        using var pack = PackFile.TryOpen(indexPath)!;
        Assert.False(pack.Index.HasSortedOffsetsForTest);

        var offsets = Enumerable.Range(0, pack.Index.Count).Select(pack.Index.OffsetAt).Order().ToArray();
        Assert.True(offsets.Length > 1);
        for (var i = 0; i < offsets.Length; i++)
        {
            Assert.True(pack.Index.TryGetEntryEnd(offsets[i], pack.DataEnd, out var end));
            Assert.Equal(i + 1 < offsets.Length ? offsets[i + 1] : pack.DataEnd, end);
        }
        Assert.False(pack.Index.TryGetEntryEnd(offsets[0] + 1, pack.DataEnd, out _));

        Assert.True(pack.Index.HasReverseIndex);
        Assert.False(pack.Index.HasSortedOffsetsForTest);
    }

    public void Dispose() => _environment.Dispose();
}
