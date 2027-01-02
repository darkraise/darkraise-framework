namespace Darkraise.Web.Networking;

/// <summary>The settings of an <see cref="HttpPageNetwork"/>, which reads them once, when it is created.</summary>
public sealed class PageNetworkOptions
{
    internal const string DefaultUserAgent = "Mozilla/5.0 (compatible; Darkraise)";

    /// <summary>Gets or sets what the servers are told as <c>User-Agent</c>, and a page's scripts as <c>navigator.userAgent</c>.</summary>
    public string UserAgent { get; set; } = DefaultUserAgent;

    /// <summary>Gets or sets the languages to ask for, the preferred one first, such as <c>en-US</c>. The first ten count.</summary>
    public IReadOnlyList<string> Languages { get; set; } = ["en-US", "en"];

    /// <summary>Gets or sets whether the servers are asked not to track (<c>DNT: 1</c>). Defaults to false.</summary>
    public bool SendsDoNotTrack { get; set; }

    /// <summary>
    /// Gets or sets whether the authorities of a server's certificate are asked if it was revoked. Defaults to false, because that
    /// asks other servers than those of the page. A certificate counts as good when there is no answer within two seconds, when it
    /// names no list of its authority, and when its authority is one that the user has added.
    /// </summary>
    public bool ChecksRevocation { get; set; }

    /// <summary>
    /// Gets or sets whether the system's proxy servers are used. Defaults to true. A proxy looks the names up itself: whether
    /// one is of the local network is then told from the name, and from its addresses where this computer finds them. This
    /// computer itself is never reached through one.
    /// </summary>
    public bool UseProxy { get; set; } = true;

    /// <summary>
    /// Gets or sets how long it may take to find a server and to connect to it, and then to hear from a secure one. Defaults to
    /// 15 seconds.
    /// </summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Gets or sets how long a server may take from the end of a request to the end of its answer's headers. Defaults to 30
    /// seconds.
    /// </summary>
    public TimeSpan AnswerTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Gets or sets how long a read of a body may wait for the next bytes. Defaults to 30 seconds.</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets how long the server of a request that a script makes may be quiet, before its answer and within it, in place
    /// of <see cref="AnswerTimeout"/> and <see cref="IdleTimeout"/>: some hold it open until there is news. Defaults to 5
    /// minutes.
    /// </summary>
    public TimeSpan FetchTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or sets how long the body of a page or of a part of one may take in all, so that one that trickles ends. Not for a
    /// file to save, which may be large, nor for what a script asks for, which its page limits. Defaults to 15 minutes.
    /// </summary>
    public TimeSpan PartTimeout { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Gets or sets how many redirects are followed. Defaults to 20.</summary>
    public int MaxRedirects { get; set; } = 20;

    /// <summary>Gets or sets how many connections one server gets at a time. Defaults to 6.</summary>
    public int MaxConnectionsPerServer { get; set; } = 6;

    /// <summary>Gets or sets the most KiB of headers an answer may have. Defaults to 300.</summary>
    public int MaxHeaderKiB { get; set; } = 300;

    /// <summary>
    /// Gets or sets the most bytes of answers to keep in memory for later requests, their headers included. Defaults to 64 MiB;
    /// zero keeps none.
    /// </summary>
    public long MaxCacheBytes { get; set; } = 64L << 20;

    /// <summary>Gets or sets the largest body that is kept, in bytes. Defaults to 8 MiB.</summary>
    public int MaxCachedAnswerBytes { get; set; } = 8 << 20;

    /// <summary>
    /// Gets or sets how many cookies one site may have, before the least used ones go. A site is what one owner registered,
    /// such as example.com with all names under it. Defaults to 180.
    /// </summary>
    public int MaxCookiesPerSite { get; set; } = 180;

    /// <summary>Gets or sets how many cookies are kept in all. Defaults to 3,000; zero keeps none.</summary>
    public int MaxCookies { get; set; } = 3000;

    // What a compressed body may unpack to, however little of it has arrived.
    internal long FreeUnpackedBytes { get; set; } = 1L << 30;

    internal PageNetworkOptions Copy()
    {
        var copy = (PageNetworkOptions)MemberwiseClone();
        copy.Languages = [.. Languages];
        return copy;
    }

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ConnectTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(AnswerTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(IdleTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(FetchTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(PartTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(MaxRedirects);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxConnectionsPerServer, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxHeaderKiB, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(MaxCacheBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(MaxCachedAnswerBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(MaxCookiesPerSite);
        ArgumentOutOfRangeException.ThrowIfNegative(MaxCookies);
        ArgumentException.ThrowIfNullOrWhiteSpace(UserAgent);
        ArgumentNullException.ThrowIfNull(Languages);
        if (UserAgent.AsSpan().ContainsAnyExceptInRange(' ', '~'))
            throw new ArgumentException("A user agent is written in ASCII, on one line.", nameof(UserAgent));
        foreach (string language in Languages)
            if (language.Length == 0 || language.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
                throw new ArgumentException($"'{language}' is not a language tag.", nameof(Languages));
    }
}
