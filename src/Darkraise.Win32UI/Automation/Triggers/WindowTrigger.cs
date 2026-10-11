using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// Window event trigger types.
/// </summary>
public enum WindowTriggerEvent
{
    /// <summary>Fires when the window becomes the active foreground window.</summary>
    Active,

    /// <summary>Fires once when the window becomes active (then auto-disables).</summary>
    ActiveOnce,

    /// <summary>Fires when a new window matching the criteria is created and activated.</summary>
    ActiveCreated,

    /// <summary>Fires when the window becomes visible.</summary>
    Visible,

    /// <summary>Fires once when the window becomes visible.</summary>
    VisibleOnce,

    /// <summary>Fires when a new matching window becomes visible.</summary>
    VisibleCreated,

    /// <summary>Fires when the window name changes.</summary>
    NameChanged,

    /// <summary>Fires when the window is destroyed.</summary>
    Destroyed,
}

/// <summary>
/// Represents a window event trigger registration.
/// </summary>
public sealed class WindowTrigger
{
    /// <summary>The event type to watch for.</summary>
    public WindowTriggerEvent Event { get; }

    /// <summary>Window name pattern (supports wildcards).</summary>
    public string? Name { get; }

    /// <summary>Window class pattern.</summary>
    public string? ClassName { get; }

    /// <summary>Program name pattern.</summary>
    public string? ProgramName { get; }

    /// <summary>Action to execute with the matched window.</summary>
    public Action<WindowHandle> Action { get; }

    /// <summary>Whether the trigger is enabled.</summary>
    public bool Enabled { get; set; } = true;

    public WindowTrigger(
        WindowTriggerEvent triggerEvent,
        string? name,
        string? className,
        string? programName,
        Action<WindowHandle> action
    )
    {
        Event = triggerEvent;
        Name = name;
        ClassName = className;
        ProgramName = programName;
        Action = action;
    }

    internal bool MatchesWindow(WindowHandle window)
    {
        if (Name is not null && !WildcardMatcher.IsMatch(window.Name, Name))
            return false;
        if (ClassName is not null && !WildcardMatcher.IsMatch(window.ClassName, ClassName))
            return false;
        if (ProgramName is not null && !WildcardMatcher.IsMatch(window.ProgramName, ProgramName))
            return false;
        return true;
    }

    public override string ToString() => $"Window({Event}, Name={Name}, Class={ClassName}, Program={ProgramName})";
}
