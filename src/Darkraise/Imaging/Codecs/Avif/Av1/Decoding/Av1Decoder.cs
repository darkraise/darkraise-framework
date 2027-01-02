// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/av1_dx_iface.c, av1/decoder/obu.c, av1/decoder/decodeframe.c, av1/decoder/decoder.c, av1/common/reconintra.c, av1/common/cfl.c, av1/common/blockd.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// A frame the decoder shows: its planes at the frame's size before film grain, the header it was decoded from and the
// sequence header in force.
internal sealed record Av1DecodedFrame(Av1Picture Picture, FrameHeader Header, SequenceHeader Sequence)
{
    // The planes with the film grain the header signals added (av1_add_film_grain), new planes when it applies any.
    internal Av1Picture WithFilmGrain(CancellationToken cancellationToken) =>
        Header.FilmGrain is { ApplyGrain: true } grain
            ? FilmGrain.Apply(Picture, grain, Sequence.MatrixCoefficients, cancellationToken)
            : Picture;
}

// aom_codec_decode of a stream's temporal units (aom_decode_frame_from_obus): the sequence header, then each frame's
// header and tile groups, each tile reconstructed block by block (FrameReconstruction), then deblocking, CDEF,
// superres and loop restoration over the decoded mode info. The eight reference slots keep decoded frames, shown or
// hidden, for the inter frames behind them and for show_existing_frame. OBUs outside the operating point are dropped,
// and of several spatial layers a temporal unit shows one. A large-scale tile list is UnsupportedFormatException; a temporal unit of more
// than eight frames is LimitExceededException.
internal sealed class Av1Decoder
{
    // The frame headers one temporal unit may hold: one per reference slot, all a decoder can use.
    internal const int MaxFramesPerUnit = FrameHeader.RefFrames;

    private readonly int _operatingPoint;
    private FrameHeaderState _state = new();

    // pbi->sequence_header_changed: a sequence header that differs from the previous one waits for its key frame.
    private bool _sequenceChanged;
    private readonly DecodedFrame?[] _slots = new DecodedFrame?[FrameHeader.RefFrames];
    private SequenceHeader? _sequence;

    internal Av1Decoder(int operatingPoint = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(operatingPoint);
        _operatingPoint = operatingPoint;
    }

    // The sequence header read last, null before the first.
    internal SequenceHeader? Sequence => _sequence;

    // Whether the stream is a video and not a picture, which may allow larger frames than it has.
    internal bool IsVideo { get; init; }

    // The spatial layer each temporal unit shows, null for the highest it has (output_all_layers 0).
    internal int? Layer { get; init; }

    // The threads that decode a frame.
    internal int Threads { get; init; } = 1;

    // When set, each frame's size, and for a picture the sequence header's maximum frame size, are checked against these
    // limits before anything is allocated for them.
    internal DecodeLimits? Limits { get; init; }

    // When set, each frame's working memory (FrameBytes) is charged through it before the frame is decoded.
    internal Action<long, string>? Charge { get; init; }

    // The bytes of the decoded frames the reference slots hold, each frame counted once.
    internal long HeldBytes
    {
        get
        {
            var seen = new HashSet<DecodedFrame>(ReferenceEqualityComparer.Instance);
            long bytes = 0;
            foreach (DecodedFrame? frame in _slots)
            {
                if (frame is not null && seen.Add(frame))
                    bytes += FrameBytes(frame);
            }

            return bytes;
        }
    }

    // A held frame's bytes: its picture, its CDFs, its motion and its segments.
    private static long FrameBytes(DecodedFrame frame) =>
        PictureBytes(frame.Picture)
        + sizeof(ushort) * (long)FrameContext.Length
        + (frame.Motion?.Bytes ?? 0)
        + (frame.Segments?.Length ?? 0);

    // A picture's sample bytes.
    internal static long PictureBytes(Av1Picture picture) =>
        2L * (picture.Y.Samples.Length + (picture.U?.Samples.Length ?? 0) + (picture.V?.Samples.Length ?? 0));

    // An upper estimate of what decoding a frame allocates: the superblock-aligned reconstruction, the copies cropped
    // to the coded size before deblocking and CDEF, the frame-size planes and loop restoration's output, and per 4x4
    // unit the mode info (a reference and a block record each in the worst case), the segment, transform type,
    // deblocking and CDEF maps.
    internal static long FrameBytes(SequenceHeader sequence, FrameHeader header)
    {
        const long PerUnit = 256;
        var (alignedWidth, alignedHeight) = AlignedSize(sequence, header);
        long samples =
            Samples(sequence, alignedWidth, alignedHeight)
            + 2 * Samples(sequence, header.MiCols * 4L, header.MiRows * 4L)
            + 2 * Samples(sequence, header.UpscaledWidth, header.FrameHeight);
        return 2 * samples + (PerUnit * header.MiRows * header.MiCols);
    }

    // Limits may allow a frame whose luma plane, superblock-aligned or upscaled, no array holds.
    internal static void CheckPlane(SequenceHeader sequence, FrameHeader header)
    {
        var (alignedWidth, alignedHeight) = AlignedSize(sequence, header);
        long samples = Math.Max(alignedWidth * alignedHeight, (long)header.UpscaledWidth * header.FrameHeight);
        if (samples > Array.MaxLength)
            throw new LimitExceededException(
                $"A plane of the {header.UpscaledWidth}x{header.FrameHeight} AV1 frame has {samples} samples; the limit is {Array.MaxLength}."
            );
    }

