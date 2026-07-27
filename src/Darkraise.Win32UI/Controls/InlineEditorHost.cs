namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Shared inline-editor host: opens an editor control over a cell/node rectangle on the framework's
/// painted path — the editor fills the cell rect verbatim and paints its own themed box (e.g.
/// <see cref="TextBox"/>'s rounded <c>RadiusMd</c> field); the host paints no chrome of its own.
/// One host instance lives on the owning control (DataGrid, TreeView) and is reused across edit
/// sessions.
/// </summary>
/// <remarks>
/// <para>
/// <b>One hosting mode.</b> Every editor — a plain <see cref="TextBox"/> included — is hosted
/// through the shared <see cref="HostedControlSlot"/>: rendered inside <see cref="EditorRect"/>
/// during <see cref="Paint"/> and resolved for pointer input via <see cref="HitTest"/>. A hosted
/// <see cref="TextBox"/> keeps its native EDIT hidden (parked offscreen, as everywhere else in the
/// framework) — caret, clipboard, selection, and IME all work through it while the visible pixels
/// are the framework's own painted box, so rounded corners and vertical text centring come from the
/// editor's normal box style. This is the seam a DataGrid cell editor, a TreeView rename box, a
/// NumberInput cell editor, or a file-dialog new-folder row plugs into.
/// </para>
/// <para>
/// <b>Division of responsibility.</b> The host owns geometry (<see cref="EditorRect"/> = the cell
/// rect), the slot render/hit-test, and the open-focus handoff for <see cref="TextBox"/> editors.
/// The consumer owns the editor's lifetime (create before <see cref="Open"/>, dispose after
/// <see cref="Close"/>), its event wiring, and all commit/cancel semantics. The consumer must call
/// <see cref="Paint"/> from its own foreground paint pass so the editor sits above cell content,
/// and route pointer input over the cell through <see cref="HitTest"/> so presses reach the painted
/// editor.
/// </para>
/// <para>
/// <b>Focus.</b> <see cref="Open"/> focuses a <see cref="TextBox"/> editor inside an
/// <see cref="IsOpening"/> bracket — its hidden EDIT takes real OS keyboard focus for
/// caret/clipboard/IME, so a consumer that commits on the editor's focus loss must gate that
/// handler on <c>!IsOpening</c>. Because the focus move runs synchronously inside
/// <see cref="Open"/>, an open triggered from a mouse-down handler is recorded by
/// <c>InputRouter</c>'s redirected-focus flag, so the router does not steal focus back to the
/// owner after the press. Composite editors are not focused by the host — a composite decides
/// which of its inner controls takes focus, which is consumer knowledge.
/// </para>
/// <para>
/// <b>Headless.</b> Without an owner window the geometry, the painted render, and the commit
/// pipeline all work (and are asserted in tests); only the hidden EDIT creation and the focus move
/// are skipped, since the EDIT window cannot exist. Native text behaviour therefore requires
/// manual verification in a live window.
/// </para>
/// </remarks>
public sealed class InlineEditorHost(Control owner)
{
    private readonly Control _owner = owner;
    private readonly HostedControlSlot _slot = new();

    /// <summary>The hosted editor control, or <c>null</c> while no editor is open.</summary>
    public Control? Editor { get; private set; }

    /// <summary>True while an editor is open over a cell rect.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>
    /// True while <see cref="Open"/> is moving keyboard focus into a freshly-opened
    /// <see cref="TextBox"/> editor. Consumers that auto-commit on the editor's focus loss gate
    /// that handler on this flag so the focus shuffle of opening never commits the session it is
    /// starting.
    /// </summary>
    public bool IsOpening { get; private set; }

    /// <summary>The cell/node rectangle the editor was opened over, in owner-content coordinates.</summary>
    public Rectangle CellRect { get; private set; }

    /// <summary>
    /// Legacy alias of <see cref="EditorRect"/>, kept for consumers of the retired owner-painted
    /// chrome recipe — the host no longer paints chrome, so the two rects are one.
    /// </summary>
    public Rectangle ChromeRect => EditorRect;

    /// <summary>
    /// The rectangle the editor occupies: the cell rect verbatim — full width and height, no inset,
    /// so the editor's own painted box gets the whole cell.
    /// </summary>
    public Rectangle EditorRect { get; private set; }

