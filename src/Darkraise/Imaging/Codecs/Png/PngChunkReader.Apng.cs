using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Png;

internal static partial class PngChunkReader
{
    // Validates acTL, fcTL and fdAT in the chunk walk's single pass against spec §3's closed defect list. The first
    // defect drops the animation with one warning and every later animation chunk is skipped; an acTL num_frames over
    // MaxFrames is a limit, not a defect.
    private sealed class ApngWalk
    {
        private const int FctlChunkBytes = 38;
        private const string WarningCode = "png.animation-ignored";

        private readonly IByteSource _source;
        private readonly PngHeader _header;
        private readonly int _numFrames;
        private readonly int _numPlays;
        private ApngFrame[]? _frames;
        private int _count;
        private uint _sequence;
        private bool _fctlBeforeIdat;
        private bool _afterIdat;

        private ApngWalk(IByteSource source, PngHeader header, int numFrames, int numPlays, int capacity)
        {
            _source = source;
            _header = header;
            _numFrames = numFrames;
            _numPlays = numPlays;
            _frames = AllocationHook.Allocate<ApngFrame>(capacity);
        }

        private ApngWalk(IByteSource source, PngHeader header, DecodeWarning warning)
        {
            _source = source;
            _header = header;
            Warning = warning;
        }

        public DecodeWarning? Warning { get; private set; }

        public ApngAnimation? Animation { get; private set; }

        private bool Active => Warning is null;

        public static ApngWalk Start(
            IByteSource source,
            long chunkStart,
            int length,
            PngHeader header,
            DecodeLimits limits,
            long fileLength
        )
        {
            if (length != 8)
                return new ApngWalk(source, header, Defect("length-actl", chunkStart));
            Span<byte> body = stackalloc byte[12];
            ReadExactly(source, chunkStart + 8, body);
            if (Crc32.Compute("acTL"u8, body[..8]) != BinaryPrimitives.ReadUInt32BigEndian(body[8..]))
                return new ApngWalk(source, header, Defect("crc-actl", chunkStart));
            uint numFrames = BinaryPrimitives.ReadUInt32BigEndian(body);
            uint numPlays = BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
            if (numFrames == 0)
                return new ApngWalk(source, header, Defect("range-field", chunkStart));
            if (numFrames > (uint)limits.MaxFrames)
                throw new ImageLimitExceededException($"The APNG declares {numFrames} frames; the limit is {limits.MaxFrames}.");
            if (numPlays > int.MaxValue)
                return new ApngWalk(source, header, Defect("range-field", chunkStart));
            // Each frame needs an fcTL of 38 bytes, so the rest of the file bounds the list as well as num_frames does.
            long capacity = Math.Min(numFrames, ((fileLength - chunkStart) / FctlChunkBytes) + 1);
            return new ApngWalk(source, header, (int)numFrames, (int)numPlays, (int)capacity);
        }

        public void Truncated(uint tag, uint length, long chunkStart)
        {
            if (!Active)
                return;
            if (tag == Fctl && length != 26)
                Fail("length-fctl", chunkStart);
            else if (tag == Fdat && length < 4)
                Fail("length-fdat", chunkStart);
        }

        public void Idat(long chunkStart)
        {
            if (Active && _afterIdat)
                Fail("position", chunkStart);
        }

        public void Chunk(uint tag, long chunkStart, int length, bool idatSeen)
        {
            if (!Active)
                return;
            if (tag == Fctl)
                Frame(chunkStart, length, idatSeen);
            else
                Data(chunkStart, length, idatSeen);
        }

