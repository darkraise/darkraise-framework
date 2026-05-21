namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Vertical/horizontal padding scale for controls. Mirrors the web template's
/// `data-density` axis — every control reads density-derived tokens
/// (<c>ButtonPaddingX</c>, <c>InputPaddingY</c>, <c>Cell</c>, <c>StackGap</c>)
/// instead of hard-coding pixel constants, so flipping this axis re-densifies
/// the whole UI live.
/// </summary>
public enum Density { Compact, Cozy, Comfortable, Spacious }
