using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Files;

/// <summary>Raw numbers of a PyTorch file, which several tensors may share.</summary>
internal sealed record TorchStorage(string Key, TensorType Type, long Count);

/// <summary>A tensor whose rows lie one after the other in its storage.</summary>
/// <param name="Storage">Where its numbers are.</param>
/// <param name="First">The index of its first number.</param>
/// <param name="Shape">Its dimensions.</param>
internal sealed record TorchTensor(TorchStorage Storage, long First, int[] Shape);

/// <summary>
/// Reads the pickles in which PyTorch describes weights. A pickle is a program, and here nothing of it is run: the only names it
/// may use are those of an ordered dictionary, a tensor and two kinds of storage, which become plain values. Everything else is
/// refused.
/// </summary>
/// <remarks>
/// The values are null, <see cref="bool"/>, <see cref="long"/>, <see cref="BigInteger"/>, <see cref="string"/>, an array for a
/// tuple, <see cref="List{T}"/>, <see cref="Dictionary{TKey,TValue}"/>, <see cref="TorchStorage"/> and <see cref="TorchTensor"/>.
/// A list may hold itself, so no code may walk through values without an end.
/// </remarks>
/// <param name="data">The pickles, which follow one another.</param>
/// <param name="isLimited">Whether the file goes on where the data ends, because no longer header is allowed.</param>
/// <param name="cancellationToken">Ends the reading.</param>
internal ref struct PickleReader(ReadOnlySpan<byte> data, bool isLimited, CancellationToken cancellationToken)
{
    /// <summary>The most operations of all pickles together.</summary>
    internal const int MaxOperations = 1_000_000;

    /// <summary>The most values that may wait on the stack.</summary>
    internal const int MaxStacked = 65_536;

    /// <summary>The longest text, in bytes. All of them are names, and long ones would make a dictionary slow.</summary>
    internal const int MaxTextBytes = 4_096;

    private const byte Protocol = 2;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ReadOnlySpan<byte> _data = data;
    private readonly List<object?> _stack = [];
    private readonly List<int> _marks = [];
    private readonly Dictionary<uint, object?> _memo = [];
    private readonly Dictionary<string, TorchStorage> _storages = new(StringComparer.Ordinal);
    private int _operations;

    private enum Operation : byte
    {
        Mark = (byte)'(',
        Stop = (byte)'.',
        BinInt = (byte)'J',
        BinInt1 = (byte)'K',
        BinInt2 = (byte)'M',
        None = (byte)'N',
        BinPersistentId = (byte)'Q',
        Reduce = (byte)'R',
        BinUnicode = (byte)'X',
        Append = (byte)'a',
        Build = (byte)'b',
        Global = (byte)'c',
        Appends = (byte)'e',
        BinGet = (byte)'h',
        LongBinGet = (byte)'j',
        BinPut = (byte)'q',
        LongBinPut = (byte)'r',
        SetItem = (byte)'s',
        Tuple = (byte)'t',
        SetItems = (byte)'u',
        EmptyList = (byte)']',
        EmptyDictionary = (byte)'}',
        EmptyTuple = (byte)')',
        Protocol = 0x80,
        Tuple1 = 0x85,
        Tuple2 = 0x86,
        Tuple3 = 0x87,
        NewTrue = 0x88,
        NewFalse = 0x89,
        Long1 = 0x8A,
    }

    private enum Global
    {
        OrderedDictionary,
        RebuildTensor,
        FloatStorage,
        HalfStorage,
    }

    /// <summary>The bytes that were read so far.</summary>
    internal int Position { get; private set; }

    /// <summary>Every storage that a pickle named so far, by its key.</summary>
    internal readonly IReadOnlyDictionary<string, TorchStorage> Storages => _storages;

    /// <summary>Reads the next pickle.</summary>
    internal object? Read()
    {
        _stack.Clear();
        _marks.Clear();
        _memo.Clear();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++_operations > MaxOperations)
                throw new InferenceLimitExceededException(
                    $"The PyTorch model has more than {MaxOperations} pickle operations, which is the most allowed."
                );
            byte code = Take(1)[0];
            if ((Operation)code == Operation.Stop)
            {
                object? result = Pop();
                return _stack.Count == 0 && _marks.Count == 0 ? result : throw Damaged("a pickle ends with more than one value");
            }

            Run((Operation)code);
        }
    }

    internal static MalformedFileException Damaged(string why, Exception? inner = null) =>
        new($"The PyTorch model is damaged: {why}.", inner);

    private void Run(Operation operation)
    {
        switch (operation)
        {
            case Operation.Protocol:
                byte protocol = Take(1)[0];
                if (protocol != Protocol)
                    throw new UnsupportedFormatException(
                        $"The PyTorch model uses pickle protocol {protocol}, and only {Protocol} is read."
                    );
                break;
            case Operation.Mark:
                RequireRoom();
                _marks.Add(_stack.Count);
                break;
            case Operation.None:
                Push(null);
                break;
            case Operation.NewTrue:
                Push(true);
                break;
            case Operation.NewFalse:
                Push(false);
                break;
            case Operation.BinInt:
                Push((long)BinaryPrimitives.ReadInt32LittleEndian(Take(sizeof(int))));
                break;
            case Operation.BinInt1:
                Push((long)Take(1)[0]);
                break;
            case Operation.BinInt2:
                Push((long)BinaryPrimitives.ReadUInt16LittleEndian(Take(sizeof(ushort))));
                break;
            case Operation.Long1:
                BigInteger number = new(Take(Take(1)[0]));
                Push(number >= long.MinValue && number <= long.MaxValue ? (long)number : number);
                break;
            case Operation.BinUnicode:
                Push(ReadText());
                break;
            case Operation.Global:
                Push(ReadGlobal());
                break;
            case Operation.BinPersistentId:
                Push(ReadStorage(Pop()));
                break;
            case Operation.Reduce:
                object? arguments = Pop();
                Push(Call(Pop(), arguments));
                break;
            case Operation.Build:
                // PyTorch hangs the versions of the layers on its dictionary, which say nothing about the weights.
                if (Pop() is not Dictionary<string, object?> || Peek() is not Dictionary<string, object?>)
                    throw Refused("sets the state of an object");
                break;
            case Operation.EmptyDictionary:
                Push(new Dictionary<string, object?>(StringComparer.Ordinal));
                break;
            case Operation.SetItem:
                object? value = Pop(),
                    key = Pop();
                Set(key, value);
                break;
            case Operation.SetItems:
                object?[] pairs = PopToMark();
                if (pairs.Length % 2 != 0)
                    throw Damaged("a pickle has a key without a value");
                for (int i = 0; i < pairs.Length; i += 2)
                    Set(pairs[i], pairs[i + 1]);
                break;
            case Operation.EmptyList:
                Push(new List<object?>());
                break;
            case Operation.Append:
                object? item = Pop();
                TopList().Add(item);
                break;
            case Operation.Appends:
                object?[] items = PopToMark();
                TopList().AddRange(items);
                break;
            case Operation.EmptyTuple:
                Push(Array.Empty<object?>());
                break;
            case Operation.Tuple1:
                Push(new[] { Pop() });
                break;
            case Operation.Tuple2:
                object? second = Pop();
                Push(new[] { Pop(), second });
                break;
            case Operation.Tuple3:
                object? third = Pop(),
                    middle = Pop();
                Push(new[] { Pop(), middle, third });
                break;
            case Operation.Tuple:
                Push(PopToMark());
                break;
            case Operation.BinPut:
                _memo[Take(1)[0]] = Peek();
                break;
            case Operation.LongBinPut:
                _memo[BinaryPrimitives.ReadUInt32LittleEndian(Take(sizeof(uint)))] = Peek();
                break;
            case Operation.BinGet:
                PushRemembered(Take(1)[0]);
                break;
            case Operation.LongBinGet:
                PushRemembered(BinaryPrimitives.ReadUInt32LittleEndian(Take(sizeof(uint))));
                break;
            default:
                throw Refused($"has the operation 0x{(byte)operation:X2}");
        }
    }

    private static UnsupportedFormatException Refused(string what) =>
        new($"The pickle of the PyTorch model {what}. That is not needed for weights, and it is refused.");

    private readonly FileFormatException Cut() =>
        isLimited
            ? new InferenceLimitExceededException(
                $"The pickles of the PyTorch model are longer than the {_data.Length} bytes allowed."
            )
            : Damaged("a pickle goes over the end of its data");

    private ReadOnlySpan<byte> Take(uint length)
    {
        if (length > (uint)(_data.Length - Position))
            throw Cut();
        ReadOnlySpan<byte> taken = _data.Slice(Position, (int)length);
        Position += (int)length;
        return taken;
    }

    private string ReadText()
    {
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(Take(sizeof(uint)));
        if (length > MaxTextBytes)
            throw Damaged($"a name of {length} bytes is longer than the {MaxTextBytes} allowed");
        try
        {
            return Utf8.GetString(Take(length));
        }
        catch (DecoderFallbackException e)
        {
            throw Damaged("a name is not UTF-8", e);
        }
    }

    private Global ReadGlobal()
    {
        ReadOnlySpan<byte> module = ReadLine(),
            name = ReadLine();
        if (module.SequenceEqual("collections"u8) && name.SequenceEqual("OrderedDict"u8))
            return Global.OrderedDictionary;
        if (module.SequenceEqual("torch._utils"u8) && name.SequenceEqual("_rebuild_tensor_v2"u8))
            return Global.RebuildTensor;
        if (module.SequenceEqual("torch"u8) && name.SequenceEqual("FloatStorage"u8))
            return Global.FloatStorage;
        if (module.SequenceEqual("torch"u8) && name.SequenceEqual("HalfStorage"u8))
            return Global.HalfStorage;
        throw Refused($"names {FileCursor.Quote(Encoding.UTF8.GetString(module) + "." + Encoding.UTF8.GetString(name))}");
    }

    private ReadOnlySpan<byte> ReadLine()
    {
        ReadOnlySpan<byte> left = _data[Position..];
        int length = left[..Math.Min(left.Length, MaxTextBytes)].IndexOf((byte)'\n');
        if (length < 0)
            throw left.Length > MaxTextBytes ? Damaged("a pickle names something without an end") : Cut();
        Position += length + 1;
        return left[..length];
    }

    // ('storage', type, key, device, count), and in the older container a sixth value for a view of another storage.
    private readonly TorchStorage ReadStorage(object? id)
    {
        if (
            id is not object?[] { Length: 5 or 6 } parts
            || parts is not ["storage", Global kind, string key, string, long count, ..]
        )
            throw Damaged("a storage is not described as PyTorch does it");
        if (parts.Length == 6 && parts[5] is not null)
            throw Refused("has a storage that is a view of another one");
        TensorType type = kind switch
        {
            Global.FloatStorage => TensorType.F32,
            Global.HalfStorage => TensorType.F16,
            _ => throw Damaged("a storage has no type of numbers"),
        };
        if (count is < 0 or > long.MaxValue / sizeof(double))
            throw Damaged($"the storage {FileCursor.Quote(key)} says that it has {count} numbers");
        TorchStorage storage = new(key, type, count);
        if (_storages.TryGetValue(key, out TorchStorage? known))
            return known == storage ? known : throw Damaged($"the storage {FileCursor.Quote(key)} is described in two ways");
        _storages.Add(key, storage);
        return storage;
    }

    private static object Call(object? function, object? arguments)
    {
        if (function is Global.OrderedDictionary && arguments is object?[] { Length: 0 })
            return new Dictionary<string, object?>(StringComparer.Ordinal);
        if (function is Global.RebuildTensor && arguments is object?[] parts)
            return MakeTensor(parts);
        throw Refused("calls something in an unknown way");
    }

    // (storage, first number, size, stride, requires_grad, backward hooks)
    private static TorchTensor MakeTensor(object?[] parts)
    {
        if (
            parts
            is not [
                TorchStorage storage,
                long first,
                object?[] size,
                object?[] stride,
                bool,
                Dictionary<string, object?> { Count: 0 },
            ]
        )
            throw Refused("describes a tensor in an unknown way");
        if (size.Length > WeightEntry.MaxRank || size.Length != stride.Length)
            throw Damaged($"a tensor has {size.Length} dimensions and {stride.Length} strides");
        int[] shape = new int[size.Length];
        for (int i = 0; i < shape.Length; i++)
            shape[i] = size[i] is long and >= 0 and <= int.MaxValue and var dimension
                ? (int)dimension
                : throw Damaged("a tensor has an impossible size");
        long count = WeightEntry.CountOf(shape);
        if (first < 0 || count < 0 || first > storage.Count || count > storage.Count - first)
            throw Damaged($"a tensor goes over the end of the storage {FileCursor.Quote(storage.Key)}");

        long expected = 1;
        for (int i = shape.Length - 1; i >= 0 && count != 0; i--)
        {
            // The stride of a dimension of one says nothing.
            if (shape[i] != 1 && !(stride[i] is long step && step == expected))
                throw new UnsupportedFormatException(
                    $"The PyTorch model has a tensor of [{string.Join(", ", shape)}] whose rows do not lie one after the other."
                );
            expected *= shape[i];
        }

        return new TorchTensor(storage, first, shape);
    }

    private readonly void Set(object? key, object? value)
    {
        if (Peek() is not Dictionary<string, object?> dictionary || key is not string name)
            throw Damaged("a pickle puts a value into something that is no dictionary of names");
        if (!dictionary.TryAdd(name, value))
            throw Damaged($"the name {FileCursor.Quote(name)} is there twice");
    }

    private readonly List<object?> TopList() =>
        Peek() as List<object?> ?? throw Damaged("a pickle adds a value to something that is no list");

    private readonly void RequireRoom()
    {
        if (_stack.Count + _marks.Count >= MaxStacked)
            throw new InferenceLimitExceededException(
                $"The PyTorch model has more than {MaxStacked} values on the stack of its pickle, which is the most allowed."
            );
    }

    private readonly void Push(object? value)
    {
        RequireRoom();
        _stack.Add(value);
    }

    private readonly void PushRemembered(uint index) =>
        Push(
            _memo.TryGetValue(index, out object? value)
                ? value
                : throw Damaged($"a pickle asks for value {index}, which it did not keep")
        );

    private readonly object? Peek() =>
        _stack.Count > (_marks.Count == 0 ? 0 : _marks[^1])
            ? _stack[^1]
            : throw Damaged("a pickle takes a value that is not there");

    private readonly object? Pop()
    {
        object? value = Peek();
        _stack.RemoveAt(_stack.Count - 1);
        return value;
    }

    private readonly object?[] PopToMark()
    {
        if (_marks.Count == 0)
            throw Damaged("a pickle ends a list that it did not begin");
        int start = _marks[^1];
        _marks.RemoveAt(_marks.Count - 1);
        object?[] values = new object?[_stack.Count - start];
        _stack.CopyTo(start, values, 0, values.Length);
        _stack.RemoveRange(start, values.Length);
        return values;
    }
}
