namespace Darkraise.Win32UI.Automation.Windows;

/// <summary>
/// Flags for window finding operations.
/// </summary>
[Flags]
public enum FindWindowOptions
{
    None = 0,

    /// <summary>Include hidden windows in the search.</summary>
    HiddenToo = 1,

    /// <summary>Match window name as a regex pattern (prefix with **r).</summary>
    Regex = 2,

    /// <summary>Match case-sensitively. Default is case-insensitive.</summary>
    CaseSensitive = 4,

    /// <summary>Require exact match (no wildcard support).</summary>
    Exact = 8,
}
