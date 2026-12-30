namespace Darkraise.Web.Networking;

/// <summary>
/// A site: the scheme and the registrable domain that the servers of one owner share. A host without one, such as an
/// address given as a number, is a site of its own.
/// </summary>
internal static class WebSite
{
    /// <summary>Gets the site of an origin, as a key to keep things under.</summary>
    /// <param name="origin">The origin.</param>
    /// <returns><c>https://example.com</c>; <c>null</c> as a text for every opaque origin.</returns>
    public static string Of(WebOrigin origin) => origin.IsOpaque ? "null" : $"{origin.Scheme}://{OwnerOf(origin.Host)}";

    /// <summary>Gets whether two origins are of one site; an opaque one is of the same site as itself alone.</summary>
    /// <param name="one">The one.</param>
    /// <param name="other">The other.</param>
    /// <returns>Whether they are.</returns>
    public static bool AreSame(WebOrigin one, WebOrigin other) => one.Equals(other) || !one.IsOpaque && Of(one) == Of(other);

    /// <summary>Gets the registrable domain of a host, or the host when it has none.</summary>
    /// <param name="host">The host as <see cref="WebOrigin.Host"/> gives it.</param>
    /// <returns>The name.</returns>
    public static string OwnerOf(string host) => PublicSuffixes.RegistrableDomain(host) ?? host;
}
