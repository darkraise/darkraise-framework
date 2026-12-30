namespace Darkraise.Web;

/// <summary>A page in the history of a <see cref="WebPage"/>, as a host lists it.</summary>
/// <param name="Address">The address, with its fragment: of the web, a <c>file:</c> one, or <c>about:blank</c> for markup.</param>
/// <param name="Title">The title the page had when it was left or, for the one shown, has now; empty when it has none.</param>
public sealed record WebHistoryEntry(string Address, string Title);
