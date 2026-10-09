namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The <see cref="ListBox.RowEditor"/> pointer seam: a painted inline editor opened over a row has no
/// HWND of its own, so the list has to route presses and releases into it. Geometry here is absolute and
/// hand-derived from the tokens (200x200 list, 1px border, 2px fill inset, 2px top pad,
/// <c>Cell</c> = 32 row height, stride 32 + 2), never read back from the value under test.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxRowEditorTests
{
    public ListBoxRowEditorTests() => ThemeManager.Initialize();

    private const int ListW = 200;
    private const int ListH = 200;

    // RowContentRect(1) on a 3-item, non-overflowing, bordered list: x = 1 + 2, y = 1 + 2 + 34,
    // width = 200 - 2 - 4, height = Cell.
    private static readonly Rectangle Row1 = new(3, 37, 194, 32);

    /// <summary>A leaf editor stand-in — <see cref="InlineEditorHost"/> hosts any control, and a probe
    /// counts the forwards a <see cref="TextBox"/> would absorb into its private drag state.</summary>
    private sealed class EditorProbe : Control
    {
        public int Downs;
        public int Ups;
        public MouseButton LastButton;
        public int LastX = -1;
        public int LastY = -1;

        public EditorProbe()
        {
            UsesBoxModel = true;
            Focusable = true;
        }

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            Downs++;
            LastButton = button;
            LastX = x;
            LastY = y;
        }

        protected internal override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            Ups++;
        }
    }

    private static (ListBox List, InlineEditorHost Host, EditorProbe Editor) ListWithOpenRowEditor()
    {
        var list = new ListBox { Width = ListW, Height = ListH };
        list.Items.Add("alpha");
        list.Items.Add("beta");
        list.Items.Add("gamma");
        list.IsVisualNode = true;
        list.ArrangeOverride(new Rectangle(0, 0, ListW, ListH));

        var host = new InlineEditorHost(list);
        list.RowEditor = host;
        var editor = new EditorProbe();
        host.Open(editor, list.RowContentRect(1));
        return (list, host, editor);
    }

    [Fact]
    public void RowContentRect_ForTheEditedRow_IsTheHandDerivedAbsoluteGeometry()
    {
        // Guards the constant every other pin in this file measures from: if the row geometry moves,
        // this fails first and by name, instead of the containment pins quietly re-centring on it.
        var (list, host, _) = ListWithOpenRowEditor();
        Assert.Equal(Row1, list.RowContentRect(1));
        Assert.Equal(Row1, host.EditorRect); // the host takes the rect verbatim — no inset, no chrome
    }

    [Fact]
    public void PressInsideTheOpenRowEditor_IsForwardedToTheEditor()
    {
        var (list, _, editor) = ListWithOpenRowEditor();

        list.OnMouseDown(MouseButton.Left, 100, 53); // Row1 centre

        Assert.Equal(1, editor.Downs);
        Assert.Equal(MouseButton.Left, editor.LastButton);
        // Local to the editor: the slot fills the rect, so local = point - rect origin.
        Assert.Equal(100 - Row1.X, editor.LastX);
        Assert.Equal(53 - Row1.Y, editor.LastY);
    }

    [Fact]
    public void RightPressInsideTheOpenRowEditor_IsForwardedToTheEditor()
    {
        // A right press is the field's own cut/copy/paste gesture, so the branch has to sit above the
        // list's left-only early return rather than below it.
        var (list, _, editor) = ListWithOpenRowEditor();

        list.OnMouseDown(MouseButton.Right, 100, 53);

        Assert.Equal(1, editor.Downs);
        Assert.Equal(MouseButton.Right, editor.LastButton);
    }

    [Fact]
    public void PressOutsideTheOpenRowEditor_IsNotForwardedToTheEditor()
    {
        var (list, _, editor) = ListWithOpenRowEditor();

        list.OnMouseDown(MouseButton.Left, 100, 20); // row 0, above the edited row

        Assert.Equal(0, editor.Downs);
    }

    [Fact]
    public void PressInsideTheOpenRowEditor_SuppressesTheListsOwnClick()
    {
        // The editor owns the gesture end-to-end: without the suppression the release still runs the
        // list's OnClick, moving the selection (and, with ActivateOnClick, activating a row) out from
        // under the field being typed into.
        var (list, _, _) = ListWithOpenRowEditor();
        list.ActivateOnClick = true;
        int activated = -1;
        list.ItemActivated += i => activated = i;

        list.OnMouseMove(100, 53); // arm the hover OnClick reads
        list.OnMouseDown(MouseButton.Left, 100, 53);
        list.OnClick();

        Assert.Equal(-1, activated);
        Assert.Equal(-1, list.SelectedIndex);
    }

    [Fact]
    public void ReleaseInsideTheOpenRowEditor_IsForwardedToTheEditor()
    {
        var (list, _, editor) = ListWithOpenRowEditor();

        list.OnMouseDown(MouseButton.Left, 100, 53);
        list.OnMouseUp(MouseButton.Left, 100, 53);

        Assert.Equal(1, editor.Ups);
        Assert.Equal(1, list.RowEditorReleasesForTest);
    }

    [Fact]
    public void ReleaseOutsideTheOpenRowEditor_IsNotForwardedToTheEditor()
    {
        // HostedControlSlot.HitTest ends in `?? host`, so it structurally never misses: a release path
        // that only asked "did the hit resolve?" would forward every left release during an edit,
        // wherever it landed. The bounds test is explicit and byte-identical to the press path's.
        var (list, _, editor) = ListWithOpenRowEditor();

        list.OnMouseUp(MouseButton.Left, 100, 20); // row 0, above the edited row

        Assert.Equal(0, editor.Ups);
        Assert.Equal(0, list.RowEditorReleasesForTest);
    }

    [Fact]
    public void ClosedRowEditor_LeavesEveryPressOnTheListsOwnPaths()
    {
        var (list, host, editor) = ListWithOpenRowEditor();
        host.Close();

        list.OnMouseMove(100, 53);
        list.OnMouseDown(MouseButton.Left, 100, 53);
        list.OnClick();

        Assert.Equal(0, editor.Downs);
        Assert.Equal(1, list.SelectedIndex); // the row the editor used to cover selects normally again
    }
}
