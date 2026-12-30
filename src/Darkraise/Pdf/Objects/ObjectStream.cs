using Darkraise.IO;

namespace Darkraise.Pdf.Objects;

/// <summary>Objects that are packed together in one stream.</summary>
internal sealed class ObjectStream
{
    private readonly PdfFile _file;
    private readonly IByteSource _data;
    private readonly List<int> _numbers = [];
    private readonly List<long> _offsets = [];

    private ObjectStream(PdfFile file, IByteSource data) => (_file, _data) = (file, data);

    internal IReadOnlyList<int> Numbers => _numbers;

    /// <summary>Unpacks a stream; null when it is no object stream.</summary>
    internal static ObjectStream? Read(PdfFile file, PdfStream stream)
    {
        int count = stream.Dictionary.GetInt32("N", -1),
            first = stream.Dictionary.GetInt32("First", -1);
        if (count < 0 || first < 0)
            return null;
        IByteSource data = ByteSource.FromMemory(stream.Decode(file.Structure, file.Limits.MaxStreamBytes).Bytes);
        var objects = new ObjectStream(file, data);
        using var reader = new PdfReader(data, file);
        for (int i = 0; i < count && reader.TryReadInteger(out long number) && reader.TryReadInteger(out long offset); i++)
        {
            if (reader.Position > first && i > 0 && reader.TokenStart >= first)
                break;
            file.Structure.Charge(16);
            objects._numbers.Add(number <= int.MaxValue ? (int)number : 0);
            objects._offsets.Add(first + offset);
        }

        return objects;
    }

    /// <summary>An object by its index; where that is another one's, by its number.</summary>
    internal PdfObject Load(int index, int number)
    {
        if ((uint)index >= (uint)_numbers.Count || _numbers[index] != number)
            index = _numbers.LastIndexOf(number);
        if (index < 0)
            return PdfNull.Instance;
        using var reader = new PdfReader(_data, _file) { Position = _offsets[index] };
        return reader.ReadObject(null) ?? PdfNull.Instance;
    }
}
