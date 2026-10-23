namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// Autotext trigger flags.
/// </summary>
[Flags]
public enum AutotextOptions
{
    None = 0,

    /// <summary>Match case-sensitively.</summary>
    MatchCase = 1,

    /// <summary>
    /// Don't erase the typed trigger text before inserting the replacement, and let the ending key (Space, Tab or
    /// Enter) through.
    /// </summary>
    DontErase = 2,

    /// <summary>Send replacement as raw text (no special key interpretation).</summary>
    ReplaceRaw = 4,
}

/// <summary>
/// Autotext postfix type that triggers the replacement.
/// </summary>
public enum AutotextPostfix
{
    /// <summary>
    /// Trigger when the text is followed by Space, Tab or Enter. Unless <see cref="AutotextOptions.DontErase"/> is
    /// set, that key is swallowed and the typed text erased first.
    /// </summary>
    Character,

    /// <summary>The same as <see cref="Character"/>.</summary>
    Key,

    /// <summary>Trigger immediately when the text is fully typed.</summary>
    None,
}

/// <summary>
/// Represents an autotext (text expansion) trigger.
/// </summary>
public sealed class AutotextTrigger
{
    /// <summary>Text pattern to match.</summary>
    public string Text { get; }

    /// <summary>Replacement text or action.</summary>
    public string Replacement { get; }

    /// <summary>Optional action instead of text replacement.</summary>
    public Action? Action { get; }

    /// <summary>Trigger flags.</summary>
    public AutotextOptions Flags { get; set; }

    /// <summary>Postfix behavior.</summary>
    public AutotextPostfix Postfix { get; set; } = AutotextPostfix.Character;

    /// <summary>Optional scope.</summary>
    public TriggerScope? Scope { get; set; }

    /// <summary>Whether the trigger is enabled.</summary>
    public bool Enabled { get; set; } = true;

    public AutotextTrigger(string text, string replacement, AutotextOptions flags = AutotextOptions.None)
    {
        Text = text;
        Replacement = replacement;
        Flags = flags;
    }

    public AutotextTrigger(string text, Action action, AutotextOptions flags = AutotextOptions.None)
    {
        Text = text;
        Replacement = "";
        Action = action;
        Flags = flags;
    }

    public override string ToString() => $"Autotext(\"{Text}\" -> \"{Replacement}\")";
}
