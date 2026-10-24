// src/Darkraise.Imaging.Editor/Input/ShortcutManager.cs
using System.Collections.Immutable;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Input;

public sealed class ShortcutManager
{
    private readonly Action<CommandId>? _onUnavailable;
    private readonly Func<bool> _isModalOpen;
    private readonly Func<CommandId, bool>? _isEnabled;
    private readonly CommandDispatcher _dispatcher;
    private readonly Func<bool> _isTextInputFocused;
    private readonly Func<bool> _ownsRefusedKeys;
    private readonly Func<ShortcutScope> _activeScope;
    private readonly Dictionary<KeyChord, ShortcutBinding> _index = [];
    private readonly List<EffectiveShortcut> _effective = [];
    private int _captureDepth;

    /// <param name="overrides">
    /// CommandId name to chord string, as persisted in DarkfotoSettings.Shortcuts. A null value unbinds
    /// the command; an unparseable value is ignored so one bad row cannot disable the whole table.
    /// </param>
    /// <param name="activeScope">
    /// Which scope the window is in right now. Supplied as a delegate, like
    /// <paramref name="isTextInputFocused"/>, so the manager stays free of shell dependencies. Null
    /// means Canvas -- the behaviour every caller had before scope was read at all.
    /// </param>
    /// <param name="dispatcher">The dispatcher a matched chord runs its command on.</param>
    /// <param name="isTextInputFocused">
    /// Whether a text control is consuming typed characters, so chords marked text-suppressed stand down.
    /// </param>
    /// <param name="onUnavailable">Told which registered command a chord named while it could not run. Null ignores it.</param>
    /// <param name="isModalOpen">Whether a modal dialog is open, which silences the unavailable notice. Null means never.</param>
    /// <param name="isEnabled">Which commands may hold a chord (<see cref="ShortcutResolver.Resolve"/>). Null means every command.</param>
    /// <param name="ownsRefusedKeys">
    /// Whether a refused chord belongs to the focused control, which then hears it instead of the status line.
    /// Null asks <paramref name="isTextInputFocused"/>. Narrower than that predicate for the canvas: a refused
    /// Ctrl+Z while the type tool is typing is the editor's to explain, not a text field's to take.
    /// </param>
    public ShortcutManager(
        CommandDispatcher dispatcher,
        Func<bool> isTextInputFocused,
        ImmutableDictionary<string, string?>? overrides = null,
        Func<ShortcutScope>? activeScope = null,
        Action<CommandId>? onUnavailable = null,
        Func<bool>? isModalOpen = null,
        Func<CommandId, bool>? isEnabled = null,
        Func<bool>? ownsRefusedKeys = null
    )
    {
        _dispatcher = dispatcher;
        _onUnavailable = onUnavailable;
        _isModalOpen = isModalOpen ?? (() => false);
        _isTextInputFocused = isTextInputFocused;
        _ownsRefusedKeys = ownsRefusedKeys ?? isTextInputFocused;
        _activeScope = activeScope ?? (() => ShortcutScope.Canvas);
        _isEnabled = isEnabled;
        Reload(overrides);
    }

    /// <summary>
    /// Rebuilds the resolved map from a new override set, REPLACING what was there rather than merging
    /// into it — a merge would leave a command reachable on both its old chord and its new one, and
    /// would make "reset all to defaults" impossible to express.
    ///
    /// <para>
    /// This exists so a rebind takes effect on the running application instead of at the next launch.
    /// The Preferences ▸ Shortcuts page reports a conflict by naming the command that currently holds a
    /// chord, and a warning about a map that is not the one running is worse than no warning at all.
    /// </para>
    /// </summary>
    public void Reload(ImmutableDictionary<string, string?>? overrides)
    {
        _index.Clear();
        _effective.Clear();
        foreach (var e in ShortcutResolver.Resolve(overrides, _isEnabled))
        {
            _index[e.Binding.Chord] = e.Binding;
            _effective.Add(e);
        }
    }

    /// <summary>Resolved bindings for the menu bar, the cheat sheet and Stage 8 (which reads .Binding.Chord).</summary>
    public IReadOnlyList<EffectiveShortcut> Effective => _effective;

