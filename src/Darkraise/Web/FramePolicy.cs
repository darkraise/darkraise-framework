using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>What the <c>allow</c> attribute of a frame gives its page (Permissions Policy, §6.2 and §9.5).</summary>
internal static class FramePolicy
{
    private const int MaxLength = 65_536;

    private static readonly char[] Spaces = [' ', '\t', '\n', '\f', '\r'];

    /// <summary>Whether the attribute allows a feature to a page.</summary>
    /// <param name="attribute">Its value, or null.</param>
    /// <param name="feature">The feature, in lower case.</param>
    /// <param name="shown">The origin of the page that the frame shows.</param>
    /// <param name="own">The origin of the page around it.</param>
    /// <param name="source">Gives the origin of what the element names.</param>
    /// <returns>Null when the attribute does not name the feature. Of a feature named twice both have to allow it. An
    /// attribute that is too long allows nothing.</returns>
    public static bool? Allows(string? attribute, string feature, WebOrigin shown, WebOrigin own, Func<WebOrigin> source)
    {
        if (attribute?.Length > MaxLength)
            return false;
        bool? allows = null;
        foreach (string policy in (attribute ?? "").Split(';'))
        {
            string[] words = policy.Split(Spaces, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0 && words[0].Equals(feature, StringComparison.OrdinalIgnoreCase))
                allows = allows != false && (words.Length == 1 ? shown.Equals(source()) : words.Skip(1).Any(IsOfPage));
        }
        return allows;

        bool IsOfPage(string word) =>
            word.ToLowerInvariant() switch
            {
                "*" => true,
                "'self'" => shown.Equals(own),
                "'src'" => shown.Equals(source()),
                "'none'" => false,
                _ => shown.Equals(WebOrigin.Of(word)),
            };
    }
}
