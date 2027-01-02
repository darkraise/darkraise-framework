using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>
/// Reads the weights that <c>torch.save</c> wrote, in the ZIP archive of today and in the older form of five pickles. The file
/// holds a dictionary of tensors in 16 or 32 bits.
/// </summary>
internal sealed class PyTorchContainer : MappedContainer
{
    private const long LegacyVersion = 1001;
    private const string Kind = "PyTorch model";

    private static readonly BigInteger LegacyMagic = new([0x6C, 0xFC, 0x9C, 0x46, 0xF9, 0x20, 0x6A, 0xA8, 0x50, 0x19]);

    private readonly Dictionary<string, WeightEntry> _weights = new(StringComparer.Ordinal);

    internal PyTorchContainer(MappedFile file, InferenceLimits limits, CancellationToken cancellationToken)
        : base(file, limits)
    {
        bool isZip = file.Length >= 4 && file.Slice(0, 4).SequenceEqual("PK\u0003\u0004"u8);
        (Dictionary<string, object?> state, Dictionary<TorchStorage, long> places) = isZip
            ? ReadZip(file, limits, cancellationToken)
            : ReadLegacy(file, limits, cancellationToken);
        RequireCount(state.Count, limits);
        foreach ((string name, object? value) in state)
        {
            if (value is not TorchTensor tensor)
                throw new UnsupportedFormatException(
                    $"The PyTorch model has {FileCursor.Quote(name)}, which is no tensor. Only a plain dictionary of weights is read."
                );
            int size = tensor.Storage.Type.BlockBytes();
            _weights.Add(
                name,
                new WeightEntry(
                    tensor.Storage.Type,
                    tensor.Shape,
                    places[tensor.Storage] + (tensor.First * size),
                    WeightEntry.CountOf(tensor.Shape) * size
                )
            );
        }
    }

    public override IReadOnlyDictionary<string, WeightEntry> Weights => _weights;

    private static (Dictionary<string, object?> State, Dictionary<TorchStorage, long> Places) ReadZip(
        MappedFile file,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        const string pickleName = "/data.pkl";
        ZipIndex index = new(file, limits, cancellationToken);
        string[] pickles = [.. index.Names.Where(name => name.EndsWith(pickleName, StringComparison.Ordinal))];
        if (pickles.Length != 1)
            throw PickleReader.Damaged($"its archive has {pickles.Length} entries {pickleName}, and one is needed");
        // The folder at the top of the archive has the name that the file had when it was written.
        string root = pickles[0][..^pickleName.Length];
        string order = root + "/byteorder";
        if (index.Names.Contains(order) && index.Find(order) is var note && !IsLittle(file, note.Offset, note.Length))
            throw new UnsupportedFormatException("The PyTorch model was not written in little-endian order, which is not read.");

        (long at, long length) = index.Find(pickles[0]);
        if (length > Math.Min(limits.MaxHeaderBytes, int.MaxValue))
            throw new InferenceLimitExceededException(
                $"The pickle of the PyTorch model has {length} bytes, and {limits.MaxHeaderBytes} are allowed."
            );
        PickleReader reader = new(file.Slice(at, (int)length), isLimited: false, cancellationToken);
        Dictionary<string, object?> state = AsState(reader.Read());
        if (reader.Position != length)
            throw PickleReader.Damaged("bytes are left over after its pickle");
        RequireCount(reader.Storages.Count, limits);

        Dictionary<TorchStorage, long> places = [];
        foreach (TorchStorage storage in reader.Storages.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (long offset, long bytes) = index.Find($"{root}/data/{storage.Key}");
            if (bytes != storage.Count * storage.Type.BlockBytes())
                throw PickleReader.Damaged(
                    $"the storage {FileCursor.Quote(storage.Key)} has {bytes} bytes, which is not {storage.Count} numbers"
                );
            places.Add(storage, offset);
        }

        return (state, places);
    }

    private static bool IsLittle(MappedFile file, long offset, long length) =>
        length == 6 && file.Slice(offset, 6).SequenceEqual("little"u8);

    // Five pickles: a magic number, the version, notes on the system, the weights and the keys of the storages. Then each
    // storage follows in the order of the keys, its numbers behind their count.
    private static (Dictionary<string, object?> State, Dictionary<TorchStorage, long> Places) ReadLegacy(
        MappedFile file,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        long header = Math.Min(file.Length, Math.Min(limits.MaxHeaderBytes, int.MaxValue));
        PickleReader reader = new(file.Slice(0, (int)header), header < file.Length, cancellationToken);
        if (header == 0 || file.Slice(0, 1)[0] != 0x80 || reader.Read() is not BigInteger magic || magic != LegacyMagic)
            throw new MalformedFileException("The file is no PyTorch model: it does not begin as one.");
        if (reader.Read() is not LegacyVersion)
            throw new UnsupportedFormatException(
                $"The PyTorch model has another version of the older container than {LegacyVersion}, which is the only one read."
            );
        if (reader.Read() is not Dictionary<string, object?> system || system.GetValueOrDefault("little_endian") is not true)
            throw new UnsupportedFormatException("The PyTorch model was not written in little-endian order, which is not read.");
        Dictionary<string, object?> state = AsState(reader.Read());
        if (reader.Read() is not List<object?> keys)
            throw PickleReader.Damaged("it has no list of its storages");
        RequireCount(keys.Count, limits);

        Dictionary<TorchStorage, long> places = [];
        FileCursor cursor = new(file, reader.Position, Kind, limits.MaxHeaderBytes);
        foreach (object? key in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (key is not string name || !reader.Storages.TryGetValue(name, out TorchStorage? storage))
                throw cursor.Damaged("its list has a storage that no weight names");
            string what = $"the storage {FileCursor.Quote(name)}";
            ulong count = cursor.ReadUInt64(what);
            if (count != (ulong)storage.Count)
                throw cursor.Damaged($"{what} has {count} numbers, and {storage.Count} are expected");
            if (!places.TryAdd(storage, cursor.Position))
                throw cursor.Damaged($"{what} is there twice");
            cursor.Skip(storage.Count * storage.Type.BlockBytes(), what);
        }

        if (places.Count != reader.Storages.Count)
            throw cursor.Damaged($"it has {places.Count} storages, and its weights name {reader.Storages.Count}");
        if (cursor.Left != 0)
            throw cursor.Damaged($"{cursor.Left} bytes are left over at its end");
        return (state, places);
    }

    private static Dictionary<string, object?> AsState(object? value) =>
        value as Dictionary<string, object?>
        ?? throw new UnsupportedFormatException("The PyTorch model holds no dictionary of weights, which is the only form read.");

    private static void RequireCount(int count, InferenceLimits limits)
    {
        if (count > limits.MaxTensors)
            throw new InferenceLimitExceededException(
                $"The PyTorch model has {count} weights, and {limits.MaxTensors} are allowed."
            );
    }
}
