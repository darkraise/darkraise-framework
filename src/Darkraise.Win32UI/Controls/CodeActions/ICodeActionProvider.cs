namespace Darkraise.Win32UI.Controls.CodeActions;

using System.Collections.Generic;

/// <summary>
/// Supplies the quick fixes / refactors offered for a caret position in a <see cref="CodeDisplay"/>. Providers
/// are queried when the lightbulb is shown or Ctrl+. is pressed; each returns the actions it considers relevant
/// for the supplied <see cref="CodeActionContext"/>. The editor merges every provider's actions into one menu.
/// </summary>
public interface ICodeActionProvider
{
    IEnumerable<CodeAction> GetCodeActions(CodeActionContext context);
}
