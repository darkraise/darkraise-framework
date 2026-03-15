using Darkraise.Net.Http.Middleware;

namespace Darkraise.Tests.Net.Http.Middleware;

public class MiddlewarePipelineTests
{
    [Fact]
    public async Task ProcessRequest_ExecutesAllMiddlewares()
    {
        var order = new List<string>();
        var pipeline = new MiddlewarePipeline()
            .AddRequest(new TestRequestMiddleware("A", order))
            .AddRequest(new TestRequestMiddleware("B", order));

        var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
        await pipeline.ProcessRequestAsync(request);

        Assert.Equal(["A", "B"], order);
    }

    [Fact]
    public async Task ProcessResponse_ExecutesAllMiddlewares()
    {
        var order = new List<string>();
        var pipeline = new MiddlewarePipeline()
            .AddResponse(new TestResponseMiddleware("X", order))
            .AddResponse(new TestResponseMiddleware("Y", order));

        var response = new HttpResponseMessage();
        await pipeline.ProcessResponseAsync(response);

        Assert.Equal(["X", "Y"], order);
    }

    [Fact]
    public async Task EmptyPipeline_DoesNotThrow()
    {
        var pipeline = new MiddlewarePipeline();

        var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
        await pipeline.ProcessRequestAsync(request);

        var response = new HttpResponseMessage();
        await pipeline.ProcessResponseAsync(response);
    }

    private sealed class TestRequestMiddleware(string name, List<string> order) : IRequestMiddleware
    {
        public ValueTask ProcessAsync(HttpRequestMessage request)
        {
            order.Add(name);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TestResponseMiddleware(string name, List<string> order) : IResponseMiddleware
    {
        public ValueTask ProcessAsync(HttpResponseMessage response)
        {
            order.Add(name);
            return ValueTask.CompletedTask;
        }
    }
}
