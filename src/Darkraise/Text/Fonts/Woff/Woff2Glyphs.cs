// Origin: https://github.com/google/woff2/blob/v1.0.3/src/woff2_dec.cc
// Version: woff2 1.0.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Woff;

// The glyf and loca tables rebuilt from their transformed form, and each glyph's left edge, from which the transformed
// hmtx table takes side bearings. The bytes are those Google's decoder writes.
internal sealed record Woff2Glyphs(ReadOnlyMemory<byte> Glyf, byte[] Loca, short[] LeftEdges)
{
    public static Woff2Glyphs Rebuild(
        ReadOnlySpan<byte> data,
        uint declaredLength,
        uint declaredLocaLength,
        LoadContext context
    ) => new Reader(data, declaredLength, declaredLocaLength, context).Rebuild();

    // What a simple glyph's triplet says of one point.
    private readonly record struct Step(int X, int Y, bool IsOnCurve);

    private ref struct Reader
    {
        private const int HeaderBytes = 36;
        private const int HasOverlapBitmap = 0x0001;
        private const int IsComposite = 0xFFFF;
        private const int BoxBytes = 8;

        // A glyph's contour count, its box and the length of its instructions, and the padding after it.
        private const int LargestFixedBytes = 15;

        // One flag and two coordinates of two bytes.
        private const int LargestPointBytes = 5;

        private const int OnCurve = 0x01;
        private const int XShort = 0x02;
        private const int YShort = 0x04;
        private const int Repeat = 0x08;
        private const int XSameOrPositive = 0x10;
        private const int YSameOrPositive = 0x20;
        private const int Overlaps = 0x40;

        private const int ArgumentsAreWords = 0x0001;
        private const int HasScale = 0x0008;
        private const int HasMoreComponents = 0x0020;
        private const int HasXAndYScale = 0x0040;
        private const int HasTwoByTwo = 0x0080;
        private const int HasInstructions = 0x0100;

        private readonly LoadContext _context;
        private readonly int _glyphs;
        private readonly bool _isLong;
        private readonly ReadOnlySpan<byte> _boxBitmap;
        private readonly ReadOnlySpan<byte> _overlapBitmap;
        private FontReader _contourCounts;
        private FontReader _pointCounts;
        private FontReader _flags;
        private FontReader _coordinates;
        private FontReader _components;
        private FontReader _boxes;
        private FontReader _instructions;

        private byte[] _glyf;
        private int _length;
        private readonly long _largestLength;
        private Step[] _steps = [];
        private byte[] _packedFlags = [];

        public Reader(ReadOnlySpan<byte> data, uint declaredLength, uint declaredLocaLength, LoadContext context)
        {
            _context = context;
            var header = new FontReader(data, "transformed glyf table");
            header.Skip(2);
            int options = header.ReadUInt16();
            _glyphs = header.ReadUInt16();
            _isLong = header.ReadUInt16() != 0;
            long locaLength = (_isLong ? 4 : 2) * (_glyphs + 1L);
            if (declaredLocaLength != locaLength)
            {
                throw new MalformedFileException(
                    $"The WOFF2 font's loca table declares {declaredLocaLength} bytes; {_glyphs} glyphs need {locaLength}."
                );
            }

            var streams = new FontReader(data, "transformed glyf table");
            streams.Skip(HeaderBytes);
            _contourCounts = Next(ref header, ref streams, "contour counts");
            _pointCounts = Next(ref header, ref streams, "point counts");
            _flags = Next(ref header, ref streams, "point flags");
            _coordinates = Next(ref header, ref streams, "coordinates");
            _components = Next(ref header, ref streams, "components");
            _boxes = Next(ref header, ref streams, "glyph boxes");
            _instructions = Next(ref header, ref streams, "instructions");
            _overlapBitmap = (options & HasOverlapBitmap) != 0 ? streams.ReadBytes((_glyphs + 7) / 8) : default;
            _largestLength =
                ((long)LargestFixedBytes * _glyphs)
                + (2L * _pointCounts.Remaining)
                + ((long)LargestPointBytes * _flags.Remaining)
                + _components.Remaining
                + _instructions.Remaining;
            _boxBitmap = _boxes.ReadBytes((_glyphs + 31) / 32 * 4);
            if (_glyphs > _contourCounts.Remaining / 2)
            {
                throw new MalformedFileException($"The transformed glyf table ends before its {_glyphs} glyphs do.");
            }

            _glyf = Allocate(Math.Min(declaredLength, _largestLength));
        }

        public Woff2Glyphs Rebuild()
        {
            _context.Charge((_isLong ? 4L : 2L) * (_glyphs + 1), "loca table");
            byte[] loca = AllocationHook.Allocate<byte>((_isLong ? 4L : 2L) * (_glyphs + 1));
            short[] leftEdges = AllocationHook.Allocate<short>(_glyphs);
            for (int glyph = 0; glyph < _glyphs; glyph++)
            {
                _context.CancellationToken.ThrowIfCancellationRequested();
                WriteOffset(loca, glyph);
                int start = _length;
                RebuildGlyph(glyph);
                if (_length > start)
                {
                    leftEdges[glyph] = BinaryPrimitives.ReadInt16BigEndian(_glyf.AsSpan(start + 2));
                }
            }

            WriteOffset(loca, _glyphs);
            // The font keeps this memory for its life, so the room a wrong length left is given back.
            return new Woff2Glyphs(_glyf.Length == _length ? _glyf : _glyf[.._length], loca, leftEdges);
        }

        private static FontReader Next(scoped ref FontReader header, scoped ref FontReader streams, string structure)
        {
            uint length = header.ReadUInt32();
            return length <= streams.Remaining
                ? new FontReader(streams.ReadBytes((int)length), structure)
                : throw new MalformedFileException($"The transformed glyf table ends inside its {structure}.");
        }

        private static bool IsSet(ReadOnlySpan<byte> bitmap, int glyph) => (bitmap[glyph / 8] & (0x80 >> (glyph % 8))) != 0;

        private readonly void WriteOffset(byte[] loca, int glyph)
        {
            if (_isLong)
            {
                BinaryPrimitives.WriteInt32BigEndian(loca.AsSpan(4 * glyph), _length);
                return;
            }

            if (_length / 2 > ushort.MaxValue)
            {
                throw new MalformedFileException($"Glyph {glyph} lies at {_length}, too far for the loca table's short offsets.");
            }

            BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(2 * glyph), (ushort)(_length / 2));
        }

