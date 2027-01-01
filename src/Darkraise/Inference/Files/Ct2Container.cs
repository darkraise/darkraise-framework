using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>Reads the <c>model.bin</c> of CTranslate2 for a model with an encoder and a decoder.</summary>
internal sealed class Ct2Container : MappedContainer
{
    private const uint BinaryVersion = 6;
    private const string Specification = "TransformerSpec";
    private const uint Revision = 7;
    private const string ScaleSuffix = "_scale";
    private const string ZeroSuffix = "_zero";

    // A name of one letter with its length and its zero, a rank, a type and a byte count.
    private const int SmallestVariable = 10;

    // Two names of one letter.
    private const int SmallestAlias = 8;

    private readonly Dictionary<string, WeightEntry> _weights = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _attributes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    internal Ct2Container(MappedFile file, InferenceLimits limits, CancellationToken cancellationToken)
        : base(file, limits)
    {
        FileCursor cursor = new(file, 0, "CTranslate2 model", limits.MaxHeaderBytes);
        ReadVersions(cursor);
        Dictionary<string, Variable> variables = ReadVariables(cursor, limits, cancellationToken);
        foreach ((string name, Variable variable) in variables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Add(file, cursor, variables, name, variable);
        }

        ReadAliases(cursor, variables, limits, cancellationToken);
        if (cursor.Left != 0)
            throw cursor.Damaged($"{cursor.Left} bytes are left over at its end");
    }

    /// <summary>The weights. An alias has the entry of its target.</summary>
    public override IReadOnlyDictionary<string, WeightEntry> Weights => _weights;

    /// <summary>The settings of the network, such as <c>encoder/num_heads</c>.</summary>
    internal IReadOnlyDictionary<string, double> Attributes => _attributes;

    /// <summary>The names of the settings that are stored as 8-bit numbers, as those are that are true or false.</summary>
    internal IReadOnlySet<string> Flags => _flags;

    private static void ReadVersions(FileCursor cursor)
    {
        uint version = cursor.ReadUInt32("the version");
        if (version != BinaryVersion)
            throw new UnsupportedFormatException(
                $"The model.bin has the binary version {version} of CTranslate2, and only {BinaryVersion} is read."
            );
        string specification = ReadName(cursor, "the specification");
        if (specification != Specification)
            throw new UnsupportedFormatException(
                $"The CTranslate2 model is a {FileCursor.Quote(specification)}, and only '{Specification}' is read."
            );
        uint revision = cursor.ReadUInt32("the revision");
        if (revision != Revision)
            throw new UnsupportedFormatException(
                $"The CTranslate2 model has revision {revision} of {Specification}, and only {Revision} is read."
            );
    }

    private static Dictionary<string, Variable> ReadVariables(
        FileCursor cursor,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        uint count = ReadCount(cursor, limits, SmallestVariable, "variables");
        Dictionary<string, Variable> variables = new((int)count, StringComparer.Ordinal);
        for (uint i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = ReadName(cursor, "the name of a variable");
            if (!variables.TryAdd(name, ReadVariable(cursor, name)))
                throw cursor.Damaged($"the variable {FileCursor.Quote(name)} is there twice");
        }

        return variables;
    }

    private static Variable ReadVariable(FileCursor cursor, string name)
    {
        string what = $"the variable {FileCursor.Quote(name)}";
        int rank = cursor.ReadByte(what);
        if (rank > WeightEntry.MaxRank)
            throw cursor.Damaged($"{what} has {rank} dimensions");
        int[] shape = new int[rank];
        for (int i = 0; i < rank; i++)
        {
            uint dimension = cursor.ReadUInt32(what);
            shape[i] = dimension is not 0 and <= int.MaxValue
                ? (int)dimension
                : throw cursor.Damaged($"{what} has a dimension of {dimension}");
        }

        byte number = cursor.ReadByte(what);
        Ct2Type type = (Ct2Type)number;
        int size = type switch
        {
            Ct2Type.F32 or Ct2Type.I32 => 4,
            Ct2Type.I16 or Ct2Type.F16 or Ct2Type.BF16 => 2,
            Ct2Type.I8 => 1,
            _ => throw new UnsupportedFormatException($"In the CTranslate2 model {what} has the unknown type {number}."),
        };
        uint bytes = cursor.ReadUInt32(what);
        long count = WeightEntry.CountOf(shape);
        if (count < 0 || count * size != bytes)
            throw cursor.Damaged(
                $"{what} says that it has {bytes} bytes, which is not what {type} [{string.Join(", ", shape)}] has"
            );
        long offset = cursor.Position;
        cursor.Skip(bytes, what);
        return new Variable(type, shape, offset, bytes);
    }

    private void Add(MappedFile file, FileCursor cursor, Dictionary<string, Variable> variables, string name, Variable variable)
    {
        if (name.EndsWith(ZeroSuffix, StringComparison.Ordinal))
            throw new UnsupportedFormatException(
                $"The CTranslate2 model has weights with a zero point ({FileCursor.Quote(name)}), which are not read."
            );
        if (variable.Shape.Length == 0)
        {
            _attributes.Add(name, ReadNumber(file, variable));
            if (variable.Type == Ct2Type.I8)
                _flags.Add(name);
            return;
        }

        // The scales of a weight are read with it.
        if (
            name.EndsWith(ScaleSuffix, StringComparison.Ordinal)
            && variables.TryGetValue(name[..^ScaleSuffix.Length], out Variable? owner)
            && owner is { Type: Ct2Type.I8, Shape.Length: > 0 }
        )
            return;

        switch (variable.Type)
        {
            case Ct2Type.F32:
                _weights.Add(name, variable.ToEntry(TensorType.F32));
                break;
            case Ct2Type.F16:
                _weights.Add(name, variable.ToEntry(TensorType.F16));
                break;
            case Ct2Type.BF16:
                _weights.Add(name, variable.ToEntry(TensorType.BF16));
                break;
            case Ct2Type.I8:
                _weights.Add(name, variable.ToEntry(TensorType.I8Row, FindScales(file, cursor, variables, name, variable)));
                break;
            default:
                throw new UnsupportedFormatException(
                    $"The CTranslate2 model has {variable.Type} weights ({FileCursor.Quote(name)}), which are not read."
                );
        }
    }

