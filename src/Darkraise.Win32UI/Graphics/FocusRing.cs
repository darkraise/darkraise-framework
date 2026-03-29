namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Theming;

/// <summary>
/// CSS focus-visible ring — rendered as outer box-shadow, no layout impact.
/// shadcn v4: focus-visible:ring-[3px] ring-ring/50
/// </summary>
public readonly record struct FocusRing(Color Color, float Width = 3f, float Offset = 2f)
{
    public static FocusRing Default(ThemeTokens tokens) =>
        new(tokens.Primary.Base.WithAlpha(128), 3f, 2f);
}