    private static (long Width, long Height) AlignedSize(SequenceHeader sequence, FrameHeader header)
    {
        int superblock = sequence.Use128x128Superblock ? 128 : 64;
        return (
            (header.MiCols * 4L + superblock - 1) / superblock * superblock,
            (header.MiRows * 4L + superblock - 1) / superblock * superblock
        );
    }

    // The samples of every plane of a width x height frame.
    private static long Samples(SequenceHeader sequence, long width, long height)
    {
        if (sequence.MonoChrome)
            return width * height;
        long chromaWidth = (width + sequence.SubsamplingX) >> sequence.SubsamplingX;
        long chromaHeight = (height + sequence.SubsamplingY) >> sequence.SubsamplingY;
        return (width * height) + (2 * chromaWidth * chromaHeight);
    }

    // The first frame a temporal unit shows, or of several spatial layers the one Decode gives, from its headers alone
    // (no tile is decoded): the sequence header in force and the frame's size, upscaled. Null when the unit shows no frame. A hidden frame's tile groups are skipped, its
    // header state kept for a show_existing_frame of it; the refusals are Decode's.
    internal (SequenceHeader Sequence, int Width, int Height)? ReadFirstShown(ReadOnlySpan<byte> unit)
    {
        var sizes = new (int Width, int Height)[FrameHeader.RefFrames];
        FrameHeader? pending = null;
        int nextTile = 0;
        int frames = 0;
        (SequenceHeader Sequence, int Width, int Height)? found = null;
        for (int at = 0; at < unit.Length; )
        {
            Obu obu = ObuReader.Read(unit, at);
            at = obu.End;
            ReadOnlySpan<byte> payload = unit.Slice(obu.PayloadOffset, obu.PayloadLength);
            if (obu.Type == ObuType.SequenceHeader)
            {
                ReadSequenceHeader(payload, frameInProgress: pending is not null);
                continue;
            }

            if (obu.Type == ObuType.TemporalDelimiter || _sequence is null)
                continue;
            if (!ObuReader.InOperatingPoint(obu, OperatingPointIdc(_sequence)))
                continue;
            switch (obu.Type)
            {
                case ObuType.FrameHeader or ObuType.Frame:
                    if (pending is not null)
                    {
                        if (obu.Type == ObuType.Frame)
                            throw new MalformedFileException("An AV1 frame OBU starts before the previous frame's tiles end.");
                        break;
                    }

                    if (++frames > MaxFramesPerUnit)
                        throw new LimitExceededException("An AV1 temporal unit holds more than eight frames.");
                    if (StartsNewSequence(payload))
                        Array.Clear(sizes);
                    bool frameObu = obu.Type == ObuType.Frame;
                    FrameHeader header = FrameHeaderReader.Read(
                        payload,
                        _sequence,
                        _state,
                        obu.TemporalId,
                        obu.SpatialId,
                        frameObu,
                        out _
                    );
                    if (header.ShowExistingFrame)
                    {
                        (int width, int height) = sizes[header.FrameToShowMapIdx];
                        if (width == 0)
                            throw new MalformedFileException("An AV1 reference slot shown again holds no decoded frame.");
                        if (!HasLayers(_sequence) || Layer == header.SpatialId)
                            return (_sequence, width, height);
                        found = (_sequence, width, height);
                        _state.Refresh(header, _sequence);
                        break;
                    }

                    if (header.ShowFrame)
                    {
                        if (!HasLayers(_sequence) || Layer == header.SpatialId)
                            return (_sequence, header.UpscaledWidth, header.FrameHeight);
                        found = (_sequence, header.UpscaledWidth, header.FrameHeight);
                    }

                    _state.Refresh(header, _sequence);
                    for (int slot = 0; slot < sizes.Length; slot++)
                    {
                        if (((header.RefreshFrameFlags >> slot) & 1) != 0)
                            sizes[slot] = (header.UpscaledWidth, header.FrameHeight);
                    }

                    if (!frameObu)
                    {
                        pending = header;
                        nextTile = 0;
                    }

                    break;
                case ObuType.TileGroup when pending is not null:
                    TileGroup group = FrameHeaderReader.ReadTileGroup(payload, 0, pending, nextTile, tileStartImplicit: false);
                    nextTile = group.End + 1;
                    if (nextTile >= pending.Tiles.Count)
                        pending = null;
                    break;
                case ObuType.TileGroup:
                    throw new MalformedFileException("An AV1 tile group has no frame header before it.");
                case ObuType.TileList:
                    throw new UnsupportedFormatException("AV1 large-scale tile lists are not decoded.");
            }
        }

        return Layer is null ? found : null;
    }

    // obu.c read_sequence_header_obu: a header that differs from the one in force (are_seq_headers_consistent) starts a
    // new coded video sequence, which may not begin in the middle of a frame.
    private void ReadSequenceHeader(ReadOnlySpan<byte> payload, bool frameInProgress)
    {
        SequenceHeader sequence = SequenceHeaderReader.Read(payload);
        if (!IsVideo)
            Limits?.CheckImage(sequence.MaxFrameWidth, sequence.MaxFrameHeight);
        if (_sequence is not null && !_sequence.ConsistentWith(sequence))
            _sequenceChanged = true;
        if (_sequenceChanged && frameInProgress)
            throw new MalformedFileException("An AV1 sequence header changes in the middle of a frame.");
        _sequence = sequence;
    }

