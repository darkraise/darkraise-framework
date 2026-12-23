using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding;

public class HevcEncodeTraceTests
{
    public static TheoryData<string> Traced() => HeicEncodeCorpus.Ids(row => row.Ctus is not null);

    // What the merged decoder reads in Kvazaar's stream, beside what Kvazaar's trace says it decided.
    [Theory]
    [MemberData(nameof(Traced))]
    public void The_CTU_records_hold_the_decisions_the_stream_codes(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        var trace = new HevcCtuTrace();
        HevcPicture picture = new HevcDecoder { Trace = trace }.DecodePicture(
            [.. HeicEncodeCorpus.Units(row).Select(unit => (ReadOnlyMemory<byte>)unit)],
            TestContext.Current.CancellationToken
        );
        (ushort[], int)[] planes = row.HasChroma
            ? [(picture.Y, picture.Width), (picture.Cb!, picture.ChromaWidth), (picture.Cr!, picture.ChromaWidth)]
            : [(picture.Y, picture.Width)];
        Assert.Equal(row.Reconstruction, HeicEncodeCorpus.Hash(row, planes));

        IReadOnlyList<HevcCtuRecord> ctus = HevcEncodeTrace.Ctus(row.Ctus!);
        Assert.Equal((picture.Width + 63) / 64 * ((picture.Height + 63) / 64), ctus.Count);
        IEnumerable<string> modes = ctus.SelectMany(ctu =>
                ctu.Cells.Select(
                    (cell, i) =>
                        (
                            X: ctu.X + i % (ctu.Width / 4) * 4,
                            Y: ctu.Y + i / (ctu.Width / 4) * 4,
                            Size: 64 >> cell.Depth,
                            Cell: cell
                        )
                )
            )
            .Where(unit => unit.Cell.IsSplit ? unit.Cell.Depth == 3 : unit.X % unit.Size == 0 && unit.Y % unit.Size == 0)
            .Select(unit => FormattableString.Invariant($"{unit.X} {unit.Y} {unit.Cell.LumaMode}"));
        Assert.Equal(DecodedModes(trace).Order(StringComparer.Ordinal), modes.Order(StringComparer.Ordinal));
        Assert.Equal(DecodedSao(trace), ctus.SelectMany(ctu => SaoLines(ctu, row.HasChroma)));
    }

    [Fact]
    public void Every_kernel_file_holds_whole_units_of_every_size()
    {
        Assert.All(
            HeicEncodeCorpus.Kernels,
            kernels =>
            {
                IReadOnlyList<HevcKernelRecord> records = HevcEncodeTrace.Kernels(kernels.File);
                HevcTuRecord[] units = [.. records.OfType<HevcTuRecord>()];
                Assert.Equal([4, 8, 16, 32], units.Select(unit => unit.Size).Distinct().Order());
                Assert.All(
                    units.Where(unit => !unit.Levels.AsSpan().ContainsAnyExcept((short)0)),
                    unit => Assert.Equal(unit.Prediction, unit.Reconstruction)
                );
                Assert.All(
                    [
                        ScannedOtherwise(records),
                        records.OfType<HevcSatdRecord>().Count(),
                        records.OfType<HevcRoughModesRecord>().Count(),
                    ],
                    count => Assert.NotEqual(0, count)
                );
            }
        );
    }

    private static int ScannedOtherwise(IReadOnlyList<HevcKernelRecord> records) =>
        records.OfType<HevcLevelBitsRecord>().Count(record => record.Scan != 0);

    private static IEnumerable<string> DecodedModes(HevcCtuTrace trace) =>
        trace.Lines.Where(line => line.StartsWith("IntraPredModeY ", StringComparison.Ordinal)).Select(line => line[15..]);

    private static IEnumerable<string> DecodedSao(HevcCtuTrace trace) =>
        trace.Lines.Where(line => line.StartsWith("sao ", StringComparison.Ordinal));

    private static IEnumerable<string> SaoLines(HevcCtuRecord ctu, bool hasChroma)
    {
        for (int c = 0; c < (hasChroma ? 3 : 1); c++)
        {
            HevcSaoParameters p = ctu.Sao[c];
            string choice =
                ctu.MergeLeft || ctu.MergeUp ? $"2 {(ctu.MergeLeft ? 0 : 1)} 0 0,0,0,0"
                : p.Type == HevcSaoParameters.Off ? "0 0 0 0,0,0,0"
                : FormattableString.Invariant(
                    $"1 {(p.Type == HevcSaoParameters.Band ? 4 : p.EdgeClass)} {p.BandPosition} {p.Offset0},{p.Offset1},{p.Offset2},{p.Offset3}"
                );
            yield return FormattableString.Invariant($"sao {ctu.X} {ctu.Y} {c} {choice}");
        }
    }
}
