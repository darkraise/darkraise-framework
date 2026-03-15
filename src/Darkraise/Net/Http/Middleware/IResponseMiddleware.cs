namespace Darkraise.Net.Http.Middleware;

public interface IResponseMiddleware
{
    ValueTask ProcessAsync(HttpResponseMessage response);
}
