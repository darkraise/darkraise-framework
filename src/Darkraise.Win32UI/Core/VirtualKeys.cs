namespace Darkraise.Win32UI.Core;

/// <summary>
/// Win32 virtual-key codes shared across the menu-family keyboard controllers
/// (<see cref="Controls.MenuPopup"/>, <see cref="Controls.MenuItemsView"/>, <see cref="Controls.Menu"/>),
/// the <see cref="InputRouter"/> forwarding that drives them, and <see cref="Controls.TextBox.KeyInterceptor"/>'s
/// fixed 8-key allowlist, so the key maps never scatter raw hex.
/// </summary>
internal static class VirtualKeys
{
    public const int Back = 0x08; // VK_BACK — Backspace
    public const int Tab = 0x09;
    public const int Return = 0x0D;
    public const int Alt = 0x12; // VK_MENU
    public const int Escape = 0x1B;
    public const int Space = 0x20;
    public const int Prior = 0x21; // VK_PRIOR — Page Up
    public const int Next = 0x22; // VK_NEXT — Page Down
    public const int End = 0x23;
    public const int Home = 0x24;
    public const int Left = 0x25;
    public const int Up = 0x26;
    public const int Right = 0x27;
    public const int Down = 0x28;
    public const int Delete = 0x2E;
    public const int Apps = 0x5D; // VK_APPS — the context-menu / Menu key
    public const int F2 = 0x71;
    public const int F3 = 0x72;
    public const int F4 = 0x73;
    public const int F10 = 0x79;

    /// <summary>
    /// Synthetic key code for Alt+Down (VK_DOWN held with Alt) — not a real Win32 VK constant, so it
    /// can never collide with one (all real VK codes are non-negative bytes). Alt-held arrow keys
    /// arrive as WM_SYSKEYDOWN, which <see cref="Controls.Control.OnKeyDown"/> never otherwise sees
    /// (see <see cref="Controls.Window"/>'s WM_SYSKEYDOWN case), so the window forwards this sentinel
    /// through <see cref="InputRouter.BubbleKeyDown"/> instead of the raw VK_DOWN — TimePicker/
    /// DatePicker (and tests) then treat it as its own key rather than reconstructing modifier state.
    /// Bare Down (no Alt) never opens either picker's dropdown/popover — the contract reserves it for
    /// stepping the active segment — so it is deliberately NOT aliased to <see cref="Down"/>.
    /// </summary>
    public const int AltDown = -101;
}
