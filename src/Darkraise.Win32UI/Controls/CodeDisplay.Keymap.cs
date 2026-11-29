namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Core;

/// <summary>
/// The keymap layer: an installed table of exact chords and two-stroke sequences, tried before the
/// bindings this editor shipped with. Task 19 made a binding and the body it runs separate things;
/// this makes the binding itself replaceable.
/// </summary>
public partial class CodeDisplay
{
    private const int EscapeKeyCode = 0x1B;

    /// <summary>
    /// How long a two-stroke prefix stays armed. Visual Studio holds one indefinitely and says so in
    /// its status bar; this control does not, because a Ctrl+K pressed and forgotten would sit there
    /// waiting to eat the user's next real chord. 1500 ms is long enough that no deliberate second
    /// reach is cut off and short enough that the prefix cannot survive into the next intentional
    /// keystroke. A stated departure from Visual Studio, not an oversight.
    /// </summary>
    internal const int PendingPrefixTimeoutMs = 1500;

    /// <summary>
    /// The clock the prefix timeout reads, injectable so tests advance time instead of sleeping.
    /// <c>TickCount64</c> rather than a <c>Stopwatch</c>: monotonic, allocation-free, and only the
    /// difference between two reads is ever used.
    /// </summary>
    internal Func<long> ChordClock { get; set; } = static () => Environment.TickCount64;

    // The installed map. Replaced wholesale by ApplyBindings and never mutated in place, so a
    // keystroke arriving mid-replacement reads one map or the other and never a half-built one.
    private Dictionary<KeyChord, CodeEditorCommand> _singleStrokes = [];

    // Before any ApplyBindings the map holds the one sequence every host gets, so a host with no keymap of its own
    // (no registry, no preset) still opens the hover from the keyboard; both presets bind it too.
    private Dictionary<(KeyChord First, KeyChord Second), CodeEditorCommand> _sequences = new()
    {
        [(KeyChord.Parse("Ctrl+K"), KeyChord.Parse("Ctrl+I"))] = CodeEditorCommand.ShowHoverAtCaret,
    };
    private HashSet<KeyChord> _prefixes = [KeyChord.Parse("Ctrl+K")];
    private HashSet<CodeEditorCommand> _overriddenCommands = [];

    /// <summary>
    /// The preset the installed bindings came from. Read by the commands whose behaviour is part of
    /// the preset rather than part of the binding — Copy's no-selection policy is the one that
    /// differs — and by the legacy layer, which only survives under <see cref="CodeEditorPreset.Current"/>.
    /// </summary>
    public CodeEditorPreset Preset { get; private set; } = CodeEditorPreset.Current;

    private KeyChord? _pendingPrefix;
    private long _pendingPrefixAt;

    /// <summary>The armed prefix as text ("Ctrl+K"), or null when none is armed. A host shows it so
    /// the user is not left guessing why the editor swallowed a keystroke.</summary>
    public string? PendingPrefix => _pendingPrefix?.Format();

    /// <summary>Raised whenever <see cref="PendingPrefix"/> changes, carrying its new value. Null
    /// means the prefix was cleared.</summary>
    public event Action<string?>? PendingPrefixChanged;

    /// <summary>
    /// Install a keymap. The bindings are validated first and installed atomically: a list with any
    /// conflict throws and leaves the editor on the map it already had, so a settings page cannot
    /// half-apply an edit.
    /// </summary>
    /// <param name="preset">Which shipped map these bindings came from.</param>
    /// <param name="bindings">The complete table. A command absent from it is unbound.</param>
    /// <param name="overriddenCommands">
    /// The commands the user has customized. Under <see cref="CodeEditorPreset.Current"/> the
    /// editor's original broad-modifier bindings still run for everything else — that is what makes
    /// an existing installation keep its shortcuts — and a command named here loses them, so a
    /// reassigned command cannot also answer to its old chord.
    /// </param>
    /// <exception cref="ArgumentException">The bindings conflict.</exception>
    public void ApplyBindings(
        CodeEditorPreset preset,
        IReadOnlyList<CodeEditorBinding> bindings,
        IReadOnlySet<CodeEditorCommand> overriddenCommands
    )
    {
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(overriddenCommands);

        var conflicts = CodeEditorKeymap.Validate(bindings);
        if (conflicts.Count > 0)
        {
            throw new ArgumentException(
                $"The keymap has {conflicts.Count} conflict(s) and was not applied. {string.Join(" ", conflicts.Select(static c => c.Reason))}",
                nameof(bindings)
            );
        }

        Dictionary<KeyChord, CodeEditorCommand> singles = [];
        Dictionary<(KeyChord First, KeyChord Second), CodeEditorCommand> sequences = [];
        HashSet<KeyChord> prefixes = [];
        foreach (var binding in bindings)
        {
            if (binding.Sequence.Second is { } second)
            {
                sequences[(binding.Sequence.First, second)] = binding.Command;
                prefixes.Add(binding.Sequence.First);
            }
            else
            {
                singles[binding.Sequence.First] = binding.Command;
            }
        }

        // A prefix armed under the old map means nothing under the new one.
        CancelPendingPrefix();

        _singleStrokes = singles;
        _sequences = sequences;
        _prefixes = prefixes;
        _overriddenCommands = [.. overriddenCommands];
        Preset = preset;
    }

