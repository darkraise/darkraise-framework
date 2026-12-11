using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class BlockSmoothingTests
{
    private static readonly JpegHuffmanSpec Dc = JpegHuffmanSpec.DcLuminance;

    // Every symbol has a code, so the encoder can write any run/size and every EOB run.
    private static readonly JpegHuffmanSpec Ac = new(
        [0, 0, 0, 0, 0, 0, 0, 254, 2, 0, 0, 0, 0, 0, 0, 0],
        [.. Enumerable.Range(0, 256).Select(v => (byte)v)]
    );

    // Q00 = 8, every other value (Q01 and Q10 included) 16, in zigzag order.
    private static readonly int[] Quant = [8, .. Enumerable.Repeat(16, 63)];

    // The DC of each block column; every block row is the same.
    private static readonly short[] Ramp = [-20, 5, 40];

    private static JpegStreamBuilder Gray() =>
        new JpegStreamBuilder().Soi().Dqt(0, zigzag: Quant).Sof(0xC2, 8, 24, 24, (1, 1, 1, 0)).Dht(0, 0, Dc).Dht(1, 0, Ac);

    private static short[][] Blocks(Func<int, short[]> column) => [.. Enumerable.Range(0, 9).Select(i => column(i % 3))];

    // A DC first scan codes each block's DC as its difference from the previous block's.
    private static short[][] DcDifferences(short[][] blocks) =>
        [
            .. blocks.Select(
                (block, i) =>
                {
                    short[] copy = [.. block];
                    copy[0] = (short)(block[0] - (i > 0 ? blocks[i - 1][0] : 0));
                    return copy;
                }
            ),
        ];

    private static short[] DcOnly(int column)
    {
        var block = new short[64];
        block[0] = Ramp[column];
        return block;
    }

    // The centre block (block row 1, column 1) as the output pass hands it to the IDCT.
    private static short[] CentreBlock(byte[] file)
    {
        var input = new JpegInput(file);
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(input, DecodeLimits.Default, stopAtFirstSos: false, default);
        short[]? centre = null;
        JpegCoefficientStore store = null!;
        store = JpegCoefficientStore.WholeImage(
            headers.Frame,
            DecodeLimits.Default,
            row =>
            {
                if (row == 1)
                    centre = store.StoredBlock(0, 1, 1).ToArray();
            }
        );
        var state = new JpegDecodeState(file, headers, store);
        JpegScan? scan = headers.FirstScan;
        while (scan is not null)
        {
            store.BeginScan(scan, headers.QuantTables);
            HuffmanScanDecoder.DecodeProgressiveScan(scan, state, default);
            input.Position = state.Position;
            scan = JpegMarkerReader.ReadNextScan(input, headers, new JpegWarnings(), default, out _);
        }
        store.LastGoodMcuRow = state.LastGoodMcuRow;
        store.Finish();
        return centre!;
    }

    // jdcoefct.c decompress_smooth_data's rounding: num / (Q << 8) rounded half away from zero, with no Al clamp while the
    // coefficient has had no scan (coef_bits -1).
    private static int Predict(long q00, long q, int sum)
    {
        long num = q00 * sum;
        return num >= 0 ? (int)(((q << 7) + num) / (q << 8)) : -(int)(((q << 7) - num) / (q << 8));
    }

    [Fact]
    public void Smooths_when_ac_incomplete()
    {
        byte[] file = Gray()
            .Sos([(1, 0, 0)], 0, 0, 0, 0)
            .ProgressiveScan(Dc, 0, 0, 0, 0, 0, DcDifferences(Blocks(DcOnly)))
            .Eoi()
            .ToArray();

        short[] block = CentreBlock(file);

        // The 5x5 DC window around the centre block, the image's edge blocks repeated past its edges; DCrc numbers it
        // row-major from 1, as decompress_smooth_data's DC01..DC25.
        int Dcw(int index)
        {
            int column = Math.Clamp(((index - 1) % 5) - 1, 0, 2);
            return Ramp[column];
        }
        (int DC01, int DC02, int DC03, int DC04, int DC05) = (Dcw(1), Dcw(2), Dcw(3), Dcw(4), Dcw(5));
        (int DC06, int DC07, int DC08, int DC09, int DC10) = (Dcw(6), Dcw(7), Dcw(8), Dcw(9), Dcw(10));
        (int DC11, int DC12, int DC13, int DC14, int DC15) = (Dcw(11), Dcw(12), Dcw(13), Dcw(14), Dcw(15));
        (int DC16, int DC17, int DC18, int DC19, int DC20) = (Dcw(16), Dcw(17), Dcw(18), Dcw(19), Dcw(20));
        (int DC21, int DC22, int DC23, int DC24, int DC25) = (Dcw(21), Dcw(22), Dcw(23), Dcw(24), Dcw(25));
        const long Q00 = 8;
        const long Q = 16;

        // Only the DC is known, so the estimates are the DC-interpolation (change_dc) ones.
        int ac01 = Predict(
            Q00,
            Q,
            -DC01
                - DC02
                + DC04
                + DC05
                - (3 * DC06)
                + (13 * DC07)
                - (13 * DC09)
                + (3 * DC10)
                - (3 * DC11)
                + (38 * DC12)
                - (38 * DC14)
                + (3 * DC15)
                - (3 * DC16)
                + (13 * DC17)
                - (13 * DC19)
                + (3 * DC20)
                - DC21
                - DC22
                + DC24
                + DC25
        );
        int ac10 = Predict(
            Q00,
            Q,
            -DC01
                - (3 * DC02)
                - (3 * DC03)
                - (3 * DC04)
                - DC05
                - DC06
                + (13 * DC07)
                + (38 * DC08)
                + (13 * DC09)
                - DC10
                + DC16
                - (13 * DC17)
                - (38 * DC18)
                - (13 * DC19)
                + DC20
                + DC21
                + (3 * DC22)
                + (3 * DC23)
                + (3 * DC24)
                + DC25
        );
        int ac20 = Predict(
            Q00,
            Q,
            DC03
                + (2 * DC07)
                + (7 * DC08)
                + (2 * DC09)
                - (5 * DC12)
                - (14 * DC13)
                - (5 * DC14)
                + (2 * DC17)
                + (7 * DC18)
                + (2 * DC19)
                + DC23
        );
        int ac11 = Predict(Q00, Q, -DC01 + DC05 + (9 * DC07) - (9 * DC09) - (9 * DC17) + (9 * DC19) + DC21 - DC25);
        int ac02 = Predict(
            Q00,
            Q,
            (2 * DC07)
                - (5 * DC08)
                + (2 * DC09)
                + DC11
                + (7 * DC12)
                - (14 * DC13)
                + (7 * DC14)
                + DC15
                + (2 * DC17)
                - (5 * DC18)
                + (2 * DC19)
        );

        Assert.NotEqual(0, ac01);
        Assert.Equal([ac01, ac10, ac20, ac11, ac02], new int[] { block[1], block[8], block[16], block[9], block[2] });
    }

    [Fact]
    public void No_smoothing_when_complete()
    {
        static short[] Full(int column)
        {
            short[] block = DcOnly(column);
            block[1] = 3;
            block[2] = -2;
            return block;
        }
        byte[] file = Gray()
            .Sos([(1, 0, 0)], 0, 0, 0, 0)
            .ProgressiveScan(Dc, 0, 0, 0, 0, 0, DcDifferences(Blocks(Full)))
            .Sos([(1, 0, 0)], 1, 63, 0, 0)
            .ProgressiveScan(Ac, 1, 63, 0, 0, 0, Blocks(Full))
            .Eoi()
            .ToArray();

        short[] block = CentreBlock(file);

        var expected = new short[64];
        expected[0] = Ramp[1];
        expected[1] = 3;
        expected[8] = -2;
        Assert.Equal(expected, block);
    }
}
