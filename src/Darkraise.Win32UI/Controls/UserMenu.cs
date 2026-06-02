namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Avatar + dropdown menu — mirrors the web template's <c>&lt;UserMenu&gt;</c>.
/// Clicking the avatar opens a <see cref="DropdownMenu"/> with the
/// configured items (Profile / Settings / Sign out etc.).
/// </summary>
public class UserMenu : Panel
{
    public UserMenu()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, 8) { Align = StackAlign.Center };

        // The avatar is the clickable trigger that opens the menu — give it the
        // hand cursor (Avatar itself is a non-interactive display control, so we
        // set it on this instance rather than globally).
        _avatar = new Avatar
        {
            Initials = "U",
            Size = Avatar.AvatarSize.Md,
            Cursor = CursorType.Hand,
        };
        _menu = new DropdownMenu { Target = _avatar };
        Add(_avatar);
    }

    private readonly Avatar _avatar;
    private readonly DropdownMenu _menu;

    public string Initials
    {
        get => _avatar.Initials;
        set => _avatar.Initials = value;
    }

    public UserMenu AddItem(string label, System.Action onClick)
    {
        _menu.AddItem(label, onClick);
        return this;
    }

    public UserMenu AddSeparator()
    {
        _menu.AddSeparator();
        return this;
    }
}
