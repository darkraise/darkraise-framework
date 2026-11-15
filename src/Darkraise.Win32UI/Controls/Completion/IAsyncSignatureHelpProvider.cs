namespace Darkraise.Win32UI.Controls.Completion;

using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Supplies the signature of the call the caret is inside when it takes time to compute. The display asks only when no
/// synchronous provider answered and never waits: the answer is shown when it arrives, if the caret is still inside the
/// same argument list. The active parameter is the display's own count at that moment.
/// </summary>
public interface IAsyncSignatureHelpProvider
{
    Task<SignatureHelp?> GetSignatureHelpAsync(SignatureHelpContext context, CancellationToken token);
}
