// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/bitstream.c, av1/common/quant_common.c, av1/common/av1_common_int.h, av1/common/common_data.h, av1/common/blockd.c, av1/decoder/decodeframe.c, av1/decoder/decodetxb.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Darkraise.Imaging.Codecs.Avif.Av1.Search;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1;

// One coded frame: the sequence header OBU, the frame's OBUs and the picture a decoder reconstructs from them.
internal sealed record Av1EncodedFrame(byte[] SequenceHeaderObu, byte[] FrameObus, Av1Picture Reconstruction);

// The AV1 key-frame encoder. At speed 9, with no test seam set, each superblock takes the partition of
// av1_choose_var_based_partitioning and each block the luma mode of av1_nonrd_pick_intra_mode; otherwise every
// superblock partitions down to 8x8 blocks (or the block of a test seam) coded DC_PRED and UV_DC_PRED at the largest
// transform, unless a test seam forces or draws other modes, CfL alphas, transform depths, luma transform types or
// skip. ModeInfoWriter codes the mode info. Each plane block is predicted and coded one
// transform block at a time in raster order through the ported intra predictors and CfL, quantised by quantize_b at
// the base qindex, at 8, 10 or 12 bits, then deblocked and CDEF-filtered; base qindex 0 codes a lossless frame, whose
// blocks take 4x4 Walsh-Hadamard transforms and no loop filter. The reconstruction is the decoder's (dequantise,
// inverse transform, add, clip, then the loop filters).
internal sealed partial class Av1FrameEncoder
{
    private const int SuperblockMi = 16;

    private readonly Av1EncodeSettings _settings;
    private readonly CancellationToken _cancellationToken;
    private readonly int _miCols;
    private readonly int _miRows;
    private readonly int _planes;
    private readonly int _subX;
    private readonly int _subY;
    private readonly bool _lossless;
    private readonly Quantizer _quantizer;
    private readonly Av1Plane[] _source;
    private readonly Av1Plane[] _reconstruction;
    private readonly byte[][] _aboveEntropy;
    private readonly byte[][] _leftEntropy;
    private readonly FrameContext _fc;
    private readonly ushort[] _initialCdfs;
    private ModeCosts _modeCosts;
    private CoefficientCosts _coefficientCosts;
    private readonly int _rdMult;
    private readonly int _frameArea;
    private readonly TileLayout _tiles;
    private readonly List<RangeEncoder> _tileWriters = [];
    private RangeEncoder _writer = new();

    // The tile being coded, in 4x4 units: its first row and column and the row and column past its end.
    private int _tileRow;
    private int _tileCol;
    private int _tileRowEnd;
    private int _tileColEnd;
    private readonly ModeInfoWriter _modeInfo;
    private readonly ChromaFromLuma? _cfl;
    private readonly DeblockGrid? _deblockGrid;
    private readonly BlockSize _target;
    private readonly int _targetDepth;
    private readonly TxType? _forcedTxType;

    // Whether the CDEF strengths come from speed 6's search, so that the range encoder records the tile and its
    // CDEF indices are coded after the search (every other lossy frame takes the from-Q pick, whose cdef_bits is 0).
    private readonly bool _cdefSearch;

    // The search mode (speed 6 or 9 with no test seam): its speed features, the variance partition's block sizes by 4x4
    // unit (0 where none was chosen, else the size plus 1), and each block's transform blocks held until its skip flag is known.
    private readonly SpeedFeatures? _features;
    private readonly byte[]? _partitionGrid;
    private readonly int[] _pendingCoefficients = new int[3 * 64 * 64];
    private readonly List<PendingTransform> _pending = [];
    private int _pendingUsed;

    // x->rdmult of the superblock being coded (the frame's, times speed 6's intra_sb_rdmult_modifier), the luma
    // transform types of the block being coded where the search chose them (by 4x4 unit of the block), and whether
    // the block is a dry run that codes nothing.
    private int _blockRdMult;
    private TxType[]? _blockTxTypes;
    private bool _dryRun;

    // Test hooks: told the index of each superblock before it is coded, and each block's
    // position in 4x4 units and mode info as it is written.
    [ThreadStatic]
    internal static Action<int>? SuperblockHook;

    [ThreadStatic]
    internal static Action<int, int, BlockModeInfo>? BlockHook;

    // A test hook: told each coded transform block's plane, size, type, quantized coefficients and eob as they are
    // written.
    [ThreadStatic]
    internal static Action<int, TxSize, TxType, int[], int>? CoefficientHook;

    // A test seam: called on the encoding thread with each frame Encode returns.
    [ThreadStatic]
    internal static Action<Av1EncodedFrame>? FrameHook;

