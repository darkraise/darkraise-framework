using Darkraise.Net.Http.Middleware;

namespace Darkraise.Tests.Net.Http.Middleware;

public sealed class MiddlewarePipelineGrowthTests
{
    [Fact]
    public async Task A_middleware_that_is_added_while_a_request_runs_sees_the_next_one()
    {
        var pipeline = new MiddlewarePipeline();
        var late = new CountingMiddleware();
        pipeline.AddRequest(new AddingMiddleware(() => pipeline.AddRequest(late)));
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://stub.test/");

        await pipeline.ProcessRequestAsync(request);
        Assert.Equal(0, late.Calls);

        await pipeline.ProcessRequestAsync(request);
        Assert.Equal(1, late.Calls);
    }

    [Fact]
    public async Task A_middleware_that_is_added_while_a_response_runs_sees_the_next_one()
    {
        var pipeline = new MiddlewarePipeline();
        var late = new CountingMiddleware();
        pipeline.AddResponse(new AddingMiddleware(() => pipeline.AddResponse(late)));
        using var response = new HttpResponseMessage();

        await pipeline.ProcessResponseAsync(response);
        Assert.Equal(0, late.Calls);

        await pipeline.ProcessResponseAsync(response);
        Assert.Equal(1, late.Calls);
    }

    [Fact]
    public async Task Middleware_that_is_added_at_once_is_all_there()
    {
        const int Count = 2_000;
        var pipeline = new MiddlewarePipeline();
        var middleware = new CountingMiddleware();
        Parallel.For(0, Count, _ => pipeline.AddRequest(middleware).AddResponse(middleware));
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://stub.test/");
        using var response = new HttpResponseMessage();

        await pipeline.ProcessRequestAsync(request);
        Assert.Equal(Count, middleware.Calls);

        await pipeline.ProcessResponseAsync(response);
        Assert.Equal(2 * Count, middleware.Calls);
    }

    private sealed class CountingMiddleware : IRequestMiddleware, IResponseMiddleware
    {
        public int Calls { get; private set; }

        public ValueTask ProcessAsync(HttpRequestMessage request) => CountAsync();

        public ValueTask ProcessAsync(HttpResponseMessage response) => CountAsync();

        private ValueTask CountAsync()
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AddingMiddleware(Action add) : IRequestMiddleware, IResponseMiddleware
    {
        public ValueTask ProcessAsync(HttpRequestMessage request) => AddAsync();

        public ValueTask ProcessAsync(HttpResponseMessage response) => AddAsync();

        private ValueTask AddAsync()
        {
            add();
            return ValueTask.CompletedTask;
        }
    }
}
