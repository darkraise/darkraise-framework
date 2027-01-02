using System.Buffers;
using System.Net;
using System.Text;
using Darkraise.Web;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>web-headers</c> target: what the server of a web page says around its files. The first byte picks the reader
/// (<c>selector % 8</c>): cookies, what may be kept and for how long, the rules between origins with media types and ranges, the
/// head of an answer, packed bodies, the policies of a page, the encoding of a text, and the names of hosts and files. The
/// rest is lines of UTF-8, or bytes behind one line or one byte.
/// </summary>
/// <remarks>
/// Nothing here refuses by an exception but a packed body, so any other one is a finding. So is a broken promise: a limit that is
/// passed, a cookie that its own host could not have set or that does not survive being saved, an answer that differs when the
/// same bytes come in pieces, and one policy more that allows more.
/// </remarks>
public static class WebHeadersTarget
{
    /// <summary>A longer input returns at once. A head has at most 300 KiB.</summary>
    public const int MaxInputBytes = 307_200;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "web-headers",
            ["Darkraise.Web", "Darkraise.Text.Html.Parsing"],
            [
                "src/Darkraise/Web/CodePolicy.cs",
                "src/Darkraise/Web/ContentPolicies.cs",
                "src/Darkraise/Web/DeclaredCharset.cs",
                "src/Darkraise/Web/DownloadName.cs",
                "src/Darkraise/Web/FramePolicy.cs",
                "src/Darkraise/Web/FramingRules.cs",
                "src/Darkraise/Web/LoadRules.cs",
                "src/Darkraise/Web/Networking",
                "src/Darkraise/Web/PageText.cs",
                "src/Darkraise/Web/ReferrerPolicy.cs",
                "src/Darkraise/Web/SandboxAllows.cs",
                "src/Darkraise/Web/SourceList.cs",
                "src/Darkraise/Web/SubresourceIntegrity.cs",
                "src/Darkraise/Web/Bindings/ByteRange.cs",
                "src/Darkraise/Web/Bindings/WebAddress.cs",
                "src/Darkraise/Text/Html/Parsing/EncodingLabels.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/WebHeadersTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/WebRun.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(0, 0, 0, HeapCeiling: 268_435_456),
            "web-headers.dict",
            false,
            Run,
            _ => false
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxInputBytes)
            return;
        context.MarkIdentifyDone();
        ReadOnlyMemory<byte> rest = input[1..];
        switch (input.Span[0] % 8)
        {
            case 0:
                Cookies(WebRun.Lines(rest.Span));
                break;
            case 1:
                Keeping(WebRun.Lines(rest.Span));
                break;
            case 2:
                Origins(Headers(WebRun.Lines(rest.Span)));
                break;
            case 3:
                Heads(rest.Span);
                break;
            case 4:
                Packed(rest);
                break;
            case 5:
                Policies(Headers(WebRun.Lines(rest.Span)));
                break;
            case 6:
                Texts(rest);
                break;
            default:
                Names(WebRun.Lines(rest.Span));
                break;
        }
    }

    private static List<NetworkHeader> Headers(IEnumerable<string> lines)
    {
        var headers = new List<NetworkHeader>();
        foreach (string line in lines)
            if (line.IndexOf(':') is > 0 and var colon)
                headers.Add(new NetworkHeader(line[..colon], line[(colon + 1)..].Trim(' ', '\t')));
        return headers;
    }

    private const int MostOfSite = 4;
    private const int MostCookies = 6;

    // "@" goes to another address, "!" is a script's cookie and "?" one of an answer to another site's page.
    private static void Cookies(string[] lines)
    {
        IReadOnlyList<WebCookie> kept = Filled(lines);
        WebRun.Promise(kept.SequenceEqual(Filled(lines)), "The same cookies are kept in another way.");
        WebRun.Promise(kept.Count <= MostCookies, "More cookies are kept than may be.");
        WebRun.Promise(
            kept.GroupBy(cookie => WebSite.OwnerOf(cookie.Domain)).All(site => site.Count() <= MostOfSite),
            "A site keeps more cookies than it may."
        );
        // What a host writes down of them.
        WebCookie[] written = [.. kept.Select(cookie => cookie with { LaxSince = null, IsForeign = false })];
        var saved = new CookieJar(Clock.Instance, MostOfSite, MostCookies);
        saved.Import(written);
        WebRun.Promise(saved.Export().SequenceEqual(written), "A cookie that was set is not the same after it was saved.");
    }

    private static IReadOnlyList<WebCookie> Filled(string[] lines)
    {
        var jar = new CookieJar(Clock.Instance, MostOfSite, MostCookies);
        string address = "https://www.example.co.uk/shop/a.html";
        var page = new NetworkInitiator(WebOrigin.Of(address), WebOrigin.Of(address), false);
        foreach (string line in lines)
        {
            if (line.StartsWith('@'))
            {
                address = line[1..];
                page = new NetworkInitiator(WebOrigin.Of(address), WebOrigin.Of(address), false);
            }
            else if (line.StartsWith('!'))
                jar.SetScriptCookie(address, page, line[1..]);
            else if (line.StartsWith('?'))
                jar.Take(address, line[1..], CookieRelation.CrossSite);
            else
                jar.Take(address, line, CookieRelation.SameSite);
        }

        foreach (WebCookie cookie in jar.Export())
        {
            WebRun.Promise(cookie.Expires <= Clock.Now + CookieText.MaxLifetime, "A cookie lives for too long.");
            WebRun.Promise(
                cookie.IsHostOnly || PublicSuffixes.RegistrableDomain(cookie.Domain) is not null,
                "A cookie is for everybody below a public suffix."
            );
        }
        string sent = jar.HeaderFor(address, CookieRelation.SameSite) ?? "";
        WebRun.Promise(!CookieText.HasControl(sent), "A cookie breaks the header.");
        WebRun.Promise(
            (jar.HeaderFor(address, CookieRelation.CrossSite) ?? "").Length <= sent.Length
                && jar.GetScriptCookies(address, page).Length <= sent.Length,
            "Another site, or a script, gets cookies that the site itself does not."
        );
        return jar.Export();
    }

    // The headers of an answer, and behind an empty line those of the 304 after it.
    private static void Keeping(string[] lines)
    {
        int end = Array.IndexOf(lines, "");
        List<NetworkHeader> first = Headers(end < 0 ? lines : lines[..end]);
        List<NetworkHeader> second = Headers(end < 0 ? [] : lines[(end + 1)..]);
        CacheControl control = CacheControl.Of(first);
        AnswerAge age = AnswerAge.Of(control, first, true, Clock.Now - TimeSpan.FromSeconds(3), Clock.Now);
        WebRun.Promise(
            age.Lifetime >= TimeSpan.Zero && age.At(Clock.Now) >= TimeSpan.Zero && !(control.NoCache && age.IsFresh(Clock.Now)),
            "An answer has an impossible age."
        );

        const string Address = "https://www.example.co.uk/a";
        var request = new CacheRequest("site", Address, [new("Accept", "text/css"), new("X-Own", "1")]);
        var other = request with { Headers = [new("Accept", "image/png"), new("X-Own", "1")] };
        var cache = new AnswerCache(Clock.Instance, maxBytes: 65_536);
        using (
            NetworkResponse answer = cache.Keep(
                request,
                new NetworkResponse(Address, 200, new MemoryStream([1, 2, 3])) { Headers = first },
                cache.Begin(Address)
            )
        )
            answer.Body.CopyTo(Stream.Null);
        CacheHit? found = cache.Find(request, NetworkCacheMode.PreferKept);
        WebRun.Promise(!(control.NoStore && found is not null), "An answer is kept that may not be.");
        WebRun.Promise(
            cache.Find(other, NetworkCacheMode.PreferKept) is null || !Names(first, "Vary").Contains("accept"),
            "An answer is given to a request that it was not for."
        );
        if (found is { } hit)
        {
            KeptAnswer newer = cache.Refresh(request, hit.Answer, second, cache.Begin(Address));
            WebRun.Promise(newer.Body.AsSpan().SequenceEqual<byte>([1, 2, 3]), "A 304 changes the body.");
            WebRun.Promise(
                cache.Find(request, NetworkCacheMode.PreferKept) is null || !CacheControl.Of(second).NoStore,
                "An answer is kept though its server took that back."
            );
        }

        var strict = new StrictHosts(Clock.Instance, most: 3);
        foreach (NetworkHeader header in first.Concat(second))
        {
            strict.Take("www.example.co.uk", header.Value);
            bool isStrict = strict.Contains("www.example.co.uk");
            WebRun.Promise(isStrict || !strict.Contains("a.www.example.co.uk"), "A host is strict below one that is not.");
            WebRun.Promise(!strict.Contains("example.co.uk"), "A host speaks for the one above it.");
            strict.Take("192.0.2.1", header.Value);
            WebRun.Promise(!strict.Contains("192.0.2.1"), "A number is strict.");
        }
    }

    private static IEnumerable<string> Names(IEnumerable<NetworkHeader> headers, string name) =>
        headers
            .Where(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .SelectMany(header => header.Value.Split(','))
            .Select(word => word.Trim(' ', '\t').ToLowerInvariant());

    private static void Origins(List<NetworkHeader> headers)
    {
        const string Page = "https://a.example";
        WebRun.Promise(
            !CrossOriginRules.Allows(Page, true, headers) || CrossOriginRules.Allows(Page, false, headers),
            "A page may read an answer only with its cookies."
        );
        WebRun.Promise(
            !CrossOriginRules.Exposed(headers, true).Except(CrossOriginRules.Exposed(headers, false)).Any(),
            "A page reads more of an answer with cookies."
        );
        string[] unsafeNames = CrossOriginRules.UnsafeNames(headers);
        foreach (NetworkHeader header in headers)
        {
            WebRun.Promise(
                CrossOriginRules.IsSafe(header.Name, header.Value) || unsafeNames.Contains(header.Name.ToLowerInvariant()),
                "A server is not asked about a header."
            );
            _ = PageRequestHeaders.IsForbidden(header.Name, header.Value);
            foreach (string word in CrossOriginRules.ListOf(headers, header.Name) ?? [])
                WebRun.Promise(PageRequestHeaders.IsToken(word), "A list of names has one that is none.");

            (string? type, string? charset) = PageMediaType.Parse(header.Value);
            string quoted = (charset ?? "")
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\"", "\\\"", StringComparison.Ordinal);
            WebRun.Promise(
                type is null
                    ? charset is null
                    : PageMediaType.Parse(charset is null ? type : $"{type};charset=\"{quoted}\"") == (type, charset),
                "A media type reads in another way when it is written again."
            );
            if (ByteRange.Of(header.Value, 1000) is var (start, length))
                WebRun.Promise(start >= 0 && length > 0 && start + length <= 1000, "A range leaves its file.");
        }

        WebOrigin origin = WebOrigin.Of(Page);
        WebRun.Promise(!CrossOriginRules.IsKeptFrom(origin, origin, headers), "An answer is kept from its own origin.");
        List<string> policies = [.. headers.Select(header => header.Value)];
        WebRun.Promise(
            NetworkReferrerPolicies.OfHeaders(policies) is null
                || ReferrerPolicies.OfHeader(string.Join(',', policies)) is not null,
            "The page does not know a referrer policy that its network does."
        );
    }

    // The first byte is the most bytes that one read returns.
    private static void Heads(ReadOnlySpan<byte> input)
    {
        if (input.IsEmpty)
            return;
        int piece = Math.Max((int)input[0], 1);
        byte[] sent = input[1..].ToArray();
        byte[] whole = Mended(sent, int.MaxValue, 4096);
        WebRun.Promise(whole.Length <= sent.Length, "A head grows.");
        WebRun.Promise(whole.AsSpan().SequenceEqual(Mended(sent, piece, 4096)), "A head differs when it comes in pieces.");
        WebRun.Promise(whole.AsSpan().SequenceEqual(Mended(sent, 4096, piece)), "A head differs when it is read in pieces.");
        WebRun.Promise(whole.AsSpan().SequenceEqual(Mended(whole, int.MaxValue, 4096)), "A mended head is mended again.");
    }

    private static byte[] Mended(byte[] sent, int piece, int room)
    {
        HeadMender.BeginRequest();
        using var mender = new HeadMender(new Server(sent, piece), MaxInputBytes);
        mender.Write("GET / HTTP/1.1\r\n\r\n"u8);
        return ReadAll(mender, room, int.MaxValue).Bytes;
    }

    private const int MostUnpacked = 2_097_152;
    private const int FreeUnpacked = MostUnpacked / 16;

    private static void Packed(ReadOnlyMemory<byte> input)
    {
        (string names, ReadOnlyMemory<byte> body) = FirstLine(input);
        IReadOnlyList<string> layers;
        try
        {
            layers = ContentCoding.LayersOf([names]);
        }
        catch (InvalidDataException)
        {
            return;
        }
        (byte[] whole, bool isWhole) = Unpacked(body.ToArray(), layers, int.MaxValue);
        (byte[] pieces, bool isWholeInPieces) = Unpacked(body.ToArray(), layers, 7);
        // A wrong checksum of an outer layer may be seen before or after the inner one has ended.
        int shared = Math.Min(whole.Length, pieces.Length);
        WebRun.Promise(
            whole.AsSpan(0, shared).SequenceEqual(pieces.AsSpan(0, shared))
                && (!isWhole || !isWholeInPieces || whole.Length == pieces.Length),
            "A body unpacks to something else when it comes in pieces."
        );
    }

    private static (byte[] Bytes, bool IsWhole) Unpacked(byte[] body, IReadOnlyList<string> layers, int piece)
    {
        using Stream unpacked = ContentCoding.Undo(new Server(body, piece), layers, FreeUnpacked, "a");
        (byte[] bytes, bool isWhole) = ReadAll(unpacked, 4096, MostUnpacked);
        WebRun.Promise(
            layers.Count == 0 || bytes.Length <= Math.Max(FreeUnpacked, 50L * body.Length + 49),
            "A body unpacks to more than it may."
        );
        return (bytes, isWhole);
    }

    // What a body of a page does with the errors of .NET's own readers (AnswerBody.Fail).
    private static (byte[] Bytes, bool IsWhole) ReadAll(Stream stream, int room, int most)
    {
        var read = new MemoryStream();
        byte[] buffer = new byte[room];
        try
        {
            while (read.Length < most && stream.Read(buffer, 0, buffer.Length) is > 0 and var count)
                read.Write(buffer, 0, count);
        }
        catch (Exception e)
            when (e is InvalidDataException or PageNetworkException
                || e is InvalidOperationException
                    && e.Source?.StartsWith("System.IO.Compression", StringComparison.Ordinal) == true
            )
        {
            return (read.ToArray(), false);
        }
        return (read.ToArray(), true);
    }

    private static void Policies(List<NetworkHeader> headers)
    {
        WebOrigin own = WebOrigin.Of("https://www.example.co.uk");
        WebOrigin[] around = [WebOrigin.Of("https://a.example:8443"), WebOrigin.Of("http://www.example.co.uk"), own];
        bool[] allowed = [.. around.Select(page => FramingRules.Allow(headers, own, [page]))];
        WebRun.Promise(
            FramingRules.Allow(headers, own, around) == allowed.All(static allows => allows),
            "A page may show in a frame by all pages around it together, and not by each."
        );
        List<NetworkHeader> stricter =
        [
            .. headers,
            new("content-security-policy", "frame-ancestors 'none'; sandbox; script-src 'self'"),
        ];
        WebRun.Promise(!FramingRules.Allow(stricter, own, [own]), "One policy more lets a page show in a frame.");
        WebRun.Promise(Sandbox.Of(stricter) == SandboxAllows.None, "One policy more opens the sandbox.");

        var self = WebAddress.Parse("https://www.example.co.uk/a/b", null)!;
        var code = new CodePolicy(self);
        code.Add(headers);
        CodePolicy copy = code.Copy();
        WebRun.Promise(
            (code.Refusal, code.RequiresTrustedTypes) == (copy.Refusal, copy.RequiresTrustedTypes),
            "A copy of a policy says something else."
        );
        foreach (string name in (string[])["default", "a", "'none'"])
            WebRun.Promise(
                code.RefusalOfName(name, false) == copy.RefusalOfName(name, false)
                    && (
                        code.RefusalOfName(name, false) == PolicyNameRefusal.None
                        || code.RefusalOfName(name, true) != PolicyNameRefusal.None
                    ),
                "A second policy of a name may be made, and the first not."
            );
        foreach (string address in (string[])["https://www.example.co.uk/c", "http://a.example/", "data:,a"])
        {
            var to = WebAddress.Parse(address, null)!;
            LoadGate? gate = code.RulesAt(0)?.GateOf(PolicyDirective.Image);
            LoadGate? copied = copy.RulesAt(0)?.GateOf(PolicyDirective.Image);
            WebRun.Promise(gate?.RefusalOf(to) == copied?.RefusalOf(to), "A copy of a policy loads something else.");
            WebRun.Promise(
                gate?.RefusalOf(to) is not null || gate?.MayRedirectTo?.Invoke(address) != false,
                "A redirect may not go where the page may."
            );
        }
        copy.Add(stricter);
        WebRun.Promise(
            copy.RulesAt(0)!
                .GateOf(PolicyDirective.ScriptElement)
                .RefusalOf(WebAddress.Parse("https://elsewhere.example/", null)!)
                is not null,
            "One policy more lets a script of elsewhere load."
        );
        WebRun.Promise(copy.TrustedRefusal is not null, "One policy more lets a text become code.");

        foreach (NetworkHeader header in headers)
        {
            string given = header.Value;
            foreach (string feature in (string[])["fullscreen", "clipboard-write"])
            {
                bool? allows = FramePolicy.Allows(given, feature, around[0], own, () => around[0]);
                WebRun.Promise(
                    allows == FramePolicy.Allows(given, feature, around[0], own, () => around[0])
                        && FramePolicy.Allows($"{given};{feature} 'none'", feature, around[0], own, () => around[0]) == false,
                    "A frame gets what is refused to it."
                );
            }
            WebRun.Promise((Sandbox.Of(given) & ~SandboxAllows.All) == 0, "A sandbox allows something unknown.");
        }
    }

    // The label of an encoding, then the bytes of the text.
    private static void Texts(ReadOnlyMemory<byte> input)
    {
        (string label, ReadOnlyMemory<byte> bytes) = FirstLine(input);
        Encoding? declared = DeclaredCharset.Find(bytes.Span);
        WebRun.Promise(Equals(declared?.CodePage, DeclaredCharset.Find(bytes.Span)?.CodePage), "A page declares two encodings.");
        foreach (Encoding? found in new[] { PageText.EncodingOf(label), WebTextDecoder.Find(label), declared })
        {
            if (found is null)
                continue;
            string name = PageText.NameOf(found);
            WebRun.Promise(
                name == "replacement" || PageText.EncodingOf(name) is { } same && PageText.NameOf(same) == name,
                "An encoding is not known by its own name."
            );
            string text = found.GetString(bytes.Span);
            WebRun.Promise(text.Length <= 2 * bytes.Length + 1, "A text is longer than its bytes say.");
        }
        if (WebTextDecoder.Find(label) is { WebName: not "replacement" } encoding)
        {
            string whole = encoding.GetString(bytes.Span);
            // .NET counts the digits behind a byte that is none of GB 18030 in another way when they come later.
            WebRun.Promise(
                whole == InPieces(encoding, bytes.Span) || encoding.CodePage == 54936 && whole.Contains('\uFFFD'),
                $"A text in {encoding.WebName} differs when it comes in pieces."
            );
        }
        string read = WebTextDecoder.Decode(bytes.Span, label, Encoding.UTF8);
        WebRun.Promise(read == WebTextDecoder.Decode(bytes.Span, label, Encoding.UTF8), "A text reads in two ways.");
    }

    private static string InPieces(Encoding encoding, ReadOnlySpan<byte> bytes)
    {
        Decoder decoder = encoding.GetDecoder();
        var text = new StringBuilder();
        for (int at = 0; at <= bytes.Length; at += 5)
        {
            bool isLast = at + 5 > bytes.Length;
            ReadOnlySpan<byte> piece = bytes[at..Math.Min(at + 5, bytes.Length)];
            char[] read = new char[decoder.GetCharCount(piece, isLast)];
            text.Append(read, 0, decoder.GetChars(piece, read, isLast));
        }
        return text.ToString();
    }

    private static readonly SearchValues<char> UnsafeInNames = SearchValues.Create("/\\:*?\"<>|%");

    private static void Names(string[] lines)
    {
        foreach (string line in lines)
        {
            if (WebAddress.Parse(line, null)?.ToString() is { } address)
                WebRun.Promise(WebAddress.Parse(address, null)?.ToString() == address, "An address reads as another one.");
            WebOrigin origin = WebOrigin.Of(line);
            if (!origin.IsOpaque)
                CheckHost(origin);
            foreach (string name in (string[])[DownloadName.OfAnswer(line, null, line, line), DownloadName.Safe(line, line)])
            {
                WebRun.Promise(
                    name.Length is > 0 and <= DownloadName.MaxLength
                        && !name.AsSpan().ContainsAny(UnsafeInNames)
                        && !name.Any(char.IsControl)
                        && name[^1] is not ('.' or ' '),
                    "A file gets a name that is not safe."
                );
                WebRun.Promise(DownloadName.Safe(name, "") == name, "A safe name is not safe.");
            }
        }
    }

    private static void CheckHost(WebOrigin origin)
    {
        WebRun.Promise(WebOrigin.Of(origin.ToString()).Equals(origin), "An origin reads as another one.");
        string host = origin.Host;
        string owner = WebSite.OwnerOf(host);
        WebRun.Promise(
            (host == owner || host.EndsWith("." + owner, StringComparison.Ordinal)) && WebSite.OwnerOf(owner) == owner,
            "A host belongs to one that it is not under."
        );
        WebRun.Promise(
            !PublicSuffixes.IsNumber(host) || PublicSuffixes.RegistrableDomain(host) is null,
            "A number belongs to a domain."
        );
        _ = LocalNetwork.IsIntranetName(host);
        WebRun.Promise(
            !LocalNetwork.IsThisComputer(host) || LocalNetwork.IsLocalhost(host) || LocalNetwork.Contains(IPAddress.Parse(host)),
            "This computer is not of the local network."
        );
    }

    private static (string Line, ReadOnlyMemory<byte> After) FirstLine(ReadOnlyMemory<byte> input)
    {
        int end = input.Span.IndexOf((byte)'\n');
        return end < 0
            ? (Encoding.UTF8.GetString(input.Span), ReadOnlyMemory<byte>.Empty)
            : (Encoding.UTF8.GetString(input.Span[..end]), input[(end + 1)..]);
    }

    private sealed class Clock : TimeProvider
    {
        internal static readonly Clock Instance = new();

        internal static readonly DateTimeOffset Now = new(2027, 1, 2, 3, 4, 5, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    // Says its bytes in pieces and takes what it is asked.
    private sealed class Server(byte[] bytes, int piece) : Stream
    {
        private int _at;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(Span<byte> buffer)
        {
            int count = Math.Min(Math.Min(piece, buffer.Length), bytes.Length - _at);
            bytes.AsSpan(_at, count).CopyTo(buffer);
            _at += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override void Write(byte[] buffer, int offset, int count) { }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
