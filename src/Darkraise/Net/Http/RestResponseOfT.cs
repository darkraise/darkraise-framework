namespace Darkraise.Net.Http;

public sealed class RestResponse<T> : RestResponse
{
    /// <summary>
    /// What the body was read as. It is the default of <typeparamref name="T"/>, 0 for an <see cref="int"/>, when the response
    /// failed, and also for a 204, a 205 and a successful answer to HEAD, which have no body:
    /// <see cref="RestResponse.IsSuccessful"/> alone does not mean there is a value.
    /// </summary>
    public T? Data { get; init; }
}
