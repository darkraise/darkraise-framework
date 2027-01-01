using System.Text;
using Darkraise.Css;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>How a server's file is shown as a page.</summary>
internal enum DocumentKind : byte
{
    Markup,
    Text,
    Image,
}

/// <summary>What a request for a page gave.</summary>
/// <param name="Result">How the load ends, once its document is shown when there is one.</param>
/// <param name="File">The document's file; null when there is no page to show.</param>
/// <param name="Kind">How the file is shown.</param>
internal sealed record WebDocument(WebLoadResult Result, PageFile? File = null, DocumentKind Kind = default)
{
    /// <summary>Gets whether this computer or the local network answered.</summary>
    public bool IsLocalNetwork { get; init; }

    /// <summary>Gets the <c>Refresh</c> header, or null.</summary>
    public string? Refresh { get; init; }

    /// <summary>Gets whether the server forbids to keep the page (<c>Cache-Control: no-store</c>).</summary>
    public bool IsUnkept { get; init; }

    /// <summary>Gets the headers it came with.</summary>
    public IReadOnlyList<NetworkHeader> Headers { get; init; } = [];

    /// <summary>Gets what the server says the page may tell of its address.</summary>
    public ReferrerPolicy ReferrerPolicy { get; init; }

    /// <summary>Gets the method that the answer is to, after the redirects; null when the network does not say.</summary>
    public string? Method { get; init; }
}

/// <summary>Decides, as Chrome does, whether a server's answer is a page, and makes its document.</summary>
internal static class WebDocumentReader
{
    // What Chrome looks at to tell what a file is.
    private const int HeadBytes = 1445;

    private const string TextPage =
        "<html><head><meta name=\"color-scheme\" content=\"light dark\"></head><body>"
        + "<pre style=\"word-wrap: break-word; white-space: pre-wrap;\"></pre></body></html>";

    private const string ImagePage =
        "<html style=\"height: 100%;\"><head><title></title></head>"
        + "<body style=\"margin: 0px; height: 100%; background-color: rgb(14, 14, 14);\">"
        + "<img style=\"display: block; margin: auto; background-color: hsl(0, 0%, 90%);\"></body></html>";

    // MIME Sniffing §7.1: each is a tag when a space or a > follows.
    private static readonly string[] Tags =
    [
        "<!DOCTYPE HTML",
        "<HTML",
        "<HEAD",
        "<SCRIPT",
        "<IFRAME",
        "<H1",
        "<DIV",
        "<FONT",
        "<TABLE",
        "<A",
        "<STYLE",
        "<TITLE",
        "<B",
        "<BODY",
        "<BR",
        "<P",
    ];

