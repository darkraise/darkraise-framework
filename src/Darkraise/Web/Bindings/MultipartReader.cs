using System.Text;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>Reads a <c>multipart/form-data</c> body into its parts (RFC 7578).</summary>
internal static class MultipartReader
{
    // Longer than any the standard lets a sender write.
    private const int MaxBoundary = 256;

    internal readonly record struct Part(string Name, string? FileName, string? Type, ReadOnlyMemory<byte> Content);

    /// <summary>Gets the boundary that a content type names, or null.</summary>
    public static string? BoundaryOf(string contentType)
    {
        string? boundary = Parameter(contentType, "boundary");
        return boundary is { Length: > 0 and <= MaxBoundary } ? boundary : null;
    }

    /// <summary>Gets the parts; null for a body that is no such form.</summary>
    public static List<Part>? Read(ReadOnlyMemory<byte> body, string boundary)
    {
        var parts = new List<Part>();
        byte[] mark = Encoding.UTF8.GetBytes($"--{boundary}");
        byte[] end = [.. "\r\n"u8, .. mark];
        ReadOnlySpan<byte> all = body.Span;
        // One that begins with the line end of the boundary before it is read too.
        int at = all.StartsWith("\r\n"u8) ? 2 : 0;
        if (!all[at..].StartsWith(mark))
            return null;
        at += mark.Length;
        while (true)
        {
            Heap.Step();
            if (all[at..].StartsWith("--"u8))
                return parts;
            if (!all[at..].StartsWith("\r\n"u8))
                return null;
            at += 2;
            int head = all[at..].IndexOf("\r\n\r\n"u8);
            if (head < 0)
                return null;
            string headers = Encoding.UTF8.GetString(all.Slice(at, head));
            at += head + 4;
            int length = all[at..].IndexOf(end);
            if (length < 0)
                return null;
            Heap.Step(1 + length / 4096);
            Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(headers.Length));
            if (PartOf(headers, body.Slice(at, length)) is not { } part)
                return null;
            parts.Add(part);
            at += length + end.Length;
        }
    }

    private static Part? PartOf(string headers, ReadOnlyMemory<byte> content)
    {
        string? name = null;
        string? fileName = null;
        string? type = null;
        foreach (string line in headers.Split("\r\n"))
        {
            int colon = line.IndexOf(':');
            if (colon < 0)
                return null;
            string value = line[(colon + 1)..].Trim();
            switch (line[..colon].Trim().ToLowerInvariant())
            {
                case "content-disposition":
                    if (!value.StartsWith("form-data", StringComparison.OrdinalIgnoreCase))
                        return null;
                    name = Unquoted(Parameter(value, "name"));
                    fileName = Unquoted(Parameter(value, "filename"));
                    break;
                case "content-type":
                    type = value;
                    break;
            }
        }
        return name is null ? null : new Part(name, fileName, type, content);
    }

    // What senders write for a quote and the line ends in a name.
    private static string? Unquoted(string? text) =>
        text
            ?.Replace("%22", "\"", StringComparison.Ordinal)
            .Replace("%0D", "\r", StringComparison.OrdinalIgnoreCase)
            .Replace("%0A", "\n", StringComparison.OrdinalIgnoreCase);

    private static string? Parameter(string value, string name)
    {
        int at = value.IndexOf(';');
        while (at >= 0 && at < value.Length)
        {
            int equals = value.IndexOf('=', at);
            if (equals < 0)
                return null;
            string found = value[(at + 1)..equals].Trim();
            string text;
            if (equals + 1 < value.Length && value[equals + 1] == '"')
            {
                int close = value.IndexOf('"', equals + 2);
                if (close < 0)
                    close = value.Length;
                text = value[(equals + 2)..close];
                at = value.IndexOf(';', close);
            }
            else
            {
                at = value.IndexOf(';', equals);
                text = (at < 0 ? value[(equals + 1)..] : value[(equals + 1)..at]).Trim();
            }
            if (found.Equals(name, StringComparison.OrdinalIgnoreCase))
                return text;
        }
        return null;
    }
}
