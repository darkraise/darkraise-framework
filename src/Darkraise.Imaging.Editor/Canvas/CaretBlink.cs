namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// The text caret's blink phase, advanced on the FX-06 frame tick. Device-free and drawing-free for the
/// same reason <see cref="AntsModel"/> is: the rule is worth asserting on its own, and neither needs a
/// window to be right.
/// </summary>
public sealed class CaretBlink
{
    /// <summary>
    /// How long the caret spends in each half of the cycle, in milliseconds. Windows' own default
    /// caret blink time, which is what every text field on this desktop already uses.
    /// </summary>
    public const float HalfPeriodMs = 530f;

    private float _elapsedMs;

    /// <summary>
    /// True while text is selected, which holds the caret steady. With a selection up the caret is an
    /// edge of the highlight rather than a separate thing to look for, and a blinking edge reads as a
    /// rendering fault. Setting it back to false restarts the cycle so what resumes is a whole visible
    /// half rather than the tail of one nobody could see.
    /// </summary>
    public bool SelectionLive
    {
        get => _selectionLive;
        set
        {
            if (_selectionLive == value)
                return;
            _selectionLive = value;
            _elapsedMs = 0;
        }
    }

    private bool _selectionLive;

    /// <summary>Visible for the first half of each cycle, and always while a selection is live.</summary>
    public bool Visible => _selectionLive || _elapsedMs < HalfPeriodMs;

    public void OnTick(float deltaMs)
    {
        if (_selectionLive)
            return;
        _elapsedMs = (_elapsedMs + deltaMs) % (HalfPeriodMs * 2);
    }

    /// <summary>
    /// Back to the start of a visible half. Called on every keystroke and caret move, because a caret
    /// that kept blinking through typing would leave a keystroke landing in the dark half looking like
    /// it went into a dead field — which is why every text field on Windows does the same.
    /// </summary>
    public void Restart() => _elapsedMs = 0;
}
