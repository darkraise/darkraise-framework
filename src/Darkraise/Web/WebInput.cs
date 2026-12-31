namespace Darkraise.Web;

/// <summary>What a pointer did.</summary>
public enum WebPointerAction
{
    /// <summary>A button went down.</summary>
    Down,

    /// <summary>The pointer moved, with or without a button down.</summary>
    Move,

    /// <summary>A button went up.</summary>
    Up,

    /// <summary>The pointer left the page's view.</summary>
    Leave,

    /// <summary>The wheel turned: <see cref="WebPointerEvent.DeltaX"/> and <see cref="WebPointerEvent.DeltaY"/> say how far.</summary>
    Wheel,

    /// <summary>
    /// The system took the pointer away while a button was down, as when a message box opens: the press, a drag or a
    /// selection ends where it is, without a click. The position is not read.
    /// </summary>
    Cancel,
}

/// <summary>A pointer button.</summary>
public enum WebPointerButton
{
    /// <summary>No button (a move or the wheel).</summary>
    None,

    /// <summary>The primary (left) button.</summary>
    Primary,

    /// <summary>The middle button or wheel press.</summary>
    Middle,

    /// <summary>The secondary (right) button.</summary>
    Secondary,
}

/// <summary>The modifier keys held during an event.</summary>
[Flags]
public enum WebModifiers
{
    /// <summary>No modifier.</summary>
    None = 0,

    /// <summary>Shift.</summary>
    Shift = 1,

    /// <summary>Control.</summary>
    Control = 2,

    /// <summary>Alt.</summary>
    Alt = 4,

    /// <summary>The Windows or Command key.</summary>
    Meta = 8,
}

/// <summary>A pointer event, in CSS pixels from the top left of the page's viewport (the host divides by the zoom).</summary>
/// <param name="Action">What the pointer did.</param>
/// <param name="X">The pointer's x.</param>
/// <param name="Y">The pointer's y.</param>
/// <param name="Button">The button that went down or up, or the button held during a move.</param>
/// <param name="Modifiers">The modifier keys held.</param>
/// <param name="ClickCount">
/// For a press: how many quick presses in a row it makes. The second one takes the word, the third and every later one
/// the paragraph, and scripts read the number as <c>detail</c>.
/// </param>
public readonly record struct WebPointerEvent(
    WebPointerAction Action,
    float X,
    float Y,
    WebPointerButton Button = WebPointerButton.None,
    WebModifiers Modifiers = WebModifiers.None,
    int ClickCount = 1
)
{
    /// <summary>For the wheel: CSS pixels to scroll right (negative: left).</summary>
    public float DeltaX { get; init; }

    /// <summary>For the wheel: CSS pixels to scroll down (negative: up).</summary>
    public float DeltaY { get; init; }
}

