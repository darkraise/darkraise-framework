using Darkraise.Imaging;

namespace Darkraise.Models.Fbx;

/// <summary>
/// One record of a binary FBX file: a name, typed properties and child records. A property is a <see cref="short"/>,
/// <see cref="bool"/>, <see cref="int"/>, <see cref="float"/>, <see cref="double"/>, <see cref="long"/>,
/// <see cref="string"/>, a <see cref="byte"/> array (raw data) or an array of <see cref="float"/>, <see cref="double"/>,
/// <see cref="long"/>, <see cref="int"/> or <see cref="bool"/>.
/// </summary>
internal sealed class FbxNode(string name, object[] properties, FbxNode[] children)
{
    public string Name { get; } = name;

    public object[] Properties { get; } = properties;

    public FbxNode[] Children { get; } = children;

    public FbxNode? Child(string name)
    {
        foreach (FbxNode child in Children)
        {
            if (child.Name == name)
                return child;
        }

        return null;
    }

    public IEnumerable<FbxNode> ChildrenNamed(string name) => Children.Where(child => child.Name == name);

    public bool Has(int index) => index < Properties.Length;

    public string Text(int index) =>
        Property(index) switch
        {
            string text => text,
            byte[] raw => System.Text.Encoding.UTF8.GetString(raw),
            var other => throw Malformed($"property {index} of '{Name}' is a {Kind(other)}, not a string"),
        };

    public long Long(int index) =>
        Property(index) switch
        {
            long value => value,
            int value => value,
            short value => value,
            bool value => value ? 1 : 0,
            double value when double.IsFinite(value) => (long)value,
            float value when float.IsFinite(value) => (long)value,
            var other => throw Malformed($"property {index} of '{Name}' is a {Kind(other)}, not an integer"),
        };

    public double Number(int index) =>
        Property(index) switch
        {
            double value => value,
            float value => value,
            long value => value,
            int value => value,
            short value => value,
            bool value => value ? 1 : 0,
            var other => throw Malformed($"property {index} of '{Name}' is a {Kind(other)}, not a number"),
        };

    /// <summary>The array property at <paramref name="index"/> as doubles, whatever its element type.</summary>
    public double[] Doubles(int index) =>
        Property(index) switch
        {
            double[] values => values,
            float[] values => [.. values.Select(value => (double)value)],
            int[] values => [.. values.Select(value => (double)value)],
            long[] values => [.. values.Select(value => (double)value)],
            var other => throw Malformed($"property {index} of '{Name}' is a {Kind(other)}, not a number array"),
        };

    /// <summary>The array property at <paramref name="index"/> as integers; a long outside the int range is malformed.</summary>
    public int[] Ints(int index) =>
        Property(index) switch
        {
            int[] values => values,
            long[] values =>
            [
                .. values.Select(value =>
                    value is >= int.MinValue and <= int.MaxValue
                        ? (int)value
                        : throw Malformed($"'{Name}' holds the index {value}")
                ),
            ],
            var other => throw Malformed($"property {index} of '{Name}' is a {Kind(other)}, not an integer array"),
        };

    public long[] Longs(int index) =>
        Property(index) switch
        {
            long[] values => values,
            int[] values => [.. values.Select(value => (long)value)],
            var other => throw Malformed($"property {index} of '{Name}' is a {Kind(other)}, not an integer array"),
        };

    /// <summary>The array of the child record <paramref name="name"/>, as doubles, or null when there is none.</summary>
    public double[]? ChildDoubles(string name) => Child(name) is { Properties.Length: > 0 } child ? child.Doubles(0) : null;

    /// <summary>The array of the child record <paramref name="name"/>, as integers, or null when there is none.</summary>
    public int[]? ChildInts(string name) => Child(name) is { Properties.Length: > 0 } child ? child.Ints(0) : null;

    /// <summary>The first property of the child record <paramref name="name"/>, as text, or null when there is none.</summary>
    public string? ChildText(string name) => Child(name) is { Properties.Length: > 0 } child ? child.Text(0) : null;

    public static MalformedFileException Malformed(string message) => new($"Malformed FBX: {message}.");

    private object Property(int index) =>
        index < Properties.Length
            ? Properties[index]
            : throw Malformed($"'{Name}' has {Properties.Length} properties, not {index + 1}");

    private static string Kind(object value) =>
        value switch
        {
            Array => "array",
            string => "string",
            _ => value.GetType().Name.ToLowerInvariant(),
        };
}
