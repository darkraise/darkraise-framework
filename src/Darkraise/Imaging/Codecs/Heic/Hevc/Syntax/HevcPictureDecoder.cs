// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibDecoder/TDecCu.cpp, source/Lib/TLibDecoder/TDecEntropy.cpp, source/Lib/TLibDecoder/TDecSbac.cpp, source/Lib/TLibDecoder/TDecSlice.cpp, source/Lib/TLibCommon/TComDataCU.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

// slice_segment_data() of an intra picture, 7.3.8, read as HM's TDecSlice, TDecCu, TDecEntropy and TDecSbac read it,
// each transform block reconstructed as soon as it is read (8.4.4.1, 8.6): HM reads a whole CTU before reconstructing
// it, in the same z-order, so the samples are the same. CTBs are read in tile scan, each tile and, under wavefront
// entry points, each CTB row of a tile from its own substream (9.3.1, HM's decompressSlice). Per 4x4 luma unit the
// decoder keeps the coding tree depth, the luma intra mode (DC for a PCM CU, as 8.4.2 reads it), QpY, the PCM and
// bypass flags, whether a transform or coding block edge runs along its left or top side, and the region (one slice
// within one tile, 6.4.1) that reconstructed it; per CTB its slice, tile, region, slice header and SAO parameters. The
// in-loop filters read the flags, QpY and the per-CTB maps.
internal sealed class HevcPictureDecoder
{
    internal const byte PcmFlag = 1;
    internal const byte BypassFlag = 2;
    internal const byte LeftEdgeFlag = 4;
    internal const byte TopEdgeFlag = 8;
    private const int Log2MaxTransformSkipSize = 2;

    private readonly HevcSps _sps;
    private readonly HevcPps _pps;
    private readonly HevcPicture _picture;
    private readonly HevcCtuTrace? _trace;
    private readonly HevcCabacDecoder _cabac = new();
    private readonly byte[] _contexts = new byte[HevcContexts.Count];
    private readonly HevcScalingFactors? _scaling;
    private readonly int _log2MinCuQpDeltaSize;

    private readonly int _unitsWide;
    private readonly byte[] _ctDepth;
    private readonly byte[] _intraMode;
    private readonly byte[] _flags;
    private readonly sbyte[] _qpY;
    private readonly int[] _reconstructed;
    private readonly int[] _ctbSlice;
    private readonly int[] _ctbTile;
    private readonly int[] _ctbRegion;
    private readonly int[] _tsToRs;
    private readonly HevcSliceHeader[] _ctbHeader;

    // TableStateIdxWpp and TableStateIdxDs (9.3.1): the contexts after a tile row's second CTB, and at the end of a
    // slice segment.
    private readonly byte[] _wppContexts = new byte[HevcContexts.Count];
    private readonly byte[] _segmentEndContexts = new byte[HevcContexts.Count];

    private readonly int[] _levels = new int[32 * 32];
    private readonly int[] _coefficients = new int[32 * 32];
    private readonly int[] _residual = new int[32 * 32];
    private readonly ushort[] _line = new ushort[(4 * 32) + 1];
    private readonly ushort[] _filtered = new ushort[(4 * 32) + 1];
    private readonly bool[] _available = new bool[(4 * 32) + 1];

    private HevcSliceHeader _header = null!;
    private int _sliceAddressRs;
    private int _sliceAddressTs;
    private int _region;
    private byte[] _data = [];
    private int[] _substreamStarts = [];
    private int _substream;
    private int _substreamEnd;

    private int _previousQpY;
    private int _qpYPredicted;
    private int _cuQpDeltaVal;
    private bool _isCuQpDeltaCoded;

    private int _cuX;
    private int _cuY;
    private bool _bypass;
    private int _chromaMode;

    internal HevcPictureDecoder(HevcSps sps, HevcPps pps, HevcPicture picture, HevcCtuTrace? trace)
    {
        _sps = sps;
        _pps = pps;
        _picture = picture;
        _trace = trace;
        if (sps.ScalingListEnabled)
            _scaling = HevcScalingFactors.Create(pps.ScalingList ?? sps.ScalingList!);
        _log2MinCuQpDeltaSize = sps.Log2CtbSize - (pps.CuQpDeltaEnabled ? pps.DiffCuQpDeltaDepth : 0);

        _unitsWide = sps.Width >> 2;
        int units = _unitsWide * (sps.Height >> 2);
        _ctDepth = AllocationHook.Allocate<byte>(units);
        _intraMode = AllocationHook.Allocate<byte>(units);
        _flags = AllocationHook.Allocate<byte>(units);
        _qpY = AllocationHook.Allocate<sbyte>(units);
        _reconstructed = AllocationHook.Allocate<int>(units);
        _ctbSlice = AllocationHook.Allocate<int>(sps.PicSizeInCtbs);
        Array.Fill(_ctbSlice, -1);
        _ctbTile = AllocationHook.Allocate<int>(sps.PicSizeInCtbs);
        _ctbRegion = AllocationHook.Allocate<int>(sps.PicSizeInCtbs);
        _tsToRs = AllocationHook.Allocate<int>(sps.PicSizeInCtbs);
        _ctbHeader = new HevcSliceHeader[sps.PicSizeInCtbs];
        Sao = AllocationHook.Allocate<HevcSaoParameters>(3L * sps.PicSizeInCtbs);

        // CtbAddrTsToRs and TileId of 6.5.1, with the tiles in raster order.
        int[] columns = pps.ColumnBoundaries;
        int[] rows = pps.RowBoundaries;
        int ts = 0;
        for (int tileY = 0; tileY < pps.TileRows; tileY++)
        {
            for (int tileX = 0; tileX < pps.TileColumns; tileX++)
            {
                for (int y = rows[tileY]; y < rows[tileY + 1]; y++)
                {
                    for (int x = columns[tileX]; x < columns[tileX + 1]; x++)
                    {
                        int rs = (y * sps.PicWidthInCtbs) + x;
                        _tsToRs[ts++] = rs;
                        _ctbTile[rs] = (tileY * pps.TileColumns) + tileX;
                    }
                }
            }
        }
    }