    /// <summary>Reads an answer as far as the page needs it. It is disposed unless it is given on as a download.</summary>
    /// <param name="response">The answer.</param>
    /// <param name="maxBytes">The most bytes a page may have.</param>
    /// <param name="received">Told the bytes read so far, on any thread.</param>
    /// <param name="downloadName">The name a link gives the file to save; null to show a page.</param>
    /// <param name="token">Ends the reading.</param>
    public static async Task<WebDocument> ReceiveAsync(
        NetworkResponse response,
        int maxBytes,
        Action<long> received,
        string? downloadName,
        CancellationToken token
    )
    {
        bool isGiven = false;
        try
        {
            if (response.Failure != NetworkFailure.None)
                return Failed(response, response.Failure, response.Reason!);
            bool isRefused = response.Status is < 200 or >= 300;
            if (response.Status is 204 or 205)
                return Failed(response, NetworkFailure.None, $"The server answered {response.Status}: there is no page to show.");
            response.LimitBody?.Invoke(true);
            string? type = response.MediaType;
            // The most careful reading of an answer without a type that may not be guessed either.
            if (PageFile.IsStrictAnswer(response))
                type ??= "text/plain";
            byte[] head = [];
            if (type is null or "text/plain" or "application/unknown" or "unknown/unknown" && !PageFile.IsStrictAnswer(response))
            {
                head = await ReadHeadAsync(response.Body, token).ConfigureAwait(false);
                type = TypeOf(head, isText: type == "text/plain");
            }
            NetworkResponse whole = head.Length == 0 ? response : WithHead(response, head, type);
            DocumentKind? kind =
                type is null || MediaTypes.IsMarkup(type) ? DocumentKind.Markup
                : MediaTypes.IsShownImage(type) ? DocumentKind.Image
                : MediaTypes.IsText(type) ? DocumentKind.Text
                : null;
            if (!isRefused && (kind is null || downloadName is not null || IsAttachment(response)))
            {
                isGiven = true;
                response.LimitBody?.Invoke(false);
                return new WebDocument(
                    new WebLoadResult(ResourceFailure.Download, "The address gives a file to save.")
                    {
                        Address = response.Address,
                        Status = response.Status,
                        Download = whole,
                        DownloadName = DownloadName.OfAnswer(
                            response.Header("Content-Disposition"),
                            downloadName,
                            response.Address,
                            type
                        ),
                    }
                );
            }
            NetworkContent content = await whole.ReadAsync(maxBytes, received, token).ConfigureAwait(false);
            if (!content.IsRead)
                return Failed(response, content.Failure, content.Reason!);
            PageFile file = PageFile.Of(whole, content) with { MediaType = type };
            if (isRefused && (kind is null || downloadName is not null || content.Bytes.IsEmpty))
                return Failed(response, NetworkFailure.None, file.StatusRefusal!);
            return new WebDocument(
                WebLoadResult.Loaded with
                {
                    Address = response.Address,
                    Status = response.Status,
                },
                file,
                kind!.Value
            )
            {
                IsLocalNetwork = response.IsLocalNetwork,
                Refresh = response.Header("Refresh"),
                IsUnkept = CacheControl.Of(response.Headers).NoStore,
                Headers = response.Headers,
                ReferrerPolicy = ReferrerPolicies.OfHeader(response.Header("Referrer-Policy")) ?? default,
                Method = response.Method,
            };
        }
        catch (NetworkBodyException e)
        {
            return Failed(response, e.Failure, e.Message);
        }
        finally
        {
            if (!isGiven)
                response.Dispose();
        }
    }

    /// <summary>Makes the document that shows a file.</summary>
    public static HtmlDocument Parse(PageFile file, DocumentKind kind, HtmlParserOptions options)
    {
        // Of our own markup, which is small: what is left for frames may be less, and the page around a file is whole always.
        HtmlDocument Around(string page) =>
            HtmlDocument.Parse(
                page,
                new HtmlParserOptions
                {
                    BrowserLineBreaks = options.BrowserLineBreaks,
                    RunsScripts = options.RunsScripts,
                    AllowsShadowTrees = true,
                }
            );
        switch (kind)
        {
            case DocumentKind.Text:
                HtmlDocument text = Around(TextPage);
                text.Encoding = EncodingOf(file, isMarkup: false);
                string content = PageText.Decode(file.Content.Span, text.Encoding);
                if (content.Length > options.MaxInputLength)
                {
                    content = content[..options.MaxInputLength];
                    text.LimitsHit |= HtmlParseLimits.InputLength;
                }
                text.ParsedLength = content.Length;
                text.ParsedNodes++;
                content = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
                text.QuerySelector("pre")!.AppendChild(text.CreateTextNode(content));
                return text;
            case DocumentKind.Image:
                HtmlDocument image = Around(ImagePage);
                image.QuerySelector("img")!.SetAttribute("src", file.Location);
                return image;
            default:
                Encoding encoding = EncodingOf(file, isMarkup: true);
                HtmlDocument document = HtmlDocument.Parse(PageText.Decode(file.Content.Span, encoding), options);
                document.Encoding = encoding;
                return document;
        }
    }

