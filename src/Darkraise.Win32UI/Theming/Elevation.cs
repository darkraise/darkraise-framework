namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Global shadow-ramp intensity. Mirrors the web template's
/// <c>data-elevation</c> axis: <see cref="Flat"/> suppresses all elevation
/// shadows; <see cref="High"/> deepens them. Cards in their default "auto"
/// mode follow this axis; explicit <c>elevation="medium"</c> cards opt into a
/// parallel axis-immune ramp via <see cref="ThemeTokens.CardElevationMedium"/>.
/// </summary>
public enum Elevation { Flat, Low, Medium, High }
