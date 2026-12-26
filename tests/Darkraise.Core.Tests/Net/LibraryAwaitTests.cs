using System.Net;
using Darkraise.Net.Http.Retry;
using Darkraise.Tests.Net.Http;

namespace Darkraise.Tests.Net;

// No await of Net/Http resumes on the caller's context: a caller that blocks on a call from its own thread, as a window
// does, would otherwise wait for itself. The compiler sees every await; the calls below show that its rule means that.
public sealed class LibraryAwaitTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    [Fact]
    public void The_build_fails_on_an_await_that_names_no_context()
    {
        var lines = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Net/Http/.editorconfig"));

        Assert.Equal(["[*.cs]", "dotnet_diagnostic.CA2007.severity = error"], lines);
    }

    [Fact]
    public async Task RestClient_posts_nothing_to_the_callers_context()
    {
        var released = Gate();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(
                async (_, _) =>
                {
                    await released.Task.ConfigureAwait(false);
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
                }
            )
        );
        var request = client.Get("item").Build();

        var posts = await PostsOfAsync(() => client.ExecuteAsync(request), released.SetResult);

        Assert.Equal(0, posts);
    }

    // The first attempt fails at once, so what the call waits for is the pause before the second.
    [Fact]
    public async Task RetryPolicy_posts_nothing_to_the_callers_context()
    {
        var clock = new ManualClock();
        var policy = new RetryPolicy(new RetryOptions { MaxRetries = 1 }, clock);
        using var client = ScriptedHandler.Client(new ScriptedHandler());
        var request = client.Get("item").Build();
        var statuses = new Queue<HttpStatusCode>([HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK]);

        var posts = await PostsOfAsync(
            () => policy.ExecuteAsync(request, () => Task.FromResult(new HttpResponseMessage(statuses.Dequeue()))),
            () => clock.Advance(TimeSpan.FromMinutes(1))
        );

        Assert.Equal(0, posts);
        Assert.Empty(statuses);
    }

    // Makes the call on a thread that has a context, lets what it waits for happen on another one, and tells how much of the
    // call came back to the context. A call that waits for nothing would say nothing, so it fails.
    private static async Task<int> PostsOfAsync(Func<Task> call, Action release)
    {
        InlinePostContext context;
        Task pending;
        using (InlinePostContext.Install(out context))
            pending = call();

        Assert.False(pending.IsCompleted);
        release();
        await pending.WaitAsync(Guard);
        return context.Posts;
    }

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
