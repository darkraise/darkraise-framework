namespace Darkraise.Win32UI.Controls.Completion;

using System.Collections.Generic;

/// <summary>
/// Supplies autocomplete candidates for a <see cref="CodeDisplay"/>. Providers are queried on every trigger
/// and prefix change; each returns the items it considers relevant for the supplied <see cref="CompletionContext"/>.
/// Filtering by prefix is the provider's responsibility; the editor de-duplicates, sorts, and caps the merged set.
/// </summary>
public interface ICompletionProvider
{
    IEnumerable<CompletionItem> GetCompletions(CompletionContext context);
}

/// <summary>
/// Optional on an <see cref="ICompletionProvider"/>: whether a quote just typed should open the completion list.
/// Any filter answering true opens the list.
/// </summary>
public interface ICompletionTriggerFilter
{
    /// <param name="context">The editor after the quote (and any auto-closed partner) went in, with an empty prefix.</param>
    /// <param name="quote">The quote character just typed.</param>
    bool ShouldTriggerOnQuote(CompletionContext context, char quote);
}
