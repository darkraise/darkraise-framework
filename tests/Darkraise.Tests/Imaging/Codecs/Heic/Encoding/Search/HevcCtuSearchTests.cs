using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Search;

public class HevcCtuSearchTests
{
    public static TheoryData<string> Traced() => HeicEncodeCorpus.Ids(row => row.Ctus is not null);

    // Each CTU is searched beside the reference's neighbours, so a wrong one shows alone.
    [Theory]
    [MemberData(nameof(Traced))]
    public void Every_CTU_is_decided_as_the_reference_decides_it(string id) => Compare(id, isChained: false);

    // The same beside the CTUs the search itself decided, as an encoder runs it.
    [Theory]
    [MemberData(nameof(Traced))]
    public void A_picture_is_decided_as_the_reference_decides_it(string id) => Compare(id, isChained: true);

    private static void Compare(string id, bool isChained)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        IReadOnlyList<HevcCtuRecord> records = HevcEncodeTrace.Ctus(row.Ctus!);
        var picture = new HevcEncoderPicture(HeicEncodeCorpus.Input(row), row.Settings);
        var search = new HevcCtuSearch(picture);
        var ctu = new HevcCtu();
        List<string> wrong = [];
        foreach (HevcCtuRecord record in records)
        {
            ctu.X = record.X;
            ctu.Y = record.Y;
            search.Search(ctu, record.Contexts);
            if (Difference(picture, ctu, record) is { } difference)
                wrong.Add($"CTU {record.X}, {record.Y}: {difference}");
            if (!isChained)
                Load(picture, record);
        }

        Assert.Equal(picture.WidthInCtus * picture.HeightInCtus, records.Count);
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // The first difference in coding order, which is the one that led to the others.
    private static string? Difference(HevcEncoderPicture picture, HevcCtu ctu, HevcCtuRecord record)
    {
        for (int index = 0; index < 256; index++)
        {
            (int x, int y) = (4 * EvenBits(index), 4 * EvenBits(index >> 1));
            if (x >= record.Width || y >= record.Height)
                continue;
            HevcCell expected = record.Cells[(y / 4 * (record.Width / 4)) + (x / 4)];
            HevcCell actual = picture.CellAt(record.X + x, record.Y + y);
            if (Text(expected) != Text(actual))
                return $"the cell at {x}, {y} is {Text(actual)}, not {Text(expected)}";

            // The flags count where a TU starts.
            int size = 64 >> expected.TransformDepth;
            if (x % size != 0 || y % size != 0)
                continue;
            if (expected.Cbf != actual.Cbf)
                return $"the flags at {x}, {y} are {actual.Cbf:x}, not {expected.Cbf:x}";
            for (int c = 0; c < record.Levels.Length; c++)
            {
                if (c > 0 && ((x | y) & 4) != 0)
                    break;
                if (UnitDifference(picture, ctu, record, expected, c, x, y) is { } what)
                    return $"the {what} of component {c} at {x}, {y} differ ({Text(expected)})";
            }
        }

        return null;
    }

    private static string? UnitDifference(
        HevcEncoderPicture picture,
        HevcCtu ctu,
        HevcCtuRecord record,
        HevcCell cell,
        int component,
        int x,
        int y
    )
    {
        int shift = component == 0 ? 0 : 1;
        int side = Math.Max(4, (64 >> cell.TransformDepth) >> shift);
        (x, y) = (x >> shift, y >> shift);

        // Levels are undefined where the flag is clear.
        if (cell.IsCoded(component, cell.TransformDepth))
        {
            short[] levels = component switch
            {
                0 => ctu.LevelsY,
                1 => ctu.LevelsCb,
                _ => ctu.LevelsCr,
            };
            int at = HevcCtu.LevelsAt(x, y);
            if (!levels.AsSpan(at, side * side).SequenceEqual(record.Levels[component].AsSpan(at, side * side)))
                return "levels";
        }

        int width = record.Width >> shift;
        for (int row = y; row < y + side; row++)
        {
            ReadOnlySpan<ushort> expected = record.Unfiltered[component].AsSpan((row * width) + x, side);
            if (!Row(picture, record, component, row).Slice(x, side).SequenceEqual(expected))
                return "samples";
        }

        return null;
    }

    // The number the even bits of value make.
    private static int EvenBits(int value)
    {
        int bits = 0;
        for (int i = 0; i < 4; i++)
            bits |= ((value >> (2 * i)) & 1) << i;
        return bits;
    }

    private static void Load(HevcEncoderPicture picture, HevcCtuRecord record)
    {
        for (int i = 0; i < record.Cells.Length; i++)
            picture.CellAt(record.X + (i % (record.Width / 4) * 4), record.Y + (i / (record.Width / 4) * 4)) = record.Cells[i];
        for (int c = 0; c < record.Unfiltered.Length; c++)
        {
            int shift = c == 0 ? 0 : 1;
            int width = record.Width >> shift;
            for (int y = 0; y < record.Height >> shift; y++)
                record.Unfiltered[c].AsSpan(y * width, width).CopyTo(Row(picture, record, c, y));
        }
    }

    private static Span<ushort> Row(HevcEncoderPicture picture, HevcCtuRecord record, int component, int y)
    {
        int shift = component == 0 ? 0 : 1;
        int stride = picture.Width >> shift;
        int at = (((record.Y >> shift) + y) * stride) + (record.X >> shift);
        return picture.Unfiltered[component].AsSpan(at, record.Width >> shift);
    }

    private static string Text(HevcCell cell) =>
        FormattableString.Invariant($"depth {cell.Depth}/{cell.TransformDepth}, split {cell.IsSplit}, mode {cell.LumaMode}");
}
