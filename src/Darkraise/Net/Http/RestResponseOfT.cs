namespace Darkraise.Net.Http;

public sealed class RestResponse<T> : RestResponse
{
    /// <summary>
    /// What the body was read as. It is the default of <typeparamref name="T"/> when the response failed, and also when a
    /// successful one has no body, as a 204 has: <see cref="RestResponse.IsSuccessful"/> alone does not mean there is a value.
    /// </summary>
    public T? Data { get; init; }
}
