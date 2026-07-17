namespace Darkraise.Win32UI.Core;

/// <summary>
/// Pairs a swallowed <c>WM_KEYDOWN</c> with the <c>WM_CHAR</c> the message loop's
/// <c>TranslateMessage</c> queued for the same keystroke BEFORE the keydown was dispatched.
/// When <see cref="Controls.Window.PreviewKeyDown"/> handles a key, that char is already
/// in flight and must be dropped too — otherwise an unmodified printable hotkey (e.g. "/")
/// types its character into the input it just focused. A following keydown re-arms the
/// latch so a swallowed key that never produces a char (arrows, F-keys) cannot eat the
/// next genuinely typed character.
/// </summary>
internal struct CharSwallowLatch
{
    private bool _pending;

    /// <summary>Every keydown starts a fresh keystroke — clear any stale suppression.</summary>
    public void OnKeyDown() => _pending = false;

    /// <summary>The keydown was swallowed; drop this keystroke's queued char, if any arrives.</summary>
    public void OnKeyDownSwallowed() => _pending = true;

    /// <summary>Returns true when this char belongs to a swallowed keydown and must be dropped.</summary>
    public bool OnChar()
    {
        if (!_pending)
            return false;
        _pending = false;
        return true;
    }
}
