namespace Darkraise.Web.Networking;

/// <summary>What a server is told of the page that asks (Referrer Policy §3).</summary>
public enum NetworkReferrerPolicy
{
    /// <summary>The whole address within one origin, the origin alone to another, and nothing from https to http.</summary>
    StrictOriginWhenCrossOrigin,

    /// <summary>Nothing.</summary>
    NoReferrer,

    /// <summary>The whole address, but nothing from https to http.</summary>
    NoReferrerWhenDowngrade,

    /// <summary>The whole address within one origin, and nothing to another.</summary>
    SameOrigin,

    /// <summary>The origin.</summary>
    Origin,

    /// <summary>The origin, but nothing from https to http.</summary>
    StrictOrigin,

    /// <summary>The whole address within one origin, and the origin to another.</summary>
    OriginWhenCrossOrigin,

    /// <summary>The whole address.</summary>
    UnsafeUrl,
}

/// <summary>The policies by their names.</summary>
internal static class NetworkReferrerPolicies
{
    private static readonly string[] Names =
    [
        "strict-origin-when-cross-origin",
        "no-referrer",
        "no-referrer-when-downgrade",
        "same-origin",
        "origin",
        "strict-origin",
        "origin-when-cross-origin",
        "unsafe-url",
    ];

    public static string NameOf(NetworkReferrerPolicy policy) => Names[(int)policy];

    /// <summary>Reads a name in lower case; null for a word that is none.</summary>
    public static NetworkReferrerPolicy? Of(string name) =>
        Array.IndexOf(Names, name) is >= 0 and var at ? (NetworkReferrerPolicy)at : null;

    /// <summary>Reads the <c>Referrer-Policy</c> headers of an answer, whose last known word counts; null without one.</summary>
    public static NetworkReferrerPolicy? OfHeaders(IEnumerable<string> values) =>
        values
            .SelectMany(static value => value.Split(','))
            .Select(static word => Of(word.Trim(' ', '\t').ToLowerInvariant()))
            .LastOrDefault(static policy => policy is not null);
}
