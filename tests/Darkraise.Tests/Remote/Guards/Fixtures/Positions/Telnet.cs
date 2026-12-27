// CS0649, CS0067: the fields and the event exist for their declared types and nothing assigns or raises them.
#pragma warning disable CS0649, CS0067

using Darkraise.Tests.Remote.Guards.Fixtures.Positions.Sftp;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Positions.Telnet;

// One type per position a reference can sit in, each reaching into the Sftp namespace.
[AttributeUsage(AttributeTargets.All)]
internal sealed class PositionMarkerAttribute : Attribute
{
    public PositionMarkerAttribute(Type type) => Type = type;

    public PositionMarkerAttribute(string name) => Name = name;

    public Type? Type { get; }

    public string? Name { get; }
}

internal sealed class BaseTypePosition : Thing;

internal sealed class InterfacePosition : IThing;

internal sealed class FieldPosition
{
    internal Thing? Value;
}

internal sealed class PropertyPosition
{
    internal Thing? Value { get; set; }
}

internal sealed class EventPosition
{
    internal event ThingHandler? Raised;
}

internal sealed class SignaturePosition
{
    internal static void Take(Thing? value) { }
}

internal sealed class GenericArgumentPosition
{
    internal List<Thing>? Values;
}

internal sealed class LocalPosition
{
    internal static object? Run(bool flag, object? source)
    {
        Thing? local = null;
        if (flag)
            local = (Thing?)source;
        return local;
    }
}

internal sealed class ConstraintPosition<T>
    where T : Thing;

internal sealed class CatchPosition
{
    internal static void Run(Action action)
    {
        try
        {
            action();
        }
        catch (ThingException) { }
    }
}

internal sealed class CallPosition
{
    internal static void Run() => Thing.Touch();
}

internal sealed class CreationPosition
{
    internal static object Run() => (object)new Thing();
}

internal sealed class CastPosition
{
    internal static bool Run(object value) => value is Thing;
}

internal sealed class TypeOfPosition
{
    internal static Type Run() => typeof(Thing);
}

[Thing]
internal sealed class AttributeTypePosition;

[PositionMarker(typeof(Thing))]
internal sealed class AttributeTypeOfPosition;

[PositionMarker("Darkraise.Tests.Remote.Guards.Fixtures.Positions.Sftp.Thing")]
internal sealed class AttributeStringPosition;

internal sealed class ReturnPosition
{
    internal static Thing? Make() => null;
}

internal sealed class MethodConstraintPosition
{
    internal static void Take<T>()
        where T : Thing { }
}

internal sealed class GenericCallPosition
{
    internal static int Run() => System.Runtime.CompilerServices.Unsafe.SizeOf<Thing>();
}

internal sealed class ReturnAttributePosition
{
    [return: Thing]
    internal static int Run() => 0;
}

internal sealed class GenericParameterAttributePosition<[Thing] T>;

internal sealed unsafe class FunctionPointerPosition
{
    internal delegate* <Thing, void> Value;
}

internal sealed unsafe class FunctionPointerReturnPosition
{
    internal delegate* <Thing> Value;
}
