using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Ocr.Layout;
using Darkraise.Ocr.Network;

namespace Darkraise.Ocr.Recognition;

/// <summary>Reads one picture: turns it upright, finds its lines, and reads each of them.</summary>
internal sealed class PageReader(LineReader[] models, TextRecognizerOptions options, CancellationToken cancellationToken)
{
    // White around a line, as the models are used to.
    private const int LinePadding = 4;

    // Lines that are longer are no text.
    private const int MostHeights = 300;

    // How sure sample lines must be for the page to be the right way up, and how many of them are read.
    private const double UprightConfidence = 0.8;
    private const int SampleLines = 4;

    // Fewer letters than this say less, and another way up must be this much surer.
    private const int SampleLetters = 12;
    private const double TurnedLead = 1.15;
    private const int SampleHeights = 25;

    /// <summary>A page the right way up, with its ink and its lines.</summary>
    private sealed record Plan(
        PageImage Page,
        byte[] Ink,
        List<RectI> Pieces,
        double Letter,
        List<List<PageLine>> Blocks,
        double Rotation
    );

    private readonly bool _canBeFromRight = models.Any(model => model.Characters.HasFromRight);

    private readonly ParallelOptions _parallel = new()
    {
        CancellationToken = cancellationToken,
        MaxDegreeOfParallelism = options.MaxDegreeOfParallelism <= 0 ? -1 : options.MaxDegreeOfParallelism,
    };

    internal RecognizedPage Read(PixelBuffer picture)
    {
        var page = new PageImage(PageImage.ToGrey(picture), Matrix3x2.Identity, new Vector2(picture.Width, picture.Height));
        if (options.Layout == TextLayout.Line)
        {
            var all = new RectI(0, 0, picture.Width, picture.Height);
            RecognizedLine? line = ToLine(
                page,
                InkPieces.Find(page.Pixels, cancellationToken).Ink,
                all,
                new PageLine(all, 0),
                ReadLine(page.Pixels)
            );
            return ToPage(line is null ? [] : [new RecognizedBlock { Lines = [line], Bounds = line.Bounds }], 0);
        }

        Plan plan = FindUpright(page);
        PageLine[] lines = [.. plan.Blocks.SelectMany(block => block)];
        var found = new RecognizedLine?[lines.Length];
        try
        {
            System.Threading.Tasks.Parallel.For(
                0,
                lines.Length,
                _parallel,
                i =>
                {
                    RectI crop = Pad(lines[i].Bounds, plan.Page);
                    found[i] = ToLine(plan.Page, plan.Ink, crop, lines[i], ReadLine(Cut(plan, crop)));
                }
            );
        }
        catch (AggregateException all)
        {
            ExceptionDispatchInfo.Throw(all.Flatten().InnerExceptions[0]);
        }

        var blocks = new List<RecognizedBlock>();
        int next = 0;
        foreach (List<PageLine> block in plan.Blocks)
        {
            int from = next;
            var own = new List<RecognizedLine>();
            bool isRowOpen = false;
            foreach (RecognizedLine? line in found.AsSpan(next, block.Count))
            {
                // The first cell with text begins the row.
                isRowOpen &= block[next - from].IsCell;
                next++;
                if (line is null)
                    continue;
                own.Add(line.IsCell && !isRowOpen ? line with { IsCell = false } : line);
                isRowOpen = true;
            }

            if (own.Count > 0)
                blocks.Add(new RecognizedBlock { Lines = own, Bounds = Around(own.Select(line => line.Bounds)) });
        }

        return ToPage(blocks, plan.Rotation > 180 ? plan.Rotation - 360 : plan.Rotation);
    }

    private static RecognizedPage ToPage(List<RecognizedBlock> blocks, double rotation) =>
        new() { Blocks = blocks, Rotation = rotation };

    private Plan FindUpright(PageImage page)
    {
        Plan best = FindLines(page, 0);
        if (!options.FindRotation && !_canBeFromRight)
            return best;
        (double highest, bool isFromRight) = Sample(best);
        for (int quarters = 1; quarters < 4 && options.FindRotation && highest < UprightConfidence; quarters++)
        {
            Plan plan = FindLines(page.TurnQuarters(quarters), quarters);
            (double confidence, bool isPlanFromRight) = Sample(plan);
            if (confidence > highest * TurnedLead)
                (best, highest, isFromRight) = (plan, confidence, isPlanFromRight);
        }

        return isFromRight ? best with { Blocks = FindBlocks(best.Page, best.Pieces, best.Letter, true) } : best;
    }

