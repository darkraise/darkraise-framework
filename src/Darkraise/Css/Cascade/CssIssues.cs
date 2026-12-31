namespace Darkraise.Css.Cascade;

/// <summary>D4's two report severities: what a page will not show as Chrome would, and what has no visible effect.</summary>
internal enum CssIssueSeverity : byte
{
    NotShown,
    Ignored,
}

internal enum CssIssueKind : byte
{
    // A property outside the subset.
    UnknownProperty,

    // A value the grammar refuses: outside the subset or invalid.
    UnsupportedValue,

    // A D4 Ignored property (touch-action, …).
    IgnoredProperty,

    // A vendor-prefixed name Chrome ignores, beside the supported property it is a form of.
    VendorPrefixed,

    // An at-rule outside the subset; its rules are dropped.
    UnsupportedAtRule,

    // @page, @charset, @media print: read and without effect on screen.
    IgnoredAtRule,

    // A style rule whose selector does not parse, or uses ::first-line, ::first-letter or a ::-webkit- name.
    UnsupportedSelector,

    // A style sheet cap (CssLimits) was reached.
    SheetLimit,

    // An @import or <link> that is refused, missing, cyclic or too deep.
    SheetNotLoaded,

    // The computed styles took all the memory they may: the elements after are not shown.
    StyleSize,

    // var() substitution failed: a cycle, a missing variable without fallback, or past the size or depth cap.
    InvalidVariable,
}

/// <summary>Where an issue was first seen: the sheet's file (null for a <c>style</c> element or attribute) and position.</summary>
internal readonly record struct CssIssueLocation(string? Source, int Line, int Column);

/// <summary>One report item: an issue, how often it was seen and where first.</summary>
internal sealed class CssIssue(CssIssueSeverity severity, CssIssueKind kind, string subject, CssIssueLocation location)
{
    internal CssIssueSeverity Severity { get; } = severity;

    internal CssIssueKind Kind { get; } = kind;

    // The property, at-rule, selector or file the issue is about.
    internal string Subject { get; } = subject;

    internal CssIssueLocation FirstLocation { get; } = location;

    internal int Count { get; set; } = 1;

    public override string ToString() =>
        $"{Severity} {Kind} {Subject} x{Count} at {FirstLocation.Source ?? "<style>"}:{FirstLocation.Line}:{FirstLocation.Column}";
}

/// <summary>
/// Issues deduplicated by kind and subject, in the order first seen; past <see cref="MaxDistinct"/> different ones, which
/// a script writing styles can make without end, new ones are dropped.
/// </summary>
internal sealed class CssIssueLog
{
    internal const int MaxDistinct = 4096;

    private readonly Dictionary<(CssIssueKind, string), CssIssue> _byKey = [];
    private readonly List<CssIssue> _items = [];

    internal IReadOnlyList<CssIssue> Items => _items;

    // Another after each change.
    internal int Version { get; private set; }

    // Those of both, one that both have with what they counted together.
    internal static IReadOnlyList<CssIssue> Join(CssIssueLog first, CssIssueLog second)
    {
        if (second._items.Count == 0)
            return [.. first._items];
        var all = new CssIssueLog();
        foreach (CssIssue issue in first._items.Concat(second._items))
        {
            all.Add(issue.Kind, issue.Subject, issue.FirstLocation);
            if (all._byKey.TryGetValue((issue.Kind, issue.Subject), out CssIssue? known))
                known.Count += issue.Count - 1;
        }
        return all._items;
    }

    internal void Add(CssIssueKind kind, string subject, CssIssueLocation location)
    {
        Version++;
        if (_byKey.TryGetValue((kind, subject), out CssIssue? known))
        {
            known.Count++;
            return;
        }
        if (_items.Count >= MaxDistinct)
            return;
        var issue = new CssIssue(SeverityOf(kind), kind, subject, location);
        _byKey.Add((kind, subject), issue);
        _items.Add(issue);
    }

    // An issue found while computing styles, which a restyle meets again: counted once.
    internal void AddOnce(CssIssueKind kind, string subject, CssIssueLocation location)
    {
        if (!_byKey.ContainsKey((kind, subject)))
            Add(kind, subject, location);
    }

    internal void Clear()
    {
        Version++;
        _byKey.Clear();
        _items.Clear();
    }

    private static CssIssueSeverity SeverityOf(CssIssueKind kind) =>
        kind is CssIssueKind.IgnoredProperty or CssIssueKind.VendorPrefixed or CssIssueKind.IgnoredAtRule
            ? CssIssueSeverity.Ignored
            : CssIssueSeverity.NotShown;
}
