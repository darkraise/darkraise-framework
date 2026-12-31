using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Darkraise.Ocr;
using Darkraise.Ocr.Network;
using Darkraise.Ocr.Recognition;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Ocr;

/// <summary>The lines of <c>tools/conformance/ocr_generate.py</c> say here what Tesseract reads in them, and the pages nearly their text.</summary>
[Trait("Category", "Conformance")]
public sealed class OcrConformanceTests
{
    private const string Asset = "conformance.ocr";
    private const string Archive = "cases/ocr.zip";

    // The share of characters that may be wrong, in percent: what it was on Linux, and a little more.
    private static readonly Dictionary<string, double> s_mostWrong = new()
    {
        ["ara-columns.png"] = 1.5,
        ["ara-table.png"] = 10.3,
        ["eng-columns-skew.png"] = 0.3,
        ["eng-columns.png"] = 0.3,
        ["eng-dark.png"] = 0.3,
        ["eng-listing-down.png"] = 0.3,
        ["eng-plain-noise.png"] = 0.5,
        ["eng-table.png"] = 0.3,
        ["jpn-columns.png"] = 0.5,
        ["jpn-plain.png"] = 0.6,
        ["vie-columns-shade.png"] = 1.7,
        ["vie-dark.png"] = 0.3,
        ["vie-plain-side.png"] = 0.3,
    };

    [Theory]
    [InlineData("eng", 103)]
    [InlineData("vie", 60)]
    [InlineData("jpn", 15)]
    [InlineData("ara", 10)]
    public void Lines_say_what_Tesseract_reads(string language, int count)
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        var reader = new LineReader(Unpack(archive, $"models/{language}.traineddata"));
        var wrong = new List<string>();
        int found = 0;
        foreach (JsonProperty one in Cases(archive).GetProperty("lines").EnumerateObject())
        {
            if (!one.Name.StartsWith(language, StringComparison.Ordinal))
                continue;
            found++;
            IReadOnlyList<ReadWord> words = reader.Read(ReadLine(Unpack(archive, $"lines/{one.Name}")), default);
            string[] expected = [.. one.Value.EnumerateArray().Select(word => word.GetString()!)];
            // The third field is how sure the word is.
            (string Word, double Certainty)[] mine = [.. words.Select(word => Split(Write(reader, word)))],
                theirs = [.. expected.Select(Split)];
            if (!mine.Select(word => word.Word).SequenceEqual(theirs.Select(word => word.Word)))
                wrong.Add($"{one.Name}: {string.Join('|', mine)}\n  and not {string.Join('|', theirs)}");
            else if (mine.Zip(theirs).Any(pair => Math.Abs(pair.First.Certainty - pair.Second.Certainty) > 0.001))
                wrong.Add($"{one.Name}: is not as sure of its words");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Equal(count, found);
    }

    [Fact]
    public void Pages_say_what_they_were_made_from()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        var shares = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (
            IGrouping<string, JsonProperty> language in Cases(archive)
                .GetProperty("pages")
                .EnumerateObject()
                .GroupBy(page => page.Name[..3])
        )
        {
            TextRecognizer recognizer = TextRecognizer.Create(Unpack(archive, $"models/{language.Key}.traineddata"));
            foreach (JsonProperty page in language)
            {
                using PixelBuffer picture = codecs.DecodeToBuffer(
                    ByteSource.FromMemory(Unpack(archive, $"pages/{page.Name}")),
                    target: PixelFormat.Bgra8
                );
                bool hasSpaces = language.Key != "jpn";
                string expected = Normalize(
                        string.Join(' ', page.Value.EnumerateArray().Select(part => part.GetString())),
                        hasSpaces
                    ),
                    text = Normalize(recognizer.Read(picture).Text, hasSpaces);
                shares[page.Name] = 100.0 * Distance(expected, text) / expected.Length;
            }
        }

        string all = string.Join(
            '\n',
            shares.Select(share => string.Create(CultureInfo.InvariantCulture, $"[\"{share.Key}\"] = {share.Value:F2},"))
        );
        Assert.Equal(s_mostWrong.Keys.Order(StringComparer.Ordinal), shares.Keys);
        Assert.True(shares.All(share => share.Value <= s_mostWrong[share.Key]), all);
    }

    private static string Write(LineReader reader, ReadWord word)
    {
        string text = string.Concat(word.Characters.Select(character => reader.Characters[character.Id].Text));
        IEnumerable<string> places = word.Characters.Select(character =>
            $"{(int)MathF.Floor(character.Left)}-{(int)MathF.Ceiling(character.Right)}"
        );
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(word.IsAfterSpace ? 1 : 0)} {(int)word.Origin} {word.Certainty:R} {text} {string.Join(' ', places)}"
        );
    }

    private static (string Word, double Certainty) Split(string word)
    {
        string[] fields = word.Split(' ');
        return (string.Join(' ', fields.Where((_, i) => i != 2)), double.Parse(fields[2], CultureInfo.InvariantCulture));
    }

    // P5, the size, 255 and the pixels.
    private static LineImage ReadLine(byte[] file)
    {
        int at = 3;
        (int width, int height, _) = (Next(), Next(), Next());
        return new LineImage(width, height, file[at..(at + width * height)]);

        int Next()
        {
            int start = at;
            while (file[at++] > ' ') { }
            return int.Parse(file.AsSpan(start, at - 1 - start), CultureInfo.InvariantCulture);
        }
    }

    private static string Normalize(string text, bool hasSpaces) =>
        string.Join(
            hasSpaces ? " " : "",
            text.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        );

    private static int Distance(string a, string b)
    {
        int[] row = [.. Enumerable.Range(0, b.Length + 1)];
        for (int i = 0; i < a.Length; i++)
        {
            int before = row[0];
            row[0] = i + 1;
            for (int j = 0; j < b.Length; j++)
                (before, row[j + 1]) = (row[j + 1], Math.Min(Math.Min(row[j + 1], row[j]) + 1, before + (a[i] == b[j] ? 0 : 1)));
        }

        return row[^1];
    }

    private static JsonElement Cases(ZipArchive archive) => JsonDocument.Parse(Unpack(archive, "cases.json")).RootElement;

    private static byte[] Unpack(ZipArchive archive, string name)
    {
        using Stream entry = archive.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        entry.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static string PathOf(string relative) => VerificationAssets.Path($"conformance/ocr/{relative}");
}
