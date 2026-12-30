// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_frame.cc, enc_group.cc, enc_chroma_from_luma.cc, quantizer.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// Writes a VarDCT frame's sections from its state, lossy frames and recompressed JPEGs alike. Order of calls:
// CreateStreams, whose streams the caller adds to the modular writer, that writer's Prepare, Prepare here, then the Write
// methods in any order. Prepare takes the coefficients out of the state as it makes their tokens, and WriteAcGroup lets the
// group's tokens go.
internal sealed class JxlVarDctWriter(JxlVarDctState state, JxlEncoderParameters parameters, JxlModularWriter modular)
{
    private static readonly JxlU32 GlobalScale0 = JxlU32.BitsOffset(11, 1);
    private static readonly JxlU32 GlobalScale1 = JxlU32.BitsOffset(11, 2049);
    private static readonly JxlU32 GlobalScale2 = JxlU32.BitsOffset(12, 4097);
    private static readonly JxlU32 GlobalScale3 = JxlU32.BitsOffset(16, 8193);
    private static readonly JxlU32 QuantDc0 = JxlU32.Val(16);
    private static readonly JxlU32 QuantDc1 = JxlU32.BitsOffset(5, 1);
    private static readonly JxlU32 QuantDc2 = JxlU32.BitsOffset(8, 1);
    private static readonly JxlU32 QuantDc3 = JxlU32.BitsOffset(16, 1);

    private readonly JxlBitWriter _histograms = new();
    private uint _usedOrders;
    private int[] _orders = [];
    private JxlTokenBuffer[] _tokens = [];
    private JxlEntropyCodes? _codes;

    public JxlVarDctState State { get; } = state;

    public JxlEncoderParameters Parameters { get; } = parameters;

    public JxlModularWriter Modular { get; } = modular;

    // The DC, block metadata and raw quantisation table streams, with modular's numbers. The channels are new arrays.
    public IReadOnlyList<JxlModularStream> CreateStreams(CancellationToken cancellationToken)
    {
        var streams = new List<JxlModularStream>();
        for (int group = 0; group < State.Dimensions.NumDcGroups; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            streams.Add(JxlDcStreams.Dc(State, group, cancellationToken));
            streams.Add(JxlDcStreams.AcMetadata(State, Modular.Layout, group, cancellationToken));
        }

        foreach (var (table, encoding) in State.QuantTables)
        {
            streams.Add(JxlQuantTableStreams.Create(Modular.Layout, table, encoding));
        }

        return streams;
    }

    // Chooses the coefficient orders, makes every group's tokens and builds their codes: ChooseOrders, TokenizeGroup for
    // each group, JxlEntropyEncoder.BuildCodes.
    public void Prepare(CancellationToken cancellationToken)
    {
        (_usedOrders, _orders) = ChooseOrders(cancellationToken);
        _tokens = new JxlTokenBuffer[State.Coefficients.Length];
        for (int group = 0; group < _tokens.Length; group++)
        {
            _tokens[group] = TokenizeGroup(group, _orders, cancellationToken);
            State.Coefficients[group] = [];
        }

        _codes = JxlEntropyEncoder.BuildCodes(
            JxlHistogramParameters.Coefficients,
            State.BlockContexts.AcContexts,
            _tokens,
            _histograms,
            cancellationToken
        );
    }

    // The orders to signal: bit i of Used for coefficient order i, and for each used order and channel its permutation at
    // JxlCoeffOrder's offsets. An order in use that is not signalled holds the natural one, an order without a transform 0.
    public (uint Used, int[] Orders) ChooseOrders(CancellationToken cancellationToken) =>
        JxlCoefficientOrders.Choose(State, Parameters.Effort, cancellationToken);

    // One group's coefficient tokens under orders.
    public JxlTokenBuffer TokenizeGroup(int group, ReadOnlySpan<int> orders, CancellationToken cancellationToken) =>
        JxlCoefficientTokens.Tokenize(State, group, orders, cancellationToken);

    // DC quantisation steps, quantiser, block context map and colour correlation, ahead of the modular global data.
    public void WriteDcGlobal(JxlBitWriter writer)
    {
        JxlQuantTableStreams.WriteDc(writer, State.DcQuant);
        writer.WriteU32((uint)State.GlobalScale, GlobalScale0, GlobalScale1, GlobalScale2, GlobalScale3);
        writer.WriteU32((uint)State.QuantDc, QuantDc0, QuantDc1, QuantDc2, QuantDc3);
        JxlContextMapEncoder.WriteBlockContexts(writer, State.BlockContexts, CancellationToken.None);
        WriteColorCorrelation(writer, Parameters.Kind);
    }

    // One DC group's extra DC precision, DC stream, count of transforms and metadata stream.
    public void WriteDcGroup(JxlBitWriter writer, int dcGroup, CancellationToken cancellationToken)
    {
        writer.WriteBits((ulong)Parameters.ExtraDcPrecision, 2);
        Modular.WriteStream(writer, JxlStreamLayout.VarDctDc(dcGroup), cancellationToken);
        Modular.WriteStream(writer, Modular.Layout.ModularDc(dcGroup), cancellationToken);
        JxlBlockRect blocks = State.DcGroupBlocks(dcGroup);
        int bits = JxlBitReader.CeilLog2Nonzero((uint)(blocks.Width * blocks.Height));
        writer.WriteBits((ulong)(JxlDcStreams.CountTransforms(State, dcGroup) - 1), bits);
        Modular.WriteStream(writer, Modular.Layout.AcMetadata(dcGroup), cancellationToken);
    }

    // Quantisation tables, coefficient orders and the coefficients' codes.
    public void WriteAcGlobal(JxlBitWriter writer, CancellationToken cancellationToken)
    {
        JxlQuantTableStreams.Write(writer, State.QuantTables, Modular, cancellationToken);

        // Every group uses the one set of histograms.
        writer.WriteBits(0, JxlBitReader.CeilLog2Nonzero((uint)State.Dimensions.NumGroups));
        JxlCoefficientOrders.Write(writer, _usedOrders, _orders, cancellationToken);
        writer.Append(_histograms);
    }

    public void WriteAcGroup(JxlBitWriter writer, int group, CancellationToken cancellationToken)
    {
        JxlEntropyCodes codes = _codes ?? throw new InvalidOperationException("Prepare has not run.");
        JxlTokenBuffer tokens = _tokens[group];
        JxlEntropyEncoder.WriteTokens(tokens.Tokens, codes, 0, writer, cancellationToken);
        tokens.Clear();
    }

    // ColorCorrelationEncodeDC: the library's correlation for XYB, none for a JPEG's channels, which are not XYB. The
    // second is the default colour factor, the base correlations 0 and the DC's factors 0, stored from -128.
    private static void WriteColorCorrelation(JxlBitWriter writer, JxlFrameKind kind)
    {
        writer.WriteBool(kind != JxlFrameKind.Jpeg);
        if (kind == JxlFrameKind.Jpeg)
        {
            writer.WriteBits(0, 2);
            writer.WriteF16(0);
            writer.WriteF16(0);
            writer.WriteBits(128, 8);
            writer.WriteBits(128, 8);
        }
    }
}
