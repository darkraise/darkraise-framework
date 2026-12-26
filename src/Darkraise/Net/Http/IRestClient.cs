using Darkraise.Net.Http.Middleware;

namespace Darkraise.Net.Http;

public interface IRestClient : IDisposable
{
    RestClientOptions Options { get; }
    MiddlewarePipeline Middleware { get; }

    RestRequestBuilder Get(string resource);
    RestRequestBuilder Post(string resource);
    RestRequestBuilder Put(string resource);
    RestRequestBuilder Patch(string resource);
    RestRequestBuilder Delete(string resource);

    /// <summary>
    /// Sends the request and reads the whole body. A failed transfer and a timeout are reported in the response, whose status is
    /// then 0; a cancellation by the caller is thrown.
    /// </summary>
    /// <remarks>
    /// <see cref="RestRequest.Timeout"/>, or without it <see cref="RestClientOptions.Timeout"/>, bounds the headers and the body
    /// of each attempt together, and with them the authenticator. The time of a middleware counts too, but the client waits until
    /// it has ended.
    /// </remarks>
    /// <exception cref="ArgumentException">A header of the request holds a line break or a NUL character.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The request's timeout is neither infinite nor above zero.</exception>
    /// <exception cref="UriFormatException">The resource does not give a URL.</exception>
    Task<RestResponse> ExecuteAsync(RestRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends the request as the other overload does, and reads a successful body as <typeparamref name="T"/>. A 204, a 205 and a
    /// successful answer to HEAD have none and leave <see cref="RestResponse{T}.Data"/> at its default; any other empty body fails.
    /// </summary>
    Task<RestResponse<T>> ExecuteAsync<T>(RestRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns once headers arrive; the caller owns the body. An explicit <see cref="RestRequest.Timeout"/>
    /// bounds headers and body together, longer or shorter than the client's, and an infinite one bounds
    /// nothing. Otherwise the client timeout bounds the headers and then each read, so a long download
    /// that keeps making progress is not cut off. A timeout before the headers throws
    /// <see cref="TaskCanceledException"/> with a <see cref="TimeoutException"/> inside.
    /// </summary>
    /// <remarks>
    /// A body that breaks off or does not decompress shows at the read: the first throws an <see cref="IOException"/>, the second
    /// an <see cref="InvalidDataException"/> for gzip and deflate and an <see cref="InvalidOperationException"/> for Brotli.
    /// </remarks>
    /// <exception cref="ArgumentException">A header of the request holds a line break or a NUL character.</exception>
    Task<RestStreamResponse> OpenResponseAsync(RestRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams a successful response body with the timeouts and the failures of <see cref="OpenResponseAsync"/>. A status outside 200 to
    /// 299 throws an <see cref="HttpRequestException"/> that carries it.
    /// </summary>
    Task<Stream> DownloadStreamAsync(RestRequest request, CancellationToken cancellationToken = default);
}
