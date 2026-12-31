using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>What the buttons of an error page do.</summary>
public enum ErrorAction
{
    /// <summary>"Try again": goes to the address once more.</summary>
    TryAgain,

    /// <summary>"Go back": to the page before, or to the start page when there is none.</summary>
    GoBack,

    /// <summary>
    /// "Open anyway", for an address of this computer or the local network that a page led to: goes there as if the user had
    /// typed it, so without the page as its initiator.
    /// </summary>
    OpenAnyway,
}

/// <summary>What stands in place of a page that could not be shown. Every text is safe to show.</summary>
/// <param name="Title">What happened, in a few words: "You are offline".</param>
/// <param name="Sentence">What it means, in one sentence.</param>
/// <param name="Address">The address, as <see cref="DisplayText.Address"/> gives it.</param>
/// <param name="Actions">The buttons, the main one first.</param>
public sealed record ErrorPage(string Title, string Sentence, string Address, IReadOnlyList<ErrorAction> Actions);

/// <summary>Writes the error pages.</summary>
public static class ErrorText
{
    /// <summary>
    /// Gets the page for a failure: one for each <see cref="Darkraise.Web.Networking.NetworkFailure"/>, for a status without a
    /// body and for a file. That of a bad certificate has the reason and <see cref="ErrorAction.GoBack"/> alone; that of the
    /// local network has <see cref="ErrorAction.GoBack"/> and <see cref="ErrorAction.OpenAnyway"/>; every other has
    /// <see cref="ErrorAction.TryAgain"/>.
    /// </summary>
    /// <param name="failure">What went wrong.</param>
    /// <returns>The page.</returns>
    public static ErrorPage Of(TabFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        bool isFile = failure.Address.Length > 0 && WebOrigin.Of(failure.Address).IsOpaque;
        string site = DisplayText.Site(failure.Address);
        if (site.Length == 0)
            site = isFile ? "The file" : "The server";
        string? reason = DisplayText.Line(failure.Reason ?? "") is { Length: > 0 } line ? line : null;
        (string title, string sentence) = failure.Failure switch
        {
            NetworkFailure.Offline => ("You are offline", "The page loads by itself when the connection is back."),
            NetworkFailure.HostNotFound => (
                "This site cannot be found",
                $"There is no site called {site}. Check the address for typos."
            ),
            NetworkFailure.ConnectionFailed => ("This site cannot be reached", $"{site} refused the connection."),
            NetworkFailure.ConnectionLost => (
                "The connection was lost",
                $"The connection to {site} ended before the page had loaded."
            ),
            NetworkFailure.TimedOut => ("This site takes too long", $"{site} did not answer in time."),
            NetworkFailure.Certificate => (
                "This site's certificate is not trusted",
                reason ?? $"{site} cannot prove that it is the site you asked for."
            ),
            NetworkFailure.NoEncryption => (
                "This site has no secure connection",
                $"{site} does not offer a secure connection that this browser supports."
            ),
            NetworkFailure.TooManyRedirects => (
                "This page redirects in a loop",
                $"{site} kept sending the browser from one address to another."
            ),
            NetworkFailure.TooLarge => ("This page is too large", $"This page of {site} is larger than the browser can open."),
            NetworkFailure.BadAnswer => ("This page cannot be read", $"{site} sent something that is not a web page."),
            NetworkFailure.RefusedAddress => (
                "This address cannot be opened",
                reason ?? "The browser does not open addresses of this kind."
            ),
            NetworkFailure.RefusedLocalNetwork => (
                "A page led to your own network",
                $"{site} is on this computer or in your local network. Open it only if you expected that."
            ),
            NetworkFailure.RefusedInsecure => (
                "This page is not secure",
                $"A secure page asked for {site} over a connection that others can read."
            ),
            // A page itself is never asked for so.
            NetworkFailure.RefusedCrossOrigin or NetworkFailure.RefusedRedirect => (
                "This page cannot be opened",
                reason ?? $"{site} does not let this page read it."
            ),
            _ when isFile => (
                "This file cannot be opened",
                reason ?? $"{site} may have been moved, renamed or deleted, or the browser cannot show files of this kind."
            ),
            _ => OfStatus(failure.Status, site, reason),
        };
        IReadOnlyList<ErrorAction> actions = failure.Failure switch
        {
            NetworkFailure.Certificate => [ErrorAction.GoBack],
            NetworkFailure.RefusedLocalNetwork => [ErrorAction.GoBack, ErrorAction.OpenAnyway],
            _ => [ErrorAction.TryAgain],
        };
        return new ErrorPage(title, sentence, DisplayText.Address(failure.Address), actions);
    }

    private static (string Title, string Sentence) OfStatus(int status, string site, string? reason) =>
        status switch
        {
            404 or 410 => ("This page does not exist", $"{site} has no page at this address (status {status})."),
            401 or 403 => ("This page is not open to you", $"{site} does not let you see it (status {status})."),
            429 => ("Too many requests", $"{site} asks you to wait before you try again (status {status})."),
            >= 500 => ("This site has a problem", $"{site} could not create the page (status {status})."),
            > 0 => ("This page is empty", $"{site} sent no page (status {status})."),
            _ => ("This page cannot be shown", reason ?? $"{site} sent no page."),
        };
}
