using System.Text;
using System.Text.Json;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Serialization;

namespace Darkraise.Net.Http;

public sealed class RestRequestBuilder
{
    private readonly IRestClient _client;
    private readonly HttpMethod _method;
    private readonly string _resource;
    private readonly Dictionary<string, string> _headers = [];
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
            Headers = new Dictionary<string, string>(_headers),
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
