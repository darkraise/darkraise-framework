using System.Text;

namespace Darkraise.Tests.Inference.Files;

/// <summary>Writes the pickles and the two containers of PyTorch, also those that no reader accepts.</summary>
internal static class TorchFile
{
    /// <summary>The first three pickles of the older container: the magic number, the version and the system.</summary>
    public static readonly byte[] LegacyStart =
    [
        .. Pickle(Convert.FromHexString("8A0A6CFC9C46F9206AA85019")),
        .. Pickle(Int(1001)),
        .. Pickle(Dictionary(("protocol_version", Int(1001)), ("little_endian", True))),
    ];

    public static byte[] True => [0x88];
    public static byte[] False => [0x89];
    public static byte[] None => [(byte)'N'];
    public static byte[] OrderedDictionary => [.. Global("collections", "OrderedDict"), .. ")R"u8];
    public static byte[] FloatType => Global("torch", "FloatStorage");
    public static byte[] HalfType => Global("torch", "HalfStorage");

    public static byte[] Pickle(params byte[][] parts) => [0x80, 2, .. parts.SelectMany(part => part), (byte)'.'];

    /// <summary>The pickle of a dictionary of weights.</summary>
    public static byte[] State(params (string Name, byte[] Value)[] weights) => Pickle(OrderedDictionary, Items(weights));

    public static byte[] Int(int value) => [(byte)'J', .. BitConverter.GetBytes(value)];

    public static byte[] Name(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return [(byte)'X', .. BitConverter.GetBytes(bytes.Length), .. bytes];
    }

    public static byte[] Global(string module, string name) => Encoding.UTF8.GetBytes($"c{module}\n{name}\n");

    public static byte[] Tuple(params byte[][] parts) => [(byte)'(', .. parts.SelectMany(part => part), (byte)'t'];

    public static byte[] Sizes(params int[] values) => Tuple([.. values.Select(Int)]);

    public static byte[] Dictionary(params (string Name, byte[] Value)[] items) => [(byte)'}', .. Items(items)];

    public static byte[] Items(params (string Name, byte[] Value)[] items) =>
        [(byte)'(', .. items.SelectMany(item => (byte[])[.. Name(item.Name), .. item.Value]), (byte)'u'];

    /// <summary>A storage as a tensor names it.</summary>
    /// <param name="view">The sixth value, which only the older container has.</param>
    public static byte[] Storage(string key, int count, byte[]? type = null, byte[]? view = null) =>
        [.. Tuple([Name("storage"), type ?? FloatType, Name(key), Name("cpu"), Int(count), view ?? []]), (byte)'Q'];

    public static byte[] Tensor(byte[] storage, int first, int[] shape, int[] stride) =>
        [
            .. Global("torch._utils", "_rebuild_tensor_v2"),
            .. Tuple(storage, Int(first), Sizes(shape), Sizes(stride), False, OrderedDictionary),
            (byte)'R',
        ];

    public static byte[] Keys(params string[] keys) => Pickle([(byte)']', (byte)'(', .. keys.SelectMany(Name), (byte)'e']);

    /// <summary>The older container.</summary>
    public static byte[] Legacy(byte[] state, params (string Key, long Count, byte[] Data)[] storages) =>
        [
            .. LegacyStart,
            .. state,
            .. Keys([.. storages.Select(storage => storage.Key)]),
            .. storages.SelectMany(storage => (byte[])[.. BitConverter.GetBytes(storage.Count), .. storage.Data]),
        ];

    /// <summary>The container of today, with the storages as entries.</summary>
    public static byte[] Zip(byte[] state, params (string Key, byte[] Data)[] storages) =>
        Archive([
            new("model/data.pkl", state),
            new("model/byteorder", "little"u8.ToArray()),
            .. storages.Select(storage => new ZipPart("model/data/" + storage.Key, storage.Data)),
            new("model/version", "3\n"u8.ToArray()),
        ]);

    /// <summary>A ZIP archive with the 64-bit end records that PyTorch always writes.</summary>
    public static byte[] Archive(IReadOnlyList<ZipPart> parts)
    {
        MemoryStream file = new();
        BinaryWriter writer = new(file);
        MemoryStream list = new();
        BinaryWriter entries = new(list);
        foreach (ZipPart part in parts)
        {
            byte[] name = Encoding.UTF8.GetBytes(part.Name);
            long header = file.Length;
            // The local header says nothing about the length, as in an archive that is written as a stream, and is padded.
            writer.Write(0x04034B50u);
            writer.Write(new byte[22]);
            writer.Write((ushort)name.Length);
            writer.Write((ushort)5);
            writer.Write(name);
            writer.Write(new byte[5]);
            writer.Write(part.Data);

            entries.Write(0x02014B50u);
            entries.Write(0u);
            entries.Write((ushort)part.Flags);
            entries.Write((ushort)part.Method);
            entries.Write(0uL);
            entries.Write(part.Is64 ? uint.MaxValue : (uint)(part.PackedLength ?? part.Data.Length));
            entries.Write(part.Is64 ? uint.MaxValue : (uint)part.Data.Length);
            entries.Write((ushort)name.Length);
            entries.Write((ushort)(part.Is64 ? 28 : 0));
            entries.Write(new byte[10]);
            entries.Write(part.Is64 ? uint.MaxValue : (uint)header);
            entries.Write(name);
            if (!part.Is64)
                continue;
            entries.Write((ushort)1);
            entries.Write((ushort)24);
            entries.Write((long)part.Data.Length);
            entries.Write((long)part.Data.Length);
            entries.Write(header);
        }

        long at = file.Length;
        writer.Write(list.ToArray());
        long end = file.Length;
        writer.Write(0x06064B50u);
        writer.Write(44L);
        writer.Write(new byte[12]);
        writer.Write((long)parts.Count);
        writer.Write((long)parts.Count);
        writer.Write(list.Length);
        writer.Write(at);
        writer.Write(0x07064B50u);
        writer.Write(0u);
        writer.Write(end);
        writer.Write(1u);
        writer.Write(0x06054B50u);
        writer.Write(0u);
        writer.Write(ushort.MaxValue);
        writer.Write(ushort.MaxValue);
        writer.Write(uint.MaxValue);
        writer.Write(uint.MaxValue);
        writer.Write((ushort)0);
        return file.ToArray();
    }

    internal sealed record ZipPart(
        string Name,
        byte[] Data,
        int Method = 0,
        int Flags = 0x808,
        bool Is64 = false,
        int? PackedLength = null
    );
}