/// <summary>A key press, or its release.</summary>
/// <param name="Key">
/// The key's DOM <c>key</c> value: <c>"Tab"</c>, <c>"Enter"</c>, <c>" "</c>, <c>"Escape"</c>, <c>"ArrowUp"</c>,
/// <c>"ArrowDown"</c>, <c>"ArrowLeft"</c>, <c>"ArrowRight"</c>, <c>"PageUp"</c>, <c>"PageDown"</c>, <c>"Home"</c>,
/// <c>"End"</c>, <c>"Backspace"</c>, <c>"Delete"</c>, or the character for a letter key, such as <c>"a"</c>. Typed text
/// arrives through <see cref="WebPage.DispatchTextInput"/>, not here.
/// </param>
/// <param name="Modifiers">The modifier keys held.</param>
public readonly record struct WebKeyEvent(string Key, WebModifiers Modifiers = WebModifiers.None)
{
    /// <summary>
    /// The physical key's DOM <c>code</c> value, such as <c>"KeyA"</c>; null for the place a US keyboard has a letter, a digit
    /// or a named key at.
    /// </summary>
    public string? Code { get; init; }

    /// <summary>Whether the key is held down and this press repeats it.</summary>
    public bool IsRepeat { get; init; }

    /// <summary>
    /// The number scripts read as <c>keyCode</c>: the key's Windows virtual-key code; null for that of a letter, a digit or
    /// a named key.
    /// </summary>
    public int? KeyCode { get; init; }

    internal static string CodeOf(string key) =>
        key switch
        {
            " " => "Space",
            "Shift" or "Control" or "Alt" or "Meta" => key + "Left",
            [>= 'a' and <= 'z' or >= 'A' and <= 'Z'] => "Key" + char.ToUpperInvariant(key[0]),
            [>= '0' and <= '9'] => "Digit" + key,
            { Length: > 1 } => key,
            _ => "",
        };

    // KeyboardEvent.keyCode: deprecated, and still what older code compares.
    internal static int LegacyCodeOf(string key) =>
        key switch
        {
            "Backspace" => 8,
            "Tab" => 9,
            "Enter" => 13,
            "Shift" => 16,
            "Control" => 17,
            "Alt" => 18,
            "Escape" => 27,
            " " => 32,
            "PageUp" => 33,
            "PageDown" => 34,
            "End" => 35,
            "Home" => 36,
            "ArrowLeft" => 37,
            "ArrowUp" => 38,
            "ArrowRight" => 39,
            "ArrowDown" => 40,
            "Delete" => 46,
            [>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'] => char.ToUpperInvariant(key[0]),
            ['F', >= '1' and <= '9'] => 111 + (key[1] - '0'),
            _ => 0,
        };
}

/// <summary>A link or a form that leads away from the page: the host decides whether and where to open it.</summary>
public sealed class WebNavigationEventArgs : EventArgs
{
    internal WebNavigationEventArgs(string href, string location, bool newWindow)
    {
        Href = href;
        Location = location;
        NewWindow = newWindow;
    }

    /// <summary>
    /// The link's <c>href</c> as the document gives it, the address a script gave, or a form's <c>action</c>, which is empty for
    /// the page's own address. It is the page's text, to be shown and never opened: <see cref="Location"/> is what was made
    /// of it.
    /// </summary>
    public string Href { get; }

    /// <summary>
    /// Where it leads: an absolute local path for a relative or <c>file:</c> link, with its <c>#fragment</c> when it has
    /// one; for any other link the address as a browser writes it, one of another program (<c>mailto:</c>) with every
    /// quote, space, backslash, bracket and bar escaped. With a network, what is no
    /// address, a <c>data:</c> address and a file that the page may not name are refused and reported, and never come here;
    /// without one, what is no address is <c>about:blank</c>. A host asks the user before it gives an address without a
    /// <see cref="Navigation"/> to the system, and only for schemes it knows. An empty address and one with a query alone lead to the page's own file,
    /// or to <c>about:blank</c> for markup loaded without one.
    /// </summary>
    public string Location { get; }

    /// <summary>
    /// Whether another window is asked for: by the user with Ctrl+click, Ctrl+Enter or a middle click, or, with a network,
    /// by the <c>target</c> of a link or a form.
    /// </summary>
    public bool NewWindow { get; }

    /// <summary>
    /// Gets whether the user asked for the other window beside this one, with Ctrl+click, Ctrl+Enter, a middle click or a menu: a
    /// host opens it and keeps showing this one. False where the page asks for it.
    /// </summary>
    public bool InBackground { get; internal init; }

    /// <summary>
    /// What a host gives to the page's load to go there, with a form's body and who asks; null where it leads to neither a
    /// web address the page's network can open nor a local file.
    /// </summary>
    public WebNavigation? Navigation { get; internal set; }

    /// <summary>Gets how the report names an address of another program, for which the user acted; null for any other.</summary>
    internal string? Program { get; init; }

    // Another page of the window that goes there; null for the page itself.
    internal WebPage? Window { get; init; }
}

/// <summary>The zoom levels a host steps through (Ctrl+wheel, Ctrl+= and Ctrl+-), as browsers step them.</summary>
public static class WebZoom
{
    /// <summary>The smallest zoom a page takes.</summary>
    public const double Minimum = 0.25;

    /// <summary>The largest zoom a page takes.</summary>
    public const double Maximum = 5;

    /// <summary>Gets the zoom levels, from 25 % to 500 %.</summary>
    public static IReadOnlyList<double> Levels { get; } =
    [0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5];

    /// <summary>The next level above or below a zoom, held at the ends.</summary>
    /// <param name="zoom">The current zoom, which need not be a level.</param>
    /// <param name="direction">Positive for the next larger level, negative for the next smaller one.</param>
    /// <returns>The level.</returns>
    public static double Step(double zoom, int direction)
    {
        if (direction > 0)
        {
            foreach (double level in Levels)
                if (level > zoom + 1e-9)
                    return level;
            return Maximum;
        }
        if (direction < 0)
        {
            for (int i = Levels.Count - 1; i >= 0; i--)
                if (Levels[i] < zoom - 1e-9)
                    return Levels[i];
            return Minimum;
        }
        return zoom;
    }
}