    /// <summary>
    /// Opens <paramref name="editor"/> over <paramref name="cellRect"/> (owner-content coordinates)
    /// on the painted path: the editor is rendered by <see cref="Paint"/> through the
    /// hosted-control slot and receives pointer input via <see cref="HitTest"/>. A
    /// <see cref="TextBox"/> editor additionally gets keyboard focus — its hidden native EDIT
    /// supplies caret, clipboard, selection, and IME. An already-open editor is closed first.
    /// Pass a freshly created editor per session: the host captures the editor's explicit-size
    /// intent here, before arranging it, so an instance recycled from a previous session would
    /// carry its stale arranged size as intent and render centred at that size instead of filling
    /// the cell.
    /// </summary>
    public void Open(Control editor, Rectangle cellRect)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (IsOpen)
            Close();

        CellRect = cellRect;
        EditorRect = cellRect;
        Editor = editor;
        IsOpen = true;

        // Detached-host stamp (host-surface seam): the OwnerWindow-only attach hides the owner from
        // the editor's HostSurface parent walk, so declare a plate for editors whose consumer did
        // not stamp their own before opening. Base, not Raised: since the host paints no chrome of
        // its own (T-1.2), every editor floats on the SAME plate as the cell it replaces — the
        // Text editor already declares this explicitly (BeginInlineEdit's HostSurfaceOverride =
        // SurfaceLevel.Base); this fallback exists only so a composite editor that forgets to stamp
        // itself (currently: the Number editor's NumberInput) still resolves to that same plate
        // instead of a stale "raised card" level left over from before the host stopped painting one.
        editor.HostSurfaceOverride ??= SurfaceLevel.Base;
        _slot.CaptureIntent(editor);
        editor.IsVisualNode = true;
        if (editor.OwnerWindow is null)
        {
            editor.OwnerWindow = _owner.OwnerWindow ?? _owner.FindOwnerWindow();
            if (editor is ContainerControl container)
                ContainerControl.PropagateVisualMode(container);
        }

        if (editor is TextBox textEditor)
            FocusTextEditor(textEditor);

        _owner.Invalidate();
    }

    private void FocusTextEditor(TextBox editor)
    {
        if (editor.OwnerWindow is null)
            return; // headless: no EDIT window can exist; the commit pipeline still works

        // Arrange before focusing: the hidden native EDIT is only created inside an arrange pass
        // under a live owner window, and the focus move below reaches it only once it exists. The
        // slot re-arranges on every render, so this is just the creation trigger.
        editor.Width = EditorRect.Width;
        editor.Height = EditorRect.Height;
        editor.ArrangeOverride(new Rectangle(0, 0, EditorRect.Width, EditorRect.Height));

        IsOpening = true;
        try
        {
            editor.Focus();
        }
        finally
        {
            IsOpening = false;
        }
    }

    /// <summary>
    /// Renders the hosted editor inside <see cref="EditorRect"/> through the hosted-control slot.
    /// The host paints no chrome of its own — the editor's own box style (fill, border, radius,
    /// focus ring) is the visible chrome. The owner calls this from its foreground paint pass so
    /// the editor sits above cell content. No-op while closed.
    /// </summary>
    public void Paint(IDrawingContext ctx)
    {
        if (!IsOpen || Editor is not { } editor)
            return;
        _slot.Render(ctx, editor, EditorRect.X, EditorRect.Y, EditorRect.Width, EditorRect.Height);
    }

    /// <summary>
    /// Resolves the deepest hit control within the hosted editor's subtree (plus the point local to
    /// it) for an owner-content pointer at (<paramref name="x"/>, <paramref name="y"/>), through the
    /// same centering the render uses — the owner forwards presses/drags/releases with the result.
    /// Returns <c>null</c> while closed.
    /// </summary>
    public (Control Target, int X, int Y)? HitTest(int x, int y)
    {
        if (!IsOpen || Editor is not { } editor)
            return null;
        return _slot.HitTest(editor, EditorRect, x, y);
    }

    /// <summary>
    /// Ends the hosting session: stops painting the editor and forgets its captured size intent.
    /// The consumer still owns the editor and disposes it (a <see cref="TextBox"/>'s dispose
    /// destroys its hidden EDIT window). Idempotent.
    /// </summary>
    public void Close()
    {
        if (!IsOpen)
            return;
        if (Editor is { } editor)
            _slot.Forget(editor);
        Editor = null;
        IsOpen = false;
        _owner.Invalidate();
    }
}
