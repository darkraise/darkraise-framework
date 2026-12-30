using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>Why an address gave no page, as the web view tells it.</summary>
/// <param name="Address">The address that failed, after its redirects, or the path of a file.</param>
/// <param name="Failure">Why; <see cref="NetworkFailure.None"/> for a file, and for a server's answer without a body.</param>
/// <param name="Status">The server's status code; 0 without an answer.</param>
/// <param name="Reason">The engine's sentence, which holds no text of a page; null for none.</param>
public sealed record TabFailure(string Address, NetworkFailure Failure, int Status = 0, string? Reason = null);