    // decodeframe.c read_uncompressed_header after a changed sequence header: the next frame must be a key frame and
    // not show_existing_frame, and it resets the reference slots (reset_frame_buffers) before the rest of its header is
    // read, so nothing decoded under the previous sequence is shown or referenced under the new one. True on a reset.
    private bool StartsNewSequence(ReadOnlySpan<byte> payload)
    {
        if (!_sequenceChanged)
            return false;
        if (!_sequence!.ReducedStillPictureHeader)
        {
            var bits = new BitReader(payload);
            if (bits.ReadFlag())
                throw new MalformedFileException("A new AV1 sequence header starts with a show_existing_frame.");
            if (bits.ReadLiteral(2) != FrameType.Key)
                throw new MalformedFileException("The AV1 sequence header changed without a key frame.");
        }

        _sequenceChanged = false;
        _state = new FrameHeaderState();
        Array.Clear(_slots);
        return true;
    }

    // The sequence header among what a track says of all its samples; frames there are not decoded.
    internal void ReadSequence(ReadOnlySpan<byte> data)
    {
        for (int at = 0; at < data.Length; )
        {
            Obu obu = ObuReader.Read(data, at);
            at = obu.End;
            if (obu.Type == ObuType.SequenceHeader)
                ReadSequenceHeader(data.Slice(obu.PayloadOffset, obu.PayloadLength), frameInProgress: false);
        }
    }

    // One temporal unit's OBUs (an item's payload, a track's sample or an IVF frame): the frames it shows, in order.
    // The token is checked once per superblock row of each tile and of each filter.
    internal IReadOnlyList<Av1DecodedFrame> Decode(byte[] data, int offset, int length, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (offset < 0 || length < 0 || offset > data.Length - length)
            throw new ArgumentOutOfRangeException(nameof(length), "The temporal unit lies outside the data.");
        var shown = new List<Av1DecodedFrame>();
        ReadOnlySpan<byte> unit = data.AsSpan(0, offset + length);
        FrameDecoding? current = null;
        int frames = 0;
        for (int at = offset; at < offset + length; )
        {
            Obu obu = ObuReader.Read(unit, at);
            at = obu.End;
            ReadOnlySpan<byte> payload = unit.Slice(obu.PayloadOffset, obu.PayloadLength);
            if (obu.Type == ObuType.SequenceHeader)
            {
                ReadSequenceHeader(payload, frameInProgress: current is not null);
                continue;
            }

            if (IsVideo && _sequence is null && obu.Type is ObuType.FrameHeader or ObuType.Frame)
                throw new MalformedFileException("An AV1 frame has no sequence header before it.");
            if (obu.Type == ObuType.TemporalDelimiter || _sequence is null)
                continue;
            if (!ObuReader.InOperatingPoint(obu, OperatingPointIdc(_sequence)))
                continue;
            switch (obu.Type)
            {
                case ObuType.FrameHeader or ObuType.Frame:
                    if (current is not null)
                    {
                        if (obu.Type == ObuType.Frame)
                            throw new MalformedFileException("An AV1 frame OBU starts before the previous frame's tiles end.");
                        break;
                    }

                    if (++frames > MaxFramesPerUnit)
                        throw new LimitExceededException("An AV1 temporal unit holds more than eight frames.");
                    StartsNewSequence(payload);
                    bool frameObu = obu.Type == ObuType.Frame;
                    FrameHeader header = FrameHeaderReader.Read(
                        payload,
                        _sequence,
                        _state,
                        obu.TemporalId,
                        obu.SpatialId,
                        frameObu,
                        out int headerBytes
                    );
                    if (header.ShowExistingFrame)
                    {
                        ShowExisting(header, shown);
                        break;
                    }

                    Limits?.CheckImage(header.UpscaledWidth, header.FrameHeight);
                    CheckPlane(_sequence, header);
                    Charge?.Invoke(FrameBytes(_sequence, header), $"an AV1 {header.UpscaledWidth}x{header.FrameHeight} frame");
                    current = new FrameDecoding(_sequence, header, Start(header), References(header), Threads);
                    if (frameObu)
                        current = TileGroup(current, data, obu, headerBytes, implicitStart: true, shown, cancellationToken);
                    break;
                case ObuType.TileGroup when current is not null:
                    current = TileGroup(current, data, obu, 0, implicitStart: false, shown, cancellationToken);
                    break;
                case ObuType.TileGroup:
                    throw new MalformedFileException("An AV1 tile group has no frame header before it.");
                case ObuType.TileList:
                    throw new UnsupportedFormatException("AV1 large-scale tile lists are not decoded.");
            }
        }

        if (current is not null)
            throw new MalformedFileException("An AV1 temporal unit ends before its frame's last tile.");
        return shown.Count > 0 && HasLayers(_sequence!) ? [Chosen(shown)] : shown;
    }

