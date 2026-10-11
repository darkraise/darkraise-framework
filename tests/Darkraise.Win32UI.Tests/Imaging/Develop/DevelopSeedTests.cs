using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopSeedTests
{
    /// <summary>
    /// Seeding a develop source installs it on the current revision and leaves the pool balanced.
    /// This passes before and after the double-publish refactor by design: it pins the END STATE the
    /// refactor must preserve. What the refactor removes is an intermediate published revision, which
    /// this cannot see -- see the task's own note.
    /// </summary>
    [Fact]
    public void SeedDevelopSource_InstallsTheSource_AndLeavesThePoolBalanced()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var doc = h.Document;
        long before = h.ResidentBytes;

        var surface = doc.BaseRasterForTests();
        doc.SeedDevelopSourceForTests(new EmbeddedSource(surface));

        // PRESENCE FIRST: the source really is installed, so the balance assertion below is about a
        // seeding that happened rather than one that silently did nothing.
        Assert.NotNull(doc.CurrentRevision.Develop);
        Assert.Same(surface, doc.CurrentRevision.Develop!.Source.Pixels);
        // Seeding installs a reference to a surface that already exists; if this ever moves,
        // the seed path has started copying pixels it should not.
        Assert.Equal(before, h.ResidentBytes);
    }
}
