namespace Darkraise.Win32UI.Controls.Completion;

using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Supplies hover content that takes time to compute, such as from a language service. The display asks only when no
/// synchronous provider answered and never waits: the answer is shown when it arrives, if the pointer is still on the
/// same word and the document has not changed.
/// </summary>
public interface IAsyncHoverProvider
{
    Task<HoverInfo?> GetHoverAsync(HoverContext context, CancellationToken token);
}
