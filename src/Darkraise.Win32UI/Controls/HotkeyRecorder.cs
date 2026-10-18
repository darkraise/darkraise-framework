namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

/// <summary>What a <see cref="HotkeyRecorder"/> did with one key event or tick.</summary>
internal enum HotkeyRecordResult
{
    /// <summary>The event was ignored or changed nothing visible.</summary>
    None,

    /// <summary>Recording continues and the preview (held modifiers or first chord) changed.</summary>
    Preview,

    /// <summary>Recording ended with a <see cref="HotkeyRecorder.Result"/>.</summary>
    Committed,

    /// <summary>The chord was refused for the mode; recording continues and <see cref="HotkeyRecorder.Error"/> is set.</summary>
    Rejected,

    /// <summary>Recording ended with no result.</summary>
    Cancelled,
}

/// <summary>
/// The recording state machine behind <see cref="HotkeyInput"/>, fed raw key-downs and key-ups with the
/// held modifiers. Modifier keys alone only preview; the first other key forms the chord. Auto-repeats,
/// the Win keys and the IME's VK_PROCESSKEY are ignored.
/// </summary>
internal sealed class HotkeyRecorder(HotkeyInputMode mode, TimeSpan secondStrokeTimeout)
{
    private const int ProcessKey = 0xE5;
    private readonly HashSet<int> _down = [];
    private KeyChord? _pendingFirst;
    private TimeSpan _firstAt;
    private bool _sawKey;
    private bool _sawModifier;
    private int _ignoreKeyUp;

    /// <summary>What the recorder accepts; read on each key-down.</summary>
    internal HotkeyInputMode Mode { get; set; } = mode;

    /// <summary>How long after the first chord of a <see cref="HotkeyInputMode.Sequence"/> the second may still arrive.</summary>
    internal TimeSpan SecondStrokeTimeout { get; set; } = secondStrokeTimeout;

    /// <summary>Whether the recorder is listening; false before <see cref="Start"/> and after a commit or cancel.</summary>
    internal bool IsRecording { get; private set; }

    /// <summary>The first chord of a sequence awaiting its second, or null.</summary>
    internal KeyChord? PendingFirst => _pendingFirst;

    /// <summary>The modifiers held at the last modifier event, for the live preview.</summary>
    internal (bool Ctrl, bool Shift, bool Alt) HeldModifiers { get; private set; }

    /// <summary>The recorded sequence after a commit; null otherwise and cleared by <see cref="Start"/>.</summary>
    internal KeySequence? Result { get; private set; }

    /// <summary>The reason the last chord was rejected while recording continues; null when none, and cleared when recording stops.</summary>
    internal string? Error { get; private set; }

    /// <summary>Starts listening; <paramref name="startingKey"/> is the Enter or Space that began it, whose repeat and release are ignored.</summary>
    internal void Start(int startingKey = 0)
    {
        IsRecording = true;
        Result = null;
        Error = null;
        _pendingFirst = null;
        _sawKey = false;
        _sawModifier = false;
        HeldModifiers = default;
        _down.Clear();
        _ignoreKeyUp = startingKey;
        if (startingKey != 0)
            _down.Add(startingKey);
    }

    /// <summary>Stops listening without a result.</summary>
    internal void Cancel() => Stop();

    /// <summary>Whether <paramref name="vk"/> is Shift, Ctrl or Alt (generic or left/right).</summary>
    internal static bool IsModifier(int vk) => vk is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5;

    private static bool IsIgnored(int vk) => vk is 0x5B or 0x5C or ProcessKey;

    /// <summary>Feeds a key-down with the modifiers held at that moment and the current time.</summary>
    internal HotkeyRecordResult KeyDown(int vk, bool ctrl, bool shift, bool alt, TimeSpan now)
    {
        // The frame tick that commits a lone first chord may not have run yet; a stroke after the timeout must not
        // join that chord, so it commits the first chord exactly as the tick would have, and the stroke goes unrecorded.
        if (Tick(now) == HotkeyRecordResult.Committed)
            return HotkeyRecordResult.Committed;
        if (!IsRecording || IsIgnored(vk) || !_down.Add(vk))
            return HotkeyRecordResult.None;
        if (IsModifier(vk))
        {
            _sawModifier = true;
            HeldModifiers = (ctrl, shift, alt);
            return HotkeyRecordResult.Preview;
        }

        _sawKey = true;
        if (vk == VirtualKeys.Escape && !ctrl && !shift && !alt)
        {
            Stop();
            return HotkeyRecordResult.Cancelled;
        }

        var chord = new KeyChord(vk, ctrl, shift, alt);
        if (Mode == HotkeyInputMode.ChordRequired && !ctrl && !alt)
        {
            // Forgotten at once: if its key-up is lost, the next press would otherwise read as a repeat.
            _down.Remove(vk);
            Error = "Add Ctrl or Alt to this shortcut.";
            return HotkeyRecordResult.Rejected;
        }
        Error = null;

        if (Mode == HotkeyInputMode.Sequence && _pendingFirst is null)
        {
            _pendingFirst = chord;
            _firstAt = now;
            return HotkeyRecordResult.Preview;
        }

        Result = _pendingFirst is { } first ? new KeySequence(first, chord) : new KeySequence(chord);
        Stop();
        return HotkeyRecordResult.Committed;
    }

    /// <summary>Feeds a key-up with the modifiers still held after it.</summary>
    internal HotkeyRecordResult KeyUp(int vk, bool ctrl, bool shift, bool alt)
    {
        if (!IsRecording)
            return HotkeyRecordResult.None;
        _down.Remove(vk);
        if (vk == _ignoreKeyUp)
        {
            _ignoreKeyUp = 0;
            return HotkeyRecordResult.None;
        }
        if (!IsModifier(vk))
            return HotkeyRecordResult.None;
        HeldModifiers = (ctrl, shift, alt);
        if (!ctrl && !shift && !alt && _sawModifier && !_sawKey && _pendingFirst is null)
        {
            Stop();
            return HotkeyRecordResult.Cancelled;
        }
        return HotkeyRecordResult.Preview;
    }

    /// <summary>Advances the sequence timer; commits the first chord alone once the second-stroke timeout has passed.</summary>
    internal HotkeyRecordResult Tick(TimeSpan now)
    {
        if (!IsRecording || Mode != HotkeyInputMode.Sequence || _pendingFirst is not { } first)
            return HotkeyRecordResult.None;
        if (now - _firstAt < SecondStrokeTimeout)
            return HotkeyRecordResult.None;
        Result = new KeySequence(first);
        Stop();
        return HotkeyRecordResult.Committed;
    }

    private void Stop()
    {
        IsRecording = false;
        Error = null;
        _pendingFirst = null;
        _down.Clear();
        HeldModifiers = default;
        _ignoreKeyUp = 0;
    }
}
