using System.ComponentModel;

namespace Darkraise.Testing.Running;

/// <summary>Conservative filtering before a generated registry opens providers.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DiscoveryFilter
{
    private readonly List<string> fragments = [];

    private DiscoveryFilter() { }

    /// <summary>A bare substring can match the key of a row whose name is unknown before discovery.</summary>
    public bool MayMatchKey { get; private set; }

    /// <summary>Read only positive ID filters. The selected host still owns full option parsing.</summary>
    public static DiscoveryFilter? Create(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        DiscoveryFilter? filter = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is not ("--filter" or "--id"))
                continue;
            bool substring = args[i] == "--filter";
            // MTP can group multiple arguments after an option.
            while (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                string fragment = args[++i];
                int bracket = fragment.IndexOf('[', StringComparison.Ordinal);
                if (bracket >= 0)
                    fragment = fragment[..bracket];
                // A search can match just the numeric row suffix.
                if (fragment.Length == 0 || fragment.All(static c => char.IsAsciiDigit(c) || c == ']'))
                    return null;
                (filter ??= new()).fragments.Add(fragment);
                if (substring && bracket < 0 && !fragment.Contains('.', StringComparison.Ordinal))
                    filter.MayMatchKey = true;
            }
        }
        return filter;
    }

    /// <summary>Whether a block of classes may contain a match for a qualified ID filter.</summary>
    public bool MatchesGroup(string groups)
    {
        // Everything before the final dot must occur in the class name. A method-only
        // fragment (including a leading dot) cannot rule out a block.
        foreach (string fragment in fragments)
        {
            int dot = fragment.LastIndexOf('.');
            if (dot <= 0 || groups.AsSpan().Contains(fragment.AsSpan(0, dot), StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>Match the two parts of an ID without storing the class prefix for every method twice.</summary>
    public bool MatchesClass(string group, string methods)
    {
        foreach (string fragment in fragments)
        {
            if (group.Contains(fragment, StringComparison.Ordinal) || methods.Contains(fragment, StringComparison.Ordinal))
                return true;
            int dot = fragment.LastIndexOf('.');
            if (
                dot >= 0
                && group.AsSpan().EndsWith(fragment.AsSpan(0, dot), StringComparison.Ordinal)
                && methods.AsSpan().Contains(fragment.AsSpan(dot + 1), StringComparison.Ordinal)
            )
                return true;
        }
        return false;
    }

    /// <summary>Whether a method ID may match a requested substring.</summary>
    public bool Matches(string names)
    {
        ArgumentNullException.ThrowIfNull(names);
        foreach (string fragment in fragments)
        {
            if (names.Contains(fragment, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