    /// <summary>
    /// The task started by the most recent handled chord, so callers and tests can await it.
    ///
    /// <para><b>Await it; never compare it by reference.</b> Any dispatch that finishes synchronously
    /// yields the runtime's cached completed-task singleton rather than a task of its own — that
    /// includes every handler returning <c>Task.CompletedTask</c> AND
    /// <see cref="CommandDispatcher.InvokeAsync"/>'s own early return for a command that is
    /// unregistered or refused by its <c>CanRun</c>. Consecutive such dispatches therefore leave the
    /// very same object in this field, so "a different task appeared" cannot detect a dispatch and reads
    /// a real one as a dropped chord. Ask <see cref="DispatchCount"/> that question instead.</para>
    /// </summary>
    public Task? LastInvocation { get; private set; }

    /// <summary>
    /// How many chords this manager has actually dispatched. It answers "did THIS chord run?", which
    /// <see cref="LastInvocation"/> cannot: a handler that returns <c>Task.CompletedTask</c> lets the
    /// async <see cref="CommandDispatcher.InvokeAsync"/> finish synchronously, and the runtime then hands
    /// back its CACHED completed-task singleton every time — so two consecutive synchronous commands
    /// leave the very same object in that field, and comparing it by reference reads a real dispatch as a
    /// dropped chord. Only ever incremented on the success path below, so a drop leaves it alone.
    /// </summary>
    public int DispatchCount { get; private set; }

    /// <summary>The chord being dispatched while its command's handler starts, null otherwise: lets a handler tell a key from a menu row.</summary>
    public KeyChord? Dispatching { get; private set; }

    /// <summary>
    /// Stops dispatching every chord until the returned handle is disposed, so a chord can be READ
    /// rather than RUN. The Preferences ▸ Shortcuts page holds one while it waits for the user to press
    /// the key they want to rebind to.
    ///
    /// <para>
    /// <b>Nothing else suppresses a Global chord.</b> <see cref="Process"/> has no modal guard, and the
    /// only suppression it carries needs <see cref="ShortcutScope.TextEditSuppressed"/>, which the tool
    /// scope has and <see cref="ShortcutScope.Global"/> does not. So without this, pressing Ctrl+Z into
    /// a capture field would undo the user's document while they were rebinding Undo.
    /// </para>
    ///
    /// <para>
    /// Scoped to the CAPTURE and not to the dialog, deliberately: a blanket "no shortcuts while a modal
    /// is open" would change behaviour for every dialog that already ships, and this version has no
    /// evidence about what that would break.
    /// </para>
    ///
    /// <para>
    /// Counted, so a nested capture does not restore dispatch early, and each handle is idempotent, so a
    /// page disposed twice cannot drive the count below zero. Getting that wrong leaves the application
    /// with no keyboard at all, which is worth more care than the feature itself.
    /// </para>
    /// </summary>
    public IDisposable SuspendForCapture() => new CaptureScope(this);

    private sealed class CaptureScope : IDisposable
    {
        private ShortcutManager? _owner;

        public CaptureScope(ShortcutManager owner)
        {
            _owner = owner;
            owner._captureDepth++;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _owner, null) is { } owner)
                owner._captureDepth--;
        }
    }

    /// <summary>Returns false when the key was not handled, so focus routing continues.</summary>
    public bool Process(KeyChord chord)
    {
        if (_captureDepth > 0)
            return false;
        if (!_index.TryGetValue(chord, out var b))
            return false;
        if ((b.Scope & ShortcutScope.TextEditSuppressed) != 0 && _isTextInputFocused())
            return false;
        // Global fires anywhere. Everything else fires only in the scope it names -- which until v0.19
        // nothing enforced, so spec 4.4's promise that editor keys go quiet in Develop was never kept.
        // Global is checked first and separately: a bug here leaves the application with no keyboard.
        // Above the dispatch, and therefore above DispatchCount: a chord refused for scope is a DROP,
        // and a counter that ticked for it would tell the GuiVerify waits a dead chord had run.
        if ((b.Scope & ShortcutScope.Global) == 0 && (b.Scope & _activeScope()) == 0)
            return false;
        if (!_dispatcher.CanExecute(b.Command))
        {
            // Said out loud only when nobody is typing — a disabled Ctrl+C in a text field is the
            // field's to handle, and a message there would be noise — and only for a command this
            // window has wired at all (v0.32, D75). Still false, so the key reaches the focused control.
            if (_dispatcher.IsRegistered(b.Command) && !_ownsRefusedKeys() && !_isModalOpen())
                _onUnavailable?.Invoke(b.Command);
            return false;
        }
        Dispatching = chord;
        try
        {
            LastInvocation = _dispatcher.InvokeAsync(b.Command);
        }
        finally
        {
            Dispatching = null;
        }
        DispatchCount++;
        return true;
    }
}
