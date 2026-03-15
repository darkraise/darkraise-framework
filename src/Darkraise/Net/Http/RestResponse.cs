using System.Net;

namespace Darkraise.Net.Http;

public class RestResponse
{
    public HttpStatusCode StatusCode { get; init; }
    public string? Content { get; init; }
    public byte[]? RawBytes { get; init; }
    public Dictionary<string, IEnumerable<string>> Headers { get; init; } = [];
    public string? ContentType { get; init; }
    public bool IsSuccessful => (int)StatusCode >= 200 && (int)StatusCode < 300;
    public string? ErrorMessage { get; init; }
    public Exception? ErrorException { get; init; }
    public Uri? ResponseUri { get; init; }
}
