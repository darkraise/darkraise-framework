using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// FR-SEL-04's four boolean modes, held once for all four selection tools rather than once per tool.
///
/// <para>
/// One object because the options bar's mode buttons and the Shift/Alt modifiers must agree, and the
/// cheapest way to guarantee that is to give them nothing to disagree about. v0.5's worst defect was a
/// set of panel controls mutating a model that nothing republished, and the fix there was to move the
/// notification to the model boundary; the same discipline applies here.
/// </para>
/// </summary>
public sealed class SelectionModeState : ObservableObject
{
    private SelectionCombineMode _mode = SelectionCombineMode.Replace;

    /// <summary>
    /// What an UNMODIFIED gesture does — the options bar's own setting. A held modifier overrides it for
    /// the duration of one gesture without changing it.
    /// </summary>
    public SelectionCombineMode Mode
    {
        get => _mode;
        set => Set(ref _mode, value);
    }

    /// <summary>The mode the current gesture committed to at pointer-down.</summary>
    public SelectionCombineMode Latched { get; private set; } = SelectionCombineMode.Replace;

    /// <summary>
    /// Fix this gesture's mode from the modifiers held at pointer-down.
    ///
    /// <para>
    /// Latching is not an optimisation. FR-SEL-02 gives Alt one meaning — draw the marquee from its
    /// centre — and FR-SEL-04 gives it another — subtract from the selection — on the same physical key.
    /// Photoshop resolves the collision by reading the boolean modifiers once, when the button goes
    /// down, and letting Alt mean "from centre" for the rest of the drag. Re-reading them per move would
    /// turn pressing Alt mid-drag into a silent change of what the gesture is about to do.
    /// </para>
    /// </summary>
    public void Latch(KeyModifiers modifiers) => Latched = Resolve(Mode, modifiers);

    /// <summary>
    /// FR-SEL-04's table: Shift adds, Alt subtracts, Shift+Alt intersects, and neither leaves
    /// <paramref name="baseMode"/> — the options bar's setting — in force. Ctrl carries no meaning here.
    /// </summary>
    public static SelectionCombineMode Resolve(
        SelectionCombineMode baseMode,
        KeyModifiers modifiers
    )
    {
        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        bool alt = (modifiers & KeyModifiers.Alt) != 0;
        return (shift, alt) switch
        {
            (true, true) => SelectionCombineMode.Intersect,
            (true, false) => SelectionCombineMode.Add,
            (false, true) => SelectionCombineMode.Subtract,
            (false, false) => baseMode,
        };
    }
}