        private void RebuildGlyph(int glyph)
        {
            int contours = _contourCounts.ReadUInt16();
            bool hasBox = IsSet(_boxBitmap, glyph);
            switch (contours)
            {
                case 0 when !hasBox:
                    break;
                case IsComposite when hasBox:
                    RebuildComposite();
                    break;
                case > 0 and <= short.MaxValue:
                    RebuildContours(glyph, contours, hasBox);
                    break;
                default:
                    throw new MalformedFileException(
                        $"The transformed glyph {glyph} has {contours} contours and {(hasBox ? "a" : "no")} box."
                    );
            }
        }

        private void RebuildComposite()
        {
            (int size, bool hasInstructions) = MeasureComponents(_components);
            ReadOnlySpan<byte> components = _components.ReadBytes(size);
            ReadOnlySpan<byte> box = _boxes.ReadBytes(BoxBytes);
            ReadOnlySpan<byte> instructions = hasInstructions ? ReadInstructions() : default;
            Span<byte> target = Append(2 + BoxBytes + size + (hasInstructions ? 2 + instructions.Length : 0));
            BinaryPrimitives.WriteUInt16BigEndian(target, IsComposite);
            box.CopyTo(target[2..]);
            components.CopyTo(target[(2 + BoxBytes)..]);
            if (hasInstructions)
            {
                WriteInstructions(target[(2 + BoxBytes + size)..], instructions);
            }
        }

