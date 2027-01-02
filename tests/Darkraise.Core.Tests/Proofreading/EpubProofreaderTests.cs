using System.IO.Compression;
using System.Text;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Inference;
using Darkraise.Llm;
using Darkraise.Proofreading;
using Darkraise.Tests.Documents.Epub.Checking;

namespace Darkraise.Tests.Proofreading;

public sealed class EpubProofreaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-proofreading-").FullName;
    private readonly string _target;

    public EpubProofreaderTests() => _target = Path.Combine(_folder, "corrected.epub");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("anthropic")]
    [InlineData("openai-compatible")]
    [InlineData("local")]
    public async Task Fifty_errors_are_found_at_their_places_and_corrected(string provider)
    {
        Assert.Equal(50, PlantedBook.Errors.Count);
        Dictionary<string, string> corrections = PlantedBook.Passages.ToDictionary(one => one.Wrong, one => one.Right);
        using IChatClient client = CorrectingClients.Create(provider, text => corrections[text]);
        EpubProofreader proofreader = Proofreader(new ChatCheck(client));
        string book = Save(PlantedBook.Create());
        byte[] before = File.ReadAllBytes(book);

        EpubProofreadingReport report = await proofreader.CheckAsync(book, cancellationToken: Token);

        Assert.Equal(PlantedBook.Errors, report.Issues.Select(Describe));
        Assert.All(report.Issues, issue => Assert.Equal(("chat", 0.5f), (issue.Issue.Source, issue.Issue.Confidence)));
        Assert.Equal(PlantedBook.Passages.Count, report.PassageCount);
        Assert.Contains("language is not 'ru'", Assert.Single(report.Problems));

        OperationResult result = await EpubProofreader.ApplyAsync(book, _target, report.Issues, Token);

        Assert.True(result.Success, result.Message);
        Assert.Equal(before, File.ReadAllBytes(book));
        byte[] expected = PlantedBook.Create(hasErrors: false).Build().ToArray();
        using ZipArchive corrected = ZipFile.OpenRead(_target),
            source = ZipFile.OpenRead(book),
            right = new(new MemoryStream(expected));
        foreach (string document in new[] { PlantedBook.First, PlantedBook.Second })
            Assert.Equal(PlantedBook.ReadBlocks(Read(right, document)), PlantedBook.ReadBlocks(Read(corrected, document)));
        AssertSameEntries(source, corrected, PlantedBook.First, PlantedBook.Second);
        Assert.Equal(Findings(book), Findings(_target));
        AssertValid(_target);
    }

    [Fact]
    public async Task Without_an_accepted_issue_the_book_is_the_same()
    {
        string book = Save(PlantedBook.Create());
        TextIssue unknown = new(0, 4, "Утро", null, "fake", 1);

        OperationResult result = await EpubProofreader.ApplyAsync(
            book,
            _target,
            [new EpubIssue(PlantedBook.First, 0, "Утро на реке", unknown)],
            Token
        );

        Assert.True(result.Success, result.Message);
        using ZipArchive source = ZipFile.OpenRead(book),
            copy = ZipFile.OpenRead(_target);
        AssertSameEntries(source, copy);
    }

    [Fact]
    public async Task Issues_of_another_book_are_refused()
    {
        string book = Save(Chapter("<p>He go home.</p><p>Nobody knows.</p>"));
        TextIssue issue = FakeCheck.Issue("He go home.", "go", "goes");
        EpubIssue right = new(PlantedBook.First, 0, "He go home.", issue);

        Assert.Contains("no document 'OEBPS/ch9.xhtml'", await Refuse(right with { Document = "OEBPS/ch9.xhtml" }));
        foreach (EpubIssue wrong in new[] { right with { Passage = 1 }, right with { Passage = 2 }, right with { Passage = -1 } })
            Assert.Contains($"Passage {wrong.Passage} of", await Refuse(wrong));
        await Assert.ThrowsAsync<ArgumentException>(() => EpubProofreader.ApplyAsync(book, _target, [right, right], Token));
        await Assert.ThrowsAsync<ArgumentException>(() => Refuse(right with { Issue = issue with { Start = 10 } }));
        Assert.False(File.Exists(_target));

        async Task<string> Refuse(EpubIssue accepted)
        {
            OperationResult result = await EpubProofreader.ApplyAsync(book, _target, [accepted], Token);
            Assert.False(result.Success);
            return result.Message!;
        }
    }

    [Fact]
    public async Task A_protected_book_is_refused_with_a_result()
    {
        const string rights = """
            <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
              <enc:EncryptedData><enc:EncryptionMethod Algorithm="http://www.w3.org/2001/04/xmlenc#aes128-cbc"/>
                <enc:CipherData><enc:CipherReference URI="OEBPS/ch1.xhtml"/></enc:CipherData></enc:EncryptedData>
            </encryption>
            """;
        string book = Save(EpubFixtureBuilder.ValidEpub3().WithEntry("META-INF/encryption.xml", Encoding.UTF8.GetBytes(rights)));

        OperationResult result = await EpubProofreader.ApplyAsync(book, _target, [], Token);

        Assert.False(result.Success);
        Assert.Contains("protected by", result.Message);
        Assert.False(File.Exists(_target));
    }

    [Fact]
    public async Task What_was_not_checked_is_said()
    {
        string book = Save(
            PlantedBook
                .Create()
                .WithEntry(PlantedBook.Second, Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"koi8-r\"?><html/>"))
        );
        FakeCheck check = new("fake", text => new CheckedPassage(
            [],
            text.StartsWith("Утро", StringComparison.Ordinal) ? null : "No."
        ));

        EpubProofreadingReport report = await Proofreader(check).CheckAsync(book, cancellationToken: Token);

        Assert.Equal(6, report.PassageCount);
        Assert.Equal(6, check.Passages.Count);
        Assert.Equal(3, report.Problems.Count);
        Assert.Contains($"{PlantedBook.Second} was not checked. ", report.Problems[0]);
        Assert.Contains("koi8-r", report.Problems[0]);
        Assert.Contains("'ru', that of most of the book: 1.", report.Problems[1]);
        Assert.Contains($": 5, the first is number 1 of {PlantedBook.First}. fake: No.", report.Problems[2]);
    }

    [Theory]
    // The book says one language, and all of its documents another.
    [InlineData("<div lang=\"fr\"><p>Un deux trois</p><p>quatre</p></div>", "Un deux trois|quatre")]
    [InlineData("<div lang=\"EN-gb\"><p>One</p></div><p>two</p><p lang=\"\">3 x</p>", "One|two|3 x")]
    [InlineData("<p>One two three</p><p lang=\"la\">sic</p>", "One two three")]
    public async Task Passages_in_the_language_of_the_book_are_checked(string body, string expected)
    {
        FakeCheck check = new("fake");

        await Proofreader(check).CheckAsync(Save(Chapter(body)), cancellationToken: Token);

        Assert.Equal(expected, string.Join('|', check.Passages));
    }

    [Fact]
    public async Task An_issue_over_something_that_is_no_text_is_left_out()
    {
        string book = Save(Chapter("<p>He <img src=\"a.png\" alt=\"\"/> go home.</p>"));
        const string text = "He \uFFFC go home.";

        EpubProofreadingReport report = await Proofreader(
                new FakeCheck("fake", text => new CheckedPassage([
                    FakeCheck.Issue(text, "\uFFFC go", "goes"),
                    FakeCheck.Issue(text, "home", "\uFFFC"),
                    FakeCheck.Issue(text, "He", "She"),
                ]))
            )
            .CheckAsync(book, cancellationToken: Token);

        EpubIssue issue = Assert.Single(report.Issues);
        Assert.Equal((text, "She"), (issue.Text, issue.Issue.Replacement));
    }

    [Fact]
    public async Task A_document_whose_name_has_a_percent_sign_is_corrected()
    {
        const string name = "OEBPS/a%2541.xhtml";
        string book = Save(
            EpubFixtureBuilder
                .ValidEpub3()
                .WithEntry(name, Document("<p>He go home.</p>"))
                .WithOpf(opf =>
                {
                    opf.Descendants()
                        .Single(element => (string?)element.Attribute("id") == "ch1")
                        .SetAttributeValue("href", "a%2541.xhtml");
                    return opf;
                })
        );
        EpubProofreader proofreader = Proofreader(
            new FakeCheck("fake", text => new CheckedPassage([FakeCheck.Issue(text, "go", "goes")]))
        );

        EpubProofreadingReport report = await proofreader.CheckAsync(book, cancellationToken: Token);
        OperationResult result = await EpubProofreader.ApplyAsync(book, _target, report.Issues, Token);

        Assert.True(result.Success, result.Message);
        using ZipArchive corrected = ZipFile.OpenRead(_target);
        Assert.Contains("<p>He goes home.</p>", Encoding.UTF8.GetString(Read(corrected, name)));
    }

    [Fact]
    [Trait("Category", "ModelFiles")]
    public async Task The_published_model_finds_errors_at_their_places()
    {
        string? models = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(models), "DARKRAISE_INFERENCE_MODELS names no folder of models");
        using GrammarTagger tagger = GrammarTagger.Load(Path.Combine(models, "gector-bert-ru"));
        EpubProofreader proofreader = Proofreader(new GrammarCheck(tagger));
        string book = Save(PlantedBook.Create());

        EpubProofreadingReport report = await proofreader.CheckAsync(book, cancellationToken: Token);

        Assert.All(report.Issues, issue =>
            Assert.Equal(issue.Issue.Original, issue.Text.Substring(issue.Issue.Start, issue.Issue.Length))
        );
        HashSet<string> passages = [.. PlantedBook.Passages.Select(one => one.Wrong)];
        Assert.All(report.Issues, issue => Assert.Contains(issue.Text, passages));
        int found = PlantedBook.Errors.Count(error => report.Issues.Any(issue => Covers(issue, error)));
        int other = report.Issues.Count(issue => !PlantedBook.Errors.Any(error => Covers(issue, error)));
        // The script published with the model makes the same 23 corrections in these sentences, and no other.
        Assert.Equal((23, 0), (found, other));
        Assert.Equal(23, report.Issues.Count);
        Assert.All(report.Issues, issue =>
            Assert.Contains(PlantedBook.Errors, error =>
                Covers(issue, error)
                && Replace(issue.Text, issue.Issue.Start, issue.Issue.Length, issue.Issue.Replacement!)
                    == Replace(issue.Text, error.Start, error.Wrong.Length, error.Right)
            )
        );

        Assert.True((await EpubProofreader.ApplyAsync(book, _target, report.Issues, Token)).Success);
        AssertValid(_target);
        string correct = Save(PlantedBook.Create(hasErrors: false));
        Assert.Empty((await proofreader.CheckAsync(correct, cancellationToken: Token)).Issues);

        static bool Covers(EpubIssue issue, PlantedError error) =>
            (issue.Document, issue.Passage) == (error.Document, error.Passage)
            && issue.Issue.Start <= error.Start + error.Wrong.Length
            && error.Start <= issue.Issue.Start + issue.Issue.Length;

        static string Replace(string text, int start, int length, string right) =>
            string.Concat(text.AsSpan(0, start), right, text.AsSpan(start + length));
    }

    private static EpubProofreader Proofreader(IProofreadingCheck check) => new(new Proofreader([check]));

    private static PlantedError Describe(EpubIssue issue) =>
        new(issue.Document, issue.Passage, issue.Issue.Start, issue.Issue.Original, issue.Issue.Replacement!);

    private static EpubFixtureBuilder Chapter(string body) =>
        EpubFixtureBuilder.ValidEpub3().WithEntry(PlantedBook.First, Document(body));

    private static byte[] Document(string body) =>
        Encoding.UTF8.GetBytes(
            $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>T</title></head><body>{body}</body></html>"
        );

    private string Save(EpubFixtureBuilder book)
    {
        string path = Path.Combine(_folder, "book.epub");
        File.WriteAllBytes(path, book.Build().ToArray());
        return path;
    }

    private static void AssertValid(string path) =>
        Assert.DoesNotContain(EpubValidator.Validate(path).Findings, finding => finding.Severity >= EpubSeverity.Error);

    private static string[] Findings(string path) =>
        [.. EpubValidator.Validate(path).Findings.Select(finding => $"{finding.Severity} {finding.Id} {finding.Path}")];

    private static void AssertSameEntries(ZipArchive expected, ZipArchive actual, params string[] except)
    {
        Assert.Equal(expected.Entries.Select(entry => entry.FullName), actual.Entries.Select(entry => entry.FullName));
        foreach (ZipArchiveEntry entry in expected.Entries.Where(entry => !except.Contains(entry.FullName)))
            Assert.Equal(Read(expected, entry.FullName), Read(actual, entry.FullName));
    }

    private static byte[] Read(ZipArchive archive, string name)
    {
        using Stream stream = archive.GetEntry(name)!.Open();
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
