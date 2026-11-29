namespace Darkraise.Win32UI.Controls.Navigation;

using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Answers Go to Definition when the answer takes time to compute. The display asks only when no synchronous provider
/// answered, and applies the first non-null answer only if the document and caret are unchanged since the request;
/// otherwise, or when every provider answers null, it raises "No definition found".
/// </summary>
public interface IAsyncDefinitionProvider
{
    Task<DefinitionResult?> GetDefinitionAsync(DefinitionContext context, CancellationToken token);
}
