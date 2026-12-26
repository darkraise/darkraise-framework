namespace Darkraise.Net.Http.Middleware;

/// <summary>The middleware of a client, in the order they were added. Adding is safe while requests run.</summary>
public sealed class MiddlewarePipeline
{
    // An array is never changed, only replaced, so a phase of a request runs through the one it found when it began.
    private readonly Lock _sync = new();
    private volatile IRequestMiddleware[] _requestMiddlewares = [];
    private volatile IResponseMiddleware[] _responseMiddlewares = [];

    public MiddlewarePipeline AddRequest(IRequestMiddleware middleware)
    {
        lock (_sync)
            _requestMiddlewares = [.. _requestMiddlewares, middleware];
        return this;
    }

    public MiddlewarePipeline AddResponse(IResponseMiddleware middleware)
    {
        lock (_sync)
            _responseMiddlewares = [.. _responseMiddlewares, middleware];
        return this;
    }

    public async ValueTask ProcessRequestAsync(HttpRequestMessage request)
    {
        foreach (var middleware in _requestMiddlewares)
            await middleware.ProcessAsync(request).ConfigureAwait(false);
    }

    public async ValueTask ProcessResponseAsync(HttpResponseMessage response)
    {
        foreach (var middleware in _responseMiddlewares)
            await middleware.ProcessAsync(response).ConfigureAwait(false);
    }
}
