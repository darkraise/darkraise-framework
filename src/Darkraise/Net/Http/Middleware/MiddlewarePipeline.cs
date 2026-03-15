namespace Darkraise.Net.Http.Middleware;

public sealed class MiddlewarePipeline
{
    private readonly List<IRequestMiddleware> _requestMiddlewares = [];
    private readonly List<IResponseMiddleware> _responseMiddlewares = [];

    public MiddlewarePipeline AddRequest(IRequestMiddleware middleware)
    {
        _requestMiddlewares.Add(middleware);
        return this;
    }

    public MiddlewarePipeline AddResponse(IResponseMiddleware middleware)
    {
        _responseMiddlewares.Add(middleware);
        return this;
    }

    public async ValueTask ProcessRequestAsync(HttpRequestMessage request)
    {
        foreach (var middleware in _requestMiddlewares)
            await middleware.ProcessAsync(request);
    }

    public async ValueTask ProcessResponseAsync(HttpResponseMessage response)
    {
        foreach (var middleware in _responseMiddlewares)
            await middleware.ProcessAsync(response);
    }
}
