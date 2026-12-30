namespace Darkraise.Documents.Epub.Validation;

/// <summary>How bad a finding is.</summary>
public enum EpubSeverity
{
    /// <summary>Something to know: old or unusual, and allowed.</summary>
    Usage,

    /// <summary>Something that may show the book in another way than it was meant.</summary>
    Warning,

    /// <summary>The book breaks a rule of the specification.</summary>
    Error,

    /// <summary>The book, or the file, cannot be read any further.</summary>
    Fatal,
}

/// <summary>Something that is wrong with a book.</summary>
/// <param name="Id">The identifier that epubcheck gives the same finding, such as <c>RSC-007</c>.</param>
/// <param name="Severity">How bad it is.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Path">The file it is in, as a path inside the book; empty for the book as a whole.</param>
/// <param name="Line">The line, from 1; 0 when it is not known.</param>
/// <param name="Column">The column, from 1; 0 when it is not known.</param>
public sealed record EpubFinding(string Id, EpubSeverity Severity, string Message, string Path, int Line = 0, int Column = 0)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Severity} {Id} {Path}{(Line > 0 ? $"({Line},{Column})" : "")}: {Message}";
}

/// <summary>What the check of a book found.</summary>
public sealed class EpubValidationReport
{
    internal EpubValidationReport(IReadOnlyList<EpubFinding> findings, bool isComplete)
    {
        Findings = findings;
        IsComplete = isComplete;
    }

    /// <summary>All findings, in the order they were made.</summary>
    public IReadOnlyList<EpubFinding> Findings { get; }

    /// <summary>Whether all was looked at and nothing breaks a rule; there may be warnings.</summary>
    public bool IsValid => IsComplete && Findings.All(finding => finding.Severity < EpubSeverity.Error);

    /// <summary>Whether all was looked at, and not the check ended at <see cref="EpubValidationOptions.MaxFindings"/>.</summary>
    public bool IsComplete { get; }
}

/// <summary>How a book is checked.</summary>
public sealed record EpubValidationOptions
{
    /// <summary>The limits of the archive.</summary>
    public EpubPackageOptions Package { get; init; } = new();

    /// <summary>The check ends when there are so many findings.</summary>
    public int MaxFindings { get; init; } = 10_000;
}
