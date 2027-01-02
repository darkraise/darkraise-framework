using System.Text.Json;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>What a page and its server are told of something that goes against a policy (CSP 3 §5.1 to §5.5).</summary>
internal sealed record ViolationText
{
    // A policy may be as long, and is a part of each report.
    private const int MostBytes = 64 * 1024;

    public required string Document { get; init; }

    public string Referrer { get; init; } = "";

    public required string Blocked { get; init; }

    public required string Directive { get; init; }

    public required string Policy { get; init; }

    public bool IsReport { get; init; }

    public string Sample { get; init; } = "";

    public int Status { get; init; }

    // Where the script stands that did it; null without one.
    public string? Source { get; init; }

    public int Line { get; init; }

    public int Column { get; init; }

    public string Disposition => IsReport ? "report" : "enforce";

    /// <summary>
    /// Gets what is told of an address (CSP 3 §5.4): of one that is not of the web its kind alone, and never the fragment, the user
    /// or the password.
    /// </summary>
    /// <param name="address">The address, or a word that stands for none.</param>
    public static string Stripped(string address) =>
        WebAddress.Parse(address, null) is not { } read ? address
        : read.Scheme is "http" or "https" ? PageIdentity.WithoutUser(read).ToString()
        : read.Scheme;

    /// <summary>Writes the report for <c>report-uri</c>; null for one that is too long.</summary>
    public byte[]? ToReport() =>
        Written(writer =>
        {
            writer.WriteStartObject();
            writer.WriteStartObject("csp-report");
            writer.WriteString("document-uri", Document);
            writer.WriteString("referrer", Referrer);
            writer.WriteString("blocked-uri", Blocked);
            writer.WriteString("effective-directive", Directive);
            writer.WriteString("violated-directive", Directive);
            writer.WriteString("original-policy", Policy);
            writer.WriteString("disposition", Disposition);
            writer.WriteNumber("status-code", Status);
            writer.WriteString("script-sample", Sample);
            if (Source is not null)
            {
                writer.WriteString("source-file", Source);
                writer.WriteNumber("line-number", Line);
                writer.WriteNumber("column-number", Column);
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        });

    /// <summary>Writes the report for an endpoint of <c>report-to</c> (Reporting API §3.5); null for one that is too long.</summary>
    public byte[]? ToEndpoint(string userAgent) =>
        Written(writer =>
        {
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteNumber("age", 0);
            writer.WriteString("type", "csp-violation");
            writer.WriteString("url", Document);
            writer.WriteString("user_agent", userAgent);
            writer.WriteStartObject("body");
            writer.WriteString("documentURL", Document);
            writer.WriteString("referrer", Referrer);
            writer.WriteString("blockedURL", Blocked);
            writer.WriteString("effectiveDirective", Directive);
            writer.WriteString("originalPolicy", Policy);
            writer.WriteString("sourceFile", Source);
            writer.WriteString("sample", Sample);
            writer.WriteString("disposition", Disposition);
            writer.WriteNumber("statusCode", Status);
            writer.WriteNumber("lineNumber", Line);
            writer.WriteNumber("columnNumber", Column);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndArray();
        });

    private static byte[]? Written(Action<Utf8JsonWriter> write)
    {
        var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes))
            write(writer);
        return bytes.Length <= MostBytes ? bytes.ToArray() : null;
    }
}
