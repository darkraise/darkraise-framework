namespace Darkraise.Win32UIShowcase.CodeEditor.Providers;

using Darkraise.Win32UI.Controls.Completion;

/// <summary>
/// The seeded signature for the mocked <c>Complete</c> call site (spec §4). One signature
/// only — multi-signature paging is a framework follow-up (spec gap G4).
/// </summary>
public sealed class CompleteSignatureHelpProvider : ISignatureHelpProvider
{
    public SignatureHelp? GetSignatureHelp(SignatureHelpContext context) =>
        context.FunctionName == "Complete"
            ? new SignatureHelp
            {
                Label = "Complete(KeyEventArgs source, bool auto = true)",
                Parameters =
                [
                    new SignatureParameter { Label = "KeyEventArgs source" },
                    new SignatureParameter { Label = "bool auto = true" },
                ],
            }
            : null;
}
