using System.Globalization;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>The capture overlay's geometry and card text, in physical virtual-screen pixels.</summary>
internal static class CaptureGeometry
{
    internal const int MagnifierSide = 19;
    internal const int MagnifierZoom = 8;
    internal const int CardNameLength = 40;

    /// <summary>
    /// The info card: below and to the right of the cursor by <paramref name="offset"/>, flipped to the left or above
    /// when it would leave <paramref name="bounds"/>, then held inside them.
    /// </summary>
    internal static AutoRect CardRect(AutoPoint cursor, int width, int height, int offset, AutoRect bounds)
    {
        var left = cursor.X + offset;
        if (left + width > bounds.Right)
            left = cursor.X - offset - width;
        var top = cursor.Y + offset;
        if (top + height > bounds.Bottom)
            top = cursor.Y - offset - height;
        left = Math.Clamp(left, bounds.Left, Math.Max(bounds.Left, bounds.Right - width));
        top = Math.Clamp(top, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - height));
        return AutoRect.FromXYWH(left, top, width, height);
    }

    /// <summary>
    /// The width of the card's content: its widest line, cut to fit the monitor inside the padding, but never narrower
    /// than the magnifier, which is drawn whole.
    /// </summary>
    internal static int CardContentWidth(int magnifierSide, int widestLine, int monitorWidth, int padding) =>
        Math.Max(magnifierSide, Math.Min(Math.Max(magnifierSide, widestLine), monitorWidth - 2 * padding));

    /// <summary>The <see cref="MagnifierSide"/>-pixel square centred on the cursor, shifted to stay inside the screen.</summary>
    internal static AutoRect MagnifierSource(AutoPoint cursor, AutoRect screen)
    {
        var half = MagnifierSide / 2;
        var left = Math.Clamp(cursor.X - half, screen.Left, screen.Right - MagnifierSide);
        var top = Math.Clamp(cursor.Y - half, screen.Top, screen.Bottom - MagnifierSide);
        return AutoRect.FromXYWH(left, top, MagnifierSide, MagnifierSide);
    }

    /// <summary>The selection from the pressed pixel to the released pixel, both included.</summary>
    internal static AutoRect Selection(AutoPoint pressed, AutoPoint released) =>
        new(
            Math.Min(pressed.X, released.X),
            Math.Min(pressed.Y, released.Y),
            Math.Max(pressed.X, released.X) + 1,
            Math.Max(pressed.Y, released.Y) + 1
        );

    /// <summary>The selection moved by (<paramref name="dx"/>, <paramref name="dy"/>), kept inside the screen.</summary>
    internal static AutoRect Nudge(AutoRect selection, int dx, int dy, AutoRect screen)
    {
        var left = Math.Clamp(selection.Left + dx, screen.Left, screen.Right - selection.Width);
        var top = Math.Clamp(selection.Top + dy, screen.Top, screen.Bottom - selection.Height);
        return AutoRect.FromXYWH(left, top, selection.Width, selection.Height);
    }

    /// <summary>The selection resized by (<paramref name="dw"/>, <paramref name="dh"/>), at least 1 × 1 and inside the screen.</summary>
    internal static AutoRect Resize(AutoRect selection, int dw, int dh, AutoRect screen)
    {
        var width = Math.Clamp(selection.Width + dw, 1, screen.Right - selection.Left);
        var height = Math.Clamp(selection.Height + dh, 1, screen.Bottom - selection.Top);
        return AutoRect.FromXYWH(selection.Left, selection.Top, width, height);
    }

    internal static AutoPoint ToScreen(AutoPoint client, AutoRect screen) => new(client.X + screen.Left, client.Y + screen.Top);

    internal static AutoPoint ToClient(AutoPoint point, AutoRect screen) => new(point.X - screen.Left, point.Y - screen.Top);

    internal static AutoRect ToClient(AutoRect rect, AutoRect screen) => rect.Offset(-screen.Left, -screen.Top);

    /// <summary>The smallest rect holding both; a rect without width or height adds nothing.</summary>
    internal static AutoRect Union(AutoRect a, AutoRect b)
    {
        if (a.Width <= 0 || a.Height <= 0)
            return b;
        if (b.Width <= 0 || b.Height <= 0)
            return a;
        return new AutoRect(
            Math.Min(a.Left, b.Left),
            Math.Min(a.Top, b.Top),
            Math.Max(a.Right, b.Right),
            Math.Max(a.Bottom, b.Bottom)
        );
    }

    internal static string Truncate(string text) =>
        text.Length <= CardNameLength ? text : string.Concat(text.AsSpan(0, CardNameLength), "…");

    /// <summary><c>#RRGGBB</c> of an <c>0xAARRGGBB</c> pixel.</summary>
    internal static string Hex(uint argb) => "#" + (argb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);

    internal static string RectText(AutoRect rect) =>
        string.Create(CultureInfo.InvariantCulture, $"rect: {rect.Left}, {rect.Top}, {rect.Width} × {rect.Height}");
}
