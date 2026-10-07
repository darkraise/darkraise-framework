using Darkraise.Imaging;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class PasteFilesCommandTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ACameraRawFile_ReportsTheHostsMessage_WhenOneIsGiven()
    {
        var port = new FakePlaceSourcePort { LoadThrows = new NeedsDevelopException(@"C:\pics\a.arw") };
        var command = new PasteFilesCommand(port, needsDevelopMessage: "No Develop here.");

        var outcome = await command.ExecuteAsync(new FakeDocumentSurface(), [@"C:\pics\a.arw"], Ct);

        Assert.Equal(PasteFilesStatus.NothingPasted, outcome.Status);
        Assert.Equal(1, outcome.Failed);
        Assert.Equal("No Develop here.", outcome.FirstFailure);
    }

    [Fact]
    public async Task ACameraRawFile_ReportsTheEnginesMessage_ByDefault()
    {
        var port = new FakePlaceSourcePort { LoadThrows = new NeedsDevelopException(@"C:\pics\a.arw") };
        var command = new PasteFilesCommand(port);

        var outcome = await command.ExecuteAsync(new FakeDocumentSurface(), [@"C:\pics\a.arw"], Ct);

        Assert.Contains("camera-raw", outcome.FirstFailure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherUnreadableFile_KeepsItsOwnMessage_EvenWithTheHostsMessageGiven()
    {
        var port = new FakePlaceSourcePort { LoadThrows = new UnsupportedFormatException("not an image") };
        var command = new PasteFilesCommand(port, needsDevelopMessage: "No Develop here.");

        var outcome = await command.ExecuteAsync(new FakeDocumentSurface(), [@"C:\pics\a.txt"], Ct);

        Assert.Equal("not an image", outcome.FirstFailure);
    }
}
