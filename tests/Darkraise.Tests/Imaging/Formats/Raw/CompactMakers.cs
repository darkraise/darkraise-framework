using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Olympus;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.Imaging.Formats.Raw.Pentax;
using Darkraise.Imaging.Formats.Raw.Samsung;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// What the tests of the Panasonic, Olympus, Pentax and Samsung readers share.
internal static class CompactMakers
{
    private static readonly IRawFormatReader[] s_readers =
    [
        new PanasonicRw2Reader(),
        new OlympusOrfReader(),
        new PentaxPefReader(),
        new SamsungSrwReader(),
    ];

    public static IRawFormatReader ReaderOf(IByteSource source)
    {
        RawFileKind kind = RawSniffer.IdentifyRaw(source);
        return Assert.Single(s_readers, reader => reader.Kinds.Contains(kind));
    }

    public static VendorCase Case(string id) => Assert.Single(VendorCase.Load("compact"), item => item.Id == id);

    public static byte[] Bytes(string id)
    {
        using IByteSource source = Case(id).Open();
        byte[] file = new byte[source.Length];
        Assert.Equal(file.Length, source.ReadAt(0, file));
        return file;
    }

    // Overwrites the first value of an entry of the directory that has it, the first one with every tag in `beside`.
    public static void Patch(byte[] file, ushort tag, uint value, params ushort[] beside)
    {
        bool little = file[0] == 'I';
        var pending = new Queue<int>([(int)Read(file, 4, 4, little)]);
        while (pending.TryDequeue(out int directory))
        {
            int count = (int)Read(file, directory, 2, little);
            int Find(ushort wanted) =>
                Enumerable
                    .Range(0, count)
                    .Select(i => directory + 2 + 12 * i)
                    .FirstOrDefault(at => Read(file, at, 2, little) == wanted);

            if (Find(tag) is not 0 and var entry && Array.TrueForAll(beside, other => Find(other) != 0))
            {
                Write(file, entry + 8, Read(file, entry + 2, 2, little) == 3 ? 2 : 4, value, little);
                return;
            }

            if (Find(330) is not 0 and var children)
            {
                int childrenCount = (int)Read(file, children + 4, 4, little);
                int first = childrenCount == 1 ? children + 8 : (int)Read(file, children + 8, 4, little);
                for (int i = 0; i < childrenCount; i++)
                    pending.Enqueue((int)Read(file, first + 4 * i, 4, little));
            }

            if (Read(file, directory + 2 + 12 * count, 4, little) is not 0 and var next && next < file.Length)
                pending.Enqueue((int)next);
        }

        Assert.Fail($"No directory has tag {tag}.");
    }

    // Null for a decode that went well.
    public static Exception? Failure(IRawFormatReader reader, byte[] file, RawDecodeContext context)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        try
        {
            using RawFrame frame = reader.ReadFrame(source, context);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    // The most bytes one call asked for at once and in all, on the calling thread.
    public static long Requested(Action action)
    {
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            action();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requested;
    }

    private static uint Read(byte[] file, int at, int size, bool little)
    {
        ReadOnlySpan<byte> bytes = file.AsSpan(at, size);
        return (size, little) switch
        {
            (2, true) => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
            (2, false) => BinaryPrimitives.ReadUInt16BigEndian(bytes),
            (_, true) => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
            _ => BinaryPrimitives.ReadUInt32BigEndian(bytes),
        };
    }

    private static void Write(byte[] file, int at, int size, uint value, bool little)
    {
        Span<byte> bytes = file.AsSpan(at, size);
        if (size == 2 && little)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)value);
        else if (size == 2)
            BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        else if (little)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        else
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
    }
}
