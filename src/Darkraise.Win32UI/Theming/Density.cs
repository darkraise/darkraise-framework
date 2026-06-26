namespace Darkraise.Win32UI.Theming;

/// <summary>
/// UI density axis — scales the spacing, control-height, padding and font tokens. Independent of the
/// surface/colour axes. <see cref="Comfortable"/> is the baseline (today's metrics, unchanged).
/// </summary>
public enum Density
{
    /// <summary>Tighter spacing and smaller controls/text — information-dense desktop UIs.</summary>
    Compact,

    /// <summary>The baseline metrics. Default.</summary>
    Comfortable,

    /// <summary>Looser spacing and larger controls/text — touch or large-display use.</summary>
    Spacious,
}