    // show_existing_frame: the slot's frame shown again; a key frame also refreshes every slot with itself.
    private void ShowExisting(FrameHeader header, List<Av1DecodedFrame> shown)
    {
        DecodedFrame frame =
            _slots[header.FrameToShowMapIdx]
            ?? throw new MalformedFileException("An AV1 reference slot shown again holds no decoded frame.");
        Refresh(header, frame);
        shown.Add(new Av1DecodedFrame(frame.Picture, header, _sequence!));
    }

    private DecodedFrame? Primary(FrameHeader header) =>
        header.PrimaryRefFrame == FrameHeader.PrimaryRefNone ? null : _slots[header.RefFrameIdx[header.PrimaryRefFrame]];

    // The CDFs a frame starts with: its primary reference's, or the default ones.
    private FrameContext Start(FrameHeader header) => Primary(header)?.Context ?? DefaultCdfs.Create(header.BaseQIdx);

    // What an inter frame is decoded from, null for an intra frame. The primary reference's segments serve a frame of
    // the same size (cm->last_frame_seg_map).
    private FrameReferences? References(FrameHeader header)
    {
        if (!header.IsInter)
            return null;
        var frames = new DecodedFrame[FrameHeader.InterRefs];
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i] =
                _slots[header.RefFrameIdx[i]]
                ?? throw new MalformedFileException("An AV1 frame refers to a reference slot that holds no frame.");
        }

        DecodedFrame? primary = Primary(header);
        bool isSameSize = primary is not null && primary.Header.MiRows == header.MiRows && primary.Header.MiCols == header.MiCols;
        return new FrameReferences(_sequence!, header, frames, isSameSize ? primary!.Segments : null);
    }

    // The reference update: the header state, and the frame in every slot of refresh_frame_flags.
    private void Refresh(FrameHeader header, DecodedFrame frame)
    {
        _state.Refresh(header, _sequence!);
        for (int slot = 0; slot < _slots.Length; slot++)
        {
            if (((header.RefreshFrameFlags >> slot) & 1) != 0)
                _slots[slot] = frame;
        }
    }

    private Av1DecodedFrame Chosen(List<Av1DecodedFrame> shown) =>
        Layer is not int layer
            ? shown[^1]
            : shown.Find(frame => frame.Header.SpatialId == layer)
                ?? throw new MalformedFileException($"An AV1 temporal unit shows no frame of layer {layer}.");

    private bool HasLayers(SequenceHeader sequence) =>
        System.Numerics.BitOperations.PopCount((uint)OperatingPointIdc(sequence) >> 8) > 1;

    // libaom's read_sequence_header_obu: an operating point the sequence does not have selects operating point 0.
    private int OperatingPointIdc(SequenceHeader sequence) =>
        sequence.OperatingPoints[_operatingPoint < sequence.OperatingPoints.Length ? _operatingPoint : 0].Idc;

    // A tile group of the frame: its tiles decoded; after the frame's last tile the frame is finished, its reference
    // slots refreshed and, when shown, added to shown. Returns the frame while tiles remain, else null.
    private FrameDecoding? TileGroup(
        FrameDecoding frame,
        byte[] data,
        in Obu obu,
        int offset,
        bool implicitStart,
        List<Av1DecodedFrame> shown,
        CancellationToken cancellationToken
    )
    {
        ReadOnlySpan<byte> payload = data.AsSpan(obu.PayloadOffset, obu.PayloadLength);
        TileGroup group = FrameHeaderReader.ReadTileGroup(payload, offset, frame.Header, frame.NextTile, implicitStart);
        frame.DecodeTiles(data, obu.PayloadOffset, group, cancellationToken);
        frame.NextTile = group.End + 1;
        if (frame.NextTile < frame.Header.Tiles.Count)
            return frame;
        DecodedFrame decoded = frame.Finish(cancellationToken);
        Refresh(frame.Header, decoded);
        if (frame.Header.ShowFrame)
            shown.Add(new Av1DecodedFrame(decoded.Picture, frame.Header, _sequence!));
        return null;
    }

    // One frame being decoded: its tile decoder and reconstruction.
    private sealed class FrameDecoding
    {
        private readonly TileDecoder _tiles;
        private readonly FrameReconstruction _reconstruction;
        private readonly int _threads;
        private readonly (TileDecoder Tiles, FrameReconstruction Reconstruction)?[] _workers;
        private FrameContext _end;

        internal FrameDecoding(
            SequenceHeader sequence,
            FrameHeader header,
            FrameContext start,
            FrameReferences? references,
            int threads
        )
        {
            Header = header;
            _threads = threads;
            _workers = new (TileDecoder, FrameReconstruction)?[threads];
            _end = start;
            _reconstruction = new FrameReconstruction(sequence, header);
            _tiles = new TileDecoder(sequence, header, _reconstruction, start, references);
            _reconstruction.Start(_tiles, references);
        }

        internal FrameHeader Header { get; }

        internal int NextTile { get; set; }

        // Tiles need nothing of one another.
        internal void DecodeTiles(byte[] data, int payload, TileGroup group, CancellationToken cancellationToken)
        {
            Av1Rows.Run(group.End - group.Start + 1, _threads, Begin, DecodeTile);

            (TileDecoder Tiles, FrameReconstruction Reconstruction) Begin(int thread)
            {
                if (thread == 0)
                    return (_tiles, _reconstruction);
                if (_workers[thread] is { } worker)
                    return worker;
                var reconstruction = new FrameReconstruction(_reconstruction);
                worker = (reconstruction.Share(_tiles), reconstruction);
                _workers[thread] = worker;
                return worker;
            }

            void DecodeTile((TileDecoder Tiles, FrameReconstruction Reconstruction) worker, int index)
            {
                int tile = group.Start + index;
                (int offset, int length) = group.Tiles[index];
                worker.Reconstruction.StartTile(tile);
                worker.Tiles.DecodeTile(data, payload + offset, length, tile, cancellationToken);
                if (tile == Header.Tiles.ContextUpdateTileId)
                    _end = worker.Tiles.EndContext;
            }
        }

        internal DecodedFrame Finish(CancellationToken cancellationToken) =>
            new(
                _reconstruction.Finish(_threads, cancellationToken),
                Header,
                _end,
                _tiles.ModeInfo.Motion,
                _tiles.ModeInfo.Segments
            );
    }

    // The ITileBlockVisitor that reconstructs a frame (decode_token_recon_block's predict_and_reconstruct_intra_block):
    // each transform block predicted (av1_predict_intra_block_facade, chroma from luma included), its levels
    // dequantised and inverse transformed onto the prediction, and the luma CfL needs stored. An inter block, and an
    // intra block copy block from the frame's decoded samples, is predicted whole before its transform blocks
    // (predict_inter_block), and stores its luma for CfL after them (cfl_store_inter_block). The planes are
    // superblock-aligned, since a transform block may reach past the coded size; Finish crops them to it for the loop
    // filters, then upscaled (superres) or cropped to the frame's size for loop restoration.
    private sealed class FrameReconstruction : ITileBlockVisitor
    {
        private readonly SequenceHeader _sequence;
        private readonly FrameHeader _header;
        private readonly Dequantizer _dequantizer;
        private readonly Av1Plane[] _planes;
        private readonly ChromaFromLuma? _cfl;
        private readonly DeblockGrid? _deblock;
        private readonly int[] _dequantized = new int[32 * 32];
        private readonly int _bitDepth;
        private readonly int _subX;
        private readonly int _subY;
        private InterPredictor? _inter;
        private FrameReferences? _references;
        private int _tileRowEnd;
        private int _tileColEnd;

        internal FrameReconstruction(SequenceHeader sequence, FrameHeader header)
        {
            _sequence = sequence;
            _header = header;
            _dequantizer = new Dequantizer(sequence, header);
            _bitDepth = sequence.BitDepth;
            _subX = sequence.SubsamplingX;
            _subY = sequence.SubsamplingY;
            int superblock = sequence.Use128x128Superblock ? 128 : 64;
            int width = (header.MiCols * 4 + superblock - 1) / superblock * superblock;
            int height = (header.MiRows * 4 + superblock - 1) / superblock * superblock;
            _planes = new Av1Plane[sequence.NumPlanes];
            for (int p = 0; p < _planes.Length; p++)
                _planes[p] = new Av1Plane(width >> (p == 0 ? 0 : _subX), height >> (p == 0 ? 0 : _subY), _bitDepth);
            if (_planes.Length > 1)
                _cfl = new ChromaFromLuma(_subX, _subY);
            if (header.LoopFilterLevel[0] != 0 || header.LoopFilterLevel[1] != 0)
                _deblock = new DeblockGrid(header.MiRows, header.MiCols, blockLevels: true);
        }

        // Another that writes the same frame.
        internal FrameReconstruction(FrameReconstruction other)
        {
            _sequence = other._sequence;
            _header = other._header;
            _dequantizer = other._dequantizer;
            _planes = other._planes;
            _deblock = other._deblock;
            _bitDepth = other._bitDepth;
            _subX = other._subX;
            _subY = other._subY;
            _references = other._references;
            if (other._cfl is not null)
                _cfl = new ChromaFromLuma(_subX, _subY);
        }

        private ModeInfoReader? ModeInfo { get; set; }

        private IReadOnlyList<RestorationPlane?>? Restoration { get; set; }

        // A decoder of other tiles whose blocks come here.
        internal TileDecoder Share(TileDecoder tiles)
        {
            var own = new TileDecoder(tiles, this);
            Start(own, _references);
            return own;
        }

        internal void Start(TileDecoder tiles, FrameReferences? references)
        {
            _references = references;
            ModeInfo = tiles.ModeInfo;
            Restoration = tiles.Restoration;
            if (references is not null)
                _inter = new InterPredictor(_sequence, _header, references, ModeInfo, _planes, Geometry);
        }

        // tile->mi_row_end and mi_col_end of the tile about to be decoded.
        internal void StartTile(int tile)
        {
            TileInfo tiles = _header.Tiles;
            _tileRowEnd = Math.Min(tiles.MiRowStarts[tile / tiles.Cols + 1], _header.MiRows);
            _tileColEnd = Math.Min(tiles.MiColStarts[tile % tiles.Cols + 1], _header.MiCols);
        }

        // An inter block's prediction; the block's size, transform sizes, losslessness and six loop filter levels, for
        // deblocking.
        public void Block(BlockInfo block)
        {
            if (block.UseIntrabc)
                PredictIntrabc(block);
            else if (block.IsInter)
                _inter!.Predict(block);
            if (_deblock is null)
                return;
            Span<byte> levels = stackalloc byte[6];
            for (int plane = 0; plane < _planes.Length; plane++)
            {
                for (int direction = 0; direction < 2; direction++)
                {
                    levels[plane * 2 + direction] = (byte)
                        Deblock.FilterLevel(
                            _header,
                            block.SegmentId,
                            block.DeltaLfFromBase,
                            block.DeltaLf,
                            plane,
                            direction,
                            block.Ref0,
                            block.InterMode is InterMode.Global or InterMode.GlobalGlobal
                        );
                }
            }

            ref readonly BlockModeInfo mode = ref block.Mode;
            _deblock.Record(
                block.MiRow,
                block.MiCol,
                mode.Size,
                mode.TxSize,
                _header.Lossless[block.SegmentId],
                mode.Skip && block.IsInter,
                levels
            );
            if (block.InterTxSizes is not TxSize[] sizes)
                return;
            int wide = BlockSizes.MiWidth(mode.Size);
            for (int i = 0; i < sizes.Length; i++)
                _deblock.Record(block.MiRow + i / wide, block.MiCol + i % wide, sizes[i]);
        }

        public void TransformBlock(
            BlockInfo block,
            int plane,
            int x,
            int y,
            TxSize txSize,
            TxType txType,
            ReadOnlySpan<int> coefficients,
            int eob
        )
        {
            int sx = plane == 0 ? 0 : _subX;
            int sy = plane == 0 ? 0 : _subY;
            Av1Plane target = _planes[plane];
            int stride = target.Width;
            int offset = y * stride + x;
            ushort[] samples = target.Samples;
            int rowOff = (y >> 2) - (block.MiRow >> sy);
            int colOff = (x >> 2) - (block.MiCol >> sx);
            ref readonly BlockModeInfo mode = ref block.Mode;
            PredictionMode predictionMode = plane == 0 ? mode.YMode : ModeInfoWriter.UvIntraMode(mode.UvMode);
            int angleDelta = plane == 0 ? mode.YAngleDelta : mode.UvAngleDelta;
            FilterIntraMode? filter = plane == 0 ? mode.Filter : null;

            if (block.IsInter)
            {
                // inverse_transform_inter_block: the block was predicted whole in Block.
            }
            else if ((plane == 0 ? block.YPaletteSize : block.UvPaletteSize) > 0)
            {
                PredictPalette(block, plane, txSize, samples, offset, stride, rowOff, colOff);
            }
            else
            {
                IntraBlock geometry = Geometry(block, plane);
                IntraEdges edges = IntraEdge.Availability(
                    geometry,
                    txSize,
                    rowOff,
                    colOff,
                    predictionMode,
                    angleDelta,
                    filter is not null
                );
                IntraPredictor.Predict(predictionMode, angleDelta, filter, txSize, edges, samples, offset, stride, _bitDepth);
                if (plane > 0 && mode.UvMode == UvPredictionMode.Cfl)
                {
                    int alpha = ChromaFromLuma.Alpha(mode.CflAlphaIndex, mode.CflAlphaSigns, plane);
                    _cfl!.Predict(samples, offset, stride, txSize, alpha, _bitDepth);
                }
            }

            if (eob > 0)
            {
                Span<int> dequantized = _dequantized.AsSpan(0, TxSizes.CodedArea(txSize));
                _dequantizer.Dequantize(block, plane, txSize, txType, coefficients, eob, dequantized);
                if (_header.Lossless[block.SegmentId])
                    InverseTransform.WhtAddTo(dequantized, samples.AsSpan(offset), stride, _bitDepth, eob);
                else
                    InverseTransform.AddTo(dequantized, samples.AsSpan(offset), stride, txSize, txType, _bitDepth, eob);
            }

            if (
                plane == 0
                && _cfl is not null
                && !block.IsInter
                && (!block.ChromaReference || mode.UvMode == UvPredictionMode.Cfl)
            )
                StoreCfl(block, samples, offset, stride, rowOff, colOff, txSize);
        }

        // cfl_store_inter_block: an inter block that is not a chroma reference stores its whole luma
        // (cfl_store_block), at the frame's edge as far as its transform size rounds up to.
        public void BlockDone(BlockInfo block)
        {
            if (!block.IsInter || _cfl is null || block.ChromaReference)
                return;
            BlockSize size = block.Mode.Size;
            TxSize txSize = block.Mode.TxSize;
            int wide = Math.Min(BlockSizes.MiWidth(size), _header.MiCols - block.MiCol) * 4;
            int high = Math.Min(BlockSizes.MiHeight(size), _header.MiRows - block.MiRow) * 4;
            int txWide = TxSizes.Width(txSize);
            int txHigh = TxSizes.Height(txSize);
            wide = (wide + txWide - 1) / txWide * txWide;
            high = (high + txHigh - 1) / txHigh * txHigh;
            Av1Plane luma = _planes[0];
            int offset = block.MiRow * 4 * luma.Width + block.MiCol * 4;
            StoreCfl(block, luma.Samples, offset, luma.Width, 0, 0, TxSizes.FromSides(wide, high));
        }

        // predict_inter_block of an intra block copy block: each coded plane's block (at least 4x4; a sub-8x8 chroma
        // block covers its 8x8 group, from the group's top-left) copied from the frame by the block's vector.
        private void PredictIntrabc(BlockInfo block)
        {
            int r = block.MiRow;
            int c = block.MiCol;
            BlockSize size = block.Mode.Size;
            int bw = BlockSizes.MiWidth(size);
            int bh = BlockSizes.MiHeight(size);
            var edges = new BlockEdges(
                -(c * 4 * 8),
                (_header.MiCols - bw - c) * 4 * 8,
                -(r * 4 * 8),
                (_header.MiRows - bh - r) * 4 * 8
            );
            int planes = block.ChromaReference ? _planes.Length : 1;
            for (int p = 0; p < planes; p++)
            {
                int sx = p == 0 ? 0 : _subX;
                int sy = p == 0 ? 0 : _subY;
                int rowStart = bh == 1 && sy != 0 ? -1 : 0;
                int colStart = bw == 1 && sx != 0 ? -1 : 0;
                Av1Plane plane = _planes[p];
                IntraBlockCopy.Predict(
                    plane.Samples,
                    plane.Width,
                    plane.Height,
                    (c * 4 + 4 * colStart) >> sx,
                    (r * 4 + 4 * rowStart) >> sy,
                    Math.Max((bw * 4) >> sx, 4),
                    Math.Max((bh * 4) >> sy, 4),
                    block.DvRow,
                    block.DvCol,
                    edges,
                    sx,
                    sy,
                    _bitDepth
                );
            }
        }

        // av1_predict_intra_block's palette branch: each sample of the transform block is its color index's color.
        private void PredictPalette(
            BlockInfo block,
            int plane,
            TxSize txSize,
            ushort[] samples,
            int offset,
            int stride,
            int rowOff,
            int colOff
        )
        {
            int mapPlane = plane == 0 ? 0 : 1;
            ReadOnlySpan<byte> map = ModeInfo!.ColorMap(mapPlane);
            int width = ModeInfo.ColorMapWidth(mapPlane);
            ReadOnlySpan<ushort> palette = block.PaletteColors.AsSpan(
                plane * ModeInfoReader.PaletteMaxSize,
                ModeInfoReader.PaletteMaxSize
            );
            int x = colOff * 4;
            int y = rowOff * 4;
            int txWide = TxSizes.Width(txSize);
            int txHigh = TxSizes.Height(txSize);
            for (int r = 0; r < txHigh; r++)
            {
                ReadOnlySpan<byte> indices = map.Slice((r + y) * width + x, txWide);
                Span<ushort> row = samples.AsSpan(offset + r * stride, txWide);
                for (int c = 0; c < txWide; c++)
                    row[c] = palette[indices[c]];
            }
        }

        // cfl_store_tx: a block with a side of 4 stores its luma at sub8x8_adjust_offset's place in its 8x8 group,
        // where the group's chroma reference, the last of its blocks, finds it.
        private void StoreCfl(BlockInfo block, ushort[] samples, int offset, int stride, int row, int col, TxSize txSize)
        {
            BlockSize size = block.Mode.Size;
            if (BlockSizes.Width(size) == 4 || BlockSizes.Height(size) == 4)
            {
                if ((block.MiRow & 1) != 0 && _subY != 0)
                    row++;
                if ((block.MiCol & 1) != 0 && _subX != 0)
                    col++;
            }

            _cfl!.Store(samples, offset, stride, row, col, txSize);
        }

        // The MACROBLOCKD state av1_predict_intra_block reads for one plane of the block, with set_mi_row_col's
        // chroma_up_available and chroma_left_available for a subsampled side of 4.
        private IntraBlock Geometry(BlockInfo block, int plane)
        {
            ModeInfoReader modeInfo = ModeInfo!;
            int r = block.MiRow;
            int c = block.MiCol;
            BlockSize size = block.Mode.Size;
            int sx = plane == 0 ? 0 : _subX;
            int sy = plane == 0 ? 0 : _subY;
            bool haveTop = sy == 1 && BlockSizes.MiHeight(size) < 2 ? modeInfo.Up(r - 1) : modeInfo.Up(r);
            bool haveLeft = sx == 1 && BlockSizes.MiWidth(size) < 2 ? modeInfo.Left(c - 1) : modeInfo.Left(c);
            return new IntraBlock
            {
                SuperblockSize = modeInfo.Superblock,
                Size = size,
                Partition = block.Partition,
                MiRow = r,
                MiCol = c,
                MiRows = _header.MiRows,
                MiCols = _header.MiCols,
                TileMiRowEnd = _tileRowEnd,
                TileMiColEnd = _tileColEnd,
                SubX = sx,
                SubY = sy,
                HaveTop = haveTop,
                HaveLeft = haveLeft,
                PlaneWidth = Math.Max(BlockSizes.Width(size) >> sx, 4),
                PlaneHeight = Math.Max(BlockSizes.Height(size) >> sy, 4),
                EnableEdgeFilter = _sequence.EnableIntraEdgeFilter,
                EdgeFilterType = modeInfo.EdgeFilterType(r, c, size, plane),
            };
        }

        // The planes cropped to the coded size, deblocked (av1_loop_filter_frame), their stripe boundaries saved for
        // loop restoration, CDEF-filtered (av1_cdef_frame), upscaled (superres_post_decode) or cropped to the frame's
        // size, and restored (av1_loop_restoration_filter_frame), as av1_decode_tg_tiles_and_wrapup orders them.
        internal Av1Picture Finish(int threads, CancellationToken cancellationToken)
        {
            var coded = new Av1Plane[_planes.Length];
            for (int p = 0; p < _planes.Length; p++)
            {
                int sx = p == 0 ? 0 : _subX;
                int sy = p == 0 ? 0 : _subY;
                coded[p] = Crop(_planes[p], (_header.MiCols * 4) >> sx, (_header.MiRows * 4) >> sy);
            }

            Span<int> widths = stackalloc int[coded.Length];
            Span<int> heights = stackalloc int[coded.Length];
            for (int p = 0; p < coded.Length; p++)
            {
                widths[p] = (_header.FrameWidth + (p == 0 ? 0 : _subX)) >> (p == 0 ? 0 : _subX);
                heights[p] = (_header.FrameHeight + (p == 0 ? 0 : _subY)) >> (p == 0 ? 0 : _subY);
            }

            if (_deblock is not null)
            {
                int[] levels = _header.LoopFilterLevel;
                var loopFilter = new LoopFilterLevels(levels[0], levels[1], levels[2], levels[3], _header.LoopFilterSharpness);
                Deblock.Apply(coded, widths, heights, _deblock, loopFilter, _subX, _subY, cancellationToken, threads);
            }

            bool superres = _header.FrameWidth != _header.UpscaledWidth;
            var upscalers = new SuperResolution?[coded.Length];
            var boundaries = new StripeBoundaries?[coded.Length];
            var restoration = new RestorationPlane?[coded.Length];
            for (int p = 0; p < coded.Length; p++)
            {
                int sx = p == 0 ? 0 : _subX;
                if (superres)
                    upscalers[p] = new SuperResolution(_header, sx, _bitDepth);
                restoration[p] = Restoration?[p];
                if (restoration[p] is RestorationPlane info)
                {
                    boundaries[p] = LoopRestoration.SaveBoundaries(
                        coded[p],
                        info.Width,
                        info.Height,
                        p == 0 ? 0 : _subY,
                        upscalers[p]
                    );
                }
            }

            if (Cdef() is CdefParams cdef)
            {
                ModeInfoReader modeInfo = ModeInfo!;
                Filters.Cdef.Apply(
                    coded,
                    _subX,
                    _subY,
                    cdef,
                    (r, c) => modeInfo.Block(r, c)!.Mode.Skip,
                    _header.MiRows,
                    _header.MiCols,
                    _bitDepth,
                    cancellationToken,
                    threads
                );
            }

            var frame = new Av1Plane[coded.Length];
            for (int p = 0; p < coded.Length; p++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                frame[p] = upscalers[p] is SuperResolution upscaler
                    ? upscaler.Upscale(coded[p], heights[p], cancellationToken)
                    : Crop(coded[p], widths[p], heights[p]);
            }

            if (_header.UsesLr)
                frame = LoopRestoration.Apply(frame, restoration, boundaries, _subX, _subY, cancellationToken, threads);
            if (frame.Length == 1)
                return new Av1Picture(frame[0], null, null, Av1ChromaLayout.Mono);
            Av1ChromaLayout layout = (_subX, _subY) switch
            {
                (1, 1) => Av1ChromaLayout.Y420,
                (1, 0) => Av1ChromaLayout.Y422,
                _ => Av1ChromaLayout.Y444,
            };
            return new Av1Picture(frame[0], frame[1], frame[2], layout);
        }

        // The frame's CDEF parameters as av1_cdef_frame reads them, null where it filters nothing (do_cdef: a coded
        // lossless frame, or cdef_bits and both first strengths 0).
        private CdefParams? Cdef()
        {
            FrameHeader h = _header;
            if (
                h.CodedLossless
                || (
                    h.CdefBits == 0
                    && Strength(h.CdefYPriStrength, h.CdefYSecStrength, 0) == 0
                    && Strength(h.CdefUvPriStrength, h.CdefUvSecStrength, 0) == 0
                )
            )
                return null;
            int count = 1 << h.CdefBits;
            var strengths = new int[count];
            var uvStrengths = new int[count];
            for (int i = 0; i < count; i++)
            {
                strengths[i] = Strength(h.CdefYPriStrength, h.CdefYSecStrength, i);
                uvStrengths[i] = Strength(h.CdefUvPriStrength, h.CdefUvSecStrength, i);
            }

            ReadOnlySpan<sbyte> indices = ModeInfo!.CdefIndices;
            var units = new int[indices.Length];
            for (int i = 0; i < units.Length; i++)
                units[i] = indices[i];
            return new CdefParams(h.CdefDamping, h.CdefBits, strengths, uvStrengths, units);
        }

        // cdef_strengths[i]: the primary strength times CDEF_SEC_STRENGTHS plus the signalled secondary.
        private static int Strength(int[] primary, int[] secondary, int index) =>
            primary[index] * Filters.Cdef.SecStrengths + secondary[index];

        private static Av1Plane Crop(Av1Plane plane, int width, int height)
        {
            var cropped = new Av1Plane(width, height, plane.BitDepth);
            for (int row = 0; row < height; row++)
                plane.Samples.AsSpan(row * plane.Width, width).CopyTo(cropped.Samples.AsSpan(row * width, width));
            return cropped;
        }
    }
}