    // HTML §13.2.3: the byte order mark, else the server, else what the markup declares.
    private static Encoding EncodingOf(PageFile file, bool isMarkup)
    {
        ReadOnlySpan<byte> bytes = file.Content.Span;
        return PageText.MarkOf(bytes).Encoding
            ?? PageText.EncodingOf(file.Charset)
            ?? (isMarkup ? DeclaredCharset.Find(bytes) : null)
            ?? PageText.Guess(bytes);
    }

    private static WebDocument Failed(NetworkResponse response, NetworkFailure failure, string reason) =>
        new(
            WebLoadResult.Failed(ResourceFailure.Network, reason) with
            {
                NetworkFailure = failure,
                Address = response.Address,
                Status = response.Status,
            }
        );

    // Any disposition but inline saves the file; a header that begins with a parameter names none.
    private static bool IsAttachment(NetworkResponse response) =>
        response.Header("Content-Disposition")?.Split(';')[0].Trim() is { Length: > 0 } disposition
        && !disposition.Contains('=')
        && !disposition.Equals("inline", StringComparison.OrdinalIgnoreCase);

    private static async Task<byte[]> ReadHeadAsync(Stream body, CancellationToken token)
    {
        byte[] head = new byte[HeadBytes];
        int count = await body.ReadAtLeastAsync(head, HeadBytes, throwOnEndOfStream: false, token).ConfigureAwait(false);
        return head[..count];
    }

    private static NetworkResponse WithHead(NetworkResponse response, byte[] head, string? type) =>
        new(response.Address, response.Status, new HeadStream(head, response.Body), response)
        {
            StatusText = response.StatusText,
            Headers = response.Headers,
            MediaType = type,
            Charset = response.Charset,
            Length = response.Length,
            IsLocalNetwork = response.IsLocalNetwork,
            HasLeftOrigin = response.HasLeftOrigin,
            Method = response.Method,
        };

    // What an untyped file is; of one that is said to be text only whether it is.
    private static string TypeOf(ReadOnlySpan<byte> head, bool isText)
    {
        bool isMarked = PageText.MarkOf(head).Encoding is not null;
        if (!isText && !isMarked)
        {
            ReadOnlySpan<byte> rest = head.TrimStart(" \t\n\f\r"u8);
            foreach (string tag in Tags)
                if (
                    rest.Length > tag.Length
                    && Ascii.EqualsIgnoreCase(rest[..tag.Length], tag)
                    && rest[tag.Length] is (byte)' ' or (byte)'>'
                )
                    return "text/html";
            if (rest.StartsWith("<!--"u8))
                return "text/html";
            if (rest.StartsWith("<?xml"u8))
                return "text/xml";
            if (ImageTypeOf(head) is { } image)
                return image;
        }
        // The bytes that no text holds (MIME Sniffing §3).
        return !isMarked && ContainsControls(head) ? "application/octet-stream" : "text/plain";
    }

    private static bool ContainsControls(ReadOnlySpan<byte> head)
    {
        foreach (byte b in head)
            if (b is <= 0x08 or 0x0B or (>= 0x0E and <= 0x1A) or (>= 0x1C and <= 0x1F))
                return true;
        return false;
    }

    private static string? ImageTypeOf(ReadOnlySpan<byte> head) =>
        head switch
        {
            [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
            [(byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'7' or (byte)'9', (byte)'a', ..] => "image/gif",
            [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] =>
                "image/webp",
            [0, 0, 1, 0, ..] => "image/x-icon",
            [(byte)'B', (byte)'M', ..] => "image/bmp",
            _ => null,
        };

    // A body whose start was read already.
    private sealed class HeadStream(byte[] head, Stream rest) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer) => _position < head.Length ? Take(buffer) : rest.Read(buffer);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _position < head.Length ? ValueTask.FromResult(Take(buffer.Span)) : rest.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int Take(Span<byte> buffer)
        {
            int count = Math.Min(buffer.Length, head.Length - _position);
            head.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }
    }
}
