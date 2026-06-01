namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Theming;

/// <summary>
/// CSS focus-visible ring — rendered as outer box-shadow, no layout impact.
/// shadcn v4: focus-visible:ring-[3px] ring-ring/50
/// </summary>
public readonly record struct FocusRing(Color Color, float Width = 3f, float Offset = 2f)
{
    public static FocusRing Default(ThemeTokens tokens) => new(tokens.Primary.Base.WithAlpha(128), 3f, 2f);

    /// <summary>
    /// Tight 1-pixel primary ring drawn flush with the element's border —
    /// matches the web template's <c>focus-ring-input</c> utility used by
    /// inputs, selects, textareas, and any other "press-or-keyboard focused"
    /// control. Fires on plain focus (not just keyboard <c>:focus-visible</c>)
    /// so clicking into a text field reads as focused immediately.
    /// </summary>
    public static FocusRing Input(ThemeTokens tokens) => new(tokens.Primary.Base, 1f, 0f);

    /// <summary>
    /// 2-pixel ring drawn INSIDE the element's border — matches the web
    /// template's <c>focus-ring-inset</c> utility used by buttons,
    /// toggle-group items, tabs triggers, and other "inset focus" controls.
    /// Implemented as a negative offset so the ring is shrunk into the
    /// element's painted footprint rather than expanding outside it.
    /// </summary>
    public static FocusRing Inset(ThemeTokens tokens) => new(tokens.Primary.Base.WithAlpha(200), 2f, -1f);
}
