namespace Darkraise.Win32UI.Theming;

/// <summary>
/// The full spacing / sizing / typography metric set for one <see cref="Density"/> level. Resolved once
/// per theme rebuild and projected onto <see cref="ThemeTokens"/>. <see cref="Comfortable"/> reproduces
/// the framework's historical literals exactly, so the default density is visually identical to before
/// the axis existed; Compact and Spacious scale from it.
/// </summary>
public sealed record DensityMetrics
{
    // Static spacing scale (Tailwind gap-1..8 equivalents).
    public required int SpacingXs { get; init; }
    public required int SpacingSm { get; init; }
    public required int SpacingMd { get; init; }
    public required int SpacingLg { get; init; }
    public required int SpacingXl { get; init; }

    // Button / input paddings.
    public required int ButtonPaddingX { get; init; }
    public required int ButtonPaddingY { get; init; }
    public required int ButtonPaddingXSm { get; init; }
    public required int ButtonPaddingYSm { get; init; }
    public required int ButtonPaddingXLg { get; init; }
    public required int ButtonPaddingYLg { get; init; }
    public required int InputPaddingX { get; init; }
    public required int InputPaddingY { get; init; }

    // Control row heights (Cell aliases ControlHeight).
    public required int Cell { get; init; }
    public required int CellSm { get; init; }
    public required int CellLg { get; init; }

    // Container / row / stack spacing.
    public required int ContainerPadding { get; init; }
    public required int RowPaddingY { get; init; }
    public required int StackGap { get; init; }

    // Typography sizes — the 7-step type ramp (design-system.md §4). Weights are density-independent
    // (see ThemeTokens.FontWeightNormal/Bold/Display).
    public required float FontSizeCaption { get; init; }
    public required float FontSizeSmall { get; init; }
    public required float FontSizeBody { get; init; }
    public required float FontSizeEmphasis { get; init; }
    public required float FontSizeTitle { get; init; }
    public required float FontSizeHeading { get; init; }
    public required float FontSizeDisplay { get; init; }

    // Legacy aliases — assigned-from the ramp steps above (Sm=Small, Md=Body, Lg=Title, Xl=Heading) so
    // pre-ramp call sites keep resolving without a rename pass.
    public required float FontSizeSm { get; init; }
    public required float FontSizeMd { get; init; }
    public required float FontSizeLg { get; init; }
    public required float FontSizeXl { get; init; }

    /// <summary>The baseline density — the framework's historical metric literals, unchanged.</summary>
    public static readonly DensityMetrics Comfortable = new()
    {
        SpacingXs = 4,
        SpacingSm = 8,
        SpacingMd = 12,
        SpacingLg = 16,
        SpacingXl = 24,

        ButtonPaddingX = 12,
        ButtonPaddingY = 6,
        ButtonPaddingXSm = 8,
        ButtonPaddingYSm = 2,
        ButtonPaddingXLg = 16, // A-9: was 20 (drifted from actions.md's SpacingLg cell); nothing consumed it before Task 7.2
        ButtonPaddingYLg = 10,
        InputPaddingX = 10,
        InputPaddingY = 8,

        Cell = 32,
        CellSm = 24,
        CellLg = 40,

        ContainerPadding = 16,
        RowPaddingY = 6,
        StackGap = 12,

        FontSizeCaption = 11f,
        FontSizeSmall = 12f,
        FontSizeBody = 13f,
        FontSizeEmphasis = 14f,
        FontSizeTitle = 16f,
        FontSizeHeading = 20f,
        FontSizeDisplay = 28f,

        FontSizeSm = 12f, // = FontSizeSmall
        FontSizeMd = 13f, // = FontSizeBody — the G2 body-size change (was 14)
        FontSizeLg = 16f, // = FontSizeTitle (was 18)
        FontSizeXl = 20f, // = FontSizeHeading (was 24)
    };

    /// <summary>Resolve the metric set for a density level.</summary>
    public static DensityMetrics For(Density density) =>
        density switch
        {
            // Geometry scales harder than type; type stays gentle so Compact never compromises legibility.
            Density.Compact => Scale(Comfortable, geometry: 0.875f, font: 0.92f),
            Density.Spacious => Scale(Comfortable, geometry: 1.15f, font: 1.08f),
            _ => Comfortable,
        };

    private static DensityMetrics Scale(DensityMetrics b, float geometry, float font)
    {
        static int G(int v, float f) => (int)System.MathF.Round(v * f);
        static float F(float v, float f) => System.MathF.Round(v * f * 2f) / 2f; // nearest 0.5pt

        float small = F(b.FontSizeSmall, font);
        float body = F(b.FontSizeBody, font);
        float title = F(b.FontSizeTitle, font);
        float heading = F(b.FontSizeHeading, font);

        return new DensityMetrics
        {
            SpacingXs = G(b.SpacingXs, geometry),
            SpacingSm = G(b.SpacingSm, geometry),
            SpacingMd = G(b.SpacingMd, geometry),
            SpacingLg = G(b.SpacingLg, geometry),
            SpacingXl = G(b.SpacingXl, geometry),

            ButtonPaddingX = G(b.ButtonPaddingX, geometry),
            ButtonPaddingY = G(b.ButtonPaddingY, geometry),
            ButtonPaddingXSm = G(b.ButtonPaddingXSm, geometry),
            ButtonPaddingYSm = G(b.ButtonPaddingYSm, geometry),
            ButtonPaddingXLg = G(b.ButtonPaddingXLg, geometry),
            ButtonPaddingYLg = G(b.ButtonPaddingYLg, geometry),
            InputPaddingX = G(b.InputPaddingX, geometry),
            InputPaddingY = G(b.InputPaddingY, geometry),

            Cell = G(b.Cell, geometry),
            CellSm = G(b.CellSm, geometry),
            CellLg = G(b.CellLg, geometry),

            ContainerPadding = G(b.ContainerPadding, geometry),
            RowPaddingY = G(b.RowPaddingY, geometry),
            StackGap = G(b.StackGap, geometry),

            FontSizeCaption = F(b.FontSizeCaption, font),
            FontSizeSmall = small,
            FontSizeBody = body,
            FontSizeEmphasis = F(b.FontSizeEmphasis, font),
            FontSizeTitle = title,
            FontSizeHeading = heading,
            FontSizeDisplay = F(b.FontSizeDisplay, font),

            // Legacy aliases point at the same scaled step value — never independently re-rounded.
            FontSizeSm = small,
            FontSizeMd = body,
            FontSizeLg = title,
            FontSizeXl = heading,
        };
    }
}
