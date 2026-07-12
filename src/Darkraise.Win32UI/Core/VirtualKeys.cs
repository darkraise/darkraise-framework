namespace Darkraise.Win32UI.Core;

/// <summary>
/// Win32 virtual-key codes shared across the menu-family keyboard controllers
/// (<see cref="Controls.MenuPopup"/>, <see cref="Controls.MenuItemsView"/>, <see cref="Controls.Menu"/>)
/// and the <see cref="InputRouter"/> forwarding that drives them, so the key maps never scatter raw hex.
/// </summary>
internal static class VirtualKeys
{
    public const int Tab = 0x09;
    public const int Return = 0x0D;
    public const int Alt = 0x12; // VK_MENU
    public const int Escape = 0x1B;
    public const int Space = 0x20;
    public const int End = 0x23;
    public const int Home = 0x24;
    public const int Left = 0x25;
    public const int Up = 0x26;
    public const int Right = 0x27;
    public const int Down = 0x28;
    public const int Apps = 0x5D; // VK_APPS — the context-menu / Menu key
    public const int F10 = 0x79;
}