    private Plan FindLines(PageImage page, int quarters)
    {
        // What was turned to the right to be upright, lay to the left.
        double rotation = quarters == 0 ? 0 : 360 - 90 * quarters;
        (byte[] ink, List<RectI> pieces, double letter) = FindPieces(page.Pixels);
        double skew = PageSkew.Find([.. pieces.Where(piece => PageLayout.IsLetter(piece, letter))], letter, cancellationToken);
        // Less than this no line shows.
        if (
            Math.Abs(Math.Tan(skew * Math.PI / 180)) * page.Pixels.Width > 0.1 * letter
            && page.Level(skew, cancellationToken) is var level
            && level != page
        )
        {
            page = level;
            rotation = (rotation + skew + 360) % 360;
            (ink, pieces, letter) = FindPieces(page.Pixels);
        }

        return new Plan(page, ink, pieces, letter, FindBlocks(page, pieces, letter, false), rotation);
    }

    private List<List<PageLine>> FindBlocks(PageImage page, List<RectI> pieces, double letter, bool isFromRight)
    {
        var bounds = new RectI(0, 0, page.Pixels.Width, page.Pixels.Height);
        List<List<PageLine>> blocks = PageLayout.Find(
            pieces,
            letter,
            bounds,
            options.Layout == TextLayout.Page,
            isFromRight,
            cancellationToken
        );
        foreach (List<PageLine> block in blocks)
        {
            for (int i = block.Count - 1; i >= 0; i--)
            {
                if (block[i].Bounds.Width <= MostHeights * block[i].Bounds.Height)
                    continue;
                if (!block[i].IsCell && i + 1 < block.Count)
                    block[i + 1] = block[i + 1] with { IsCell = false };
                block.RemoveAt(i);
            }
        }

        return blocks;
    }

    private (byte[] Ink, List<RectI> Pieces, double Letter) FindPieces(LineImage page)
    {
        (byte[] ink, List<RectI> pieces) = InkPieces.Find(page, cancellationToken);
        return (ink, pieces, PageLayout.FindLetterHeight(pieces));
    }

    // How sure some lines are, which are long enough to tell and not so long that they take much time.
    private (double Confidence, bool IsFromRight) Sample(Plan plan)
    {
        PageLine[] lines =
        [
            .. plan
                .Blocks.SelectMany(block => block)
                .OrderByDescending(line => Math.Min((double)line.Bounds.Width / line.Bounds.Height, SampleHeights))
                .Take(SampleLines),
        ];
        double sum = 0;
        int count = 0,
            fromRight = 0;
        foreach (PageLine line in lines)
        {
            RectI bounds = line.Bounds;
            bounds = bounds with { Width = Math.Min(bounds.Width, SampleHeights * bounds.Height) };
            Reading reading = ReadLine(Cut(plan, Pad(bounds, plan.Page)));
            foreach (ReadWord word in reading.Words)
            {
                fromRight += word.Characters.Count(one => ReadingOrder.IsFromRight(reading.Model!.Characters[one.Id].Text));
                sum += ToConfidence(word.Certainty) * word.Characters.Length;
                count += word.Characters.Length;
            }
        }

        return count == 0 ? (0, false) : (sum / Math.Max(count, SampleLetters), fromRight * 2 > count);
    }

    // Takes a line out of the page, with its ink dark on light as the models are used to.
    private static LineImage Cut(Plan plan, RectI part)
    {
        LineImage line = plan.Page.Crop(part);
        long inkSum = 0,
            sum = 0;
        int count = 0;
        for (int y = 0; y < part.Height; y++)
        {
            ReadOnlySpan<byte> marks = plan.Ink.AsSpan((part.Y + y) * plan.Page.Pixels.Width + part.X, part.Width);
            ReadOnlySpan<byte> row = line.Row(y);
            for (int x = 0; x < row.Length; x++)
            {
                sum += row[x];
                inkSum += row[x] * marks[x];
                count += marks[x];
            }
        }

        // Whether the mean of the ink is above that of all.
        return inkSum * line.Pixels.Length > sum * count ? line.Invert() : line;
    }

    private static RectI Pad(RectI bounds, PageImage page) =>
        RectI.Intersect(
            new RectI(
                bounds.X - LinePadding,
                bounds.Y - LinePadding,
                bounds.Width + 2 * LinePadding,
                bounds.Height + 2 * LinePadding
            ),
            new RectI(0, 0, page.Pixels.Width, page.Pixels.Height)
        );

    private readonly record struct Reading(LineReader? Model, IReadOnlyList<ReadWord> Words, double Confidence);

