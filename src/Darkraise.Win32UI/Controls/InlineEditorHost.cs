namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Shared themed inline-editor host: opens an editor control over a cell/node rectangle with the
/// data.md inline-editor chrome — <c>CellSm</c> height filling the cell minus a <c>SpacingXs</c>
/// horizontal inset, a 1px <see cref="ThemeTokens.BorderFocus"/> outline, and a
/// <see cref="ThemeTokens.SurfaceRaised"/> fill. One host instance lives on the owning control
/// (DataGrid, TreeView) and is reused across edit sessions.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two hosting modes, chosen by editor type.</b> A <see cref="TextBox"/> (including subclasses
/// such as <see cref="Textarea"/>) rides the <em>native-EDIT</em> path: the host stamps
/// <see cref="TextBox.InlineHost"/>, arranges the visible native EDIT inside the painted chrome
/// (never on top of the outline), and moves keyboard focus into it — native caret, clipboard,
/// double-click word-select, and the right-click context menu all come for free. Any other control
/// is hosted as a <em>composite</em>: it is rendered through the shared
/// <see cref="HostedControlSlot"/> inside <see cref="EditorRect"/> during <see cref="Paint"/>, and
/// the owner routes pointer input to it via <see cref="HitTest"/>. This is the seam a
/// NumberInput cell editor or a file-dialog new-folder row plugs into.
/// </para>
/// <para>
/// <b>Division of responsibility.</b> The host owns geometry (<see cref="ChromeRect"/> /
/// <see cref="EditorRect"/> from the cell rect), the chrome painting, the native arrange, and the
/// open-focus handoff. The consumer owns the editor's lifetime (create before <see cref="Open"/>,
/// dispose after <see cref="Close"/>), its event wiring, and all commit/cancel semantics. The
/// consumer must call <see cref="Paint"/> from its own foreground paint pass — the chrome is drawn
/// by the owner, beneath the native EDIT, so it is visible headlessly too.
/// </para>
/// <para>
/// <b>Focus.</b> On the native path, <see cref="Open"/> focuses the editor inside an
/// <see cref="IsOpening"/> bracket; a consumer that commits on the editor's focus loss must gate
/// that handler on <c>!IsOpening</c>. Because the focus move runs synchronously inside
/// <see cref="Open"/>, an open triggered from a mouse-down handler is recorded by
/// <c>InputRouter</c>'s redirected-focus flag, so the router does not steal focus back to the
/// owner after the press. Composite editors are not focused by the host — a composite decides
/// which of its inner controls takes focus, which is consumer knowledge.
/// </para>
/// <para>
/// <b>Headless.</b> Without an owner window the geometry and chrome still work (and are asserted
/// in tests); only the native EDIT arrange/focus is skipped, since the EDIT window cannot exist.
/// Native text behaviour therefore requires manual verification in a live window.
/// </para>
/// </remarks>
public sealed class InlineEditorHost(Control owner)
{
    // The chrome outline is the recipe's fixed 1px BorderFocus stroke; the editor rect insets by
    // the same amount so the editor sits inside the outline instead of covering it.
    private const int OutlineWidth = 1;

    private readonly Control _owner = owner;
    private readonly HostedControlSlot _slot = new();
    private bool _composite;

    /// <summary>The hosted editor control, or <c>null</c> while no editor is open.</summary>
    public Control? Editor { get; private set; }

    /// <summary>True while an editor is open over a cell rect.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>
    /// True while <see cref="Open"/> is moving keyboard focus into a freshly-opened native editor.
    /// Consumers that auto-commit on the editor's focus loss gate that handler on this flag so the
    /// focus shuffle of opening never commits the session it is starting.
    /// </summary>
    public bool IsOpening { get; private set; }

    /// <summary>The cell/node rectangle the editor was opened over, in owner-content coordinates.</summary>
    public Rectangle CellRect { get; private set; }

    /// <summary>
    /// The chrome rectangle computed from <see cref="CellRect"/> per the data.md recipe:
    /// <c>CellSm</c> high (clamped to the cell height), vertically centered, filling the cell width
    /// minus a <c>SpacingXs</c> inset on each side.
    /// </summary>
    public Rectangle ChromeRect { get; private set; }

    /// <summary>
    /// The rectangle the editor occupies: <see cref="ChromeRect"/> inset by the 1px outline so the
    /// editor never paints over the <see cref="ThemeTokens.BorderFocus"/> stroke.
    /// </summary>
    public Rectangle EditorRect { get; private set; }

    /// <summary>
    /// Opens <paramref name="editor"/> over <paramref name="cellRect"/> (owner-content
    /// coordinates). A <see cref="TextBox"/> is hosted as a visible native EDIT (the host stamps
    /// <see cref="TextBox.InlineHost"/>, so pass a freshly created box whose native EDIT has not
    /// been realized yet); any other control is hosted compositely and rendered by
    /// <see cref="Paint"/>. An already-open editor is closed first.
    /// </summary>
    public void Open(Control editor, Rectangle cellRect)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (IsOpen)
            Close();

