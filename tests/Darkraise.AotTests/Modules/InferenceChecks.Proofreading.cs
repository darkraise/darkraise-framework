using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Inference;
using Darkraise.Inference.NGrams;
using Darkraise.Llm;
using Darkraise.Proofreading;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterProofreading(List<Check> checks)
    {
        checks.Add(new("Proofreading", "a book is checked by three models and corrected", CorrectBook));
    }

    private static void CorrectBook(CheckContext context)
    {
        const string chapter = """
            <html xmlns="http://www.w3.org/1999/xhtml"><head><title>T</title></head>
            <body><p>Сегодня в городе идёт дождь. Дети стр<i>оит</i> дом из&#32;песка.</p><p>Бабушка печёт пироги с щфхгом и яблоками.</p></body></html>
            """;
        string folder = context.CreateTempDirectory(),
            book = context.WriteFile(folder, "book.epub", WriteBook(chapter)),
            target = Path.Combine(folder, "corrected.epub");
        NgramModelBuilder builder = new(
            new NgramOptions
            {
                Order = 5,
                Unit = NgramUnit.Character,
                AllowFallbackDiscounts = true,
            }
        );
        builder.Add("Сегодня в городе идёт дождь. Дети строят дом из песка.").Add("Бабушка печёт пироги с грибами и яблоками.");
        OperationResult<NgramModel> characters = builder.Build();
        context.Require(characters.Success, $"the model failed: {characters.Message}");
        using NgramModel model = characters.Data!;
        using GrammarTagger tagger = GrammarTagger.Load(WriteModel(context, "gector"), options => options.Threads = 2);
        using CorrectingClient client = new();
        EpubProofreader proofreader = new(
            new Proofreader([new GrammarCheck(tagger), new ChatCheck(client), new UnlikelyTextCheck(model, 0.07)])
        );

        EpubProofreadingReport report = proofreader.CheckAsync(book).GetAwaiter().GetResult();
        string found = string.Join(
            '|',
            report.Issues.Select(one =>
                $"{one.Passage} {one.Issue.Start} {one.Issue.Original}>{one.Issue.Replacement} {one.Issue.Source}"
            )
        );
        context.Require(
            found == "0 34 строит>строят grammar|1 23 щфхгом>грибами chat" && report.Problems.Count == 0,
            $"the issues are {found}, the problems {string.Join(", ", report.Problems)}"
        );
        context.Require(report.Issues[1].Issue.Confidence > 0.5f, $"the confidence is {report.Issues[1].Issue.Confidence}");

        OperationResult result = EpubProofreader.ApplyAsync(book, target, report.Issues).GetAwaiter().GetResult();
        context.Require(result.Success, $"the book was not written: {result.Message}");
        using ZipArchive corrected = ZipFile.OpenRead(target);
        using Stream entry = corrected.GetEntry("ch1.xhtml")!.Open();
        using MemoryStream bytes = new();
        entry.CopyTo(bytes);
        string text = Encoding.UTF8.GetString(bytes.ToArray());
        context.Require(
            text == chapter.Replace("стр<i>оит</i>", "строят<i></i>").Replace("щфхгом", "грибами"),
            $"the chapter is {text}"
        );
        EpubValidationReport validation = EpubValidator.Validate(target);
        context.Require(validation.IsValid, $"the book has faults: {string.Join("; ", validation.Findings)}");
    }

    private static byte[] WriteBook(string chapter)
    {
        using MemoryStream file = new();
        using (ZipArchive archive = new(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("mimetype", "application/epub+zip", CompressionLevel.NoCompression);
            Add(
                "META-INF/container.xml",
                """
                <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles>
                <rootfile full-path="book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>
                """
            );
            Add(
                "book.opf",
                """
                <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id">
                <metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:identifier id="id">urn:uuid:9f1d2c3a-0000-4000-8000-000000000032</dc:identifier>
                <dc:title>T</dc:title><dc:language>ru</dc:language><meta property="dcterms:modified">2026-01-01T00:00:00Z</meta></metadata>
                <manifest><item id="n" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
                <item id="c" href="ch1.xhtml" media-type="application/xhtml+xml"/></manifest><spine><itemref idref="c"/></spine></package>
                """
            );
            Add(
                "nav.xhtml",
                """
                <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><head><title>T</title></head>
                <body><nav epub:type="toc"><ol><li><a href="ch1.xhtml">1</a></li></ol></nav></body></html>
                """
            );
            Add("ch1.xhtml", chapter);

            void Add(string name, string content, CompressionLevel level = CompressionLevel.Optimal)
            {
                using Stream entry = archive.CreateEntry(name, level).Open();
                entry.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return file.ToArray();
    }

    private sealed class CorrectingClient : IChatClient
    {
        public string Provider => "local";

        public string Model => "local";

        public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            ChatUpdates.ReadResponseAsync(StreamAsync(request, cancellationToken), cancellationToken);

        public async IAsyncEnumerable<ChatUpdate> StreamAsync(
            ChatRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default
        )
        {
            await Task.Yield();
            yield return new ChatUpdate
            {
                Response = new ChatResponse
                {
                    Message = ChatMessage.Assistant(request.Messages[0].Text.Replace("щфхгом", "грибами")),
                    FinishReason = ChatFinishReason.Stop,
                },
            };
        }

        public void Dispose() { }
    }
}
