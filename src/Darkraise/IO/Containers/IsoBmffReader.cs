using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.IO.Containers;

internal readonly record struct IsoBox(uint Type, long Offset, long HeaderSize, long Size, Guid? UserType)
{
    public long PayloadOffset => Offset + HeaderSize;

    public long PayloadSize => Size - HeaderSize;

    public string TypeName => IsoBmffReader.TypeNameOf(Type);
}

internal sealed class IsoBmffReader
{
    private const uint Uuid = 0x75756964; // "uuid"

    private readonly ContainerLimits _limits;
    private readonly CancellationToken _cancellationToken;

    // The nesting depth of every box listed, by offset, so Children knows how deep a box sits.
    private readonly Dictionary<long, int> _depths = [];

    private IsoBmffReader(IByteSource source, ContainerLimits limits, CancellationToken cancellationToken)
    {
        Source = source;
        _limits = limits;
        Budget = new AllocationBudget(limits);
        _cancellationToken = cancellationToken;
    }

    public IByteSource Source { get; }

    public AllocationBudget Budget { get; }

    public ContainerLimits Limits => _limits;

    public CancellationToken CancellationToken => _cancellationToken;

    public static IsoBmffReader Open(IByteSource source, ContainerLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        return new IsoBmffReader(source, limits, cancellationToken);
    }

    public IReadOnlyList<IsoBox> TopLevel() => Walk(0, Source.Length, 0, toEndAllowed: true);

    public IReadOnlyList<IsoBox> Children(IsoBox box, long skipPayloadBytes = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skipPayloadBytes);
        CheckInSource(box);
        if (skipPayloadBytes > box.PayloadSize)
        {
            throw new MalformedFileException(
                $"box '{box.TypeName}' at {box.Offset} declares {box.PayloadSize} payload bytes, {skipPayloadBytes} needed before its children."
            );
        }

        int depth = (_depths.TryGetValue(box.Offset, out int parent) ? parent : 0) + 1;
        if (depth > _limits.MaxNestingDepth)
        {
            throw new ImageLimitExceededException(
                $"box '{box.TypeName}' at {box.Offset} holds children {depth} deep, over the MaxNestingDepth cap of {_limits.MaxNestingDepth}."
            );
        }

        return Walk(box.PayloadOffset + skipPayloadBytes, box.Offset + box.Size, depth, toEndAllowed: false);
    }

    public (byte Version, uint Flags) ReadFullBoxHeader(IsoBox box)
    {
        CheckInSource(box);
        if (box.PayloadSize < 4)
        {
            throw new MalformedFileException(
                $"box '{box.TypeName}' at {box.Offset} declares {box.PayloadSize} payload bytes, under its 4-byte full box header."
            );
        }

        Span<byte> header = stackalloc byte[4];
        ReadExactly(box, box.PayloadOffset, header);
        return (header[0], BinaryPrimitives.ReadUInt32BigEndian(header) & 0xFF_FFFF);
    }

    public byte[] ReadPayload(IsoBox box)
    {
        CheckInSource(box);
        byte[] payload = Budget.Allocate<byte>(box.PayloadSize, $"box '{box.TypeName}'", box.Offset);
        ReadExactly(box, box.PayloadOffset, payload);
        return payload;
    }

    internal static string TypeNameOf(uint type) =>
        string.Create(
            4,
            type,
            static (chars, value) =>
            {
                for (int i = 0; i < 4; i++)
                {
                    chars[i] = (char)(byte)(value >> (24 - (8 * i)));
                }
            }
        );

    // A size of 0 runs to the end of the file, so only a top-level box may declare it (ISO/IEC 14496-12 4.2).
    private List<IsoBox> Walk(long start, long end, int depth, bool toEndAllowed)
    {
        var boxes = new List<IsoBox>();
        Span<byte> header = stackalloc byte[16];
        long position = start;
        while (position < end)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            long available = end - position;
            if (available < 8)
            {
                throw new MalformedFileException($"box header at {position} declares 8 bytes, {available} available.");
            }

            ReadHeader(position, header[..8]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
            string name = TypeNameOf(type);
            long headerSize = 8;
            if (size == 1)
            {
                if (available < 16)
                {
                    throw new MalformedFileException(
                        $"box '{name}' at {position} declares a 16-byte header, {available} available."
                    );
                }

                ReadHeader(position + 8, header[8..16]);
                ulong large = BinaryPrimitives.ReadUInt64BigEndian(header[8..]);
                size = large > long.MaxValue ? long.MaxValue : (long)large;
                headerSize = 16;
            }
            else if (size == 0)
            {
                if (!toEndAllowed)
                {
                    throw new MalformedFileException(
                        $"box '{name}' at {position} declares size 0, which runs to the end of the file, inside a {end - start}-byte range."
                    );
                }

                size = available;
            }

            if (type == Uuid)
            {
                headerSize += 16;
            }

            if (size < headerSize)
            {
                throw new MalformedFileException(
                    $"box '{name}' at {position} declares {size} bytes, under its {headerSize}-byte header."
                );
            }

            if (size > available)
            {
                throw new MalformedFileException($"box '{name}' at {position} declares {size} bytes, {available} available.");
            }

            Guid? userType = null;
            if (type == Uuid)
            {
                ReadHeader(position + headerSize - 16, header);
                userType = new Guid(header, bigEndian: true);
            }

            Record(name, position, depth);
            boxes.Add(new IsoBox(type, position, headerSize, size, userType));
            position += size;
        }

        return boxes;
    }

    // A box listed again is not counted again.
    private void Record(string name, long offset, int depth)
    {
        if (_depths.ContainsKey(offset))
        {
            return;
        }

        if (_depths.Count >= _limits.MaxEntries)
        {
            throw new ImageLimitExceededException(
                $"box '{name}' at {offset} would be box {_depths.Count + 1}, over the MaxEntries cap of {_limits.MaxEntries}."
            );
        }

        _depths[offset] = depth;
    }

    private void CheckInSource(IsoBox box)
    {
        if (box.Offset < 0 || box.HeaderSize < 8 || box.Size < box.HeaderSize || box.Size > Source.Length - box.Offset)
        {
            throw new MalformedFileException(
                $"box '{box.TypeName}' at {box.Offset} declares {box.Size} bytes, {Math.Max(Source.Length - box.Offset, 0)} available."
            );
        }
    }

    private void ReadHeader(long position, Span<byte> destination)
    {
        int read = Source.ReadAt(position, destination);
        if (read != destination.Length)
        {
            throw new MalformedFileException($"box header at {position} declares {destination.Length} bytes, {read} available.");
        }
    }

    private void ReadExactly(IsoBox box, long position, Span<byte> destination)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        int read = Source.ReadAt(position, destination);
        if (read != destination.Length)
        {
            throw new MalformedFileException(
                $"box '{box.TypeName}' at {box.Offset} declares {destination.Length} bytes, {read} available."
            );
        }
    }
}