    /// <summary>
    /// Drop any armed prefix. Called on focus loss, application deactivation, disposal and a map
    /// change; public because a host that hides the editor without moving focus has to be able to
    /// say so too.
    /// </summary>
    public void CancelPendingPrefix() => SetPendingPrefix(null);

    private void SetPendingPrefix(KeyChord? prefix)
    {
        bool had = _pendingPrefix is not null;
        if (!had && prefix is null)
            return;

        _pendingPrefix = prefix;
        _pendingPrefixAt = prefix is null ? 0 : ChordClock();

        // Subscribed only while a prefix is actually armed — at most one editor at a time, for at
        // most the timeout — so the process-wide arbiter never holds a reference to every editor
        // that was ever constructed.
        if (prefix is null)
            PopupCaptureArbiter.Shared.AppActivationChanged -= OnAppActivationChanged;
        else if (!had)
            PopupCaptureArbiter.Shared.AppActivationChanged += OnAppActivationChanged;

        PendingPrefixChanged?.Invoke(PendingPrefix);
    }

    private void OnAppActivationChanged(bool active)
    {
        if (!active)
            SetPendingPrefix(null);
    }

    /// <summary>
    /// Whether a key code is a modifier's own key-down rather than a stroke. VK_SHIFT, VK_CONTROL and
    /// VK_MENU, plus the left/right twins Win32 reports when the extended flag is set.
    /// </summary>
    private static bool IsModifierKey(int keyCode) => keyCode is 0x10 or 0x11 or 0x12 or (>= 0xA0 and <= 0xA5);

    /// <summary>
    /// Resolve one keystroke against the keymap: a pending sequence first, then the installed exact
    /// chords, then a new prefix, then the bindings this editor shipped with. True means the stroke
    /// was consumed here.
    /// <para>
    /// The contract the whole two-stroke design turns on: a stroke that neither completes a sequence
    /// nor starts one is NOT eaten. The prefix is dropped and the same stroke continues down this
    /// method in the same call, so it is processed exactly once — never twice, and never not at all.
    /// </para>
    /// </summary>
    private bool TryHandleKeymap(KeyChord chord)
    {
        // A modifier's own key-down is not a stroke. Win32 sends WM_KEYDOWN for VK_SHIFT, VK_CONTROL
        // and VK_MENU (and their left/right twins) before the character key, and the router bubbles
        // them here unchanged — so without this, releasing and re-pressing Ctrl between the two
        // strokes of a sequence cleared the armed prefix and the second stroke ran as a single.
        // Ctrl+K, Ctrl+C — the Visual Studio preset's own comment binding — silently ran Copy.
        if (IsModifierKey(chord.KeyCode))
            return false;

        if (_pendingPrefix is { } pending)
        {
            // Lazy expiry: the stroke that finds a stale prefix is the stroke that clears it. No
            // timer, so nothing fires inside a headless gate and nothing holds the frame scheduler
            // open for a second and a half. The prefix is cleared BEFORE the command runs, so a
            // command's callbacks cannot observe a prefix that is already spent.
            bool expired = ChordClock() - _pendingPrefixAt > PendingPrefixTimeoutMs;
            SetPendingPrefix(null);

            if (!expired)
            {
                if (_sequences.TryGetValue((pending, chord), out var sequenced))
                {
                    // A completed sequence claims its stroke whether or not the command then runs:
                    // the user finished a chord, and falling through would run whatever single
                    // stroke happens to share the second key.
                    ExecuteCommand(sequenced);
                    return true;
                }

                // Escape is the way out of a prefix, and only that: one press cancels the sequence
                // and dismisses nothing else.
                if (chord.KeyCode == EscapeKeyCode)
                    return true;
            }
        }

        // A chord whose command cannot run right now is NOT claimed, and that is the faithful reading
        // of the shipped table rather than a softer one: its predicates carry their guards inside the
        // match (`k == 0x09 && !e.ReadOnly`), so Tab in a read-only editor has always bubbled to the
        // focus ring and F3 with nothing found has always reached the ancestor. Moving the guard into
        // the registry must not quietly start swallowing those.
        if (_singleStrokes.TryGetValue(chord, out var command))
            return ExecuteCommand(command);

        // A chord that is both a complete shortcut and a prefix stays a complete shortcut — which
        // Validate makes unreachable, and the order here keeps true anyway.
        if (_prefixes.Contains(chord))
        {
            SetPendingPrefix(chord);
            return true;
        }

        // Fixed behaviour rather than a binding, so it survives every preset: Escape closes the
        // innermost thing that is open, one layer per press. Visual Studio binds no editor command to
        // it, and an editor whose Escape did nothing would leave signature help, a multi-caret
        // selection and the find bar with no way out. A user who binds Escape to something else has
        // already been answered above.
        if (chord.KeyCode == EscapeKeyCode && ExecuteCommand(CodeEditorCommand.Dismiss))
            return true;

        return TryHandleLegacyBinding(chord.KeyCode, chord.Ctrl, chord.Shift, chord.Alt);
    }
}