    // Each CTB's SAO parameters, three components each, for the in-loop filters.
    internal HevcSaoParameters[] Sao { get; }

    internal HevcSps Sps => _sps;

    internal HevcPps Pps => _pps;

    // Per 4x4 luma unit, row-major, UnitsWide to a row: the flags above and QpY.
    internal int UnitsWide => _unitsWide;

    internal ReadOnlySpan<byte> Flags => _flags;

    internal ReadOnlySpan<sbyte> QpY => _qpY;

    // Per CTB in raster order: the tile scan address of the slice that holds it (HM's SliceCurStartCtuTsAddr, so a
    // later slice has a larger value), its tile, and its slice's header.
    internal ReadOnlySpan<int> CtbSlice => _ctbSlice;

    internal ReadOnlySpan<int> CtbTile => _ctbTile;

    internal ReadOnlySpan<HevcSliceHeader> CtbHeader => _ctbHeader;

    // The bytes a picture of the SPS's size keeps in these maps.
    internal static long MapBytes(HevcSps sps)
    {
        long units = (long)(sps.Width >> 2) * (sps.Height >> 2);
        return (units * 8) + (sps.PicSizeInCtbs * (16L + 8 + (3 * 28)));
    }

    internal void Decode(HevcSliceSegment segment, HevcNalUnit unit, CancellationToken cancellationToken)
    {
        // 7.4.2.4.2 keeps a picture's parameter sets unchanged; one sent again between its slice segments would size a
        // segment by other parameters than the picture's maps, so it is refused, an identical copy included.
        if (!ReferenceEquals(segment.Pps, _pps))
            throw Malformed("An HEVC picture's parameter sets change between its slice segments.");

        bool sync = _pps.EntropyCodingSyncEnabled;
        int widthInCtbs = _sps.PicWidthInCtbs;
        int start = segment.TileScanAddress;
        _header = segment.Header;
        if (!segment.Dependent)
        {
            _sliceAddressRs = segment.Address;
            _sliceAddressTs = start;
            _previousQpY = _header.QpY;
        }

        _data = unit.RbspBuffer;
        _substreamStarts = unit.SubstreamStarts(segment.DataOffset, segment.EntryPointOffsets);
        _substream = -1;
        NextSubstream();
        HevcContexts.Initialize(_contexts, _header.QpY);
        _trace?.Add("slice_segment", 0, 0, $" {_header.PicOrderCntLsb} {start} {(segment.Dependent ? 1 : 0)}");

        // A dependent segment carries on from the contexts the previous segment ended with, unless it starts a tile,
        // or a tile row under wavefronts where the tile is one CTB wide (HM's decompressSlice).
        if (segment.Dependent && !FirstInTile(segment.Address) && (TileColumnWidth(segment.Address) >= 2 || !sync))
        {
            _segmentEndContexts.CopyTo(_contexts, 0);
        }

        for (int ts = start; ; ts++)
        {
            if (ts >= _sps.PicSizeInCtbs)
                throw Malformed("An HEVC slice segment's data continue past the picture's last CTB.");
            int ctb = _tsToRs[ts];
            int ctbX = ctb % widthInCtbs;
            int ctbY = ctb / widthInCtbs;
            int tile = _ctbTile[ctb];
            int tileLeft = _pps.ColumnBoundaries[tile % _pps.TileColumns];
            int tileRight = _pps.ColumnBoundaries[(tile % _pps.TileColumns) + 1];
            int tileBottom = _pps.RowBoundaries[(tile / _pps.TileColumns) + 1];
            bool firstInTile = FirstInTile(ctb);
            bool rowStart = ctbX == tileLeft;

            if ((ts == start && !segment.Dependent) || firstInTile)
                _region++;
            if (_ctbSlice[ctb] >= 0)
                throw Malformed("A CTB is coded by two slice segments.");
            _ctbSlice[ctb] = _sliceAddressTs;
            _ctbRegion[ctb] = _region;
            _ctbHeader[ctb] = _header;

            // 9.3.1: a tile, and a tile's CTB row under wavefronts, start a substream with fresh contexts; a row's
            // first CTB takes the contexts stored after the second CTB of the row above when that CTB is in the same
            // slice and tile. qPY_PREV starts again at SliceQpY there too (8.6.1).
            if (firstInTile || (sync && rowStart))
            {
                if (ts != start)
                {
                    NextSubstream();
                    HevcContexts.Initialize(_contexts, _header.QpY);
                }

                if (!firstInTile && ctbY > 0 && ctbX + 1 < widthInCtbs && _ctbRegion[ctb - widthInCtbs + 1] == _region)
                    _wppContexts.CopyTo(_contexts, 0);
                _previousQpY = _header.QpY;
            }

            if (rowStart)
                HeicCheckpoints.Check(HeicCheckpoint.CtuRow, ctbY, cancellationToken);

            int x0 = ctbX << _sps.Log2CtbSize;
            int y0 = ctbY << _sps.Log2CtbSize;
            _trace?.Add("ctu", x0, y0, $" {ctb}");
            if (_header.SaoLuma || _header.SaoChroma)
                ReadSao(ctb, ctbX, ctbY, x0, y0);
            CodingQuadtree(x0, y0, _sps.Log2CtbSize, 0);

            int end = _cabac.DecodeTerminate();
            _trace?.Add("end_of_slice_segment_flag", _cuX, _cuY, $" {end}");
            if (sync && ctbX == tileLeft + 1)
                _contexts.CopyTo(_wppContexts, 0);
            if (end != 0)
            {
                _cabac.Finish();
                if (_pps.DependentSliceSegmentsEnabled)
                    _contexts.CopyTo(_segmentEndContexts, 0);
                return;
            }

            if (ctbX + 1 == tileRight && (sync || ctbY + 1 == tileBottom))
            {
                if (_cabac.DecodeTerminate() == 0)
                    throw Malformed("An HEVC substream does not end with end_of_subset_one_bit.");
                _cabac.Finish();
            }
        }
    }

