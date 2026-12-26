using System.Buffers.Binary;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.Canon;

// Builds a CRW: records in one heap, or in heaps of their own.
internal sealed class CrwFile
{
    private const int HeaderBytes = 26;
    private readonly List<(ushort Type, byte[] Data)> _records = [];

    public static byte[] Shorts(params int[] numbers)
    {
        byte[] bytes = new byte[numbers.Length * 2];
        for (int i = 0; i < numbers.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), (ushort)numbers[i]);
        return bytes;
    }

    // The camera's name and a sensor of a size; what LibRaw takes for a whole picture.
    public static CrwFile Of(string model, int width, int height) =>
        new CrwFile()
            .Add(0x080A, [.. "Canon\0Canon "u8, .. System.Text.Encoding.ASCII.GetBytes(model), 0])
            .Add(0x1031, Shorts(34, width, height));

    public CrwFile Add(ushort type, byte[] data)
    {
        _records.Add((type, data));
        return this;
    }

    public CrwFile AddHeap(ushort type, CrwFile inner) => Add(type, inner.Heap());

    public byte[] Heap()
    {
        var heap = new List<byte>();
        var table = new List<byte>();
        table.AddRange(Shorts(_records.Count));
        foreach ((ushort type, byte[] data) in _records)
        {
            byte[] record = new byte[10];
            BinaryPrimitives.WriteUInt16LittleEndian(record, type);
            if ((type & 0x4000) != 0)
            {
                data.CopyTo(record, 2);
            }
            else
            {
                BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(2), data.Length);
                BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(6), heap.Count);
                heap.AddRange(data);
            }

            table.AddRange(record);
        }

        byte[] place = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(place, heap.Count);
        return [.. heap, .. table, .. place];
    }

    public byte[] ToArray() => [.. "II"u8, HeaderBytes, 0, 0, 0, .. "HEAPCCDR"u8, .. new byte[HeaderBytes - 14], .. Heap()];

    public IByteSource Open() => CameraStream.Source(ToArray());
}