    // The surest of what the models read.
    private Reading ReadLine(LineImage line)
    {
        Reading best = new(null, [], 0);
        foreach (LineReader model in models)
        {
            IReadOnlyList<ReadWord> words = model.Read(line, cancellationToken);
            int length = words.Sum(word => word.Characters.Length);
            double confidence =
                length == 0 ? 0 : words.Sum(word => ToConfidence(word.Certainty) * word.Characters.Length) / length;
            if (best.Model is null || confidence > best.Confidence)
                best = new Reading(model, words, confidence);
        }

        return best;
    }

    // As Tesseract tells it to its callers.
    private static double ToConfidence(float certainty) => Math.Clamp(1 + 0.35 * certainty, 0, 1);

    private RecognizedLine? ToLine(PageImage page, byte[] ink, RectI crop, PageLine line, Reading reading)
    {
        if (reading.Model is not { } model || reading.Confidence < options.MinimumConfidence)
            return null;
        var texts = new List<string>();
        var owners = new List<int>();
        for (int i = 0; i < reading.Words.Count; i++)
        {
            if (i > 0)
            {
                texts.Add(" ");
                owners.Add(-1);
            }

            foreach (ReadCharacter character in reading.Words[i].Characters)
            {
                texts.Add(model.Characters[character.Id].Text);
                owners.Add(i);
            }
        }

        int[] order = ReadingOrder.Find([.. texts], out bool[] isMirrored) ?? [.. Enumerable.Range(0, texts.Count)];
        var content = new Dictionary<int, StringBuilder>();
        var places = new List<int>();
        foreach (int at in order)
        {
            if (owners[at] < 0)
                continue;
            if (!content.TryGetValue(owners[at], out StringBuilder? text))
            {
                content.Add(owners[at], text = new());
                places.Add(owners[at]);
            }

            text.Append(isMirrored.Length > 0 && isMirrored[at] ? ReadingOrder.Mirror(texts[at]) : texts[at]);
        }

        var words = new List<RecognizedWord>();
        for (int i = 0; i < places.Count; i++)
        {
            ReadWord word = reading.Words[places[i]];
            double confidence = ToConfidence(word.Certainty);
            string text = content[places[i]].ToString().Trim();
            if (text.Length == 0)
                continue;
            // Between two words that were beside each other, the one more to the right knows.
            bool isAfterSpace =
                i > 0
                && (Math.Abs(places[i] - places[i - 1]) != 1 || reading.Words[Math.Max(places[i], places[i - 1])].IsAfterSpace);
            words.Add(
                new RecognizedWord
                {
                    Text = text,
                    Bounds = page.ToPictureBounds(BoundsOf(word, crop, line.Bounds, page, ink)),
                    Confidence = confidence,
                    IsAfterSpace = isAfterSpace,
                }
            );
        }

        return words.Count == 0
            ? null
            : new RecognizedLine
            {
                Words = words,
                Bounds = Around(words.Select(word => word.Bounds)),
                IsCell = line.IsCell,
            };
    }

    // The network tells only about where a word begins and ends; the ink tells the rest.
    private static RectD BoundsOf(ReadWord word, RectI crop, RectI line, PageImage page, byte[] ink)
    {
        int left = Math.Clamp((int)word.Characters[0].Left, 0, crop.Width - 1) + crop.X,
            right = Math.Clamp((int)MathF.Ceiling(word.Characters[^1].Right) + crop.X, left + 1, crop.Right);
        var all = new RectD(left, line.Y, right - left, line.Height);
        int width = page.Pixels.Width,
            leftmost = right,
            rightmost = left,
            top = line.Bottom,
            bottom = line.Y;
        for (int y = line.Y; y < line.Bottom; y++)
        {
            ReadOnlySpan<byte> row = ink.AsSpan(y * width + left, right - left);
            int first = row.IndexOf((byte)1);
            if (first < 0)
                continue;
            (leftmost, rightmost) = (Math.Min(leftmost, left + first), Math.Max(rightmost, left + row.LastIndexOf((byte)1) + 1));
            (top, bottom) = (Math.Min(top, y), y + 1);
        }

        return top >= bottom ? all : new RectD(leftmost, top, rightmost - leftmost, bottom - top);
    }

    private static RectD Around(IEnumerable<RectD> parts)
    {
        double left = double.MaxValue,
            top = double.MaxValue,
            right = double.MinValue,
            bottom = double.MinValue;
        foreach (RectD part in parts)
        {
            (left, top) = (Math.Min(left, part.X), Math.Min(top, part.Y));
            (right, bottom) = (Math.Max(right, part.X + part.Width), Math.Max(bottom, part.Y + part.Height));
        }

        return new RectD(left, top, right - left, bottom - top);
    }
}
