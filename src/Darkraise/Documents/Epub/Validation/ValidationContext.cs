using System.Xml;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>Where the rules put what they find.</summary>
internal sealed class ValidationContext(EpubValidationOptions options, CancellationToken cancellationToken)
{
    // A data: URL may be as long as a picture.
    private const int MaxMessage = 300;

    private readonly List<EpubFinding> _findings = [];

    internal EpubValidationOptions Options => options;

    internal CancellationToken CancellationToken => cancellationToken;

    internal IReadOnlyList<EpubFinding> Findings => _findings;

    internal bool IsEpub2 { get; set; }

    /// <summary>Whether one file is checked on its own, and nothing is known of what it links to.</summary>
    internal bool IsAlone { get; init; }

    internal void Usage(string id, string path, XObject? at, string message) => Add(EpubSeverity.Usage, id, path, at, message);

    internal void Warn(string id, string path, XObject? at, string message) => Add(EpubSeverity.Warning, id, path, at, message);

    internal void Error(string id, string path, XObject? at, string message) => Add(EpubSeverity.Error, id, path, at, message);

    internal void Fatal(string id, string path, XObject? at, string message) => Add(EpubSeverity.Fatal, id, path, at, message);

    /// <summary>Something that the schema of a file does not allow.</summary>
    internal void Schema(string path, XObject? at, string message) => Add(EpubSeverity.Error, "RSC-005", path, at, message);

    internal void Add(EpubSeverity severity, string id, string path, XObject? at, string message)
    {
        IXmlLineInfo? place = at;
        if (at is XAttribute { Parent: { } parent } && place?.HasLineInfo() != true)
            place = parent;
        Add(
            new EpubFinding(
                id,
                severity,
                message,
                path,
                place?.HasLineInfo() == true ? place.LineNumber : 0,
                place?.HasLineInfo() == true ? place.LinePosition : 0
            )
        );
    }

    internal void Add(EpubFinding finding)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _findings.Add(
            finding.Message.Length > MaxMessage ? finding with { Message = finding.Message[..MaxMessage] + "…" } : finding
        );
        if (_findings.Count >= options.MaxFindings)
            throw new TooManyFindingsException();
    }

    /// <summary>Adds the last finding, for which there is always room.</summary>
    internal void TryAdd(EpubFinding finding) => _findings.Add(finding);
}

/// <summary>Ends a check; never leaves the validator.</summary>
internal sealed class TooManyFindingsException : Exception;