    private Av1FrameEncoder(Av1Picture source, Av1EncodeSettings settings, CancellationToken cancellationToken)
    {
        _settings = settings;
        _cancellationToken = cancellationToken;
        _miCols = FrameHeaderWriter.MiUnits(source.Y.Width);
        _miRows = FrameHeaderWriter.MiUnits(source.Y.Height);
        _planes = source.Layout == Av1ChromaLayout.Mono ? 1 : 3;
        (_subX, _subY) = Av1SequenceHeader.Subsampling(source.Layout);
        _lossless = settings.BaseQIndex == 0;
        _quantizer = Quantizer.For(settings.BaseQIndex, settings.BitDepth);
        _fc = DefaultCdfs.Create(settings.BaseQIndex);
        _initialCdfs = (ushort[])_fc.Words.Clone();
        _tiles = FrameHeaderWriter.Tiles(_miCols, _miRows);
        _modeCosts = CostTables.FillModeRates(_fc);
        _coefficientCosts = CostTables.FillCoeffCosts(_fc);
        _frameArea = source.Y.Width * source.Y.Height;
        _rdMult = Av1Math.RdMult(Quantizer.DcStep(settings.BaseQIndex, settings.BitDepth), settings.BitDepth);
        _blockRdMult = _rdMult;
        _cdefSearch = !_lossless && Av1SequenceHeader.EnableCdef(settings) && settings.Speed == 6 && Searches(settings);
        _modeInfo = new ModeInfoWriter(_writer, _fc, _miRows, _miCols, source.Layout, _lossless, _cdefSearch);
        _cfl = _planes > 1 ? new ChromaFromLuma(_subX, _subY) : null;
        (_target, _targetDepth, _forcedTxType) = Target(settings);
        if (!_lossless)
            _deblockGrid = new DeblockGrid(_miRows, _miCols);
        if (Searches(settings))
        {
            _features = SpeedFeatures.ForAllIntra(settings.Speed, source.Y.Width, source.Y.Height);
            if (settings.Speed == 9)
                _partitionGrid = AllocationHook.Allocate<byte>((long)_miRows * _miCols);
        }

        Av1Plane?[] planes = [source.Y, source.U, source.V];
        _source = new Av1Plane[_planes];
        _reconstruction = new Av1Plane[_planes];
        _aboveEntropy = new byte[_planes][];
        _leftEntropy = new byte[_planes][];
        for (int p = 0; p < _planes; p++)
        {
            int sx = p == 0 ? 0 : _subX;
            int sy = p == 0 ? 0 : _subY;
            _source[p] = Padded(planes[p]!, (_miCols * 4) >> sx, (_miRows * 4) >> sy);
            _reconstruction[p] = new Av1Plane(_source[p].Width, _source[p].Height, settings.BitDepth);
            _aboveEntropy[p] = AllocationHook.Allocate<byte>(_miCols >> sx);
            _leftEntropy[p] = new byte[SuperblockMi >> sy];
        }
    }

    // Codes source as one shown key frame. The encoder runs on the calling thread and checks the token once per
    // superblock, once per superblock row while deblocking and CDEF-filtering, and before each strength of the CDEF
    // search.
    internal static Av1EncodedFrame Encode(Av1Picture source, Av1EncodeSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(settings);
        Check(source, settings);
        cancellationToken.ThrowIfCancellationRequested();
        var size = new SizeI(source.Y.Width, source.Y.Height);
        byte[] sequenceHeader = Av1SequenceHeader.Write(settings, size);
        var encoder = new Av1FrameEncoder(source, settings, cancellationToken);
        encoder.EncodeTiles();
        LoopFilterLevels loopFilter =
            settings.BaseQIndex == 0 || settings.LoopFilterOff
                ? default
                : DeblockSearch.Pick(settings.BaseQIndex, settings.BitDepth);
        encoder.Deblock(source, loopFilter);
        CdefParams? cdef = encoder.Cdef();
        byte[][] tiles = encoder.FinishTiles(cdef);
        byte[] frame = FrameHeaderWriter.WriteFrameObu(settings, size, settings.BaseQIndex, loopFilter, cdef, tiles);
        var encoded = new Av1EncodedFrame(sequenceHeader, frame, encoder.Reconstruction(source));
        FrameHook?.Invoke(encoded);
        return encoded;
    }

    // The block every superblock partitions down to, its luma transform depth and the forced luma transform type: a
    // forced transform is the block whose sides are the transform's, coded at depth 0.
    private static (BlockSize Size, int Depth, TxType? Type) Target(Av1EncodeSettings settings)
    {
        if (settings.ForcedTransform is (TxSize size, TxType type))
            return (BlockSizes.FromSides(TxSizes.Width(size), TxSizes.Height(size)), 0, type);
        if (settings.ForcedBlock is (BlockSize block, int depth))
            return (block, depth, settings.ForcedTxType);
        return (BlockSize.Block8x8, 0, settings.ForcedTxType);
    }

    // Whether the frame is coded through the search: speed 6 (av1_rd_pick_partition) or 9 (the variance partition
    // and the non-RD pick) with no test seam set; a lossless frame at speed 6 keeps the 8x8 DC skeleton.
    private static bool Searches(Av1EncodeSettings settings) =>
        (settings.Speed == 9 || (settings.Speed == 6 && settings.BaseQIndex != 0))
        && settings.ForcedTransform is null
        && settings.ForcedBlock is null
        && settings.ForcedTxType is null
        && settings.ForcedSkip is null
        && settings.ForcedMode is null
        && settings.ForcedUvMode is null
        && settings.MixedModeInfo is null;

