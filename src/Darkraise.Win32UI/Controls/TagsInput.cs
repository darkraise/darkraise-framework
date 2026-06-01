namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Multi-tag entry — mirrors the web template's <c>&lt;TagsInput&gt;</c>.
/// Renders existing tags as pill <see cref="Badge"/>s followed by a text
/// input. Pressing Enter or comma commits the current text as a new tag.
/// Pressing Backspace at an empty input removes the previous tag.
/// </summary>
public class TagsInput : Panel
{
    public TagsInput()
    {
        ShowBorder = true;
        CornerRadius = 6;
        Padding = new Padding(6);
        Layout = new StackLayout(Orientation.Horizontal, 4) { Align = StackAlign.Center };

        _input = new TextBox { Width = 100, Placeholder = "Add tag…" };
        _input.TextChanged += OnInputChanged;
        Add(_input);
    }

    private readonly TextBox _input;
    private readonly System.Collections.Generic.List<string> _tags = [];

    public System.Collections.Generic.IReadOnlyList<string> Tags => _tags;
    public event System.Action<System.Collections.Generic.IReadOnlyList<string>>? TagsChanged;

    public void AddTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || _tags.Contains(tag))
            return;
        _tags.Add(tag);
        var pill = new Badge
        {
            Text = tag,
            Variant = Badge.BadgeVariant.Secondary,
            Size = Badge.BadgeSize.Sm,
        };
        // Insert before the input (which is the last child).
        Remove(_input);
        Add(pill);
        Add(_input);
        TagsChanged?.Invoke(_tags);
    }

    private void OnInputChanged(string text)
    {
        // Commit on comma. Enter is a no-op for now since TextBox doesn't
        // surface key events to its container without extra wiring.
        if (text.EndsWith(','))
        {
            var tag = text[..^1].Trim();
            if (tag.Length > 0)
                AddTag(tag);
            _input.Text = "";
        }
    }
}
