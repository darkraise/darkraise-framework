using System.Diagnostics.CodeAnalysis;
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

    [RequiresUnreferencedCode(
        "Serializing the JSON body uses reflection over arbitrary types; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Serializing the JSON body uses reflection over arbitrary types which requires runtime code generation."
    )]
    public RestRequestBuilder WithJsonBody<T>(T body, JsonSerializerOptions? options = null)
    {
        var serializer = new JsonContentSerializer(options ?? _client.Options.JsonSerializerOptions);
        _bodyBytes = serializer.SerializeToBytes(body);
        _bodyContentType = ContentType.Json;
        return this;
    }

    public RestRequestBuilder WithFormBody(IEnumerable<KeyValuePair<string, string>> formData)
    {
        using var content = new FormUrlEncodedContent(formData);
        _bodyBytes = content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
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
        var content = new MultipartFormDataContent();
        configure(content);
        var boundary = content.Headers.ContentType?.Parameters.FirstOrDefault(p => p.Name == "boundary")?.Value ?? string.Empty;
        _bodyBytes = content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        _bodyContentType = $"multipart/form-data; boundary={boundary}";
        content.Dispose();
        return this;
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
        };
    }

    public Task<RestResponse> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        return _client.ExecuteAsync(Build(), cancellationToken);
    }

    [RequiresUnreferencedCode(
        "Deserializing the response uses reflection-based JSON; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Deserializing the response uses reflection-based JSON which requires runtime code generation.")]
    public Task<RestResponse<T>> ExecuteAsync<T>(CancellationToken cancellationToken = default)
    {
        return _client.ExecuteAsync<T>(Build(), cancellationToken);
    }

    public Task<Stream> DownloadStreamAsync(CancellationToken cancellationToken = default)
    {
        return _client.DownloadStreamAsync(Build(), cancellationToken);
    }
}
