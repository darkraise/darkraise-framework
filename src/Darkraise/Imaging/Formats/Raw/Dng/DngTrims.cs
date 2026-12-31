using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>Finds what the TrimBounds opcodes of a list leave of a picture, without parsing its other opcodes.</summary>
internal static class DngTrims
{
    private const uint TrimBounds = 6;
    private const int HeaderBytes = 16;

    /// <summary>The number of opcodes a list declares; 0 for no list.</summary>
    public static uint Count(ReadOnlySpan<byte> list) =>
        list.IsEmpty ? 0
        : list.Length < 4 ? throw Cut()
        : BinaryPrimitives.ReadUInt32BigEndian(list);

    /// <summary>The size of a picture of <paramref name="size"/> after the list's trims.</summary>
    /// <exception cref="MalformedFileException">The list is cut short, or a trim does not lie inside the picture.</exception>
    public static SizeI Apply(ReadOnlySpan<byte> list, SizeI size)
    {
        uint count = Count(list);
        if (count > DngOpcodeList.MaxOpcodes)
        {
            throw new ImageLimitExceededException(
                $"An opcode list has {count} opcodes; the limit is {DngOpcodeList.MaxOpcodes}."
            );
        }

        for (list = count == 0 ? [] : list[4..]; count > 0; count--)
        {
            if (list.Length < HeaderBytes)
                throw Cut();

            uint code = BinaryPrimitives.ReadUInt32BigEndian(list);
            uint version = BinaryPrimitives.ReadUInt32BigEndian(list[4..]);
            uint bytes = BinaryPrimitives.ReadUInt32BigEndian(list[12..]);
            list = list[HeaderBytes..];
            if (bytes > list.Length)
                throw Cut();
            if (code == TrimBounds && version <= DngFile.NewestVersion)
                size = Trim(list[..(int)bytes], size);

            list = list[(int)bytes..];
        }

        return size;
    }

    private static SizeI Trim(ReadOnlySpan<byte> bounds, SizeI size)
    {
        if (bounds.Length < 16)
            throw Cut();

        uint top = BinaryPrimitives.ReadUInt32BigEndian(bounds);
        uint left = BinaryPrimitives.ReadUInt32BigEndian(bounds[4..]);
        uint bottom = BinaryPrimitives.ReadUInt32BigEndian(bounds[8..]);
        uint right = BinaryPrimitives.ReadUInt32BigEndian(bounds[12..]);
        return top < bottom && left < right && bottom <= size.Height && right <= size.Width
            ? new SizeI((int)(right - left), (int)(bottom - top))
            : throw new MalformedFileException(
                $"A TrimBounds opcode to {top}, {left}, {bottom}, {right} is not inside its {size.Width}x{size.Height} picture."
            );
    }

    private static MalformedFileException Cut() => new("An opcode list is cut short.");
}
