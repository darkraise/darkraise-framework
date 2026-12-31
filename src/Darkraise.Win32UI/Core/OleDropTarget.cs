namespace Darkraise.Win32UI.Core;

using System.Runtime.InteropServices.Marshalling;

/// <summary>
/// Binds the four <c>IDropTarget</c> callbacks to a <see cref="DropTargetStateMachine"/>. Handing this
/// object to <c>RegisterDragDrop</c> against a window is a separate step; nothing here needs an HWND.
/// </summary>
/// <param name="stateMachine">The session this target drives.</param>
/// <param name="readFiles">
/// Turns the drag's data object into paths. Defaults to the CF_HDROP reader; overridable so the
/// sequencing can be exercised without a live OLE data object.
/// </param>
[GeneratedComClass]
internal sealed partial class OleDropTarget(
    DropTargetStateMachine stateMachine,
    Func<IDataObject?, IReadOnlyList<string>>? readFiles = null
) : IDropTarget
{
    private const int S_OK = 0;
    private const int E_UNEXPECTED = unchecked((int)0x8000FFFF);

    private readonly DropTargetStateMachine _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));
    private readonly Func<IDataObject?, IReadOnlyList<string>> _readFiles =
        readFiles ?? (stateMachine.AcceptsLinks ? DropTextReader.ReadFilesOrLink : HDropReader.ReadFileDropList);

    public int DragEnter(IDataObject? pDataObj, uint grfKeyState, POINT pt, ref uint pdwEffect)
    {
        var allowed = (DropEffect)pdwEffect;
        try
        {
            pdwEffect = (uint)_stateMachine.DragEnter(_readFiles(pDataObj), grfKeyState, pt.X, pt.Y, allowed);
            return S_OK;
        }
        catch (Exception)
        {
            return Abandon(ref pdwEffect);
        }
    }

    public int DragOver(uint grfKeyState, POINT pt, ref uint pdwEffect)
    {
        var allowed = (DropEffect)pdwEffect;
        try
        {
            pdwEffect = (uint)_stateMachine.DragOver(grfKeyState, pt.X, pt.Y, allowed);
            return S_OK;
        }
        catch (Exception)
        {
            return Abandon(ref pdwEffect);
        }
    }

    public int DragLeave()
    {
        try
        {
            _stateMachine.DragLeave();
            return S_OK;
        }
        catch (Exception)
        {
            var ignored = 0u;
            return Abandon(ref ignored);
        }
    }

    public int Drop(IDataObject? pDataObj, uint grfKeyState, POINT pt, ref uint pdwEffect)
    {
        var allowed = (DropEffect)pdwEffect;
        try
        {
            pdwEffect = (uint)_stateMachine.Drop(_readFiles(pDataObj), grfKeyState, pt.X, pt.Y, allowed);
            return S_OK;
        }
        catch (Exception)
        {
            return Abandon(ref pdwEffect);
        }
    }

    /// <summary>
    /// A managed exception must never unwind into the OLE drag loop, and a half-run callback must not
    /// leave the session live — the next DragEnter would otherwise start on top of it.
    /// </summary>
    private int Abandon(ref uint effect)
    {
        effect = (uint)DropEffect.None;
        try
        {
            _stateMachine.DragLeave();
        }
        catch (Exception)
        {
            // Nothing left to salvage; the drag loop still must not see an exception.
        }
        return E_UNEXPECTED;
    }
}
