using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Dialogs;

public sealed record NewDocumentSpec(
    SizeI Size,
    double Ppi,
    ColorDepth Depth,
    ColorProfileId Profile,
    BackgroundFill Background
);

public sealed record DocumentPreset(string Id, string Name, SizeI Size, double Ppi);

public enum SizeUnit : byte
{
    Pixels,
    Inches,
    Centimeters,
}

public static class DocumentPresets
{
    public const string ClipboardId = "clipboard";

    public static DocumentPreset SocialSquare { get; } =
        new("social.square", "Square 1080 × 1080", new SizeI(1080, 1080), 72);
    public static DocumentPreset SocialLandscape { get; } =
        new("social.landscape", "Landscape 1920 × 1080", new SizeI(1920, 1080), 72);
    public static DocumentPreset SocialStory { get; } =
        new("social.story", "Story 1080 × 1920", new SizeI(1080, 1920), 72);
    public static DocumentPreset Thumbnail { get; } =
        new("social.thumbnail", "Thumbnail 1280 × 720", new SizeI(1280, 720), 72);

    public static DocumentPreset PrintLetter { get; } =
        new("print.letter", "Letter 8.5 × 11 in @ 300", new SizeI(2550, 3300), 300);
    public static DocumentPreset PrintA4 { get; } =
        new("print.a4", "A4 210 × 297 mm @ 300", new SizeI(2480, 3508), 300);
    public static DocumentPreset PrintPhoto { get; } =
        new("print.photo", "Photo 4 × 6 in @ 300", new SizeI(1200, 1800), 300);

    public static DocumentPreset ScreenFullHd { get; } =
        new("screen.fhd", "1920 × 1080", new SizeI(1920, 1080), 72);
    public static DocumentPreset ScreenQuadHd { get; } =
        new("screen.qhd", "2560 × 1440", new SizeI(2560, 1440), 72);
    public static DocumentPreset ScreenUltraHd { get; } =
        new("screen.uhd", "3840 × 2160", new SizeI(3840, 2160), 72);

    public static ImmutableArray<DocumentPreset> Standard { get; } =
    [
        SocialSquare,
        SocialLandscape,
        SocialStory,
        Thumbnail,
        PrintLetter,
        PrintA4,
        PrintPhoto,
        ScreenFullHd,
        ScreenQuadHd,
        ScreenUltraHd,
    ];

    // Always built from a measured clipboard size: a `default` SizeI is 0x0 and DocumentManager.CreateAsync
    // would throw from DocumentLimits.Validate.
    public static DocumentPreset Clipboard(SizeI size) =>
        new(ClipboardId, $"Clipboard {size.Width} × {size.Height}", size, 72);
}
