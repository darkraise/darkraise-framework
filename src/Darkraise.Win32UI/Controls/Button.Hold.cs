namespace Darkraise.Win32UI.Controls;

public partial class Button
{
    private const float HoldMs = 500;

    private float? _heldFor;
    private bool _wasHeld;

    /// <summary>
    /// Raised once when the left button has been held down on it for half a second, for a second meaning such as the list behind
    /// a browser's Back button. The release then clicks nothing. A key does not hold: give the same list to
    /// <see cref="Control.ContextMenu"/>, which a right click and the Menu key open.
    /// </summary>
    public event Action? Held;

    private void BeginHold(MouseButton button)
    {
        _wasHeld = false;
        if (button != MouseButton.Left || Held is null || !Enabled || _isBusy)
            return;
        // The first frame's time began before the press.
        _heldFor = -1;
        StartFrameTicks();
    }

    private void EndHold()
    {
        if (_heldFor is null)
            return;
        _heldFor = null;
        StopFrameTicks();
    }

    private void TickHold(float deltaMs)
    {
        if (_heldFor is not { } heldFor)
            return;
        _heldFor = heldFor < 0 ? 0 : heldFor + deltaMs;
        if (_heldFor < HoldMs)
            return;
        EndHold();
        _wasHeld = true;
        Held?.Invoke();
    }
}
