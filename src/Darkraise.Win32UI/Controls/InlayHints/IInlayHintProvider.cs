namespace Darkraise.Win32UI.Controls.InlayHints;

using System.Collections.Generic;

/// <summary>
/// Supplies inlay hints (inferred types, parameter names) for a line range in a <see cref="CodeDisplay"/>.
/// Queried for the visible window and recomputed on edit; the editor merges every provider's hints and draws
/// them inline between tokens without altering the document text.
/// </summary>
public interface IInlayHintProvider
{
    IEnumerable<InlayHint> GetInlayHints(InlayHintContext context);
}
