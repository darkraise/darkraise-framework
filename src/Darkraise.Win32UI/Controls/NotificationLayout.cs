namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Shared corner-anchoring math for the floating notifications (<see cref="Toast"/> and
/// <see cref="NotificationBanner"/>), so both place and stack identically across the four corners.
/// </summary>
internal static class NotificationLayout
{
    /// <summary>True for the two left-edge corners — drives both placement and the slide-in direction.</summary>
    public static bool IsLeft(NotificationPosition position) =>
        position is NotificationPosition.TopLeft or NotificationPosition.BottomLeft;

    /// <summary>True for the two bottom-edge corners — items there stack upward from the bottom edge.</summary>
    public static bool IsBottom(NotificationPosition position) =>
        position is NotificationPosition.BottomLeft or NotificationPosition.BottomRight;

    /// <summary>
    /// Top-left of a notification of size <paramref name="contentW"/>×<paramref name="contentH"/> anchored to
    /// <paramref name="position"/> inside a <paramref name="containerW"/>×<paramref name="containerH"/> area,
    /// pushed <paramref name="stackOffset"/> px from its corner along the vertical axis (the running stack
    /// distance) and inset <paramref name="margin"/> px from the horizontal edge.
    /// </summary>
    public static (int X, int Y) Place(
        NotificationPosition position,
        int containerW,
        int containerH,
        int contentW,
        int contentH,
        int margin,
        int stackOffset
    )
    {
        int x = IsLeft(position) ? margin : containerW - contentW - margin;
        int y = IsBottom(position) ? containerH - stackOffset - contentH : stackOffset;
        return (x, y);
    }
}
