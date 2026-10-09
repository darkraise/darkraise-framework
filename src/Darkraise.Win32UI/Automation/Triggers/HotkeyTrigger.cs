using Darkraise.Win32UI.Automation.Input;

namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// Represents a hotkey trigger registration.
/// </summary>
public sealed class HotkeyTrigger
{
    /// <summary>The key that activates the trigger.</summary>
    public KeyCode Key { get; }

    /// <summary>Modifier keys required.</summary>
    public ModifierKeys Modifiers { get; }

    /// <summary>Action to execute when the hotkey is pressed.</summary>
    public Action Action { get; }

    /// <summary>Optional scope limiting which windows the trigger applies to.</summary>
    public TriggerScope? Scope { get; set; }

    /// <summary>Whether to share the key event with other applications.</summary>
    public bool ShareEvent { get; set; }

    /// <summary>Whether the trigger is currently enabled.</summary>
    public bool Enabled { get; set; } = true;

    public HotkeyTrigger(KeyCode key, ModifierKeys modifiers, Action action)
    {
        Key = key;
        Modifiers = modifiers;
        Action = action;
    }

    public override string ToString() => $"Hotkey({FormatModifiers()}{Key})";

    string FormatModifiers()
    {
        var parts = new List<string>();
        if ((Modifiers & ModifierKeys.Ctrl) != 0)
            parts.Add("Ctrl+");
        if ((Modifiers & ModifierKeys.Shift) != 0)
            parts.Add("Shift+");
        if ((Modifiers & ModifierKeys.Alt) != 0)
            parts.Add("Alt+");
        if ((Modifiers & ModifierKeys.Win) != 0)
            parts.Add("Win+");
        return string.Concat(parts);
    }
}