    // The engine starts on the slice segment's next substream (entry points, 7.4.7.1).
    private void NextSubstream()
    {
        _substream++;
        if (_substream + 1 >= _substreamStarts.Length)
            throw Malformed("An HEVC slice segment has more substreams than entry points.");
        _substreamEnd = _substreamStarts[_substream + 1];
        _cabac.Start(_data, _substreamStarts[_substream], _substreamEnd);
    }

    private bool FirstInTile(int ctb)
    {
        int tile = _ctbTile[ctb];
        int widthInCtbs = _sps.PicWidthInCtbs;
        return ctb % widthInCtbs == _pps.ColumnBoundaries[tile % _pps.TileColumns]
            && ctb / widthInCtbs == _pps.RowBoundaries[tile / _pps.TileColumns];
    }

    private int TileColumnWidth(int ctb)
    {
        int column = _ctbTile[ctb] % _pps.TileColumns;
        return _pps.ColumnBoundaries[column + 1] - _pps.ColumnBoundaries[column];
    }

    // Every CTB of the picture belongs to a decoded slice segment.
    internal void CheckComplete()
    {
        if (Array.IndexOf(_ctbSlice, -1) >= 0)
            throw Malformed("An HEVC picture's slice segments do not cover all of its CTBs.");
    }

    // sao_merge_left_flag and sao_merge_up_flag are sent when that CTB is in the slice and the tile, as 7.3.8.3 tests
    // the slice: by raster address against SliceAddrRs.
    private void ReadSao(int ctb, int ctbX, int ctbY, int x0, int y0)
    {
        int widthInCtbs = _sps.PicWidthInCtbs;
        int left = ctbX > 0 && ctb - 1 >= _sliceAddressRs && _ctbTile[ctb - 1] == _ctbTile[ctb] ? ctb - 1 : -1;
        int up =
            ctbY > 0 && ctb - widthInCtbs >= _sliceAddressRs && _ctbTile[ctb - widthInCtbs] == _ctbTile[ctb]
                ? ctb - widthInCtbs
                : -1;
        Span<bool> enabled = [_header.SaoLuma, _header.SaoChroma, _header.SaoChroma];
        Span<int> depths = [_sps.BitDepthLuma, _sps.BitDepthChroma, _sps.BitDepthChroma];
        HevcSao.Read(_cabac, _contexts, Sao, ctb, left, up, enabled, Components, depths, _trace, x0, y0);
    }

    private int Components => _sps.ChromaFormatIdc == 0 ? 1 : 3;