    private static void Check(Av1Picture source, Av1EncodeSettings settings)
    {
        if (source.Layout != settings.Layout)
            throw new ArgumentException(
                $"The picture is {source.Layout} but the settings code {settings.Layout}.",
                nameof(source)
            );
        if ((source.Layout == Av1ChromaLayout.Mono) != (source.U is null || source.V is null))
            throw new ArgumentException("A Mono picture has only a Y plane; any other has U and V.", nameof(source));
        if (settings.BitDepth is not (8 or 10 or 12))
            throw new ArgumentException($"AV1 codes 8, 10 or 12 bits, not {settings.BitDepth}.", nameof(settings));
        foreach (Av1Plane? plane in new[] { source.Y, source.U, source.V })
        {
            if (plane is not null && plane.BitDepth != settings.BitDepth)
                throw new ArgumentException(
                    $"A {plane.BitDepth}-bit plane cannot be coded at {settings.BitDepth} bits.",
                    nameof(source)
                );
        }

        if (settings.BaseQIndex is < 0 or > 255)
            throw new ArgumentException($"AV1 codes a base qindex of 0 to 255, not {settings.BaseQIndex}.", nameof(settings));
        if (settings.Lossless != (settings.BaseQIndex == 0))
            throw new ArgumentException("A lossless frame is the frame of base qindex 0.", nameof(settings));
        bool wholeSuperblocks = source.Y.Width % 64 == 0 && source.Y.Height % 64 == 0;
        if (settings.ForcedTransform is (TxSize size, TxType type))
        {
            if (settings.Lossless)
                throw new ArgumentException("A lossless frame codes 4x4 Walsh-Hadamard transforms only.", nameof(settings));
            if (source.Layout != Av1ChromaLayout.Mono || !wholeSuperblocks)
                throw new ArgumentException(
                    "A forced transform codes Mono pictures of whole 64x64 superblocks.",
                    nameof(settings)
                );
            if (!TxSizes.Allows(TxSizes.IntraSet(size), type))
                throw new ArgumentException($"An intra {size} block cannot use {type}.", nameof(settings));
            if (settings.ForcedBlock is not null || settings.ForcedTxType is not null)
                throw new ArgumentException("A forced transform sets the block and its transform type.", nameof(settings));
        }

        (BlockSize target, int depth, _) = Target(settings);
        (int subX, int subY) = Av1SequenceHeader.Subsampling(source.Layout);
        if (settings.ForcedBlock is not null)
        {
            if (!wholeSuperblocks)
                throw new ArgumentException("A forced block codes pictures of whole 64x64 superblocks.", nameof(settings));
            if (BlockSizes.Width(target) > 64 || BlockSizes.Height(target) > 64)
                throw new ArgumentException($"The encoder codes blocks of at most 64x64, not {target}.", nameof(settings));
            if (depth < 0 || depth > ModeInfoWriter.MaxTxDepth(target) || (settings.Lossless && depth != 0))
                throw new ArgumentException($"A {target} block cannot code a transform depth of {depth}.", nameof(settings));
            if (source.Layout != Av1ChromaLayout.Mono && BlockSizes.PlaneSize(target, subX, subY) is null)
                throw new ArgumentException($"A {target} block has no chroma block in {source.Layout}.", nameof(settings));
            bool subsampled = source.Layout is Av1ChromaLayout.Y420 or Av1ChromaLayout.Y422;
            if (subsampled && (BlockSizes.Width(target) < 8 || BlockSizes.Height(target) < 8))
                throw new ArgumentException(
                    "Blocks with a side of 4 are coded in Mono and 4:4:4 pictures only.",
                    nameof(settings)
                );
        }

        if (settings.ForcedTxType is TxType forced && settings.ForcedTransform is null)
        {
            TxSize luma = ModeInfoWriter.LumaTxSize(target, depth);
            if (settings.Lossless)
                throw new ArgumentException("A lossless frame codes 4x4 Walsh-Hadamard transforms only.", nameof(settings));
            if (!TxSizes.Allows(TxSizes.IntraSet(luma), forced))
                throw new ArgumentException($"An intra {luma} transform cannot use {forced}.", nameof(settings));
        }

        if (settings.ForcedMode is var (mode, angleDelta, filter))
        {
            if (settings.ForcedTransform is not null)
                throw new ArgumentException("A forced mode codes no forced transform.", nameof(settings));
            if (angleDelta is < -IntraPredictor.MaxAngleDelta or > IntraPredictor.MaxAngleDelta)
                throw new ArgumentException($"An angle delta is -3 to 3, not {angleDelta}.", nameof(settings));
            if (angleDelta != 0 && (!IntraPredictor.IsDirectional(mode) || !ModeInfoWriter.UsesAngleDelta(target)))
                throw new ArgumentException($"{mode} takes no angle delta in a {target} block.", nameof(settings));
            if (filter is not null && !ModeInfoWriter.FilterIntraAllowed(mode, target))
                throw new ArgumentException("Filter intra applies to DC_PRED blocks of at most 32x32 only.", nameof(settings));
        }

        if (settings.ForcedUvMode is var (uvMode, uvDelta, alphaU, alphaV))
        {
            if (source.Layout == Av1ChromaLayout.Mono)
                throw new ArgumentException("A Mono picture has no uv mode.", nameof(settings));
            if (uvDelta is < -IntraPredictor.MaxAngleDelta or > IntraPredictor.MaxAngleDelta)
                throw new ArgumentException($"An angle delta is -3 to 3, not {uvDelta}.", nameof(settings));
            PredictionMode intra = ModeInfoWriter.UvIntraMode(uvMode);
            if (uvDelta != 0 && (!IntraPredictor.IsDirectional(intra) || !ModeInfoWriter.UsesAngleDelta(target)))
                throw new ArgumentException($"{uvMode} takes no angle delta in a {target} block.", nameof(settings));
            if (uvMode == UvPredictionMode.Cfl)
            {
                if (!ModeInfoWriter.CflAllowed(target, settings.Lossless, subX, subY))
                    throw new ArgumentException($"A {target} block cannot use CfL here.", nameof(settings));
                ChromaFromLuma.Code(alphaU, alphaV);
            }
            else if (alphaU != 0 || alphaV != 0)
            {
                throw new ArgumentException("Only UV_CFL_PRED takes alphas.", nameof(settings));
            }
        }

        if (settings.MixedModeInfo is not null)
        {
            bool othersForced =
                settings.ForcedTransform is not null
                || settings.ForcedBlock is not null
                || settings.ForcedTxType is not null
                || settings.ForcedSkip is not null
                || settings.ForcedMode is not null
                || settings.ForcedUvMode is not null;
            if (othersForced)
                throw new ArgumentException("Mixed mode info forces nothing else.", nameof(settings));
        }
    }

    // The plane extended to the coded size (MiCols and MiRows in 4x4 units) by repeating its last column and row.
    private static Av1Plane Padded(Av1Plane plane, int width, int height)
    {
        var padded = new Av1Plane(width, height, plane.BitDepth);
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> row = plane.Samples.AsSpan(Math.Min(y, plane.Height - 1) * plane.Width, plane.Width);
            Span<ushort> target = padded.Samples.AsSpan(y * width, width);
            row.CopyTo(target);
            target[plane.Width..].Fill(row[^1]);
        }

