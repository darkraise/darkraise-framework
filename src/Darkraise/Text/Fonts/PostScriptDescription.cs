using Darkraise.Imaging;

namespace Darkraise.Text.Fonts;

// What a font program without sfnt tables says about itself in its dictionary.
internal sealed record PostScriptDescription
{
    private static readonly (string Name, int Class)[] Weights =
    [
        ("thin", 100),
        ("hairline", 100),
        ("extralight", 200),
        ("ultralight", 200),
        ("light", 300),
        ("medium", 500),
        ("semibold", 600),
        ("demibold", 600),
        ("demi", 600),
        ("bold", 700),
        ("extrabold", 800),
        ("ultrabold", 800),
        ("black", 900),
        ("heavy", 900),
    ];

    private readonly FontMatrix _matrix;

    public required FontMatrix Matrix
    {
        get => _matrix;
        init
        {
            double units = Math.Round(1 / Math.Abs(value.A));
            if (units is not (>= 1 and <= int.MaxValue))
            {
                throw new MalformedFileException($"The font's matrix scales x by {value.A}, which gives no units per em.");
            }

            _matrix = value;
            UnitsPerEm = (int)units;
        }
    }

    public int UnitsPerEm { get; private init; }

    public FontBounds Bounds { get; init; }

    public string? PostScriptName { get; init; }

    public string? FamilyName { get; init; }

    public string? FullName { get; init; }

    public string? Version { get; init; }

    public string? Weight { get; init; }

    public double ItalicAngle { get; init; }

    public bool IsFixedPitch { get; init; }

    // The middle of the line, as PostScript places it.
    public double UnderlinePosition { get; init; }

    public double UnderlineThickness { get; init; }

    public FontNames Names => new(FamilyName, FullName, PostScriptName, Version);

    public FontStyle Style
    {
        get
        {
            int weight = WeightClass(Weight);
            return new FontStyle
            {
                WeightClass = weight,
                IsBold = weight >= 700,
                IsItalic = ItalicAngle != 0,
                IsMonospaced = IsFixedPitch,
            };
        }
    }

    public FontMetrics Metrics =>
        new()
        {
            Ascender = Bounds.YMax,
            Descender = Bounds.YMin,
            UnderlinePosition = (float)(UnderlinePosition + (UnderlineThickness / 2)),
            UnderlineThickness = (float)UnderlineThickness,
        };

    // The weight is free text; a name not listed, such as "Regular" or "Book", is 400.
    private static int WeightClass(string? weight)
    {
        string name = (weight ?? "").Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        foreach ((string known, int value) in Weights)
        {
            if (name.Equals(known, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return 400;
    }
}