    // coding_quadtree(), 7.3.8.4 (HM's xDecodeCU above the CU).
    private void CodingQuadtree(int x0, int y0, int log2Size, int depth)
    {
        int size = 1 << log2Size;
        bool split;
        if (x0 + size <= _sps.Width && y0 + size <= _sps.Height && log2Size > _sps.Log2MinCbSize)
        {
            int context =
                (Parsed(x0 - 1, y0) && _ctDepth[Unit(x0 - 1, y0)] > depth ? 1 : 0)
                + (Parsed(x0, y0 - 1) && _ctDepth[Unit(x0, y0 - 1)] > depth ? 1 : 0);
            split = _cabac.DecodeBin(ref _contexts[HevcContexts.SplitCuFlag + context]) != 0;
            _trace?.Add("split_cu_flag", x0, y0, $" {(split ? 1 : 0)}");
        }
        else
        {
            split = log2Size > _sps.Log2MinCbSize;
        }

        if (log2Size >= _log2MinCuQpDeltaSize)
            StartQuantizationGroup(x0, y0);

        if (!split)
        {
            CodingUnit(x0, y0, log2Size, depth);
            return;
        }

        int half = size >> 1;
        int x1 = x0 + half;
        int y1 = y0 + half;
        CodingQuadtree(x0, y0, log2Size - 1, depth + 1);
        if (x1 < _sps.Width)
            CodingQuadtree(x1, y0, log2Size - 1, depth + 1);
        if (y1 < _sps.Height)
            CodingQuadtree(x0, y1, log2Size - 1, depth + 1);
        if (x1 < _sps.Width && y1 < _sps.Height)
            CodingQuadtree(x1, y1, log2Size - 1, depth + 1);
    }

    // 8.6.1: qPY_PRED of the quantization group at (xQg, yQg), from the QpY to its left and above inside the CTB, else
    // qPY_PREV, the QpY of the last CU of the previous quantization group (SliceQpY at the slice's start).
    private void StartQuantizationGroup(int xQg, int yQg)
    {
        _isCuQpDeltaCoded = false;
        _cuQpDeltaVal = 0;
        int mask = _sps.CtbSize - 1;
        int qpA = (xQg & mask) != 0 ? _qpY[Unit(xQg - 1, yQg)] : _previousQpY;
        int qpB = (yQg & mask) != 0 ? _qpY[Unit(xQg, yQg - 1)] : _previousQpY;
        _qpYPredicted = (qpA + qpB + 1) >> 1;
    }

    // QpY of (8-283).
    private int CuQpY
    {
        get
        {
            int offset = _sps.QpBdOffsetLuma;
            return ((_qpYPredicted + _cuQpDeltaVal + 52 + (2 * offset)) % (52 + offset)) - offset;
        }
    }

    // coding_unit(), 7.3.8.5, for an intra slice (HM's xDecodeCU at the leaf).
    private void CodingUnit(int x0, int y0, int log2Size, int depth)
    {
        int size = 1 << log2Size;
        _cuX = x0;
        _cuY = y0;
        _bypass = false;
        if (_pps.TransquantBypassEnabled)
        {
            _bypass = _cabac.DecodeBin(ref _contexts[HevcContexts.CuTransquantBypassFlag]) != 0;
            _trace?.Add("cu_transquant_bypass_flag", x0, y0, $" {(_bypass ? 1 : 0)}");
        }

        bool nxn = log2Size == _sps.Log2MinCbSize && _cabac.DecodeBin(ref _contexts[HevcContexts.PartSize]) == 0;
        _trace?.Add("part_mode", x0, y0, $" {(nxn ? 3 : 0)}");

        bool pcm = false;
        if (!nxn && _sps.PcmEnabled && log2Size >= _sps.Log2MinPcmCbSize && log2Size <= _sps.Log2MaxPcmCbSize)
        {
            pcm = _cabac.DecodeTerminate() != 0;
            _trace?.Add("pcm_flag", x0, y0, $" {(pcm ? 1 : 0)}");
        }

        byte flags = (byte)((pcm ? PcmFlag : 0) | (_bypass ? BypassFlag : 0));
        Fill(_ctDepth, x0, y0, size, (byte)depth);
        Fill(_flags, x0, y0, size, flags);
        MarkEdges(x0, y0, size);

        if (pcm)
        {
            Fill(_intraMode, x0, y0, size, (byte)HevcIntraPredictor.Dc);
            ReadPcm(x0, y0, log2Size);
        }
        else
        {
            ReadIntraModes(x0, y0, log2Size, nxn);
            int maxDepth = _sps.MaxTransformHierarchyDepthIntra + (nxn ? 1 : 0);
            TransformTree(x0, y0, x0, y0, log2Size, 0, 0, nxn, maxDepth, false, false);
        }

        int qpY = CuQpY;
        Fill(_qpY, x0, y0, size, (sbyte)qpY);
        _previousQpY = qpY;
    }

