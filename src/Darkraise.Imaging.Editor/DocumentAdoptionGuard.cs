using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Closes the ghost-document window. A host's open, paste and recovery paths each build an
/// <see cref="EditorDocument"/> around a document the engine has ALREADY adopted and only THEN hand it to the
/// <see cref="DocumentRegistry"/>. A throw anywhere in that gap — from the EditorDocument constructor or from
/// DocumentRegistry.Add itself — would leave the document engine-registered with nothing on screen referencing
/// it: invisible, unclosable, and still being snapshotted by the autosave scheduler. Every such path routes its
/// construct-and-register step through <see cref="RegisterAsync"/>, so a throw closes the document back out of the
/// engine before the caller ever sees it.
/// </summary>
public static class DocumentAdoptionGuard
{
    /// <param name="surface">
    /// The already-adopted document's handle. Its CloseAsync is the same close every other close path runs
    /// through, reached here without naming the engine's Document.
    /// </param>
    /// <param name="registerWorkspace">
    /// Builds the EditorDocument around <paramref name="surface"/> and hands it to the registry.
    /// Everything this does counts as inside the guarded window.
    /// </param>
    public static async Task<EditorDocument> RegisterAsync(IDocumentSurface surface, Func<EditorDocument> registerWorkspace)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(registerWorkspace);
        try
        {
            return registerWorkspace();
        }
        catch
        {
            try
            {
                await surface.CloseAsync().ConfigureAwait(true);
            }
            catch
            {
                // A cleanup failure must never replace the exception that caused it: swallow it and let the
                // original propagate from the bare `throw` below.
            }
            throw;
        }
    }
}
