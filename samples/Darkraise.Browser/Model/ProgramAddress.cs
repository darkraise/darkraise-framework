namespace Darkraise.Browser.Model;

/// <summary>An address of another program, such as <c>mailto:</c>, which the system may be given once the user agreed.</summary>
/// <param name="Scheme">The scheme, in lower case and without its colon, to be named in the question.</param>
/// <param name="Address">The address to give to the system, with every quote, space, backslash, bracket and bar escaped.</param>
public sealed record ProgramAddress(string Scheme, string Address)
{
    /// <summary>
    /// Reads where a page leads (<see cref="Darkraise.Web.WebNavigationEventArgs.Location"/> of an event without a
    /// <c>Navigation</c>).
    /// </summary>
    /// <param name="location">The address.</param>
    /// <returns>
    /// The address, or null for what the system must never get: a path, <c>file:</c>, a scheme of one letter, one that the
    /// browser or a page alone reads (http, https, about, blob, data, javascript), one known to start programs or commands with
    /// what the address says (<c>ms-msdt:</c>, <c>search-ms:</c>, <c>shell:</c> and the like), or a text with a character that
    /// an address does not have.
    /// </returns>
    public static ProgramAddress? Read(string location) => throw new NotImplementedException();
}
