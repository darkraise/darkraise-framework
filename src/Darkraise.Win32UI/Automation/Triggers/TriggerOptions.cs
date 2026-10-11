namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// Options for trigger behavior.
/// </summary>
public sealed class TriggerOptions
{
    /// <summary>Maximum number of threads for trigger action execution. Default 4.</summary>
    public int MaxThreads { get; set; } = 4;

    /// <summary>Timeout in seconds for trigger action execution. 0 = no timeout. Default 0.</summary>
    public double ActionTimeout { get; set; }

    /// <summary>Callback invoked before each trigger action.</summary>
    public Action<TriggerEventArgs>? BeforeAction { get; set; }

    /// <summary>Callback invoked after each trigger action completes.</summary>
    public Action<TriggerEventArgs>? AfterAction { get; set; }

    /// <summary>Whether to run trigger actions on a thread pool. Default true.</summary>
    public bool UseThreadPool { get; set; } = true;
}

/// <summary>
/// Event arguments for trigger events.
/// </summary>
public sealed class TriggerEventArgs : EventArgs
{
    /// <summary>The trigger that fired.</summary>
    public required string TriggerName { get; init; }

    /// <summary>Timestamp when the trigger fired.</summary>
    public DateTime FiredAt { get; init; } = DateTime.Now;
}
