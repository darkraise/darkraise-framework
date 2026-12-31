using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Ocr.Models;

/// <summary>Reads the numbers and lists of a part of a model, which are little-endian.</summary>
internal ref struct ModelReader(ReadOnlySpan<byte> data)
{
    private ReadOnlySpan<byte> _left = data;

    internal ReadOnlySpan<byte> Take(long length)
    {
        if (length < 0 || length > _left.Length)
            throw new MalformedFileException("The OCR model is damaged: a part of it is not whole.");
        ReadOnlySpan<byte> taken = _left[..(int)length];
        _left = _left[(int)length..];
        return taken;
    }

    internal byte ReadByte() => Take(1)[0];

    internal short ReadInt16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));

    internal int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    internal long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));

    internal float ReadSingle() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    internal double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    /// <summary>Reads how many items follow, each of which has some bytes, so that no list is longer than the file.</summary>
    internal int ReadCount(int itemBytes)
    {
        int count = ReadInt32();
        if (count < 0 || (long)count * itemBytes > _left.Length)
            throw new MalformedFileException("The OCR model is damaged: a list has more items than there are.");
        return count;
    }

    internal string ReadText() => Encoding.UTF8.GetString(Take(ReadCount(1)));
}