        private void RebuildContours(int glyph, int contours, bool hasBox)
        {
            FontReader pointCounts = _pointCounts;
            int points = 0;
            for (int i = 0; i < contours; i++)
            {
                points += Woff2Directory.Read255UInt16(ref _pointCounts);
                // A contour ends at its last point, which is numbered in two bytes.
                if (points is 0 or > ushort.MaxValue + 1)
                {
                    throw new MalformedFileException($"Contour {i} of the transformed glyph {glyph} ends after {points} points.");
                }
            }

            ReadSteps(points);
            ReadOnlySpan<byte> instructions = ReadInstructions();
            ReadOnlySpan<byte> box = hasBox ? _boxes.ReadBytes(BoxBytes) : default;
            bool overlaps = !_overlapBitmap.IsEmpty && IsSet(_overlapBitmap, glyph);
            (int flagBytes, int xBytes, int yBytes) = PackFlags(points, overlaps);

            int ends = 2 + BoxBytes;
            int flags = ends + (2 * contours) + 2 + instructions.Length;
            Span<byte> target = Append(flags + flagBytes + xBytes + yBytes);
            BinaryPrimitives.WriteInt16BigEndian(target, (short)contours);
            if (hasBox)
            {
                box.CopyTo(target[2..]);
            }
            else
            {
                WriteBox(target[2..], _steps.AsSpan(0, points));
            }

            int end = -1;
            for (int i = 0; i < contours; i++)
            {
                end += Woff2Directory.Read255UInt16(ref pointCounts);
                BinaryPrimitives.WriteUInt16BigEndian(target[(ends + (2 * i))..], (ushort)end);
            }

            WriteInstructions(target[(ends + (2 * contours))..], instructions);
            _packedFlags.AsSpan(0, flagBytes).CopyTo(target[flags..]);
            WriteCoordinates(
                target.Slice(flags + flagBytes, xBytes),
                target.Slice(flags + flagBytes + xBytes, yBytes),
                _steps.AsSpan(0, points)
            );
        }

        private static (int Size, bool HasInstructions) MeasureComponents(FontReader components)
        {
            int start = components.Position;
            int allFlags = 0;
            int flags;
            do
            {
                flags = components.ReadUInt16();
                allFlags |= flags;
                int transform =
                    (flags & HasScale) != 0 ? 2
                    : (flags & HasXAndYScale) != 0 ? 4
                    : (flags & HasTwoByTwo) != 0 ? 8
                    : 0;
                components.Skip(2 + ((flags & ArgumentsAreWords) != 0 ? 4 : 2) + transform);
            } while ((flags & HasMoreComponents) != 0);

            return (components.Position - start, (allFlags & HasInstructions) != 0);
        }

        // Their length is among the coordinates.
        private ReadOnlySpan<byte> ReadInstructions() => _instructions.ReadBytes(Woff2Directory.Read255UInt16(ref _coordinates));

        private static void WriteInstructions(Span<byte> target, ReadOnlySpan<byte> instructions)
        {
            BinaryPrimitives.WriteUInt16BigEndian(target, (ushort)instructions.Length);
            instructions.CopyTo(target[2..]);
        }

        // Each point has a flag, whose top bit is set off the curve and whose other bits say how the one to four bytes of
        // its step are shared between x and y.
        private void ReadSteps(int count)
        {
            ReadOnlySpan<byte> flags = _flags.ReadBytes(count);
            if (_steps.Length < count)
            {
                int length = Math.Min(Math.Max(count, 2 * _steps.Length), ushort.MaxValue + 1);
                _steps = AllocationHook.Allocate<Step>(length);
                _packedFlags = AllocationHook.Allocate<byte>(length);
            }

            for (int i = 0; i < flags.Length; i++)
            {
                int flag = flags[i] & 0x7F;
                ReadOnlySpan<byte> data = _coordinates.ReadBytes(
                    flag < 84 ? 1
                    : flag < 120 ? 2
                    : flag < 124 ? 3
                    : 4
                );
                (int x, int y) = flag switch
                {
                    < 10 => (0, Signed(flag, ((flag & 14) << 7) + data[0])),
                    < 20 => (Signed(flag, (((flag - 10) & 14) << 7) + data[0]), 0),
                    < 84 => (
                        Signed(flag, 1 + ((flag - 20) & 0x30) + (data[0] >> 4)),
                        Signed(flag >> 1, 1 + (((flag - 20) & 0x0C) << 2) + (data[0] & 0x0F))
                    ),
                    < 120 => (
                        Signed(flag, 1 + ((flag - 84) / 12 << 8) + data[0]),
                        Signed(flag >> 1, 1 + ((flag - 84) % 12 >> 2 << 8) + data[1])
                    ),
                    < 124 => (
                        Signed(flag, (data[0] << 4) + (data[1] >> 4)),
                        Signed(flag >> 1, ((data[1] & 0x0F) << 8) + data[2])
                    ),
                    _ => (Signed(flag, (data[0] << 8) + data[1]), Signed(flag >> 1, (data[2] << 8) + data[3])),
                };
                _steps[i] = new Step(x, y, flags[i] < 0x80);
            }
        }

