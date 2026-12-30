using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>
/// What a page tells of its address to those it asks (Referrer Policy §3). The network cuts what it is given as the default
/// does, so that a policy that tells more has the default's effect.
/// </summary>
internal enum ReferrerPolicy : byte
{
    Default,
    None,
    SameOrigin,
    Origin,
    OriginWhenCrossOrigin,
}

/// <summary>Where a page finds its referrer policy: a header, a <c>meta</c> element or an element's own attributes.</summary>
internal static class ReferrerPolicies
{
    /// <summary>Reads a policy; null for a word that is none, which changes nothing.</summary>
    public static ReferrerPolicy? Of(string? text) =>
        text?.Trim(DomBindings.AsciiWhitespace).ToLowerInvariant() switch
        {
            "no-referrer" => ReferrerPolicy.None,
            "same-origin" => ReferrerPolicy.SameOrigin,
            "origin" or "strict-origin" => ReferrerPolicy.Origin,
            "origin-when-cross-origin" => ReferrerPolicy.OriginWhenCrossOrigin,
            "strict-origin-when-cross-origin" or "no-referrer-when-downgrade" or "unsafe-url" => ReferrerPolicy.Default,
            _ => null,
        };

    /// <summary>Reads the <c>Referrer-Policy</c> header, whose last known word counts.</summary>
    public static ReferrerPolicy? OfHeader(string? header) =>
        header?.Split(',').Select(Of).LastOrDefault(policy => policy is not null);

    /// <summary>Reads a <c>meta name=referrer</c> element, which also knows older words; null for any other element.</summary>
    public static ReferrerPolicy? OfMeta(HtmlElement element) =>
        element is { LocalName: "meta", IsSvg: false }
        && "referrer".Equals(element.GetAttributeValue("name"), StringComparison.OrdinalIgnoreCase)
        && element.GetAttributeValue("content") is { } content
            ? content.Trim(DomBindings.AsciiWhitespace).ToLowerInvariant() switch
            {
                "never" => ReferrerPolicy.None,
                "default" or "always" => ReferrerPolicy.Default,
                "origin-when-crossorigin" => ReferrerPolicy.OriginWhenCrossOrigin,
                _ => Of(content),
            }
            : null;

    /// <summary>Reads what a link, a form, a script or an image says for itself; null when that is nothing.</summary>
    public static ReferrerPolicy? OfElement(HtmlElement? element) =>
        element is null ? null
        : IsHidden(element) ? ReferrerPolicy.None
        : Of(element.GetAttributeValue("referrerpolicy"));

    private static bool IsHidden(HtmlElement element) =>
        element.LocalName is "a" or "area" or "form"
        && element.GetAttributeValue("rel") is { } rel
        && rel.Split(DomBindings.AsciiWhitespace, StringSplitOptions.RemoveEmptyEntries)
            .Contains("noreferrer", StringComparer.OrdinalIgnoreCase);
}
