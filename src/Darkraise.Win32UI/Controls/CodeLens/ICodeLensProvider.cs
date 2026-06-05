namespace Darkraise.Win32UI.Controls.CodeLenses;

using System.Collections.Generic;

/// <summary>
/// Supplies code lenses for a <see cref="CodeDisplay"/>. Recomputed on edit; the editor reserves one
/// annotation row above each lensed line (only lensed lines gain a row, so unlensed documents are unaffected).
/// </summary>
public interface ICodeLensProvider
{
    IEnumerable<CodeLens> GetCodeLenses(CodeLensContext context);
}
