// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/fvar.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Variations;

// The axes of a variable font and the locations it names.
internal sealed class FvarTable
{
    private const int AxisBytes = 20;
    private const int InstanceHeaderBytes = 4;
    private const int HiddenAxis = 0x0001;
    private const int NoName = 0xFFFF;

    // What one axis, one instance and one value of an instance take in memory, roughly.
    private const int AxisCost = 96;
    private const int InstanceCost = 96;
    private const int ValueCost = 16;

    private const string Structure = "fvar table";

    private FvarTable(FontAxis[] axes, FontNamedInstance[] instances)
    {
        Axes = Array.AsReadOnly(axes);
        Instances = Array.AsReadOnly(instances);
    }

    // Never empty: a font that declares no axis is not a variable one.
    public IReadOnlyList<FontAxis> Axes { get; }

    public IReadOnlyList<FontNamedInstance> Instances { get; }

    // Null for a table without axes, with which OpenType has the font read as one that does not vary.
    public static FvarTable? Parse(ReadOnlyMemory<byte> data, LoadContext context)
    {
        var header = new FontReader(data.Span, Structure);
        uint version = header.ReadUInt32();
        if (version != 0x00010000)
        {
            throw new MalformedFileException($"The fvar table has the version 0x{version:X8}.");
        }

        int axesStart = header.ReadUInt16();
        header.Skip(2);
        int axisCount = header.ReadUInt16();
        int axisSize = header.ReadUInt16();
        int instanceCount = header.ReadUInt16();
        int instanceSize = header.ReadUInt16();
        if (axisCount == 0)
        {
            return null;
        }

        int valueBytes = 4 * axisCount;
        if (axisSize < AxisBytes || (instanceCount > 0 && instanceSize < InstanceHeaderBytes + valueBytes))
        {
            throw new MalformedFileException(
                $"The fvar table declares {axisSize} bytes per axis and {instanceSize} per instance of {axisCount} axes."
            );
        }

        long needed = axesStart + ((long)axisCount * axisSize) + ((long)instanceCount * instanceSize);
        if (needed > data.Length)
        {
            throw new MalformedFileException($"The fvar table has {data.Length} bytes; its axes and instances need {needed}.");
        }

        long cost = ((long)axisCount * AxisCost) + (instanceCount * (InstanceCost + ((long)axisCount * ValueCost)));
        context.Charge(cost, Structure);
        AllocationHook.Report(cost);
        var axes = new FontAxis[axisCount];
        for (int i = 0; i < axes.Length; i++)
        {
            axes[i] = ReadAxis(data.Span.Slice(axesStart + (i * axisSize), axisSize));
        }

        int instancesStart = axesStart + (axisCount * axisSize);
        var instances = new FontNamedInstance[instanceCount];
        for (int i = 0; i < instances.Length; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            instances[i] = ReadInstance(data.Span.Slice(instancesStart + (i * instanceSize), instanceSize), axes);
        }

        return new FvarTable(axes, instances);
    }

    // Where the settings lie on each axis, from -1 at its minimum over 0 at its default to 1 at its maximum. Of two
    // settings of one axis the last counts, and one of an axis the font does not have is passed over.
    public float[] Normalize(ReadOnlySpan<FontVariation> settings)
    {
        float[] location = AllocationHook.Allocate<float>(Axes.Count);
        var values = new Dictionary<string, float>(settings.Length, StringComparer.Ordinal);
        foreach (FontVariation setting in settings)
        {
            // A default setting has no tag.
            values[setting.Tag ?? ""] = setting.Value;
        }

        for (int i = 0; i < location.Length; i++)
        {
            if (values.TryGetValue(Axes[i].Tag, out float value))
            {
                location[i] = Normalize(Axes[i], value);
            }
        }

        return location;
    }

    private static float Normalize(FontAxis axis, float value)
    {
        value = Math.Clamp(value, axis.Minimum, axis.Maximum);
        return value < axis.Default ? (value - axis.Default) / (axis.Default - axis.Minimum)
            : value > axis.Default ? (value - axis.Default) / (axis.Maximum - axis.Default)
            : 0;
    }

    private static FontAxis ReadAxis(ReadOnlySpan<byte> data)
    {
        var reader = new FontReader(data, Structure);
        uint tag = reader.ReadUInt32();
        float minimum = ReadFixed(ref reader);
        float start = ReadFixed(ref reader);
        float maximum = ReadFixed(ref reader);
        int flags = reader.ReadUInt16();
        return new FontAxis
        {
            Tag = SfntTag.ToText(tag),
            Minimum = Math.Min(minimum, start),
            Default = start,
            Maximum = Math.Max(maximum, start),
            IsHidden = (flags & HiddenAxis) != 0,
            NameId = reader.ReadUInt16(),
        };
    }

    private static FontNamedInstance ReadInstance(ReadOnlySpan<byte> data, FontAxis[] axes)
    {
        var reader = new FontReader(data, Structure);
        int name = reader.ReadUInt16();
        reader.Skip(2);
        var values = new FontVariation[axes.Length];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = new FontVariation(axes[i].Tag, ReadFixed(ref reader));
        }

        int postScriptName = reader.Remaining >= 2 ? reader.ReadUInt16() : NoName;
        return new FontNamedInstance
        {
            SubfamilyNameId = name,
            PostScriptNameId = postScriptName == NoName ? null : postScriptName,
            Variations = Array.AsReadOnly(values),
        };
    }

    // A signed number with 16 fraction bits.
    private static float ReadFixed(ref FontReader reader) => reader.ReadInt32() / 65_536f;
}
