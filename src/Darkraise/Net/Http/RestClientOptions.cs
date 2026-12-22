using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Net.Http;

/// <summary>
/// Settings for a <see cref="RestClient"/>. Only <see cref="Authenticator"/>, <see cref="BaseUrl"/> and, for a
/// request body built by <c>WithJsonBody</c>, <see cref="JsonSerializerOptions"/> and <see cref="TypeInfoResolver"/>
/// are read on every request; every other setting, and those two for response bodies, is read when the client is
/// constructed. <see cref="Retry"/> is read then too, but the members of the <see cref="RetryOptions"/> instance it
/// names are read on every request.
/// </summary>
public sealed class RestClientOptions
{
    public Uri? BaseUrl { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
    public Dictionary<string, string> DefaultHeaders { get; set; } = [];
    public string UserAgent { get; set; } = NetConstants.DefaultUserAgent;
    public IAuthenticator? Authenticator { get; set; }
    public RetryOptions? Retry { get; set; }
    public JsonSerializerOptions? JsonSerializerOptions { get; set; }

    /// <summary>
    /// Supplies JSON metadata for request bodies and responses, ahead of the options' own resolver. Where reflection is
    /// off (NativeAOT), a type it does not list throws <see cref="NotSupportedException"/> at the call.
    /// </summary>
    public IJsonTypeInfoResolver? TypeInfoResolver { get; set; }
    public IWebProxy? Proxy { get; set; }
    public bool FollowRedirects { get; set; } = true;
    public int MaxRedirects { get; set; } = 10;
    public bool AutoDecompress { get; set; } = true;

    /// <summary>
    /// The most bytes <c>ExecuteAsync</c> buffers for one response body, counted after decompression; 64 MiB
    /// by default, and between 1 and <see cref="int.MaxValue"/>. A larger body is refused: the response keeps
    /// its status and headers, has no content and carries the <see cref="HttpRequestException"/> as its error.
    /// <c>OpenResponseAsync</c> and <c>DownloadStreamAsync</c> are not capped.
    /// </summary>
    public long MaxResponseBytes { get; set; } = 67_108_864;

    /// <summary>
    /// How long a pooled connection is kept before it is closed when the request on it ends, so a long-lived
    /// client follows DNS changes; two minutes by default. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>
    /// keeps connections as long as the server allows.
    /// </summary>
    public TimeSpan PooledConnectionLifetime { get; set; } = NetConstants.DefaultPooledConnectionLifetime;
}
