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

    /// <summary>
    /// The body as text, in the character set its <c>Content-Type</c> names, or in UTF-8 when it names none that .NET knows. A
    /// byte order mark is left out; <see cref="RawBytes"/> has it.
    /// </summary>
    public string? Content { get; init; }
    public byte[]? RawBytes { get; init; }

    /// <summary>The headers of the response and of its body; their names are compared without case.</summary>
    public Dictionary<string, IEnumerable<string>> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string? ContentType { get; init; }

    /// <summary>
    /// True when the status code is 2xx AND nothing went wrong locally. The error check
    /// matters for the typed overload: a 200 whose body is empty or fails to deserialize leaves Data
    /// null, and reporting that as a success sends callers straight into a null reference.
    /// </summary>
    public bool IsSuccessful => (int)StatusCode >= 200 && (int)StatusCode < 300 && ErrorException is null;
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// What went wrong, or null. A timeout is a <see cref="TaskCanceledException"/> with a <see cref="TimeoutException"/> inside.
    /// A body that does not decompress is an <see cref="HttpRequestException"/> with <see cref="HttpRequestError.InvalidResponse"/>.
    /// </summary>
    public Exception? ErrorException { get; init; }
    public Uri? ResponseUri { get; init; }
}
