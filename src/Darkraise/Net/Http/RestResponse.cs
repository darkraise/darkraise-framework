using System.Net;

namespace Darkraise.Net.Http;

public class RestResponse
{
    public HttpStatusCode StatusCode { get; init; }
    public string? Content { get; init; }
    public byte[]? RawBytes { get; init; }
    public Dictionary<string, IEnumerable<string>> Headers { get; init; } = [];
    public string? ContentType { get; init; }

    /// <summary>
    /// True when the status code is 2xx AND nothing went wrong locally. The error check
    /// matters for the typed overload: a 200 whose body fails to deserialize leaves Data
    /// null, and reporting that as a success sends callers straight into a null reference.
    /// </summary>
    public bool IsSuccessful => (int)StatusCode >= 200 && (int)StatusCode < 300 && ErrorException is null;
    public string? ErrorMessage { get; init; }
    public Exception? ErrorException { get; init; }
    public Uri? ResponseUri { get; init; }
}
