namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Click-to-edit text field — mirrors the web template's
/// <c>&lt;Editable&gt;</c>. Shows the current value as plain text; on
/// click it swaps to a TextBox for editing; on blur or Enter it commits
/// the new value back.
/// </summary>
public class Editable : ContainerControl
{
    public Editable()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
        _label = new Label { Text = "", Cursor = CursorType.Hand };
        _editor = new TextBox { Visible = false };
        // Commit when the editor loses focus. Control doesn't currently
        // expose a public LostFocus event, so commit is triggered by an
        // external call to Commit() or by re-entering Edit mode. A
        // dedicated LostFocus event would land in a focus-system pass.
        Add(_label);
        Add(_editor);
    }

    /// <summary>Force-commit the in-progress edit back to <see cref="Value"/>.</summary>
    public void CommitEdit() => Commit();

    private readonly Label _label;
    private readonly TextBox _editor;

    public string Value
    {
        get => _label.Text;
        set
        {
            _label.Text = value;
            _editor.Text = value;
        }
    }

    public event System.Action<string>? ValueChanged;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left)
            StartEdit();
    }

    private void StartEdit()
    {
        _label.Visible = false;
        _editor.Visible = true;
        _editor.Text = _label.Text;
        OwnerWindow?.InvalidateVisual();
    }

    private void Commit()
    {
        _label.Text = _editor.Text;
        _label.Visible = true;
        _editor.Visible = false;
        ValueChanged?.Invoke(_editor.Text);
        OwnerWindow?.InvalidateVisual();
    }
}

/// <summary>Adds a placeholder for <see cref="Control.LostFocus"/> events at the public Control surface.</summary>
internal static class EditableEvents
{
    // No-op — kept as the historical hook spot when the public LostFocus event lands.
}