    // pcm_sample(), 7.3.8.7: after pcm_flag's terminating bin the engine has read up to the alignment; the samples
    // follow as fixed-length codes and the engine starts again after them (9.3.2.5).
    private void ReadPcm(int x0, int y0, int log2Size)
    {
        _cabac.Finish();
        long bit = (long)_cabac.Position * 8;
        int size = 1 << log2Size;
        for (int c = 0; c < Components; c++)
        {
            int side = c == 0 ? size : size / _sps.SubWidthC;
            int pcmDepth = c == 0 ? _sps.PcmBitDepthLuma : _sps.PcmBitDepthChroma;
            int shift = (c == 0 ? _sps.BitDepthLuma : _sps.BitDepthChroma) - pcmDepth;
            if (bit + ((long)side * side * pcmDepth) > (long)_substreamEnd * 8)
                throw Malformed("An HEVC CU's PCM samples run past the end of its slice data.");
            ushort[] plane = _picture.Plane(c);
            int stride = c == 0 ? _picture.Width : _picture.ChromaWidth;
            int px = c == 0 ? x0 : x0 / _sps.SubWidthC;
            int py = c == 0 ? y0 : y0 / _sps.SubHeightC;
            List<int>? traced = _trace is null ? null : [];
            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    int code = ReadBits(ref bit, pcmDepth);
                    traced?.Add(code);
                    plane[((py + y) * stride) + px + x] = (ushort)(code << shift);
                }
            }

