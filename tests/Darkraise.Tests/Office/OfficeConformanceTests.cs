using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Darkraise.Documents.Office;
using Darkraise.Documents.Office.Presentation;
using Darkraise.Documents.Office.Spreadsheet;
using Darkraise.Documents.Office.Word;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Office;

/// <summary>
/// The sample files of <c>tools/conformance/office_generate.py</c> say here what python-docx, openpyxl, LibreOffice and
/// python-pptx read in them, a saved copy says the same again, and numbers look in their formats as Excel shows them.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class OfficeConformanceTests
{
    private const string Asset = "conformance.office";
    private const string Archive = "cases/office.zip";

    // Encrypted; the texts of a sheet are missing or damaged.
    private static readonly Dictionary<string, Type> s_refused = new()
    {
        ["calamine/password_protected.xlsx"] = typeof(UnsupportedFormatException),
        ["calamine/invalid_relationship_errors.xlsx"] = typeof(MalformedFileException),
    };

    private static readonly Lazy<JsonElement> s_cases = new(() => JsonDocument.Parse(Unpack("cases.json")).RootElement);

    [Theory]
    [InlineData(".docx", 55)]
    [InlineData(".xlsx", 95)]
    [InlineData(".xlsm", 1)]
    [InlineData(".pptx", 45)]
    public void Files_say_what_other_programs_read(string extension, int atLeast)
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        var wrong = new List<string>();
        int count = 0;
        foreach (JsonProperty one in s_cases.Value.GetProperty("files").EnumerateObject())
        {
            if (!one.Name.EndsWith(extension, StringComparison.Ordinal))
                continue;
            count++;
            byte[] file = Unpack($"files/{one.Name}");
            void Say(string text) => wrong.Add($"{one.Name}: {text}");
            if (s_refused.TryGetValue(one.Name, out Type? failure))
            {
                Assert.Throws(failure, () => Check(extension, file, one.Value, Say));
                continue;
            }

            Check(extension, file, one.Value, Say);
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} differences\n{string.Join('\n', wrong.Take(100))}");
        Assert.True(count >= atLeast, $"Only {count} files.");
    }

    [Fact]
    public void Numbers_look_as_in_Excel()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        var wrong = new List<string>();
        int count = 0;
        foreach (JsonElement one in s_cases.Value.GetProperty("numbers").EnumerateArray())
        {
            count++;
            NumberFormat format = NumberFormat.Parse(one[0].GetString()!);
            string shown =
                one[1].ValueKind is JsonValueKind.String ? format.Format(one[1].GetString()!) : format.Format(one[1].GetDouble());
            if (shown != one[2].GetString())
                wrong.Add($"[{one[0]}] {one[1]}: [{shown}] and not [{one[2]}]");
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of {count}\n{string.Join('\n', wrong.Take(100))}");
        Assert.True(count > 2400, $"Only {count} numbers.");
    }

    private static void Check(string extension, byte[] file, JsonElement expected, Action<string> say)
    {
        bool isKnown = expected.ValueKind is not JsonValueKind.Null;
        IByteSource source = ByteSource.FromMemory(file);
        using var copy = new MemoryStream();
        string first,
            again;
        if (extension == ".docx")
        {
            using WordDocument document = WordDocument.Open(source);
            if (isKnown)
                CompareLines(expected, Lines(document.Blocks, ""), say);
            document.Save(copy);
            using WordDocument saved = WordDocument.Open(ByteSource.FromMemory(copy.ToArray()));
            (first, again) = (document.GetText().TrimEnd('\n'), saved.GetText().TrimEnd('\n'));
        }
        else if (extension == ".pptx")
        {
            using SlideShow show = SlideShow.Open(source);
            if (isKnown)
                CompareSlides(expected, show, say);
            show.Save(copy);
            using SlideShow saved = SlideShow.Open(ByteSource.FromMemory(copy.ToArray()));
            (first, again) = (show.GetText(), saved.GetText());
        }
        else
        {
            using Workbook workbook = Workbook.Open(source);
            if (isKnown)
                CompareCells(expected, workbook, say);
            workbook.Save(copy);
            using Workbook saved = Workbook.Open(ByteSource.FromMemory(copy.ToArray()));
            (first, again) = (TextOf(workbook), TextOf(saved));
        }

        if (first != again)
            say("the saved copy has another text");
    }

    private static string TextOf(Workbook workbook) =>
        string.Join('\f', workbook.Sheets.Select(sheet => sheet.Name + "\n" + sheet.GetText()));

    private static IEnumerable<string> Lines(IList<WordBlock> blocks, string indent)
    {
        foreach (WordBlock block in blocks)
        {
            if (block is WordParagraph paragraph)
            {
                yield return $"{indent}P|{paragraph.Style}|{paragraph.Text}";
                continue;
            }

            foreach (WordRow row in ((WordTable)block).Rows)
            {
                yield return indent + "R";
                foreach (WordCell cell in row.Cells)
                {
                    yield return $"{indent}C {cell.ColumnSpan}x{cell.RowSpan}";
                    foreach (string line in Lines(cell.Blocks, indent + " "))
                        yield return line;
                }
            }
        }
    }

    private static void CompareLines(JsonElement expected, IEnumerable<string> lines, Action<string> say)
    {
        string[] wanted = expected.Deserialize<string[]>()!,
            found = [.. lines];
        for (int i = 0; i < Math.Max(wanted.Length, found.Length); i++)
        {
            string? want = i < wanted.Length ? wanted[i] : null,
                have = i < found.Length ? found[i] : null;
            if (want == have)
                continue;
            say($"line {i} is [{have}] and not [{want}]");
            return;
        }
    }

    private static void CompareCells(JsonElement expected, Workbook workbook, Action<string> say)
    {
        foreach (JsonProperty one in expected.EnumerateObject())
        {
            Worksheet? sheet = workbook.Sheets.FirstOrDefault(sheet => sheet.Name == one.Name);
            if (sheet is null)
            {
                say($"no sheet {one.Name}");
                continue;
            }

            Dictionary<string, SheetCell> cells = sheet
                .ReadRows()
                .SelectMany(row => row.Cells)
                .ToDictionary(cell => cell.Address.ToString());
            foreach (JsonProperty cell in one.Value.EnumerateObject())
            {
                if (!cells.TryGetValue(cell.Name, out SheetCell? found))
                {
                    if (cell.Value[0].ValueKind is not JsonValueKind.String || cell.Value[0].GetString() != "")
                        say($"no cell {cell.Name}");
                    continue;
                }

                string? fault = FaultOf(cell.Value, found);
                if (fault is not null)
                    say($"{one.Name}!{cell.Name}: {fault}");
            }
        }
    }

    private static string? FaultOf(JsonElement expected, SheetCell cell)
    {
        JsonElement value = expected[0];
        bool isSame = value.ValueKind switch
        {
            JsonValueKind.Null => expected[4].GetBoolean() ? cell.Value is double : cell.Value is null or "",
            JsonValueKind.True or JsonValueKind.False => cell.Value is bool flag && flag == value.GetBoolean(),
            JsonValueKind.Number => cell.Value is double number
                && Math.Abs(number - value.GetDouble()) <= Math.Abs(number) * 1e-12,
            _ => (cell.Value as string ?? cell.Value?.ToString())?.ReplaceLineEndings("\n")
                == value.GetString()!.ReplaceLineEndings("\n"),
        };
        if (!isSame)
            return $"[{cell.Value}] and not {value}";
        if (cell.Format != expected[1].GetString())
            return $"format [{cell.Format}] and not {expected[1]}";
        if (WithoutSpace(cell.Formula) != WithoutSpace(expected[2].GetString()))
            return $"formula [{cell.Formula}] and not {expected[2]}";
        if (expected[3].GetString() is { } shown && WithoutSpace(cell.Text) != WithoutSpace(shown))
            return $"shown as [{cell.Text}] and not [{shown}], {cell.Value} in {cell.Format}";
        return null;
    }

    private static string WithoutSpace(string? text) => string.Concat((text ?? "").Where(letter => !char.IsWhiteSpace(letter)));

    private static void CompareSlides(JsonElement expected, SlideShow show, Action<string> say)
    {
        if (show.Slides.Count != expected.GetArrayLength())
        {
            say($"{show.Slides.Count} slides and not {expected.GetArrayLength()}");
            return;
        }

        for (int i = 0; i < show.Slides.Count; i++)
        {
            Slide slide = show.Slides[i];
            JsonElement wanted = expected[i];
            var left = new List<SlideShape>(slide.Shapes);
            foreach (JsonElement one in wanted.GetProperty("shapes").EnumerateArray())
            {
                string kind = one[0].GetString()!,
                    name = one[1].GetString()!;
                SlideShape? shape = left.Find(shape => shape.Name == name && KindOf(shape) == kind);
                if (shape is null)
                {
                    say($"slide {i + 1} has no {kind} {name}");
                    continue;
                }

                left.Remove(shape);
                string content = ContentOf(one),
                    found = ContentOf(shape);
                if (content != found)
                    say($"slide {i + 1}, {name}: [{found}] and not [{content}]");
                if (one[2].ValueKind is not JsonValueKind.Null && kind != "table" && !IsAt(shape.Box, one[2]))
                    say($"slide {i + 1}, {name} is at {shape.Box} and not {one[2]}");
            }

            string notes = string.Join('\n', slide.Notes.Select(one => one.Text).Where(text => text.Length > 0)),
                wantedNotes = string.Join('\n', wanted.GetProperty("notes").EnumerateArray().Select(one => one.GetString()));
            if (notes != wantedNotes)
                say($"slide {i + 1} has the notes [{notes}] and not [{wantedNotes}]");
        }
    }

    private static string KindOf(SlideShape shape) =>
        shape switch
        {
            SlideText => "text",
            SlideTable => "table",
            _ => "picture",
        };

    private static bool IsAt(SlideBox box, JsonElement place) =>
        Math.Abs(box.Left - place[0].GetDouble()) < 0.11
        && Math.Abs(box.Top - place[1].GetDouble()) < 0.11
        && Math.Abs(box.Width - place[2].GetDouble()) < 0.11
        && Math.Abs(box.Height - place[3].GetDouble()) < 0.11;

    private static string ContentOf(SlideShape shape) =>
        shape switch
        {
            SlideText text => ContentOf(text.Paragraphs),
            SlideTable table => string.Join(
                '|',
                table.Rows.Select(row => string.Join('&', row.Select(cell => ContentOf(cell.Paragraphs))))
            ),
            SlidePicture picture => picture.ReadBytes().Length.ToString(CultureInfo.InvariantCulture),
            _ => "",
        };

    // An empty cell has an empty paragraph there and none here.
    private static string ContentOf(IList<SlideParagraph> paragraphs) =>
        paragraphs.Count == 0 ? "0" : string.Join('/', paragraphs.Select(one => one.Level + WithoutSpace(one.Text)));

    private static string ContentOf(JsonElement shape) =>
        shape[0].GetString() switch
        {
            "text" => Paragraphs(shape[3]),
            "table" => string.Join(
                '|',
                shape[3].EnumerateArray().Select(row => string.Join('&', row.EnumerateArray().Select(Paragraphs)))
            ),
            _ => shape[3].ToString(),
        };

    private static string Paragraphs(JsonElement paragraphs) =>
        string.Join('/', paragraphs.EnumerateArray().Select(one => one[0] + WithoutSpace(one[1].GetString())));

    private static byte[] Unpack(string name)
    {
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        using Stream file = archive.GetEntry(name)!.Open();
        using var content = new MemoryStream();
        file.CopyTo(content);
        return content.ToArray();
    }

    private static string PathOf(string path) => VerificationAssets.Path($"conformance/office/{path}");
}
