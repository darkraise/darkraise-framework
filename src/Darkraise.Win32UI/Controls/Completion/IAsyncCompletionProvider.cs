namespace Darkraise.Win32UI.Controls.Completion;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Supplies completion candidates that take time to compute, such as from a language service. The display asks on a
/// trigger and never waits: the items appear when they arrive, if the caret is still in the word they were asked for.
/// Filtering by the prefix typed since the request is the display's.
/// </summary>
public interface IAsyncCompletionProvider
{
    Task<AsyncCompletionResult> GetCompletionsAsync(CompletionContext context, CancellationToken token);
}

/// <param name="Items">The candidates for the word.</param>
/// <param name="Incomplete">
/// True when <paramref name="Items"/> is not every candidate, so typing on in the word asks again instead of filtering.
/// </param>
public sealed record AsyncCompletionResult(IReadOnlyList<CompletionItem> Items, bool Incomplete);
