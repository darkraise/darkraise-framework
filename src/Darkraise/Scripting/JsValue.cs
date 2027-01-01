using System.Runtime.CompilerServices;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting;

/// <summary>The type of a <see cref="JsValue"/>, as JavaScript's <c>typeof</c> tells them apart.</summary>
public enum JsValueKind
{
    /// <summary><c>undefined</c>.</summary>
    Undefined,

    /// <summary><c>null</c>.</summary>
    Null,

    /// <summary><c>true</c> or <c>false</c>.</summary>
    Boolean,

    /// <summary>A double-precision number.</summary>
    Number,

    /// <summary>A string of UTF-16 code units.</summary>
    String,

    /// <summary>A symbol.</summary>
    Symbol,

    /// <summary>A <c>BigInt</c>: an integer of any size.</summary>
    BigInt,

    /// <summary>An object, functions included.</summary>
    Object,
}

/// <summary>
/// A JavaScript value: <c>undefined</c>, <c>null</c>, a boolean, a number, a string, a symbol, a BigInt or an object. The default
/// value is <c>undefined</c>. Objects belong to the <see cref="ScriptEngine"/> that made them.
/// </summary>
public readonly struct JsValue : IEquatable<JsValue>
{
    internal readonly object? Ref;
    internal readonly double Number;
    internal readonly JsTag Tag;

    internal JsValue(JsTag tag, double number, object? reference)
    {
        Tag = tag;
        Number = number;
        Ref = reference;
    }

    /// <summary>Gets <c>undefined</c>.</summary>
    public static JsValue Undefined => default;

    /// <summary>Gets <c>null</c>.</summary>
    public static JsValue Null { get; } = new(JsTag.Null, 0, null);

    /// <summary>Gets <c>true</c>.</summary>
    public static JsValue True { get; } = new(JsTag.Boolean, 1, null);

    /// <summary>Gets <c>false</c>.</summary>
    public static JsValue False { get; } = new(JsTag.Boolean, 0, null);

    // The temporal dead zone of a let, const or class binding, and an array's hole; never seen by a script.
    internal static JsValue Empty { get; } = new(JsTag.Empty, 0, null);

    /// <summary>Gets the value's type.</summary>
    public JsValueKind Kind =>
        Tag switch
        {
            JsTag.Null => JsValueKind.Null,
            JsTag.Boolean => JsValueKind.Boolean,
            JsTag.Number => JsValueKind.Number,
            JsTag.String => JsValueKind.String,
            JsTag.Symbol => JsValueKind.Symbol,
            JsTag.BigInt => JsValueKind.BigInt,
            JsTag.Object => JsValueKind.Object,
            _ => JsValueKind.Undefined,
        };

    /// <summary>Gets whether the value is <c>undefined</c>.</summary>
    public bool IsUndefined => Tag is JsTag.Undefined;

    /// <summary>Gets whether the value is <c>null</c>.</summary>
    public bool IsNull => Tag == JsTag.Null;

    /// <summary>Gets whether the value is a number.</summary>
    public bool IsNumber => Tag == JsTag.Number;

    /// <summary>Gets whether the value is a string.</summary>
    public bool IsString => Tag == JsTag.String;

    /// <summary>Gets whether the value is a boolean.</summary>
    public bool IsBoolean => Tag == JsTag.Boolean;

    /// <summary>Gets whether the value is an object.</summary>
    public bool IsObject => Tag == JsTag.Object;

    internal bool IsNullish => Tag is JsTag.Undefined or JsTag.Null;

    internal bool IsEmpty => Tag == JsTag.Empty;

    internal JsObject AsObject => (JsObject)Ref!;

    internal JsObject? ObjectOrNull => Tag == JsTag.Object ? (JsObject)Ref! : null;

    // A string's text; a joined string is put together here.
    internal string AsStringUnchecked => Ref as string ?? ((JsRope)Ref!).Text;

    internal int StringLength => Ref is string text ? text.Length : ((JsRope)Ref!).Length;

    // For the interpreter's slots, which are on the heap: storing a reference there tells the collector, which costs more
    // than the rest of a number's instruction, so a value without one is stored field by field.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Copy(in JsValue from, out JsValue to)
    {
        Unsafe.SkipInit(out to);
        if (from.Ref is null)
        {
            (double number, JsTag tag) = (from.Number, from.Tag);
            Store(ref to, tag, number);
        }
        else
            to = from;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Write(out JsValue to, double number)
    {
        Unsafe.SkipInit(out to);
        Store(ref to, JsTag.Number, number);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Write(out JsValue to, bool value)
    {
        Unsafe.SkipInit(out to);
        Store(ref to, JsTag.Boolean, value ? 1 : 0);
    }

    // These two without a value of their own in between, which a method's start would have to clear.
    internal static void Write(out JsValue to, JsObject value) => Write(out to, JsTag.Object, value);

    internal static void Write(out JsValue to, string value) => Write(out to, JsTag.String, value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Write(out JsValue to, JsTag tag, object value)
    {
        Unsafe.SkipInit(out to);
        Store(ref to, tag, 0);
        Unsafe.AsRef(in to.Ref) = value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(ref JsValue to, JsTag tag, double number)
    {
        Unsafe.AsRef(in to.Ref) = null;
        Unsafe.AsRef(in to.Number) = number;
        Unsafe.AsRef(in to.Tag) = tag;
    }

    /// <summary>Makes a number.</summary>
    public static JsValue FromNumber(double value) => new(JsTag.Number, value, null);

    /// <summary>Makes a boolean.</summary>
    public static JsValue FromBoolean(bool value) => value ? True : False;

    /// <summary>Makes a string.</summary>
    /// <exception cref="ArgumentNullException">When <paramref name="value"/> is null.</exception>
    public static JsValue FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new JsValue(JsTag.String, 0, value);
    }

    internal static JsValue From(JsObject value) => new(JsTag.Object, 0, value);

    internal static JsValue From(JsRope value) => new(JsTag.String, 0, value);

    internal static JsValue From(JsSymbol value) => new(JsTag.Symbol, 0, value);

    internal static JsValue From(JsBigInt value) => new(JsTag.BigInt, 0, value);

    internal System.Numerics.BigInteger AsBigInt => ((JsBigInt)Ref!).Value;

    internal static JsValue Internal(object value) => new(JsTag.Internal, 0, value);

    /// <summary>Makes a number.</summary>
    public static implicit operator JsValue(double value) => FromNumber(value);

    /// <summary>Makes a boolean.</summary>
    public static implicit operator JsValue(bool value) => FromBoolean(value);

    /// <summary>Makes a string.</summary>
    public static implicit operator JsValue(string value) => FromString(value);

    /// <summary>Returns the number.</summary>
    /// <exception cref="InvalidOperationException">When the value is not a number.</exception>
    public double AsNumber() =>
        Tag == JsTag.Number ? Number : throw new InvalidOperationException($"The value is {Kind}, not a number.");

    /// <summary>Returns the boolean.</summary>
    /// <exception cref="InvalidOperationException">When the value is not a boolean.</exception>
    public bool AsBoolean() =>
        Tag == JsTag.Boolean ? Number != 0 : throw new InvalidOperationException($"The value is {Kind}, not a boolean.");

    /// <summary>Returns the string.</summary>
    /// <exception cref="InvalidOperationException">When the value is not a string.</exception>
    public string AsString() =>
        Tag == JsTag.String ? AsStringUnchecked : throw new InvalidOperationException($"The value is {Kind}, not a string.");

    /// <summary>
    /// Returns the value as JavaScript's <c>String()</c> gives a primitive; an object is shown as
    /// <c>[object Object]</c> or <c>[object Function]</c> without running any of its code.
    /// </summary>
    public override string ToString() =>
        Tag switch
        {
            JsTag.Null => "null",
            JsTag.Boolean => Number != 0 ? "true" : "false",
            JsTag.Number => NumberFormatter.ToString(Number),
            JsTag.String => AsStringUnchecked,
            JsTag.Symbol => ((JsSymbol)Ref!).ToString(),
            JsTag.BigInt => ((JsBigInt)Ref!).ToString(),
            JsTag.Object => Ref is JsFunction ? "[object Function]" : "[object Object]",
            _ => "undefined",
        };

    /// <summary>Compares as JavaScript's <c>Object.is</c> does: <c>NaN</c> equals itself and <c>0</c> differs from <c>-0</c>.</summary>
    public bool Equals(JsValue other)
    {
        if (Kind != other.Kind)
            return false;
        return Tag switch
        {
            JsTag.Boolean => Number == other.Number,
            JsTag.Number => Number.Equals(other.Number) && double.IsNegative(Number) == double.IsNegative(other.Number),
            JsTag.String => string.Equals(AsStringUnchecked, other.AsStringUnchecked, StringComparison.Ordinal),
            JsTag.Symbol or JsTag.Object => ReferenceEquals(Ref, other.Ref),
            JsTag.BigInt => AsBigInt == other.AsBigInt,
            _ => true,
        };
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is JsValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        Tag switch
        {
            JsTag.Boolean or JsTag.Number => HashCode.Combine(Kind, Number),
            JsTag.String => HashCode.Combine(Kind, StringComparer.Ordinal.GetHashCode(AsStringUnchecked)),
            JsTag.BigInt => AsBigInt.GetHashCode(),
            JsTag.Symbol or JsTag.Object => HashCode.Combine(
                Kind,
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Ref!)
            ),
            _ => (int)Kind,
        };

    /// <summary>Compares as <see cref="Equals(JsValue)"/> does.</summary>
    public static bool operator ==(JsValue left, JsValue right) => left.Equals(right);

    /// <summary>Compares as <see cref="Equals(JsValue)"/> does.</summary>
    public static bool operator !=(JsValue left, JsValue right) => !left.Equals(right);
}

internal enum JsTag : byte
{
    Undefined,
    Null,
    Boolean,
    Number,
    String,
    Symbol,
    BigInt,
    Object,

    // Internal: the temporal dead zone and array holes.
    Empty,

    // Internal: a compiler-made payload on the operand stack, such as a for-in iterator.
    Internal,
}
