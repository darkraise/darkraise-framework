namespace Darkraise.Net.Http;

public sealed class RestResponse<T> : RestResponse
{
    public T? Data { get; init; }
}
