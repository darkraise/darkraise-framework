using System.Net;
using System.Text.Json;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Net.Http;

public sealed class RestClientOptions
{
    public Uri? BaseUrl { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
    public Dictionary<string, string> DefaultHeaders { get; set; } = [];
    public string UserAgent { get; set; } = NetConstants.DefaultUserAgent;
    public IAuthenticator? Authenticator { get; set; }
    public RetryOptions? Retry { get; set; }
    public JsonSerializerOptions? JsonSerializerOptions { get; set; }
    public IWebProxy? Proxy { get; set; }
    public bool FollowRedirects { get; set; } = true;
    public int MaxRedirects { get; set; } = 10;
    public bool AutoDecompress { get; set; } = true;
}