        private void Frame(long chunkStart, int length, bool idatSeen)
        {
            if (!idatSeen)
            {
                if (_fctlBeforeIdat)
                {
                    Fail("position", chunkStart);
                    return;
                }
                _fctlBeforeIdat = true;
            }
            if (length != 26)
            {
                Fail("length-fctl", chunkStart);
                return;
            }
            Span<byte> body = stackalloc byte[30];
            ReadExactly(_source, chunkStart + 8, body);
            if (Crc32.Compute("fcTL"u8, body[..26]) != BinaryPrimitives.ReadUInt32BigEndian(body[26..]))
            {
                Fail("crc-fctl", chunkStart);
                return;
            }
            uint sequence = BinaryPrimitives.ReadUInt32BigEndian(body);
            uint width = BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
            uint height = BinaryPrimitives.ReadUInt32BigEndian(body[8..]);
            uint x = BinaryPrimitives.ReadUInt32BigEndian(body[12..]);
            uint y = BinaryPrimitives.ReadUInt32BigEndian(body[16..]);
            if (sequence > int.MaxValue || width > int.MaxValue || height > int.MaxValue || x > int.MaxValue || y > int.MaxValue)
            {
                Fail("range-field", chunkStart);
                return;
            }
            if (!Sequence(sequence))
                return;
            if (_count == _numFrames)
            {
                Fail("count-over", chunkStart);
                return;
            }
            if (_count > 0 && !_frames![_count - 1].IsIdat && _frames[_count - 1].DataChunkCount == 0)
            {
                Fail("data-missing", chunkStart);
                return;
            }
            if (width == 0 || height == 0 || (long)x + width > _header.Width || (long)y + height > _header.Height)
            {
                Fail("range-region", chunkStart);
                return;
            }
            bool isIdat = !idatSeen;
            if (isIdat && (x != 0 || y != 0 || width != _header.Width || height != _header.Height))
            {
                Fail("range-frame0", chunkStart);
                return;
            }
            byte dispose = body[24];
            byte blend = body[25];
            if (dispose > 2 || blend > 1)
            {
                Fail("range-op", chunkStart);
                return;
            }
            if (idatSeen)
                _afterIdat = true;
            _frames![_count++] = new ApngFrame(
                (int)width,
                (int)height,
                (int)x,
                (int)y,
                BinaryPrimitives.ReadUInt16BigEndian(body[20..]),
                BinaryPrimitives.ReadUInt16BigEndian(body[22..]),
                dispose,
                blend,
                -1,
                0,
                isIdat
            );
        }

        private void Data(long chunkStart, int length, bool idatSeen)
        {
            if (!idatSeen || !_afterIdat)
            {
                Fail("position", chunkStart);
                return;
            }
            if (length < 4)
            {
                Fail("length-fdat", chunkStart);
                return;
            }
            Span<byte> prefix = stackalloc byte[4];
            ReadExactly(_source, chunkStart + 8, prefix);
            uint sequence = BinaryPrimitives.ReadUInt32BigEndian(prefix);
            if (sequence > int.MaxValue)
            {
                Fail("range-field", chunkStart);
                return;
            }
            if (!Sequence(sequence))
                return;
            ref ApngFrame frame = ref _frames![_count - 1];
            frame = frame with
            {
                FirstDataChunkOffset = frame.DataChunkCount == 0 ? chunkStart : frame.FirstDataChunkOffset,
                DataChunkCount = frame.DataChunkCount + 1,
            };
        }

        public void Finish(long end, long firstIdat, int idatCount)
        {
            if (!Active)
                return;
            if (_count < _numFrames)
            {
                Fail("count-under", end);
                return;
            }
            if (!_frames![_count - 1].IsIdat && _frames[_count - 1].DataChunkCount == 0)
            {
                Fail("data-missing", end);
                return;
            }
            if (_frames[0].IsIdat)
                _frames[0] = _frames[0] with { FirstDataChunkOffset = firstIdat, DataChunkCount = idatCount };
            Animation = new ApngAnimation
            {
                NumFrames = _numFrames,
                NumPlays = _numPlays,
                IdatIsFrame0 = _frames[0].IsIdat,
                Frames = new ArraySegment<ApngFrame>(_frames, 0, _count),
            };
        }

        private bool Sequence(uint sequence)
        {
            if (sequence == _sequence)
            {
                _sequence++;
                return true;
            }
            Warning = new DecodeWarning(
                WarningCode,
                $"The APNG animation is ignored: sequence at sequence {sequence}, expected {_sequence}."
            );
            _frames = null;
            return false;
        }

        private void Fail(string defect, long chunkStart)
        {
            Warning = Defect(defect, chunkStart);
            _frames = null;
        }

        private static DecodeWarning Defect(string defect, long chunkStart) =>
            new(WarningCode, $"The APNG animation is ignored: {defect} at offset {chunkStart}.");
    }
}
