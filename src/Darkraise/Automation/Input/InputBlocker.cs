using Darkraise.Automation.Interop;

namespace Darkraise.Automation.Input;

/// <summary>
/// Blocks user input during automation operations.
/// Requires elevated permissions.
/// </summary>
public sealed class InputBlocker : IDisposable
{
    bool _blocked;

    /// <summary>Blocks all user input. Requires admin rights. Returns true if successful.</summary>
    public bool Block()
    {
        if (!_blocked && NativeMethods.BlockInput(true))
            _blocked = true;
        return _blocked;
    }

    /// <summary>Unblocks user input.</summary>
    public void Unblock()
    {
        if (_blocked)
        {
            NativeMethods.BlockInput(false);
            _blocked = false;
        }
    }

    public void Dispose() => Unblock();
}
