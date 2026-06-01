namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// CSS box-shadow equivalent. All shadows are painted behind the element.
/// Among multiple shadows, they are painted in reverse list order (last first)
/// so that the first shadow in the list appears topmost, matching CSS behavior.
/// </summary>
public readonly record struct BoxShadow(
    float OffsetX,
    float OffsetY,
    float BlurRadius,
    float SpreadRadius,
    Color Color,
    bool Inset = false
)
{
    public bool IsNone => Color.A == 0 && BlurRadius == 0 && SpreadRadius == 0;

    public static BoxShadow None => new(0, 0, 0, 0, Color.Transparent);
    public static BoxShadow Xs => new(0, 1, 2, 0, new Color(0, 0, 0, 13));
    public static BoxShadow Sm => new(0, 1, 3, 0, new Color(0, 0, 0, 26));
    public static BoxShadow Md => new(0, 4, 6, -1, new Color(0, 0, 0, 26));
    public static BoxShadow Lg => new(0, 10, 15, -3, new Color(0, 0, 0, 26));
    public static BoxShadow Xl => new(0, 20, 25, -5, new Color(0, 0, 0, 26));

    public static BoxShadow InsetHighlight => new(0, 1, 0, 0, new Color(255, 255, 255, 13), Inset: true);

    private static readonly BoxShadow[] _shadowSm = [new(0, 1, 2, 0, new Color(0, 0, 0, 13))];
    private static readonly BoxShadow[] _shadowMd =
    [
        new(0, 4, 6, -1, new Color(0, 0, 0, 26)),
        new(0, 2, 4, -2, new Color(0, 0, 0, 13)),
    ];
    private static readonly BoxShadow[] _shadowLg =
    [
        new(0, 10, 15, -3, new Color(0, 0, 0, 26)),
        new(0, 4, 6, -4, new Color(0, 0, 0, 13)),
    ];
    private static readonly BoxShadow[] _shadowXsInset =
    [
        new(0, 1, 2, 0, new Color(0, 0, 0, 13)),
        new(0, 1, 0, 0, new Color(255, 255, 255, 13), Inset: true),
    ];

    public static ReadOnlyMemory<BoxShadow> ShadowSm => _shadowSm;
    public static ReadOnlyMemory<BoxShadow> ShadowMd => _shadowMd;
    public static ReadOnlyMemory<BoxShadow> ShadowLg => _shadowLg;
    public static ReadOnlyMemory<BoxShadow> ShadowXsInset => _shadowXsInset;
}
