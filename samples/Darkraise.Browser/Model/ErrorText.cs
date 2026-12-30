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
    /// local network has <see cref="ErrorAction.OpenAnyway"/>; every other has <see cref="ErrorAction.TryAgain"/>.
    /// </summary>
    /// <param name="failure">What went wrong.</param>
    /// <returns>The page.</returns>
    public static ErrorPage Of(TabFailure failure) => throw new NotImplementedException();
}