        var tokens = ThemeManager.Current;
        int chromeHeight = Math.Min(tokens.CellSm, cellRect.Height);
        ChromeRect = new Rectangle(
            cellRect.X + tokens.SpacingXs,
            cellRect.Y + (cellRect.Height - chromeHeight) / 2,
            cellRect.Width - tokens.SpacingXs * 2,
            chromeHeight
        );
        EditorRect = new Rectangle(
            ChromeRect.X + OutlineWidth,
            ChromeRect.Y + OutlineWidth,
            ChromeRect.Width - OutlineWidth * 2,
            ChromeRect.Height - OutlineWidth * 2
        );
        CellRect = cellRect;
        Editor = editor;
        IsOpen = true;

        if (editor is TextBox nativeEditor)
            OpenNative(nativeEditor);
        else
            OpenComposite(editor);

        _owner.Invalidate();
    }

    private void OpenNative(TextBox editor)
    {
        _composite = false;
        editor.InlineHost = true; // visible in-place native EDIT; the owner-painted chrome replaces WS_BORDER

        var window = _owner.OwnerWindow ?? _owner.FindOwnerWindow();
        if (window is null)
            return; // headless: the chrome and commit pipeline still work, no native EDIT exists

        // The native EDIT is a child of the owner window, so arrange in window-client coordinates.
        var (ox, oy) = OriginInWindow();
        editor.OwnerWindow = window;
        editor.IsVisualNode = true;
        editor.ArrangeOverride(new Rectangle(ox + EditorRect.X, oy + EditorRect.Y, EditorRect.Width, EditorRect.Height));

        IsOpening = true;
        try
        {
            editor.Focus(); // OS keyboard focus to the visible native EDIT
        }
        finally
        {
            IsOpening = false;
        }
    }

    private void OpenComposite(Control editor)
    {
        _composite = true;
        // Detached-host stamp (host-surface seam): the editor rests on the chrome's SurfaceRaised
        // plate, which the OwnerWindow-only attach hides from the HostSurface parent walk.
        editor.HostSurfaceOverride ??= SurfaceLevel.Raised;
        _slot.CaptureIntent(editor);
        editor.IsVisualNode = true;
        if (editor.OwnerWindow is null)
        {
            editor.OwnerWindow = _owner.OwnerWindow ?? _owner.FindOwnerWindow();
            if (editor is ContainerControl container)
                ContainerControl.PropagateVisualMode(container);
        }
    }

    /// <summary>
    /// Paints the themed chrome (SurfaceRaised fill, 1px BorderFocus outline) and, for a composite
    /// editor, renders the editor inside <see cref="EditorRect"/> through the hosted-control slot.
    /// The owner calls this from its foreground paint pass so the chrome sits above cell content; a
    /// native EDIT draws itself as an HWND on top of everything painted here. No-op while closed.
    /// </summary>
    public void Paint(IDrawingContext ctx)
    {
        if (!IsOpen)
            return;

        var tokens = ThemeManager.Current;
        ctx.FillRectangle(ChromeRect.X, ChromeRect.Y, ChromeRect.Width, ChromeRect.Height, tokens.SurfaceRaised);
        ctx.DrawRectangle(ChromeRect.X, ChromeRect.Y, ChromeRect.Width, ChromeRect.Height, tokens.BorderFocus, OutlineWidth);

        if (_composite && Editor is { } editor)
            _slot.Render(ctx, editor, EditorRect.X, EditorRect.Y, EditorRect.Width, EditorRect.Height);
    }

    /// <summary>
    /// Resolves the deepest hit control within a composite editor's subtree (plus the point local to
    /// it) for an owner-content pointer at (<paramref name="x"/>, <paramref name="y"/>), through the
    /// same centering the render uses — the owner forwards presses/drags/releases with the result.
    /// For a native editor the EDIT's own HWND receives input directly, so this returns the editor
    /// with plain rect-relative coordinates. Returns <c>null</c> while closed.
    /// </summary>
    public (Control Target, int X, int Y)? HitTest(int x, int y)
    {
        if (!IsOpen || Editor is not { } editor)
            return null;
        if (!_composite)
            return (editor, x - EditorRect.X, y - EditorRect.Y);
        return _slot.HitTest(editor, EditorRect, x, y);
    }

    /// <summary>
    /// Ends the hosting session: stops painting the chrome and forgets the composite size intent.
    /// The consumer still owns the editor and disposes it (a native <see cref="TextBox"/>'s dispose
    /// destroys its EDIT window). Idempotent.
    /// </summary>
    public void Close()
    {
        if (!IsOpen)
            return;
        if (_composite && Editor is { } editor)
            _slot.Forget(editor);
        Editor = null;
        IsOpen = false;
        _composite = false;
        _owner.Invalidate();
    }

    /// <summary>The owner's top-left offset within its owner window's client coordinates.</summary>
    private (int X, int Y) OriginInWindow()
    {
        int ax = 0,
            ay = 0;
        for (Control? c = _owner; c is not null && c is not Window; c = c.Parent)
        {
            ax += c.X;
            ay += c.Y;
        }
        return (ax, ay);
    }
}
