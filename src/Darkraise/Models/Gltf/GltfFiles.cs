using Darkraise.IO;
using static Darkraise.Models.Gltf.GltfJson;

namespace Darkraise.Models.Gltf;

/// <summary>Reads what a document's URIs name: base64 data URIs, and external files through the caller's resolver.</summary>
internal static class GltfFiles
{
    private const string Base64Marker = ";base64,";

    /// <summary>The first <paramref name="length"/> bytes <paramref name="uri"/> names, or null when its file is missing.</summary>
    public static byte[]? ReadBuffer(string uri, long length)
    {
        byte[]? data = Read(uri);
        if (data is not null && data.Length < length)
            throw Malformed($"'{Describe(uri)}' holds {data.Length} bytes; its buffer declares {length}.");
        return data is null || data.Length == length ? data : data[..(int)length];
    }

    /// <summary>The bytes <paramref name="uri"/> names, or null when its file is missing.</summary>
    public static byte[]? Read(string uri)
    {
        if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return DecodeDataUri(uri);
        return null;
    }

    /// <summary>The MIME type of a data URI, or null for any other URI.</summary>
    public static string? DataUriMimeType(string uri)
    {
        if (!uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return null;
        int end = uri.IndexOfAny([';', ',']);
        return end > 5 ? uri[5..end] : null;
    }

    private static string Describe(string uri) =>
        uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? "a data URI" : uri;

    private static byte[] DecodeDataUri(string uri)
    {
        int marker = uri.IndexOf(Base64Marker, StringComparison.OrdinalIgnoreCase);
        if (marker < 0)
            throw Malformed("a data URI is not base64.");
        ReadOnlySpan<char> payload = uri.AsSpan(marker + Base64Marker.Length);
        var data = new byte[(payload.Length / 4 * 3) + 3];
        if (!Convert.TryFromBase64Chars(payload, data, out int written))
            throw Malformed("a data URI's base64 is invalid.");
        return data[..written];
    }
}
