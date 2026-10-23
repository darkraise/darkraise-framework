using Darkraise.Win32UI.Automation.Input;

namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// Mouse trigger event types.
/// </summary>
public enum MouseTriggerEvent
{
    /// <summary>Mouse button click.</summary>
    Click,

    /// <summary>Mouse reaches screen edge.</summary>
    Edge,

    /// <summary>Mouse wheel scroll.</summary>
    Wheel,
}

/// <summary>
/// Screen edge or corner for edge triggers. An edge is a monitor's own border where no other monitor continues; a corner
/// is where two such edges meet, and matches only corner triggers.
/// </summary>
public enum ScreenEdge
{
    Left,
    Right,
    Top,
    Bottom,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>
/// Represents a mouse trigger registration.
/// </summary>
public sealed class MouseTrigger
{
    /// <summary>The event type.</summary>
    public MouseTriggerEvent Event { get; }

    /// <summary>Mouse button for click triggers.</summary>
    public MouseButton? Button { get; }

    /// <summary>Modifier keys required.</summary>
    public ModifierKeys Modifiers { get; }

    /// <summary>Screen edge for edge triggers.</summary>
    public ScreenEdge? Edge { get; }

    /// <summary>Action to execute.</summary>
    public Action Action { get; }

    /// <summary>Optional scope.</summary>
    public TriggerScope? Scope { get; set; }

    /// <summary>Whether the trigger is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>If true, the mouse event is passed through to other applications. Default false (blocked).</summary>
    public bool ShareEvent { get; set; }

    /// <summary>
    /// How long the cursor must stay at the edge or corner before an edge trigger fires. Default zero: it fires on
    /// arrival. Either way it fires once per visit and re-arms when the cursor leaves; an edge move is never blocked.
    /// </summary>
    public TimeSpan Dwell { get; set; }

    // Visit state, read and written on the trigger manager's message thread only.
    internal long? VisitStart { get; set; }

    internal bool FiredThisVisit { get; set; }

    // The manager's pause count when the visit began; a later pause ends the visit, since moves are not tracked while paused.
    internal int VisitPauses { get; set; }

    MouseTrigger(
        MouseTriggerEvent triggerEvent,
        Action action,
        MouseButton? button = null,
        ModifierKeys modifiers = ModifierKeys.None,
        ScreenEdge? edge = null
    )
    {
        Event = triggerEvent;
        Action = action;
        Button = button;
        Modifiers = modifiers;
        Edge = edge;
    }

    /// <summary>Creates a click trigger.</summary>
    public static MouseTrigger OnClick(MouseButton button, ModifierKeys modifiers, Action action) =>
        new(MouseTriggerEvent.Click, action, button, modifiers);

    /// <summary>Creates a screen edge trigger.</summary>
    public static MouseTrigger OnEdge(ScreenEdge edge, Action action) => new(MouseTriggerEvent.Edge, action, edge: edge);

    /// <summary>Creates a wheel trigger.</summary>
    public static MouseTrigger OnWheel(ModifierKeys modifiers, Action action) =>
        new(MouseTriggerEvent.Wheel, action, modifiers: modifiers);

    public override string ToString() =>
        Event switch
        {
            MouseTriggerEvent.Click => $"Mouse(Click {Button} + {Modifiers})",
            MouseTriggerEvent.Edge => $"Mouse(Edge {Edge})",
            MouseTriggerEvent.Wheel => $"Mouse(Wheel + {Modifiers})",
            _ => $"Mouse({Event})",
        };
}