            _trace?.Add("pcm_sample", x0, y0, $" {c} {string.Join(',', traced!)}");
        }

        _cabac.Start(_data, (int)(bit >> 3), _substreamEnd);
        MarkReconstructed(x0, y0, size);
    }

    private int ReadBits(ref long bit, int count)
    {
        int value = 0;
        for (int i = 0; i < count; i++, bit++)
            value = (value << 1) | ((_data[(int)(bit >> 3)] >> (7 - (int)(bit & 7))) & 1);
        return value;
    }

    // prev_intra_luma_pred_flag, mpm_idx, rem_intra_luma_pred_mode and intra_chroma_pred_mode, 7.3.8.5, with 8.4.2 and
    // 8.4.3 (HM's parseIntraDirLumaAng and parseIntraDirChroma).
    private void ReadIntraModes(int x0, int y0, int log2Size, bool nxn)
    {
        int parts = nxn ? 4 : 1;
        int pb = nxn ? 1 << (log2Size - 1) : 1 << log2Size;
        Span<bool> mpm = stackalloc bool[4];
        for (int j = 0; j < parts; j++)
        {
            mpm[j] = _cabac.DecodeBin(ref _contexts[HevcContexts.IntraPredMode]) != 0;
            _trace?.Add("prev_intra_luma_pred_flag", x0 + ((j & 1) * pb), y0 + ((j >> 1) * pb), $" {(mpm[j] ? 1 : 0)}");
        }

        Span<int> candidates = stackalloc int[3];
        int firstMode = 0;
        for (int j = 0; j < parts; j++)
        {
            int xPb = x0 + ((j & 1) * pb);
            int yPb = y0 + ((j >> 1) * pb);
            MostProbableModes(xPb, yPb, candidates);
            int mode;
            if (mpm[j])
            {
                int index = _cabac.DecodeBypass();
                if (index != 0)
                    index += _cabac.DecodeBypass();
                _trace?.Add("mpm_idx", xPb, yPb, $" {index}");
                mode = candidates[index];
            }
            else
            {
                mode = (int)_cabac.DecodeBypassBins(5);
                _trace?.Add("rem_intra_luma_pred_mode", xPb, yPb, $" {mode}");
                candidates.Sort();
                for (int i = 0; i < 3; i++)
                {
                    if (mode >= candidates[i])
                        mode++;
                }
            }

            _trace?.Add("IntraPredModeY", xPb, yPb, $" {mode}");
            Fill(_intraMode, xPb, yPb, pb, (byte)mode);
            if (j == 0)
                firstMode = mode;
        }

        if (_sps.ChromaFormatIdc == 0)
            return;
        int chroma = 4;
        if (_cabac.DecodeBin(ref _contexts[HevcContexts.ChromaPredMode]) != 0)
            chroma = (int)_cabac.DecodeBypassBins(2);
        _trace?.Add("intra_chroma_pred_mode", x0, y0, $" {chroma}");
        _chromaMode = HevcIntraPredictor.ChromaMode(chroma, firstMode);
    }

    // 8.4.2: candModeList from the left and above neighbours; the above one counts only inside the current CTB.
    private void MostProbableModes(int xPb, int yPb, Span<int> list)
    {
        int left = Parsed(xPb - 1, yPb) ? _intraMode[Unit(xPb - 1, yPb)] : HevcIntraPredictor.Dc;
        int above =
            Parsed(xPb, yPb - 1) && (yPb & (_sps.CtbSize - 1)) != 0 ? _intraMode[Unit(xPb, yPb - 1)] : HevcIntraPredictor.Dc;
        if (left == above)
        {
            if (left < 2)
            {
                list[0] = HevcIntraPredictor.Planar;
                list[1] = HevcIntraPredictor.Dc;
                list[2] = HevcIntraPredictor.Vertical;
            }
            else
            {
                list[0] = left;
                list[1] = 2 + ((left + 29) % 32);
                list[2] = 2 + ((left - 2 + 1) % 32);
            }

            return;
        }

        list[0] = left;
        list[1] = above;
        list[2] =
            left != HevcIntraPredictor.Planar && above != HevcIntraPredictor.Planar ? HevcIntraPredictor.Planar
            : left + above < 2 ? HevcIntraPredictor.Vertical
            : HevcIntraPredictor.Dc;
    }

    // transform_tree(), 7.3.8.8 (HM's xDecodeTransform). For 4:2:0 a 4x4 luma block's chroma cbfs are its parent's.
    private void TransformTree(
        int x0,
        int y0,
        int xBase,
        int yBase,
        int log2Size,
        int depth,
        int blkIdx,
        bool intraSplit,
        int maxDepth,
        bool parentCbfCb,
        bool parentCbfCr
    )
    {
        bool split;
        if (log2Size <= _sps.Log2MaxTbSize && log2Size > _sps.Log2MinTbSize && depth < maxDepth && !(intraSplit && depth == 0))
        {
            split = _cabac.DecodeBin(ref _contexts[HevcContexts.TransSubdivFlag + 5 - log2Size]) != 0;
            _trace?.Add("split_transform_flag", x0, y0, $" {log2Size} {(split ? 1 : 0)}");
        }
        else
        {
            split = log2Size > _sps.Log2MaxTbSize || (intraSplit && depth == 0);
        }

        bool cbfCb = parentCbfCb;
        bool cbfCr = parentCbfCr;
        if (_sps.ChromaFormatIdc != 0 && log2Size > 2)
        {
            cbfCb = (depth == 0 || parentCbfCb) && ReadCbf(x0, y0, 1, depth);
            cbfCr = (depth == 0 || parentCbfCr) && ReadCbf(x0, y0, 2, depth);
        }

        if (split)
        {
            int half = 1 << (log2Size - 1);
            TransformTree(x0, y0, x0, y0, log2Size - 1, depth + 1, 0, intraSplit, maxDepth, cbfCb, cbfCr);
            TransformTree(x0 + half, y0, x0, y0, log2Size - 1, depth + 1, 1, intraSplit, maxDepth, cbfCb, cbfCr);
            TransformTree(x0, y0 + half, x0, y0, log2Size - 1, depth + 1, 2, intraSplit, maxDepth, cbfCb, cbfCr);
            TransformTree(x0 + half, y0 + half, x0, y0, log2Size - 1, depth + 1, 3, intraSplit, maxDepth, cbfCb, cbfCr);
            return;
        }

        bool cbfLuma = ReadCbf(x0, y0, 0, depth);
        TransformUnit(x0, y0, xBase, yBase, log2Size, blkIdx, cbfLuma, cbfCb, cbfCr);
    }

    // cbf_luma, cbf_cb and cbf_cr: luma on context 1 at depth 0 and 0 below it, chroma on its depth (HM's
    // getCtxQtCbf).
    private bool ReadCbf(int x0, int y0, int cIdx, int depth)
    {
        int context = cIdx == 0 ? HevcContexts.QtCbf + (depth == 0 ? 1 : 0) : HevcContexts.QtCbf + 5 + depth;
        int cbf = _cabac.DecodeBin(ref _contexts[context]);
        _trace?.Add("cbf", x0, y0, $" {cIdx} {cbf}");
        return cbf != 0;
    }

    // transform_unit(), 7.3.8.10, and the intra decoding of its blocks, 8.4.4.1.
    private void TransformUnit(
        int x0,
        int y0,
        int xBase,
        int yBase,
        int log2Size,
        int blkIdx,
        bool cbfLuma,
        bool cbfCb,
        bool cbfCr
    )
    {
        if ((cbfLuma || cbfCb || cbfCr) && _pps.CuQpDeltaEnabled && !_isCuQpDeltaCoded)
            ReadCuQpDelta();

        Block(0, x0, y0, log2Size, _intraMode[Unit(x0, y0)], cbfLuma, x0, y0);
        if (_sps.ChromaFormatIdc != 0)
        {
            if (log2Size > 2)
            {
                Block(1, x0 / 2, y0 / 2, log2Size - 1, _chromaMode, cbfCb, x0, y0);
                Block(2, x0 / 2, y0 / 2, log2Size - 1, _chromaMode, cbfCr, x0, y0);
            }
            else if (blkIdx == 3)
            {
                Block(1, xBase / 2, yBase / 2, 2, _chromaMode, cbfCb, xBase, yBase);
                Block(2, xBase / 2, yBase / 2, 2, _chromaMode, cbfCr, xBase, yBase);
            }
        }

        MarkEdges(x0, y0, 1 << log2Size);
        MarkReconstructed(x0, y0, 1 << log2Size);
    }

    // cu_qp_delta_abs (a TR prefix of cMax 5, then EG0) and cu_qp_delta_sign_flag, 7.3.8.14; CuQpDeltaVal's range,
    // 7.4.9.14.
    private void ReadCuQpDelta()
    {
        int magnitude = HevcBinarization.ReadUnaryMax(_cabac, _contexts.AsSpan(HevcContexts.DeltaQp, 3), 1, 5);
        if (magnitude >= 5)
            magnitude += HevcBinarization.ReadExpGolomb(_cabac, 0);
        int delta = magnitude > 0 && _cabac.DecodeBypass() != 0 ? -magnitude : magnitude;
        int half = _sps.QpBdOffsetLuma / 2;
        if (delta < -(26 + half) || delta > 25 + half)
            throw Malformed("An HEVC CuQpDeltaVal is outside its range.");
        _isCuQpDeltaCoded = true;
        _cuQpDeltaVal = delta;
        _trace?.Add("cu_qp_delta", _cuX, _cuY, $" {delta} {CuQpY}");
    }

    // One transform block: its intra prediction, then its residual_coding() (7.3.8.11) and reconstruction when its cbf
    // is set (HM's xIntraRecBlk). (xTb, yTb) is in the component's samples, (xTrace, yTrace) the luma position HM
    // traces the block at.
    private void Block(int cIdx, int xTb, int yTb, int log2Size, int mode, bool cbf, int xTrace, int yTrace)
    {
        ushort[] plane = _picture.Plane(cIdx);
        int stride = cIdx == 0 ? _picture.Width : _picture.ChromaWidth;
        int bitDepth = cIdx == 0 ? _sps.BitDepthLuma : _sps.BitDepthChroma;
        int origin = (yTb * stride) + xTb;
        Predict(cIdx, xTb, yTb, log2Size, mode, plane.AsSpan(origin), stride, bitDepth);
        if (!cbf)
            return;

        bool transformSkip = false;
        if (_pps.TransformSkipEnabled && !_bypass && log2Size <= Log2MaxTransformSkipSize)
        {
            transformSkip = _cabac.DecodeBin(ref _contexts[HevcContexts.TransformSkipFlag + (cIdx > 0 ? 1 : 0)]) != 0;
            _trace?.Add("transform_skip_flag", xTrace, yTrace, $" {cIdx} {(transformSkip ? 1 : 0)}");
        }

        int size = 1 << log2Size;
        int count = size * size;
        Span<int> levels = _levels.AsSpan(0, count);
        (int lastX, int lastY) = HevcResidualCoding.Read(
            _cabac,
            _contexts,
            levels,
            log2Size,
            cIdx > 0,
            ScanIndex(log2Size, cIdx, mode),
            _pps.SignDataHidingEnabled && !_bypass
        );
        if (_trace is not null)
            TraceCoefficients(xTrace, yTrace, cIdx, size, lastX, lastY, levels);

        Span<int> residual = _residual.AsSpan(0, count);
        if (_bypass)
        {
            levels.CopyTo(residual);
        }
        else
        {
            int qp = cIdx == 0 ? CuQpY + _sps.QpBdOffsetLuma : ChromaQp(cIdx);
            ReadOnlySpan<int> factors = _scaling is null ? default : _scaling.Factors(log2Size - 2, cIdx);
            Span<int> coefficients = _coefficients.AsSpan(0, count);
            HevcDequantizer.Dequantize(levels, coefficients, log2Size, bitDepth, qp, factors);
            if (transformSkip)
                HevcInverseTransform.TransformSkip(coefficients, residual, log2Size, bitDepth);
            else
                HevcInverseTransform.Inverse(coefficients, residual, log2Size, cIdx == 0 && log2Size == 2, bitDepth);
        }

        int maximum = (1 << bitDepth) - 1;
        for (int y = 0; y < size; y++)
        {
            Span<ushort> row = plane.AsSpan(origin + (y * stride), size);
            for (int x = 0; x < size; x++)
                row[x] = (ushort)Math.Clamp(row[x] + residual[(y * size) + x], 0, maximum);
        }
    }

    private void TraceCoefficients(int x, int y, int cIdx, int size, int lastX, int lastY, ReadOnlySpan<int> levels)
    {
        _trace!.Add("last_sig_coeff", x, y, $" {cIdx} {size} {lastX} {lastY}");
        var coded = new List<string>();
        for (int i = 0; i < levels.Length; i++)
        {
            if (levels[i] != 0)
                coded.Add(FormattableString.Invariant($"{i}:{levels[i]}"));
        }

        _trace.Add("coeffs", x, y, $" {cIdx} {size} {string.Join(',', coded)}");
    }

    // scanIdx of 7.4.9.11: the vertical scan for modes 6 to 14 and the horizontal one for 22 to 30, in 4x4 blocks and
    // 8x8 luma blocks.
    private static int ScanIndex(int log2Size, int cIdx, int mode)
    {
        if (log2Size != 2 && !(log2Size == 3 && cIdx == 0))
            return HevcScan.DiagonalIndex;
        if (mode is >= 6 and <= 14)
            return HevcScan.VerticalIndex;
        if (mode is >= 22 and <= 30)
            return HevcScan.HorizontalIndex;
        return HevcScan.DiagonalIndex;
    }

    // Qp'Cb and Qp'Cr, 8.6.1, with Table 8-10 for 4:2:0.
    private int ChromaQp(int cIdx)
    {
        int offset = cIdx == 1 ? _pps.CbQpOffset + _header.CbQpOffset : _pps.CrQpOffset + _header.CrQpOffset;
        int qpi = Math.Clamp(CuQpY + offset, -_sps.QpBdOffsetChroma, 57);
        int qpc = qpi switch
        {
            < 30 => qpi,
            > 42 => qpi - 6,
            _ => ChromaQpTable[qpi - 30],
        };
        return qpc + _sps.QpBdOffsetChroma;
    }

    private static ReadOnlySpan<byte> ChromaQpTable => [29, 30, 31, 32, 33, 33, 34, 34, 35, 35, 36, 36, 37];

    // 8.4.4.2: the reference line from the reconstructed neighbours, substituted and, for luma, filtered; then the
    // prediction into the plane.
    private void Predict(int cIdx, int xTb, int yTb, int log2Size, int mode, Span<ushort> target, int stride, int bitDepth)
    {
        int size = 1 << log2Size;
        int length = HevcIntraReferences.Length(size);
        Span<ushort> line = _line.AsSpan(0, length);
        Span<bool> available = _available.AsSpan(0, length);
        ushort[] plane = _picture.Plane(cIdx);
        int planeWidth = cIdx == 0 ? _picture.Width : _picture.ChromaWidth;
        int planeHeight = cIdx == 0 ? _picture.Height : _picture.ChromaHeight;
        int scale = cIdx == 0 ? 0 : 1;

        for (int i = 0; i < length; i++)
        {
            int x;
            int y;
            if (i < 2 * size)
            {
                x = xTb - 1;
                y = yTb + (2 * size) - 1 - i;
            }
            else if (i == 2 * size)
            {
                x = xTb - 1;
                y = yTb - 1;
            }
            else
            {
                x = xTb + i - (2 * size) - 1;
                y = yTb - 1;
            }

            bool inside = x >= 0 && y >= 0 && x < planeWidth && y < planeHeight;
            available[i] = inside && Reconstructed(x << scale, y << scale);
            line[i] = available[i] ? plane[(y * planeWidth) + x] : (ushort)0;
        }

        HevcIntraReferences.Substitute(line, available, bitDepth);
        ReadOnlySpan<ushort> references = line;
        if (cIdx == 0 && HevcIntraReferences.ShouldFilter(mode, log2Size, luma: true))
        {
            bool strong = _sps.StrongIntraSmoothingEnabled && HevcIntraReferences.UseStrongSmoothing(line, log2Size, bitDepth);
            Span<ushort> filtered = _filtered.AsSpan(0, length);
            HevcIntraReferences.Filter(line, filtered, log2Size, strong);
            references = filtered;
        }

        HevcIntraPredictor.Predict(references, target, stride, log2Size, mode, cIdx == 0, bitDepth);
    }

    // 6.4.1 for a neighbour the current block reads samples of: inside the picture, in the current slice and tile, and
    // already reconstructed. A slice and a tile each take consecutive CTBs in tile scan, so the CTBs of one slice in
    // one tile are a run that no other region shares, numbered from 1 as they start.
    private bool Reconstructed(int x, int y) => _reconstructed[Unit(x, y)] == _region;

    // 6.4.1 for a left or above neighbour, which always precedes the current block in z-scan order: inside the
    // picture and in the current slice and tile.
    private bool Parsed(int x, int y) =>
        x >= 0
        && y >= 0
        && x < _sps.Width
        && y < _sps.Height
        && _ctbRegion[((y >> _sps.Log2CtbSize) * _sps.PicWidthInCtbs) + (x >> _sps.Log2CtbSize)] == _region;

    private void MarkReconstructed(int x0, int y0, int size) => Fill(_reconstructed, x0, y0, size, _region);

    // 8.7.2.3: a coding or transform block's left and top sides are the edges deblocking may filter.
    private void MarkEdges(int x0, int y0, int size)
    {
        int units = size >> 2;
        int start = Unit(x0, y0);
        for (int i = 0; i < units; i++)
        {
            _flags[start + (i * _unitsWide)] |= LeftEdgeFlag;
            _flags[start + i] |= TopEdgeFlag;
        }
    }

    private int Unit(int x, int y) => ((y >> 2) * _unitsWide) + (x >> 2);

    private void Fill<T>(T[] map, int x0, int y0, int size, T value)
    {
        int units = Math.Max(size >> 2, 1);
        int start = Unit(x0, y0);
        for (int row = 0; row < units; row++)
            map.AsSpan(start + (row * _unitsWide), units).Fill(value);
    }

    private static MalformedFileException Malformed(string message) => new(message);
}