        return padded;
    }

    private void Deblock(Av1Picture source, in LoopFilterLevels loopFilter)
    {
        if (_deblockGrid is null)
            return;
        Av1Plane?[] planes = [source.Y, source.U, source.V];
        Span<int> widths = stackalloc int[_planes];
        Span<int> heights = stackalloc int[_planes];
        for (int p = 0; p < _planes; p++)
        {
            widths[p] = planes[p]!.Width;
            heights[p] = planes[p]!.Height;
        }

        Filters.Deblock.Apply(_reconstruction, widths, heights, _deblockGrid, loopFilter, _subX, _subY, _cancellationToken);
    }

    // av1_cdef_search and av1_cdef_frame: the frame's CDEF parameters, applied to the deblocked reconstruction; null
    // where the frame codes none (lossless, or CDEF off).
    private CdefParams? Cdef()
    {
        if (_lossless || !Av1SequenceHeader.EnableCdef(_settings))
            return null;
        int units = ((_miRows + SuperblockMi - 1) / SuperblockMi) * ((_miCols + SuperblockMi - 1) / SuperblockMi);
        CdefParams cdef = _cdefSearch
            ? CdefSearch.Search(
                _source,
                _reconstruction,
                _subX,
                _subY,
                _modeInfo.IsSkip,
                _miRows,
                _miCols,
                _settings.BitDepth,
                _settings.BaseQIndex,
                _rdMult,
                _cancellationToken
            )
            : CdefSearch.FromQ(_settings.BaseQIndex, _settings.BitDepth, units);
        Filters.Cdef.Apply(
            _reconstruction,
            _subX,
            _subY,
            cdef,
            _modeInfo.IsSkip,
            _miRows,
            _miCols,
            _settings.BitDepth,
            _cancellationToken
        );
        return cdef;
    }

    // Each tile's bytes in raster order: a recorded tile is replayed with each unit's CDEF index at cdef_bits.
    private byte[][] FinishTiles(CdefParams? cdef)
    {
        var tiles = new byte[_tileWriters.Count][];
        for (int i = 0; i < tiles.Length; i++)
        {
            if (_cdefSearch)
                _tileWriters[i].Replay(unit => ((uint)cdef!.Units[unit], cdef.Bits));
            tiles[i] = _tileWriters[i].Finish();
        }

        return tiles;
    }

    private Av1Picture Reconstruction(Av1Picture source)
    {
        Av1Plane Crop(int p, Av1Plane like)
        {
            var plane = new Av1Plane(like.Width, like.Height, like.BitDepth);
            for (int y = 0; y < like.Height; y++)
            {
                _reconstruction[p]
                    .Samples.AsSpan(y * _reconstruction[p].Width, like.Width)
                    .CopyTo(plane.Samples.AsSpan(y * like.Width, like.Width));
            }

            return plane;
        }

        return _planes == 1
            ? new Av1Picture(Crop(0, source.Y), null, null, source.Layout)
            : new Av1Picture(Crop(0, source.Y), Crop(1, source.U!), Crop(2, source.V!), source.Layout);
    }

    // av1_encode_tiles: each tile in raster order starts from the frame's initial CDFs, a range coder of its own and
    // empty above contexts.
    private void EncodeTiles()
    {
        int superblock = 0;
        for (int row = 0; row < _tiles.Rows; row++)
        {
            for (int col = 0; col < _tiles.Cols; col++)
            {
                _tileRow = _tiles.MiRowStarts[row];
                _tileRowEnd = _tiles.MiRowStarts[row + 1];
                _tileCol = _tiles.MiColStarts[col];
                _tileColEnd = _tiles.MiColStarts[col + 1];
                _writer = new RangeEncoder();
                if (_cdefSearch)
                    _writer.StartRecording();
                _tileWriters.Add(_writer);
                _initialCdfs.CopyTo(_fc.Words, 0);
                _modeCosts = CostTables.FillModeRates(_fc);
                _coefficientCosts = CostTables.FillCoeffCosts(_fc);
                _modeInfo.StartTile(_writer, _tileRow, _tileCol);
                foreach (byte[] above in _aboveEntropy)
                    Array.Clear(above);
                EncodeTile(ref superblock);
            }
        }
    }

    private void EncodeTile(ref int superblock)
    {
        for (int sbRow = _tileRow; sbRow < _tileRowEnd; sbRow += SuperblockMi)
        {
            _modeInfo.StartSuperblockRow();
            foreach (byte[] left in _leftEntropy)
                Array.Clear(left);
            for (int sbCol = _tileCol; sbCol < _tileColEnd; sbCol += SuperblockMi)
            {
                SuperblockHook?.Invoke(superblock++);
                _cancellationToken.ThrowIfCancellationRequested();
                if (_features is not null)
                {
                    // av1_set_cost_upd_freq: the costs follow the adapted CDFs, refilled before each superblock or
                    // before each superblock row.
                    if (_features.CostUpdatePerSuperblock || sbCol == _tileCol)
                    {
                        _modeCosts = CostTables.FillModeRates(_fc);
                        _coefficientCosts = CostTables.FillCoeffCosts(_fc);
                    }

                    if (_partitionGrid is null)
                    {
                        EncodeSearchedSuperblock(sbRow, sbCol);
                        continue;
                    }

                    VariancePartition.Choose(
                        _source[0].Samples,
                        _source[0].Width,
                        sbRow,
                        sbCol,
                        _miRows,
                        _miCols,
                        _frameArea,
                        _settings.BaseQIndex,
                        _settings.BitDepth,
                        _subX,
                        _subY,
                        _features,
                        _partitionGrid!
                    );
                }

                Partition(sbRow, sbCol, BlockSize.Block64x64);
            }
        }
    }

    // write_modes_sb: the partition toward the target block (PARTITION_SPLIT where the block lies partly outside the
    // frame), its blocks, then update_ext_partition_context.
    private void Partition(int r, int c, BlockSize size)
    {
        if (r >= _miRows || c >= _miCols)
            return;
        int n4 = BlockSizes.MiWidth(size);
        int half = n4 / 2;
        int quarter = n4 / 4;
        bool complete = r + half < _miRows && c + half < _miCols;
        PartitionType partition =
            !complete ? PartitionType.Split
            : _partitionGrid is null ? Toward(size, _target)
            : GridPartition(r, c, size);
        _modeInfo.WritePartition(r, c, size, partition);
        BlockSize subsize = ModeInfoWriter.Subsize(size, partition);
        switch (partition)
        {
            case PartitionType.None:
                EncodeBlock(r, c, subsize, partition);
                break;
            case PartitionType.Horz:
                EncodeBlock(r, c, subsize, partition);
                EncodeBlock(r + half, c, subsize, partition);
                break;
            case PartitionType.Vert:
                EncodeBlock(r, c, subsize, partition);
                EncodeBlock(r, c + half, subsize, partition);
                break;
            case PartitionType.Horz4:
                for (int i = 0; i < 4 && r + i * quarter < _miRows; i++)
                    EncodeBlock(r + i * quarter, c, subsize, partition);
                break;
            case PartitionType.Vert4:
                for (int i = 0; i < 4 && c + i * quarter < _miCols; i++)
                    EncodeBlock(r, c + i * quarter, subsize, partition);
                break;
            case PartitionType.Split when size == BlockSize.Block8x8:
                for (int i = 0; i < 4; i++)
                    EncodeBlock(r + (i >> 1), c + (i & 1), subsize, partition);
                break;
            default:
                Partition(r, c, subsize);
                Partition(r, c + half, subsize);
                Partition(r + half, c, subsize);
                Partition(r + half, c + half, subsize);
                break;
        }

        _modeInfo.UpdatePartitionContext(r, c, size, partition);
    }

    // get_partition over the variance partition's grid, limited to NONE, HORZ, VERT and SPLIT. A block that would
    // reach past the coded area splits instead (8x8 blocks never do), so no transform block lies outside the planes:
    // libaom keeps such a block where half of it fits.
    private PartitionType GridPartition(int r, int c, BlockSize size)
    {
        int n4 = BlockSizes.MiWidth(size);
        if (r + n4 > _miRows || c + n4 > _miCols)
            return PartitionType.Split;
        int chosen = _partitionGrid![r * _miCols + c];
        var subsize = (BlockSize)(chosen - 1);
        if (chosen == 0 || subsize == size || BlockSizes.Width(subsize) > BlockSizes.Width(size))
            return PartitionType.None;
        bool vertical = BlockSizes.Width(subsize) < BlockSizes.Width(size);
        bool horizontal = BlockSizes.Height(subsize) < BlockSizes.Height(size);
        if (vertical && horizontal)
            return PartitionType.Split;
        return vertical ? PartitionType.Vert : PartitionType.Horz;
    }

    // The partition of a square block that reaches target: NONE at it, HORZ, VERT, HORZ_4 or VERT_4 where it is a
    // half or quarter of the block, SPLIT otherwise.
    private static PartitionType Toward(BlockSize size, BlockSize target)
    {
        int side = BlockSizes.Width(size);
        int w = BlockSizes.Width(target);
        int h = BlockSizes.Height(target);
        return (w == side, h == side) switch
        {
            (true, true) => PartitionType.None,
            (true, false) when h * 2 == side => PartitionType.Horz,
            (true, false) when h * 4 == side => PartitionType.Horz4,
            (false, true) when w * 2 == side => PartitionType.Vert,
            (false, true) when w * 4 == side => PartitionType.Vert4,
            _ => PartitionType.Split,
        };
    }

    // write_modes_b and the decoder's decode_token_recon_block: the mode info, then each coded plane's transform
    // blocks in raster order, luma first. A skipped block codes no coefficients and zeroes its entropy contexts; its
    // reconstruction is the prediction. The luma reconstruction is stored for CfL after each luma transform block.
    // chosen is the partition search's mode info and luma transform types for the block; a dry run codes nothing but
    // leaves the reconstruction and every context the coded block would.
    private void EncodeBlock(
        int r,
        int c,
        BlockSize size,
        PartitionType partition,
        BlockChoice? chosen = null,
        bool dryRun = false
    )
    {
        BlockModeInfo mi =
            chosen is not null ? chosen.Mode
            : _features is null ? ModeInfo(r, c, size)
            : Search(r, c, size, partition);
        _blockTxTypes = chosen?.Types;
        _dryRun = dryRun;
        if (_features is null)
        {
            _modeInfo.WriteBlock(r, c, mi);
            _deblockGrid?.Record(r, c, mi.Size, mi.TxSize);
            BlockHook?.Invoke(r, c, mi);
        }
        bool chroma = _planes > 1 && ModeInfoWriter.IsChromaReference(r, c, size, _subX, _subY);
        bool cfl = chroma && mi.UvMode == UvPredictionMode.Cfl;
        int planes = chroma ? _planes : 1;
        for (int p = 0; p < planes; p++)
        {
            int sx = p == 0 ? 0 : _subX;
            int sy = p == 0 ? 0 : _subY;
            BlockSize planeSize = p == 0 ? size : BlockSizes.PlaneSize(size, sx, sy)!.Value;
            int blockWidth = BlockSizes.Width(planeSize);
            int blockHeight = BlockSizes.Height(planeSize);
            // A sub-8x8 chroma reference at an odd mi position codes the chroma of its whole 8x8 group.
            int x = (c >> sx) * 4;
            int y = (r >> sy) * 4;
            if (mi.Skip)
            {
                _aboveEntropy[p].AsSpan(x >> 2, Math.Min(blockWidth >> 2, _aboveEntropy[p].Length - (x >> 2))).Clear();
                int leftStart = (y >> 2) & ((SuperblockMi >> sy) - 1);
                _leftEntropy[p].AsSpan(leftStart, Math.Min(blockHeight >> 2, _leftEntropy[p].Length - leftStart)).Clear();
            }

            TxSize txSize =
                p == 0 ? mi.TxSize
                : _lossless ? TxSize.Tx4x4
                : ModeInfoWriter.ChromaTxSize(size, sx, sy);
            int txWidth = TxSizes.Width(txSize);
            int txHeight = TxSizes.Height(txSize);
            bool blockLargerThanTx = blockWidth * blockHeight > txWidth * txHeight;
            IntraBlock block = Geometry(p, r, c, size, partition, _modeInfo.EdgeFilterType(r, c, size, p));
            PredictionMode mode = p == 0 ? mi.YMode : ModeInfoWriter.UvIntraMode(mi.UvMode);
            int angleDelta = p == 0 ? mi.YAngleDelta : mi.UvAngleDelta;
            FilterIntraMode? filter = p == 0 ? mi.Filter : null;
            int? alpha = p > 0 && cfl ? ChromaFromLuma.Alpha(mi.CflAlphaIndex, mi.CflAlphaSigns, p) : null;
            int index = 0;
            for (int ty = 0; ty < blockHeight; ty += txHeight)
            {
                for (int tx = 0; tx < blockWidth; tx += txWidth, index++)
                {
                    TxType txType =
                        p == 0
                            ? LumaTxType(r, c, txSize, index, (ty >> 2) * (blockWidth >> 2) + (tx >> 2))
                            : ModeInfoWriter.ChromaTxType(mi.UvMode, txSize, _lossless);
                    var transform = new TransformBlockInfo(p, x + tx, y + ty, txSize, txType, blockLargerThanTx);
                    TransformBlock(transform, block, ty >> 2, tx >> 2, mode, angleDelta, filter, mi.Skip, alpha);
                    if (p == 0 && cfl)
                    {
                        Av1Plane luma = _reconstruction[0];
                        _cfl!.Store(luma.Samples, (y + ty) * luma.Width + x + tx, luma.Width, ty >> 2, tx >> 2, txSize);
                    }
                }
            }
        }

        if (_features is not null)
        {
            // encode_block_intra clears skip_txfm at the first transform block with coefficients.
            mi.Skip = _pending.TrueForAll(t => t.Eob == 0);
            if (dryRun)
            {
                _modeInfo.RecordBlock(r, c, mi);
            }
            else
            {
                _modeInfo.WriteBlock(r, c, mi);
                _deblockGrid?.Record(r, c, mi.Size, mi.TxSize);
                BlockHook?.Invoke(r, c, mi);
            }
        }

        // A skipped block codes no coefficients: its transform blocks all quantised to zero.
        foreach (PendingTransform t in mi.Skip || dryRun ? [] : _pending)
        {
            EntropyContexts contexts = t.Contexts;
            ReadOnlySpan<int> qcoeffs = _pendingCoefficients.AsSpan(t.Offset, TxSizes.CodedArea(t.TxSize));
            CoefficientWriter.Write(_writer, _fc, t.TxSize, t.TxType, qcoeffs, t.Eob, ref contexts);
            CoefficientHook?.Invoke(t.Contexts.Plane, t.TxSize, t.TxType, qcoeffs.ToArray(), t.Eob);
        }

        _pending.Clear();
        _pendingUsed = 0;
        _blockTxTypes = null;
        _dryRun = false;
    }

    // av1_nonrd_pick_intra_mode for the block at (r, c): its luma mode at the largest transform, UV_DC_PRED. The
    // search predicts over the block's reconstruction, which the block's own coding then rewrites.
    private BlockModeInfo Search(int r, int c, BlockSize size, PartitionType partition)
    {
        (PredictionMode above, PredictionMode left, int skipContext) = _modeInfo.Neighbours(r, c);
        IntraBlock block = Geometry(0, r, c, size, partition, _modeInfo.EdgeFilterType(r, c, size, 0));
        Av1Plane source = _source[0];
        int stride = source.Width;
        uint variance = IntraModeSearch.SourceVariance(
            source.Samples.AsSpan(r * 4 * stride + c * 4),
            stride,
            BlockSizes.Width(size),
            BlockSizes.Height(size),
            _settings.BitDepth
        );
        var inputs = new IntraSearchInputs(
            _settings.BitDepth,
            _quantizer,
            _rdMult,
            _modeCosts,
            above,
            left,
            skipContext,
            variance,
            _features!
        );
        IntraSearchResult result = IntraModeSearch.PickLumaNonRd(
            block,
            source.Samples,
            _reconstruction[0].Samples,
            stride,
            inputs
        );
        return new BlockModeInfo
        {
            Size = size,
            YMode = result.Mode,
            UvMode = UvPredictionMode.Dc,
            // The search runs at the block's largest transform even when lossless; av1_get_tx_size codes TX_4X4 then.
            TxSize = _lossless ? TxSize.Tx4x4 : result.TxSize,
        };
    }

    // One transform block's coefficients, held until its block's mode info is written.
    private readonly record struct PendingTransform(TxSize TxSize, TxType TxType, int Offset, int Eob, EntropyContexts Contexts);

    // The block's mode info: DC_PRED, UV_DC_PRED, no skip and the target's transform depth, with the test seams
    // applied, or the draws of MixedModeInfo.
    private BlockModeInfo ModeInfo(int r, int c, BlockSize size)
    {
        if (_settings.MixedModeInfo is int seed)
            return Mixed(seed, r, c, size);

        var mi = new BlockModeInfo
        {
            Size = size,
            YMode = PredictionMode.Dc,
            UvMode = UvPredictionMode.Dc,
            TxSize = _lossless ? TxSize.Tx4x4 : ModeInfoWriter.LumaTxSize(size, _targetDepth),
            Skip = _settings.ForcedSkip ?? false,
        };
        if (_settings.ForcedMode is var (mode, angleDelta, filter))
        {
            mi.YMode = mode;
            mi.YAngleDelta = angleDelta;
            mi.Filter = filter;
        }

        if (_settings.ForcedUvMode is var (uvMode, uvDelta, alphaU, alphaV))
        {
            mi.UvMode = uvMode;
            mi.UvAngleDelta = uvDelta;
            if (uvMode == UvPredictionMode.Cfl)
                (mi.CflAlphaIndex, mi.CflAlphaSigns) = ChromaFromLuma.Code(alphaU, alphaV);
        }

        return mi;
    }

    // Mode info drawn from a hash of the seed and the block's position: every value each element can take where the
    // block allows it.
    private BlockModeInfo Mixed(int seed, int r, int c, BlockSize size)
    {
        uint Draw(int salt, uint count) => Hash(seed, r, c, salt) % count;

        var mi = new BlockModeInfo
        {
            Size = size,
            Skip = Draw(0, 4) == 0,
            YMode = (PredictionMode)Draw(1, 13),
        };
        bool angleDeltas = ModeInfoWriter.UsesAngleDelta(size);
        if (angleDeltas && IntraPredictor.IsDirectional(mi.YMode))
            mi.YAngleDelta = (int)Draw(2, 7) - IntraPredictor.MaxAngleDelta;
        if (ModeInfoWriter.FilterIntraAllowed(mi.YMode, size) && Draw(3, 2) == 0)
            mi.Filter = (FilterIntraMode)Draw(4, 5);
        if (_planes > 1)
        {
            bool cflAllowed = ModeInfoWriter.CflAllowed(size, _lossless, _subX, _subY);
            mi.UvMode = (UvPredictionMode)Draw(5, cflAllowed ? 14u : 13u);
            if (angleDeltas && IntraPredictor.IsDirectional(ModeInfoWriter.UvIntraMode(mi.UvMode)))
                mi.UvAngleDelta = (int)Draw(6, 7) - IntraPredictor.MaxAngleDelta;
            if (mi.UvMode == UvPredictionMode.Cfl)
            {
                int alphaU = (int)Draw(7, 33) - ChromaFromLuma.MaxAlpha;
                int alphaV = (int)Draw(8, 33) - ChromaFromLuma.MaxAlpha;
                (mi.CflAlphaIndex, mi.CflAlphaSigns) = ChromaFromLuma.Code(alphaU == 0 && alphaV == 0 ? 1 : alphaU, alphaV);
            }
        }

        mi.TxSize = _lossless
            ? TxSize.Tx4x4
            : ModeInfoWriter.LumaTxSize(size, (int)Draw(9, (uint)ModeInfoWriter.MaxTxDepth(size) + 1));
        return mi;
    }

    // The luma transform type of the index-th transform block of the block at (r, c), whose top-left 4x4 unit is
    // unit of the block: the search's type, the forced type, a type of the intra set drawn by MixedModeInfo, or
    // DCT_DCT.
    private TxType LumaTxType(int r, int c, TxSize txSize, int index, int unit)
    {
        if (_lossless)
            return TxType.DctDct;
        if (_blockTxTypes is TxType[] types)
            return TxSizes.Width(txSize) > 32 || TxSizes.Height(txSize) > 32 ? TxType.DctDct : types[unit];
        if (_forcedTxType is TxType forced)
            return forced;
        if (_settings.MixedModeInfo is not int seed)
            return TxType.DctDct;
        ExtTxSet set = TxSizes.IntraSet(txSize);
        TxType[] allowed = [.. Enum.GetValues<TxType>().Where(t => TxSizes.Allows(set, t))];
        return allowed[Hash(seed, r, c, 16 + index) % (uint)allowed.Length];
    }

    // splitmix64's finaliser over the seed, the position and the element.
    private static uint Hash(int seed, int r, int c, int salt)
    {
        ulong x = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL;
        x ^= (((ulong)(uint)r << 32) | (uint)c) * 0xBF58476D1CE4E5B9UL;
        x ^= (ulong)(uint)salt * 0x94D049BB133111EBUL;
        x ^= x >> 30;
        x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 27;
        x *= 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return (uint)x;
    }

    // The MACROBLOCKD state av1_predict_intra_block reads for one plane of the block at (r, c) in 4x4 units, with
    // set_mi_row_col's chroma_up_available and chroma_left_available for a subsampled side of 4.
    private IntraBlock Geometry(int plane, int r, int c, BlockSize size, PartitionType partition, int edgeFilterType)
    {
        int sx = plane == 0 ? 0 : _subX;
        int sy = plane == 0 ? 0 : _subY;
        bool haveTop = sy == 1 && BlockSizes.MiHeight(size) < 2 ? _modeInfo.Up(r - 1) : _modeInfo.Up(r);
        bool haveLeft = sx == 1 && BlockSizes.MiWidth(size) < 2 ? _modeInfo.Left(c - 1) : _modeInfo.Left(c);
        return new IntraBlock
        {
            SuperblockSize = BlockSize.Block64x64,
            Size = size,
            Partition = partition,
            MiRow = r,
            MiCol = c,
            MiRows = _miRows,
            MiCols = _miCols,
            TileMiRowEnd = _tileRowEnd,
            TileMiColEnd = _tileColEnd,
            SubX = sx,
            SubY = sy,
            HaveTop = haveTop,
            HaveLeft = haveLeft,
            PlaneWidth = Math.Max(BlockSizes.Width(size) >> sx, 4),
            PlaneHeight = Math.Max(BlockSizes.Height(size) >> sy, 4),
            EnableEdgeFilter = Av1SequenceHeader.EnableIntraEdgeFilter,
            EdgeFilterType = edgeFilterType,
        };
    }

    // One transform block of a plane at (X, Y) in that plane's samples. BlockLargerThanTx is the plane block holding
    // more pixels than the transform, which the coefficient contexts read.
    private readonly record struct TransformBlockInfo(
        int Plane,
        int X,
        int Y,
        TxSize TxSize,
        TxType TxType,
        bool BlockLargerThanTx
    );

    // One transform block: the intra prediction at (rowOff, colOff) of its plane block (then CfL's alpha times the
    // luma AC where alpha is set), and unless the block is skipped the forward transform (the 4x4 Walsh-Hadamard in a
    // lossless frame), quantize_b, the coefficients, then the decoder's reconstruction (decodetxb.c's dequantisation
    // with the size's scale shift, the inverse transform).
    private void TransformBlock(
        in TransformBlockInfo t,
        in IntraBlock block,
        int rowOff,
        int colOff,
        PredictionMode mode,
        int angleDelta,
        FilterIntraMode? filter,
        bool skip,
        int? alpha
    )
    {
        int plane = t.Plane;
        int x = t.X;
        int y = t.Y;
        TxSize txSize = t.TxSize;
        TxType txType = t.TxType;
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        int area = TxSizes.CodedArea(txSize);
        int scale = TxSizes.Scale(txSize);
        Av1Plane source = _source[plane];
        Av1Plane reconstruction = _reconstruction[plane];
        int stride = reconstruction.Width;
        ushort[] recon = reconstruction.Samples;

        IntraEdges edges = IntraEdge.Availability(block, txSize, rowOff, colOff, mode, angleDelta, filter is not null);
        IntraPredictor.Predict(mode, angleDelta, filter, txSize, edges, recon, y * stride + x, stride, _settings.BitDepth);
        if (alpha is int alphaQ3)
            _cfl!.Predict(recon, y * stride + x, stride, txSize, alphaQ3, _settings.BitDepth);
        if (skip)
            return;

        Span<short> residual = stackalloc short[w * h];
        for (int i = 0; i < h; i++)
        {
            for (int j = 0; j < w; j++)
                residual[i * w + j] = (short)(source.Samples[(y + i) * stride + x + j] - recon[(y + i) * stride + x + j]);
        }

        Span<int> coeffs = stackalloc int[area];
        if (_lossless)
            ForwardTransform.Wht(residual, w, coeffs);
        else
            ForwardTransform.Apply(residual, w, coeffs, txSize, txType, _settings.BitDepth);
        Span<int> qcoeffs = stackalloc int[area];
        Span<int> dqcoeffs = stackalloc int[area];
        int sy = plane == 0 ? 0 : _subY;
        Span<byte> above = _aboveEntropy[plane].AsSpan(x >> 2, w >> 2);
        Span<byte> left = _leftEntropy[plane].AsSpan((y >> 2) & ((SuperblockMi >> sy) - 1), h >> 2);
        (int skipContext, int dcSignContext) = CoefficientWriter.Contexts(plane, txSize, t.BlockLargerThanTx, above, left);
        // The output run's trellis (optimize_coefficients at its speed-0 default, none in a lossless frame), or a dry
        // run's (is_trellis_used), at the superblock's rdmult.
        int eob = IntraEncode.Quantize(
            coeffs,
            qcoeffs,
            dqcoeffs,
            txSize,
            txType,
            _quantizer,
            !_lossless && (!_dryRun || IntraEncode.TrellisUsed(_features!.OptimizeCoefficients, output: false)),
            _coefficientCosts.For(txSize, plane > 0 ? 1 : 0),
            skipContext,
            dcSignContext,
            Trellis.RdMult(_blockRdMult, 0, plane, _settings.BitDepth, _features?.UseChromaTrellisRdMult ?? false),
            IntraEncode.TxTypeCost(
                _modeCosts,
                plane,
                txSize,
                filter is FilterIntraMode direction ? FilterIntra.Direction(direction) : mode,
                txType
            )
        );
        var contexts = new EntropyContexts
        {
            Plane = plane,
            SkipContext = skipContext,
            DcSignContext = dcSignContext,
            IntraDirection = (int)(filter is FilterIntraMode filterMode ? FilterIntra.Direction(filterMode) : mode),
            BaseQIndex = _settings.BaseQIndex,
        };
        contexts.Context = CoefficientWriter.EntropyContextByte(qcoeffs, TxSizes.Scan(txSize, txType), eob);
        above.Fill(contexts.Context);
        left.Fill(contexts.Context);
        qcoeffs.CopyTo(_pendingCoefficients.AsSpan(_pendingUsed, area));
        _pending.Add(new PendingTransform(txSize, txType, _pendingUsed, eob, contexts));
        _pendingUsed += area;

        if (eob == 0)
            return;
        Span<int> dequantized = dqcoeffs;
        int maximum = (1 << (7 + _settings.BitDepth)) - 1;
        int minimum = -(1 << (7 + _settings.BitDepth));
        for (int pos = 0; pos < area; pos++)
        {
            int level = Math.Abs(qcoeffs[pos]) & 0xFFFFF;
            int value = (int)((long)level * (pos == 0 ? _quantizer.DcDequant : _quantizer.AcDequant) & 0xFFFFFF) >> scale;
            dequantized[pos] = Math.Clamp(qcoeffs[pos] < 0 ? -value : value, minimum, maximum);
        }

        if (_lossless)
            InverseTransform.WhtAddTo(dequantized, recon.AsSpan(y * stride + x), stride, _settings.BitDepth, eob);
        else
            InverseTransform.AddTo(dequantized, recon.AsSpan(y * stride + x), stride, txSize, txType, _settings.BitDepth, eob);
    }
}
