using System.Text;
using System.Text.Json;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Serialization;

namespace Darkraise.Net.Http;

/// <summary>Builds a <see cref="RestRequest"/> step by step, and sends it with the client it came from.</summary>
public sealed class RestRequestBuilder
{
    private readonly IRestClient _client;
    private readonly HttpMethod _method;
    private readonly string _resource;
    private readonly Dictionary<string, string> _headers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _queryParameters = [];
    private byte[]? _bodyBytes;
    private string? _bodyContentType;
    private IAuthenticator? _authenticator;
    private TimeSpan? _timeout;
    private bool? _safeToRetry;

    internal RestRequestBuilder(IRestClient client, HttpMethod method, string resource)
    {
        _client = client;
        _method = method;
        _resource = resource;
    }

    /// <summary>
    /// Sets a header, in place of one of the same name in any case. One that belongs to a body, such as <c>Content-Type</c>,
    /// replaces what the body has of that name and is left out when there is no body; <c>Content-Length</c> is always left out,
    /// and a <c>Content-Type</c> never replaces that of <see cref="WithMultipartBody"/>, which holds the boundary of the parts.
    /// A key given here follows a redirect to another host, one of <see cref="WithAuthenticator"/> does not; see
    /// <see cref="RestRequest.Headers"/>.
    /// </summary>
    public RestRequestBuilder AddHeader(string name, string value)
    {
        _headers[name] = value;
        return this;
    }

    public RestRequestBuilder AddQueryParameter(string name, string value)
    {
        _queryParameters[name] = value;
        return this;
    }

    public RestRequestBuilder WithBearerToken(string token)
    {
        _authenticator = new BearerTokenAuthenticator(token);
        return this;
    }

    public RestRequestBuilder WithBasicAuth(string username, string password)
    {
        _authenticator = new BasicAuthenticator(username, password);
        return this;
    }

    public RestRequestBuilder WithAuthenticator(IAuthenticator authenticator)
    {
        _authenticator = authenticator;
        return this;
    }

    public RestRequestBuilder AcceptJson()
    {
        _headers["Accept"] = ContentType.Json;
        return this;
    }

    public RestRequestBuilder WithJsonBody<T>(T body, JsonSerializerOptions? options = null)
    {
        var serializer = new JsonContentSerializer(
            options ?? _client.Options.JsonSerializerOptions,
            _client.Options.TypeInfoResolver
        );
        _bodyBytes = serializer.SerializeToBytes(body);
        _bodyContentType = ContentType.Json;
        return this;
    }

    public RestRequestBuilder WithFormBody(IEnumerable<KeyValuePair<string, string>> formData)
    {
        using var content = new FormUrlEncodedContent(formData);

        // CopyTo, not ReadAsByteArrayAsync().GetAwaiter().GetResult(): builders are routinely
        // called from UI threads, where blocking on a task risks deadlock.
        _bodyBytes = ReadSynchronously(content);
        _bodyContentType = ContentType.FormUrlEncoded;
        return this;
    }

    public RestRequestBuilder WithFormBody(Action<Dictionary<string, string>> configure)
    {
        var data = new Dictionary<string, string>();
        configure(data);
        return WithFormBody(data);
    }

    /// <summary>
    /// Makes a body of several parts. Its <c>Content-Type</c> comes with it and holds the boundary, so one given with
    /// <see cref="AddHeader"/> is left out.
    /// </summary>
    public RestRequestBuilder WithMultipartBody(Action<MultipartFormDataContent> configure)
    {
        using var content = new MultipartFormDataContent();
        configure(content);
        var boundary = content.Headers.ContentType?.Parameters.FirstOrDefault(p => p.Name == "boundary")?.Value ?? string.Empty;
        _bodyBytes = ReadSynchronously(content);
        _bodyContentType = $"multipart/form-data; boundary={boundary}";
        return this;
    }

    private static byte[] ReadSynchronously(HttpContent content)
    {
        using var buffer = new MemoryStream();
        content.CopyTo(buffer, context: null, CancellationToken.None);
        return buffer.ToArray();
    }

    public RestRequestBuilder WithStringBody(string content, string contentType = ContentType.TextPlain)
    {
        _bodyBytes = Encoding.UTF8.GetBytes(content);
        _bodyContentType = contentType;
        return this;
    }

    /// <summary>
    /// Sets how long one attempt may take, in place of the client's timeout; see <see cref="RestRequest.Timeout"/>.
    /// </summary>
    public RestRequestBuilder WithTimeout(TimeSpan timeout)
    {
        _timeout = timeout;
        return this;
    }

    /// <summary>
    /// Marks the request as safe, or with <c>false</c> as unsafe, for the retry policy to send again; see
    /// <see cref="RestRequest.SafeToRetry"/>.
    /// </summary>
    public RestRequestBuilder WithSafeToRetry(bool safe = true)
    {
        _safeToRetry = safe;
        return this;
    }

    public RestRequest Build()
    {
        return new RestRequest(_method, _resource)
        {
            Headers = new Dictionary<string, string>(_headers, _headers.Comparer),
            QueryParameters = new Dictionary<string, string>(_queryParameters),
            BodyBytes = _bodyBytes,
            BodyContentType = _bodyContentType,
            Authenticator = _authenticator,
            Timeout = _timeout,
            SafeToRetry = _safeToRetry,
        };
    }

    public Task<RestResponse> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        return _client.ExecuteAsync(Build(), cancellationToken);
    }

    public Task<RestResponse<T>> ExecuteAsync<T>(CancellationToken cancellationToken = default)
    {
        return _client.ExecuteAsync<T>(Build(), cancellationToken);
    }

    public Task<Stream> DownloadStreamAsync(CancellationToken cancellationToken = default)
    {
        return _client.DownloadStreamAsync(Build(), cancellationToken);
    }
}
