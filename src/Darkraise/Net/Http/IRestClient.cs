using System.Diagnostics.CodeAnalysis;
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

    Task<RestResponse> ExecuteAsync(RestRequest request, CancellationToken cancellationToken = default);

    [RequiresUnreferencedCode(
        "Deserializing the response uses reflection-based JSON; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Deserializing the response uses reflection-based JSON which requires runtime code generation.")]
    Task<RestResponse<T>> ExecuteAsync<T>(RestRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns once headers arrive; the caller owns the body. An explicit <see cref="RestRequest.Timeout"/>
    /// bounds headers and body together. Otherwise the client timeout bounds the headers and then each
    /// read, so a long download that keeps making progress is not cut off.
    /// </summary>
    Task<RestStreamResponse> OpenResponseAsync(RestRequest request, CancellationToken cancellationToken = default);

    /// <summary>Streams a successful response body with the timeout behaviour of <see cref="OpenResponseAsync"/>.</summary>
    Task<Stream> DownloadStreamAsync(RestRequest request, CancellationToken cancellationToken = default);
}