        private static int Signed(int flag, int size) => (flag & 1) != 0 ? size : -size;

        // The flags as glyf has them, where a run of equal ones is written once with a count.
        private readonly (int FlagBytes, int XBytes, int YBytes) PackFlags(int points, bool overlaps)
        {
            int written = 0;
            int xBytes = 0;
            int yBytes = 0;
            int last = -1;
            int repeats = 0;
            for (int i = 0; i < points; i++)
            {
                Step step = _steps[i];
                int flag =
                    (step.IsOnCurve ? OnCurve : 0)
                    | (overlaps && i == 0 ? Overlaps : 0)
                    | Pack(step.X, XShort, XSameOrPositive, ref xBytes)
                    | Pack(step.Y, YShort, YSameOrPositive, ref yBytes);
                if (flag != last || repeats == byte.MaxValue)
                {
                    _packedFlags[written++] = (byte)flag;
                    last = flag;
                    repeats = 0;
                }
                else if (++repeats == 1)
                {
                    _packedFlags[written - 1] |= Repeat;
                    _packedFlags[written++] = 1;
                }
                else
                {
                    _packedFlags[written - 1] = (byte)repeats;
                }
            }

            return (written, xBytes, yBytes);
        }

        private static int Pack(int step, int isShort, int isSameOrPositive, ref int bytes)
        {
            if (step == 0)
            {
                return isSameOrPositive;
            }

            if (Math.Abs(step) > byte.MaxValue)
            {
                bytes += 2;
                return 0;
            }

            bytes++;
            return step > 0 ? isShort | isSameOrPositive : isShort;
        }

        private static void WriteCoordinates(Span<byte> xs, Span<byte> ys, ReadOnlySpan<Step> steps)
        {
            foreach (Step step in steps)
            {
                xs = WriteStep(xs, step.X);
                ys = WriteStep(ys, step.Y);
            }
        }

        // A step past 16 bits, which no sound font has, is cut off.
        private static Span<byte> WriteStep(Span<byte> target, int step)
        {
            if (step == 0)
            {
                return target;
            }

            if (Math.Abs(step) <= byte.MaxValue)
            {
                target[0] = (byte)Math.Abs(step);
                return target[1..];
            }

            BinaryPrimitives.WriteInt16BigEndian(target, (short)step);
            return target[2..];
        }

        private static void WriteBox(Span<byte> target, ReadOnlySpan<Step> steps)
        {
            int x = steps[0].X;
            int y = steps[0].Y;
            (int left, int bottom, int right, int top) = (x, y, x, y);
            foreach (Step step in steps[1..])
            {
                x += step.X;
                y += step.Y;
                left = Math.Min(left, x);
                bottom = Math.Min(bottom, y);
                right = Math.Max(right, x);
                top = Math.Max(top, y);
            }

            BinaryPrimitives.WriteInt16BigEndian(target, (short)left);
            BinaryPrimitives.WriteInt16BigEndian(target[2..], (short)bottom);
            BinaryPrimitives.WriteInt16BigEndian(target[4..], (short)right);
            BinaryPrimitives.WriteInt16BigEndian(target[6..], (short)top);
        }

        // Room for one glyph, which is padded to a multiple of four bytes.
        private Span<byte> Append(int size)
        {
            int start = _length;
            long end = start + WoffLayout.Padded(size);
            if (end > _glyf.Length)
            {
                byte[] larger = Allocate(Math.Max(end, Math.Min(2L * _glyf.Length, _largestLength)));
                _glyf.AsSpan(0, start).CopyTo(larger);
                _glyf = larger;
            }

            _length = (int)end;
            return _glyf.AsSpan(start, size);
        }

        private readonly byte[] Allocate(long length)
        {
            _context.Charge(length, "glyf table");
            return AllocationHook.Allocate<byte>(length);
        }
    }
}
