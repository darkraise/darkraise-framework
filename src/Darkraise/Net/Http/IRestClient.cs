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

    Task<RestStreamResponse> OpenResponseAsync(RestRequest request, CancellationToken cancellationToken = default);

    Task<Stream> DownloadStreamAsync(RestRequest request, CancellationToken cancellationToken = default);
}
