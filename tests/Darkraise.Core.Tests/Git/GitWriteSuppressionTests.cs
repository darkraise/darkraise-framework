using System.Threading.Channels;
using Darkraise.Git.Layout;
using Darkraise.Git.Staging;
using Darkraise.Git.Watching;
using Darkraise.Git.Writing;

namespace Darkraise.Tests.Git;

public sealed class GitWriteSuppressionTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static async Task<(RepositoryChangeKind Kinds, int Count)> CollectAsync(
        ChannelReader<RepositoryChangeKind> events,
        TimeSpan period
    )
    {
        var kinds = RepositoryChangeKind.None;
        var count = 0;
        using var cancellation = new CancellationTokenSource(period);
        try
        {
            while (true)
            {
                kinds |= await events.ReadAsync(cancellation.Token);
                count++;
            }
        }
        catch (OperationCanceledException) { }
        return (kinds, count);
    }

    [Trait("Category", "Timing")]
    [Fact]
    public async Task A_queued_write_under_suppression_ends_in_one_full_refresh()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "changed\n");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var layout = open.Layout;
        using var watcher = new RepositoryWatcher(
            layout,
            new RepositoryWatcherOptions { Debounce = TimeSpan.FromMilliseconds(150) }
        );
        var events = Channel.CreateUnbounded<RepositoryChangeKind>();
        watcher.Changed += (_, e) => events.Writer.TryWrite(e.Kinds);
        watcher.Start();

        var result = await GitWriteQueue
            .For(layout)
            .RunAsync(async token =>
            {
                using (watcher.SuppressDuringWrite())
                {
                    var staged = await GitStaging.StageAsync(_environment.Runner, layout, ["a.txt"], token);
                    var during = await CollectAsync(events.Reader, TimeSpan.FromSeconds(1));
                    return (staged, during);
                }
            });
        var after = await CollectAsync(events.Reader, TimeSpan.FromSeconds(1.5));

        Assert.True(result.staged.Success, result.staged.Run.StandardError);
        Assert.Equal((RepositoryChangeKind.None, 0), result.during);
        Assert.Equal((RepositoryChangeKind.Full, 1), after);
    }

    public void Dispose() => _environment.Dispose();
}
