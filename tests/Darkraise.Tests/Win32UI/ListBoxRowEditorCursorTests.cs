namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// While an inline row editor (rename, new-folder) is open, the pointer over the editor's text
/// field is over a text field, not over the row beneath it — mirrors
/// <see cref="TreeViewRenameCursorTests"/> for <see cref="ListBox.RowEditor"/>.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxRowEditorCursorTests
{
    public ListBoxRowEditorCursorTests() => ThemeManager.Initialize();

    private static ListBox ThreeRowList()
    {
        var list = new ListBox { Width = 200, Height = 200 };
        list.Items.Add("alpha");
        list.Items.Add("beta");
        list.Items.Add("gamma");
        list.IsVisualNode = true;
        list.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        return list;
    }

    private static (ListBox List, InlineEditorHost Host) ListWithOpenRowEditorOnRow1()
    {
        var list = ThreeRowList();
        var host = new InlineEditorHost(list);
        list.RowEditor = host;
        var editor = new TextBox { Text = "beta" };
        host.Open(editor, list.RowContentRect(1));
        return (list, host);
    }

    [Fact]
    public void Cursor_OverRowWithNoEditorOpen_IsHand()
    {
        var list = ThreeRowList();

        list.OnMouseMove(20, 6);

        Assert.Equal(CursorType.Hand, list.Cursor);
    }

    [Fact]
    public void Cursor_InsideOpenRowEditor_IsIBeam()
    {
        var (list, host) = ListWithOpenRowEditorOnRow1();
        var rect = host.EditorRect;

        list.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(CursorType.IBeam, list.Cursor);
    }

    [Fact]
    public void Cursor_OnADifferentRowWhileEditorOpen_StaysHand()
    {
        var (list, _) = ListWithOpenRowEditorOnRow1();

        list.OnMouseMove(20, 6); // row 0, not the edited row

        Assert.Equal(CursorType.Hand, list.Cursor);
    }

    [Fact]
    public void Cursor_AfterEditorClosed_ReturnsToHand()
    {
        var (list, host) = ListWithOpenRowEditorOnRow1();
        var rect = host.EditorRect;
        list.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        host.Close();
        list.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(CursorType.Hand, list.Cursor);
    }
}
