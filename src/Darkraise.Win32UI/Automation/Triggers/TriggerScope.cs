using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// Defines the window scope for triggers — which windows a trigger applies to.
/// </summary>
public sealed class TriggerScope
{
    readonly List<ScopeEntry> _entries = [];
    bool _allWindows;

    /// <summary>Trigger applies in all windows.</summary>
    public static TriggerScope AllWindows()
    {
        return new TriggerScope { _allWindows = true };
    }

    /// <summary>Trigger applies only in windows matching the criteria.</summary>
    public static TriggerScope Window(string? name = null, string? className = null, string? programName = null)
    {
        var scope = new TriggerScope();
        scope._entries.Add(new ScopeEntry(name, className, programName));
        return scope;
    }

    /// <summary>Adds another window to the scope.</summary>
    public TriggerScope Also(string? name = null, string? className = null, string? programName = null)
    {
        _entries.Add(new ScopeEntry(name, className, programName));
        return this;
    }

    /// <summary>Checks if the given window matches this scope.</summary>
    internal bool Matches(WindowHandle window)
    {
        if (_allWindows)
            return true;
        if (_entries.Count == 0)
            return true;

        // Walk up the window hierarchy checking each entry
        var w = window;
        while (!w.IsNull)
        {
            foreach (var entry in _entries)
            {
                if (entry.Matches(w))
                    return true;
            }
            var parent = w.TopLevelWindow;
            if (parent == w)
                break;
            w = parent;
        }
        return false;
    }

    readonly record struct ScopeEntry(string? Name, string? ClassName, string? ProgramName)
    {
        public bool Matches(WindowHandle window)
        {
            if (Name is not null && !WildcardMatcher.IsMatch(window.Name, Name))
                return false;
            if (ClassName is not null && !WildcardMatcher.IsMatch(window.ClassName, ClassName))
                return false;
            if (ProgramName is not null && !WildcardMatcher.IsMatch(window.ProgramName, ProgramName))
                return false;
            return true;
        }
    }
}
