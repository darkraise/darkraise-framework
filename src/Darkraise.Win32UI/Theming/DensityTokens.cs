namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Pixel dimensions resolved from the active <see cref="Density"/>. Values
/// mirror the web template's <c>--density-*</c> tokens at 96 DPI
/// (1rem = 16px), so a Compact/Cozy/Comfortable/Spacious selection in
/// Win32UI lays controls out exactly like the web equivalent.
/// </summary>
internal readonly record struct DensityValues(
    int ButtonPaddingX,
    int ButtonPaddingY,
    int InputPaddingX,
    int InputPaddingY,
    int Cell,
    int ContainerPadding,
    int RowPaddingY,
    int StackGap)
{
    // sm/lg variants follow the web's max()/+calc() rules so compact-sm
    // doesn't collapse to zero padding and spacious-lg doesn't blow the cell
    // height past sensible bounds.
    public int ButtonPaddingXSm => System.Math.Max(ButtonPaddingX - 4, 4);
    public int ButtonPaddingYSm => System.Math.Max(ButtonPaddingY - 4, 2);
    public int ButtonPaddingXLg => ButtonPaddingX + 8;
    public int ButtonPaddingYLg => ButtonPaddingY + 4;
    public int CellSm => System.Math.Max(Cell - 4, 24);
    public int CellLg => Cell + 8;
}

internal static class DensityTokens
{
    public static DensityValues Get(Density density) => density switch
    {
        Density.Compact     => new(ButtonPaddingX:  8, ButtonPaddingY:  4, InputPaddingX:  8, InputPaddingY:  6, Cell: 28, ContainerPadding: 12, RowPaddingY:  4, StackGap:  6),
        Density.Cozy        => new(ButtonPaddingX: 12, ButtonPaddingY:  6, InputPaddingX: 10, InputPaddingY:  8, Cell: 32, ContainerPadding: 16, RowPaddingY:  6, StackGap:  8),
        Density.Comfortable => new(ButtonPaddingX: 16, ButtonPaddingY:  8, InputPaddingX: 14, InputPaddingY: 10, Cell: 36, ContainerPadding: 20, RowPaddingY:  8, StackGap: 12),
        Density.Spacious    => new(ButtonPaddingX: 20, ButtonPaddingY: 10, InputPaddingX: 18, InputPaddingY: 12, Cell: 40, ContainerPadding: 24, RowPaddingY: 10, StackGap: 16),
        _                   => Get(Density.Cozy),
    };
}
