using System.Net;

namespace Darkraise.Net.Http;

public class RestResponse
{
    /// <summary>
    /// The status the server answered with, or 0 when no complete response was received: the failure or the
    /// timeout came before the response head or while the body was being read. A status of 0 says nothing
    /// about whether the server carried the request out.
    /// </summary>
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
