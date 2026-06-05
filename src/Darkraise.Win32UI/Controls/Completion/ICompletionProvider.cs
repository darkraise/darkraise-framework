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
