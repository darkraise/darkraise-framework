using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

/// <summary>A symbol: a unique property key with an optional description.</summary>
internal class JsSymbol(string? description)
{
    public string? Description { get; } = description;

    public override string ToString()
    {
        Heap.Allocate(Heap.StringBytes(Description?.Length ?? 0));
        return $"Symbol({Description})";
    }
}

/// <summary>A private name of one evaluation of a class: the key of an object's private elements, never seen by scripts.</summary>
internal sealed class PrivateName(string text, string className, PrivateKind kind) : JsSymbol(text)
{
    public string Text { get; } = text;

    public string ClassName { get; } = className;

    public PrivateKind Kind { get; } = kind;
}

/// <summary>A property key: a string or a symbol.</summary>
internal readonly struct PropertyKey : IEquatable<PropertyKey>
{
    private readonly object _value;

    public PropertyKey(string name) => _value = name;

    public PropertyKey(JsSymbol symbol) => _value = symbol;

    public bool IsSymbol => _value is JsSymbol;

    public string Name => (string)_value;

    public JsSymbol Symbol => (JsSymbol)_value;

    public static implicit operator PropertyKey(string name) => new(name);

    public static implicit operator PropertyKey(JsSymbol symbol) => new(symbol);

    // The string or the symbol.
    public object Reference => _value;

    // The name, or the symbol's description.
    public string? Text => _value is JsSymbol symbol ? symbol.Description : (string)_value;

    public JsValue ToValue() => _value is JsSymbol symbol ? JsValue.From(symbol) : JsValue.FromString((string)_value);

    // A canonical array index: "0" to "4294967294", no sign, no leading zero.
    public bool TryGetIndex(out uint index) => TryParseIndex(_value as string, out index);

    public static bool TryParseIndex(string? name, out uint index)
    {
        index = 0;
        if (string.IsNullOrEmpty(name) || name.Length > 10 || (name.Length > 1 && name[0] == '0'))
            return false;
        ulong value = 0;
        foreach (char c in name)
        {
            if (c is < '0' or > '9')
                return false;
            value = value * 10 + (uint)(c - '0');
        }
        if (value >= uint.MaxValue)
            return false;
        index = (uint)value;
        return true;
    }

    public bool Equals(PropertyKey other) =>
        _value is string name
            ? other._value is string otherName && string.Equals(name, otherName, StringComparison.Ordinal)
            : ReferenceEquals(_value, other._value);

    public override bool Equals(object? obj) => obj is PropertyKey other && Equals(other);

    public override int GetHashCode() =>
        _value is string name
            ? StringComparer.Ordinal.GetHashCode(name)
            : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_value);

    public override string ToString() => _value is JsSymbol symbol ? symbol.ToString() : (string)_value;
}

[Flags]
internal enum PropertyFlags : byte
{
    None = 0,
    Writable = 1,
    Enumerable = 2,
    Configurable = 4,

    // The property has a getter or a setter instead of a value.
    Accessor = 8,

    // Writable, enumerable and configurable: what assignment creates.
    Default = Writable | Enumerable | Configurable,

    // Writable and configurable but not enumerable: built-in methods.
    Hidden = Writable | Configurable,
}

/// <summary>A property's value or accessors and its attributes; the <c>Has</c> flags say which fields a definition sets.</summary>
internal struct PropertyDescriptor
{
    public JsValue Value;
    public JsObject? Getter;
    public JsObject? Setter;
    public PropertyFlags Flags;
    public DescriptorFields Fields;

    public readonly bool IsAccessor => (Flags & PropertyFlags.Accessor) != 0;

    public readonly bool Writable => (Flags & PropertyFlags.Writable) != 0;

    public readonly bool Enumerable => (Flags & PropertyFlags.Enumerable) != 0;

    public readonly bool Configurable => (Flags & PropertyFlags.Configurable) != 0;

    // A data definition that leaves a property writable, enumerable and configurable, which it is when it is present.
    public readonly bool IsPlainData(bool isPresent)
    {
        if ((Fields & (DescriptorFields.Get | DescriptorFields.Set)) != 0)
            return false;
        if ((Fields & DescriptorFields.Writable) != 0 && !Writable)
            return false;
        if ((Fields & DescriptorFields.Enumerable) != 0 && !Enumerable)
            return false;
        if ((Fields & DescriptorFields.Configurable) != 0 && !Configurable)
            return false;
        // A new one with an attribute left out would default it to false.
        return isPresent || (Fields & DescriptorFields.Attributes) == DescriptorFields.Attributes;
    }

    public static PropertyDescriptor Data(JsValue value, PropertyFlags flags = PropertyFlags.Default) =>
        new()
        {
            Value = value,
            Flags = flags & ~PropertyFlags.Accessor,
            Fields = DescriptorFields.Value | DescriptorFields.Attributes,
        };

    public static PropertyDescriptor Accessor(JsObject? getter, JsObject? setter, PropertyFlags flags) =>
        new()
        {
            Getter = getter,
            Setter = setter,
            Flags = (flags & ~PropertyFlags.Writable) | PropertyFlags.Accessor,
            Fields = DescriptorFields.Get | DescriptorFields.Set | DescriptorFields.Enumerable | DescriptorFields.Configurable,
        };

    // Sets the getter or the setter and leaves the other as it is, as a literal's or a class's accessor does.
    public static PropertyDescriptor GetterOnly(JsObject getter, PropertyFlags flags) =>
        new()
        {
            Getter = getter,
            Flags = (flags & ~PropertyFlags.Writable) | PropertyFlags.Accessor,
            Fields = DescriptorFields.Get | DescriptorFields.Enumerable | DescriptorFields.Configurable,
        };

    public static PropertyDescriptor SetterOnly(JsObject setter, PropertyFlags flags) =>
        new()
        {
            Setter = setter,
            Flags = (flags & ~PropertyFlags.Writable) | PropertyFlags.Accessor,
            Fields = DescriptorFields.Set | DescriptorFields.Enumerable | DescriptorFields.Configurable,
        };

    // Changes the value only: what assignment to an existing data property does.
    public static PropertyDescriptor ValueOnly(JsValue value) => new() { Value = value, Fields = DescriptorFields.Value };
}

[Flags]
internal enum DescriptorFields : byte
{
    None = 0,
    Value = 1,
    Get = 2,
    Set = 4,
    Writable = 8,
    Enumerable = 16,
    Configurable = 32,
    Attributes = Writable | Enumerable | Configurable,
}
