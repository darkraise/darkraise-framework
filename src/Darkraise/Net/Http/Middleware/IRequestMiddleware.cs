namespace Darkraise.Net.Http.Middleware;

public interface IRequestMiddleware
{
    ValueTask ProcessAsync(HttpRequestMessage request);
}
