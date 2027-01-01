using Darkraise.Documents;
using Darkraise.Documents.Epub;

namespace Darkraise.Proofreading;

/// <summary>Finds errors in the documents of an EPUB book, and writes a copy of the book without those that the caller accepts.</summary>
public sealed class EpubProofreader
{
    private readonly Proofreader _proofreader;

    /// <summary>A proofreader for books.</summary>
    /// <param name="proofreader">Checks the passages of a book.</param>
    public EpubProofreader(Proofreader proofreader)
    {
        ArgumentNullException.ThrowIfNull(proofreader);
        _proofreader = proofreader;
    }

    /// <summary>
    /// Checks the text of all documents that are read in turn or that a link leads to. Passages in another language than most of
    /// the book are left out, because a check knows one language. An issue that takes in a picture, a formula or code is left
    /// out too.
    /// </summary>
    /// <param name="epubPath">The book.</param>
    /// <param name="progress">Gets the number of passages that are done; null for none.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>The issues. A document that cannot be read is one of the problems of the report.</returns>
    /// <exception cref="IOException">The file is missing or cannot be read.</exception>
    /// <exception cref="EpubException">The file is no EPUB book, is damaged or protected.</exception>
    public async Task<EpubProofreadingReport> CheckAsync(
        string epubPath,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(epubPath);
        List<string> problems = [];
        BookPassage[] passages = await Task.Run(() => Read(epubPath, problems, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<CheckedPassage> results = await _proofreader
            .CheckAsync([.. passages.Select(passage => passage.Text)], progress, cancellationToken)
            .ConfigureAwait(false);

        List<EpubIssue> issues = [];
        foreach ((BookPassage passage, CheckedPassage result) in passages.Zip(results))
            issues.AddRange(
                result
                    .Issues.Where(issue => !TakesInObject(passage.Text, issue))
                    .Select(issue => new EpubIssue(passage.Document, passage.Index, passage.Text, issue))
            );
        foreach (
            var failures in passages
                .Zip(results)
                .Where(one => one.Second.Error is not null)
                .GroupBy(one => one.Second.Error!, StringComparer.Ordinal)
        )
        {
            BookPassage first = failures.First().First;
            problems.Add(
                $"Passages that were not checked, or only in part: {failures.Count()}, the first is number {first.Index} of {first.Document}. {failures.Key}"
            );
        }

        return new EpubProofreadingReport(issues, passages.Length, problems);
    }

    /// <summary>
    /// Writes a copy of the book with the accepted issues applied; everything else is copied byte for byte inside its entry.
    /// An issue without a replacement changes nothing.
    /// </summary>
    /// <param name="epubPath">The book that was checked, which stays as it is.</param>
    /// <param name="targetPath">The file to write, which must not exist.</param>
    /// <param name="accepted">Issues of a report of this book, in any order. Their replacements may be other ones.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>A failure, without a file, when the book is protected or not the one that the issues are of.</returns>
    /// <exception cref="ArgumentException">Two issues overlap, which those of one report never do, or lie outside of their text.</exception>
    /// <exception cref="IOException">The book is missing, or there is a file at the target.</exception>
    /// <exception cref="EpubException">The file is no EPUB book, or is damaged.</exception>
    /// <exception cref="InvalidDataException">The book is damaged or over a limit of <see cref="EpubPackageProbeOptions"/>.</exception>
    public static Task<OperationResult> ApplyAsync(
        string epubPath,
        string targetPath,
        IReadOnlyList<EpubIssue> accepted,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(epubPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ArgumentNullException.ThrowIfNull(accepted);
        return Task.Run<OperationResult>(
            async () =>
            {
                OperationResult<Dictionary<string, byte[]>> documents = Edit(epubPath, accepted, cancellationToken);
                return documents.Success
                    ? await new EpubPackageEditor()
                        .ReplaceDocumentsAsync(epubPath, targetPath, documents.Data!, cancellationToken)
                        .ConfigureAwait(false)
                    : documents;
            },
            cancellationToken
        );
    }

    private static BookPassage[] Read(string epubPath, List<string> problems, CancellationToken cancellationToken)
    {
        using EpubPackage package = EpubPackage.Open(epubPath);
        string? usual = package.Languages.Count > 0 ? package.Languages[0] : null;
        List<(BookPassage Passage, string Language)> all = [];
        foreach (
            EpubPackageItem item in package
                .Spine.Where(item => item is { MediaType: "application/xhtml+xml", IsRemote: false, IsMissing: false })
                .DistinctBy(item => item.AbsolutePath, StringComparer.Ordinal)
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                all.AddRange(
                    ReadDocument(package, item.AbsolutePath)
                        .Passages.Select(
                            (passage, i) =>
                                (
                                    new BookPassage(item.AbsolutePath, i, passage.Text),
                                    PrimaryLanguage(passage.Language ?? usual ?? "")
                                )
                        )
                );
            }
            catch (EpubParseException exception)
            {
                problems.Add($"The document {item.AbsolutePath} was not checked. {exception.Message}");
            }
        }

        string main = all.Where(one => one.Language.Length > 0)
            .GroupBy(one => one.Language, one => (long)one.Passage.Text.Length, StringComparer.Ordinal)
            .MaxBy(lengths => lengths.Sum())
            ?.Key
            ?? "";
        BookPassage[] passages =
        [
            .. all.Where(one => one.Language.Length == 0 || one.Language == main).Select(one => one.Passage),
        ];
        if (passages.Length < all.Count)
            problems.Add(
                $"Passages that were not checked because their language is not '{main}', that of most of the book: {all.Count - passages.Length}."
            );
        return passages;
    }

    private static OperationResult<Dictionary<string, byte[]>> Edit(
        string epubPath,
        IReadOnlyList<EpubIssue> accepted,
        CancellationToken cancellationToken
    )
    {
        Dictionary<string, byte[]> documents = new(StringComparer.Ordinal);
        try
        {
            using EpubPackage package = EpubPackage.Open(epubPath);
            foreach (
                IGrouping<string, EpubIssue> issues in accepted
                    .Where(one => one.Issue.Replacement is not null)
                    .GroupBy(one => one.Document, StringComparer.Ordinal)
            )
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (
                    !package.Manifest.Any(item =>
                        item is { IsRemote: false, IsMissing: false } && item.AbsolutePath == issues.Key
                    )
                )
                    return OperationResult.Fail<Dictionary<string, byte[]>>($"The book has no document '{issues.Key}'.");
                EpubTextMap map = ReadDocument(package, issues.Key);
                if (issues.FirstOrDefault(one => !IsPassageOf(one, map)) is { } wrong)
                    return OperationResult.Fail<Dictionary<string, byte[]>>(
                        $"Passage {wrong.Passage} of '{issues.Key}' is not the one that was checked, so the book is another one."
                    );
                documents.Add(
                    EscapePath(issues.Key),
                    map.Apply([
                        .. issues.Select(one => new EpubTextEdit(
                            one.Passage,
                            one.Issue.Start,
                            one.Issue.Length,
                            one.Issue.Replacement!
                        )),
                    ])
                );
            }
        }
        catch (EpubProtectedException exception)
        {
            return OperationResult.Fail<Dictionary<string, byte[]>>($"The book is protected by {exception.Scheme}.");
        }

        return OperationResult.Ok(documents);
    }

    private static EpubTextMap ReadDocument(IBook package, string path) => EpubTextMap.Read(package.ReadResource(path));

    private static bool IsPassageOf(EpubIssue issue, EpubTextMap map) =>
        issue.Passage >= 0 && issue.Passage < map.Passages.Count && map.Passages[issue.Passage].Text == issue.Text;

    // The path of an item is decoded, and the editor takes one that is not.
    private static string EscapePath(string path) => Uri.EscapeDataString(path).Replace("%2F", "/", StringComparison.Ordinal);

    private static string PrimaryLanguage(string language) => language.Split('-')[0].Trim().ToLowerInvariant();

    private static bool TakesInObject(string text, TextIssue issue) =>
        text.AsSpan(issue.Start, issue.Length).Contains(EpubPassage.Object)
        || issue.Replacement?.Contains(EpubPassage.Object) == true;

    private readonly record struct BookPassage(string Document, int Index, string Text);
}
