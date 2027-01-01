using Darkraise.Css.Cascade;

namespace Darkraise.Css.Values;

/// <summary>
/// <c>image-set()</c>: pictures for screens of different densities, of which a computed value holds the one chosen
/// (<see cref="CssUrl.Set"/>, <see cref="CssGradient.Set"/>).
/// </summary>
internal sealed class CssImageSet(IReadOnlyList<CssImageSet.Option> options) : CssValue
{
    // Density: image pixels for one CSS pixel; Written: the resolution as the sheet has it.
    internal readonly record struct Option(CssValue Image, double Density, string Written, string? Type);

    private static readonly string[] Types =
    [
        "image/apng",
        "image/avif",
        "image/bmp",
        "image/gif",
        "image/jpeg",
        "image/jpg",
        "image/pjpeg",
        "image/png",
        "image/svg+xml",
        "image/vnd.microsoft.icon",
        "image/webp",
        "image/x-icon",
        "image/x-ms-bmp",
        "image/x-png",
    ];

    internal IReadOnlyList<Option> Options { get; } = options;

    internal static CssImageSet? Parse(CssValueReader reader, bool takesGradients = true)
    {
        if (
            reader.Peek is not CssFunction function
            || CssValueReader.Lower(function.Name) is not ("image-set" or "-webkit-image-set")
        )
            return null;
        var arguments = new CssValueReader(function.Arguments);
        var options = new List<Option>();
        do
        {
            CssValue? image =
                CssGrammar.Url(arguments)
                ?? (CssGrammar.String(arguments) is { } address ? new CssUrl(address.Text) : null)
                ?? (takesGradients ? (CssValue?)CssGradients.Parse(arguments) : null);
            if (image is null)
                return null;
            (double density, string? written) = (1, null);
            string? type = null;
            while (!arguments.AtEnd && !arguments.PeekComma)
            {
                if (written is null && arguments.Peek is CssToken { Kind: CssTokenKind.Dimension } dimension)
                {
                    string unit = CssValueReader.Lower(dimension.Unit);
                    double? pixels = unit switch
                    {
                        "x" or "dppx" => dimension.NumericValue,
                        "dpi" => dimension.NumericValue / 96,
                        "dpcm" => dimension.NumericValue * 2.54 / 96,
                        _ => null,
                    };
                    if (pixels is not >= 0)
                        return null;
                    (density, written) = (pixels.Value, CssValueWriter.Number(dimension.NumericValue) + unit);
                    arguments.Next();
                }
                else if (
                    type is null
                    && arguments.Peek is CssFunction { Arguments: [CssToken { Kind: CssTokenKind.String } name] } format
                    && CssValueReader.Lower(format.Name) == "type"
                )
                {
                    type = name.Value;
                    arguments.Next();
                }
                else
                    return null;
            }
            options.Add(new Option(image, density, written ?? "1x", type));
        } while (arguments.TryComma());
        reader.Next();
        return new CssImageSet(options);
    }

    // The option with the fewest pixels that has enough of them, else the one with the most.
    internal CssValue Choose(double devicePixelRatio)
    {
        Option? best = null;
        foreach (Option option in Options)
        {
            if (!(option.Density > 0) || option.Type is { } type && Array.IndexOf(Types, CssValueReader.Lower(type)) < 0)
                continue;
            if (
                best is not { Density: var density }
                || (density < devicePixelRatio ? option.Density > density : option.Density < density)
                    && (option.Density >= devicePixelRatio || density < devicePixelRatio)
            )
                best = option;
        }
        return best?.Image switch
        {
            CssUrl url => new CssUrl(url.Address, url.Sheet) { Set = this, Density = best.Value.Density },
            CssGradient gradient => gradient.Of(this),
            _ => CssKeyword.None,
        };
    }

    internal CssImageSet With(Func<CssValue, CssValue> change) =>
        new([.. Options.Select(option => option with { Image = change(option.Image) })]);

    public override string ToString() =>
        $"image-set({string.Join(", ", Options.Select(option => $"{option.Image} {option.Written}"))})";
}