    private static WeightEntry FindScales(
        MappedFile file,
        FileCursor cursor,
        Dictionary<string, Variable> variables,
        string name,
        Variable weight
    )
    {
        if (
            !variables.TryGetValue(name + ScaleSuffix, out Variable? scales)
            || scales.Type != Ct2Type.F32
            || scales.Shape is not [int rows]
            || rows != weight.Shape[0]
        )
            throw cursor.Damaged($"the weight {FileCursor.Quote(name)} has not one scale for each of its {weight.Shape[0]} rows");
        for (int row = 0; row < rows; row++)
        {
            float scale = BinaryPrimitives.ReadSingleLittleEndian(
                file.Slice(scales.Offset + (row * (long)sizeof(float)), sizeof(float))
            );
            if (!float.IsFinite(scale) || scale <= 0)
                throw cursor.Damaged($"the weight {FileCursor.Quote(name)} has a scale that is not above zero");
        }

        return scales.ToEntry(TensorType.F32);
    }

    private static double ReadNumber(MappedFile file, Variable variable)
    {
        ReadOnlySpan<byte> bytes = file.Slice(variable.Offset, (int)variable.Length);
        return variable.Type switch
        {
            Ct2Type.F32 => BinaryPrimitives.ReadSingleLittleEndian(bytes),
            Ct2Type.F16 => (double)BinaryPrimitives.ReadHalfLittleEndian(bytes),
            Ct2Type.BF16 => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadUInt16LittleEndian(bytes) << 16),
            Ct2Type.I32 => BinaryPrimitives.ReadInt32LittleEndian(bytes),
            Ct2Type.I16 => BinaryPrimitives.ReadInt16LittleEndian(bytes),
            _ => (sbyte)bytes[0],
        };
    }

    private void ReadAliases(
        FileCursor cursor,
        Dictionary<string, Variable> variables,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        uint count = ReadCount(cursor, limits, SmallestAlias, "aliases");
        Dictionary<string, string> scales = new(StringComparer.Ordinal);
        for (uint i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string alias = ReadName(cursor, "an alias"),
                target = ReadName(cursor, "the target of an alias");
            if (
                variables.ContainsKey(alias)
                || _weights.ContainsKey(alias)
                || _attributes.ContainsKey(alias)
                || scales.ContainsKey(alias)
            )
                throw cursor.Damaged($"the name {FileCursor.Quote(alias)} is there twice");
            if (_weights.TryGetValue(target, out WeightEntry? weight))
                _weights.Add(alias, weight);
            else if (_attributes.TryGetValue(target, out double attribute))
            {
                _attributes.Add(alias, attribute);
                if (_flags.Contains(target))
                    _flags.Add(alias);
            }
            else if (
                alias.EndsWith(ScaleSuffix, StringComparison.Ordinal) && target.EndsWith(ScaleSuffix, StringComparison.Ordinal)
            )
                scales.Add(alias, target);
            else
                throw NotThere(alias, target);
        }

        // A weight has its scales already, so such an alias is only held against them. The weights' own aliases may follow it.
        foreach ((string alias, string target) in scales)
        {
            if (ScalesOf(target) is not { } shared)
                throw NotThere(alias, target);
            if (!ReferenceEquals(ScalesOf(alias), shared))
                throw cursor.Damaged(
                    $"{FileCursor.Quote(alias)} is an alias of {FileCursor.Quote(target)}, which are not the scales of its weight"
                );
        }

        WeightEntry? ScalesOf(string name) => _weights.GetValueOrDefault(name[..^ScaleSuffix.Length])?.Scales;

        MalformedFileException NotThere(string alias, string target) =>
            cursor.Damaged($"{FileCursor.Quote(alias)} is an alias of {FileCursor.Quote(target)}, which is not there");
    }

    private static uint ReadCount(FileCursor cursor, InferenceLimits limits, int smallest, string what)
    {
        uint count = cursor.ReadUInt32($"the number of {what}");
        if (count > cursor.Left / smallest)
            throw cursor.Damaged($"it says that it has {count} {what}, and {cursor.Left} bytes are left");
        if (count > limits.MaxTensors)
            throw new InferenceLimitExceededException(
                $"The CTranslate2 model has {count} {what}, and {limits.MaxTensors} are allowed."
            );
        return count;
    }

    private static string ReadName(FileCursor cursor, string what)
    {
        int length = cursor.ReadUInt16(what);
        ReadOnlySpan<byte> bytes = cursor.Read(length, what);
        if (length < 2 || bytes[^1] != 0)
            throw cursor.Damaged($"{what} is empty or has no zero at its end");
        return cursor.Text(bytes[..^1], what);
    }

    private enum Ct2Type : byte
    {
        F32 = 0,
        I8 = 1,
        I16 = 2,
        I32 = 3,
        F16 = 4,
        BF16 = 5,
    }

    private sealed record Variable(Ct2Type Type, int[] Shape, long Offset, long Length)
    {
        internal WeightEntry ToEntry(TensorType type, WeightEntry? scales = null) => new(type, Shape, Offset, Length, scales);
    }
}
