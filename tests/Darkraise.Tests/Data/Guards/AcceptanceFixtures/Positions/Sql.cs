// CS0649: the field exists to be a field of that type; nothing assigns it.
#pragma warning disable CS0649

namespace Darkraise.Tests.Data.Guards.Acceptance.Positions.Sql;

[AttributeUsage(AttributeTargets.All)]
internal sealed class LinkAttribute(Type target) : Attribute
{
    internal Type Target => target;
}

[AttributeUsage(AttributeTargets.All)]
internal sealed class NamedAttribute(string name) : Attribute
{
    internal string Name => name;
}

internal sealed class BaseHolder : global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker;

internal sealed class InterfaceHolder : global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.IMarker;

// One member per position of a type reference. A position that cannot be a member of its own (the property's accessor, the
// event's accessors) is declared without a backing member, so the member named here is the one the position reports.
internal sealed class Members
{
    internal static global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker? Field;

    internal static global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker? Property => null;

    internal static event EventHandler<global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.MarkerArgs>? Occurred
    {
        add { }
        remove { }
    }

    internal static void Signature(global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker? marker) { }

    internal static int Local()
    {
        global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker? local = null;
        int first = local is null ? 1 : 2;
        return first + (local is null ? 1 : 0);
    }

    internal static int GenericArgument() =>
        Array.Empty<global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker>().Length;

    internal static void Constraint<T>()
        where T : global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker { }

    internal static void Catch()
    {
        try
        {
            _ = Environment.TickCount;
        }
        catch (global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.MarkerException) { }
    }

    internal static void Call() => global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker.Touch();

    internal static object? Creation() => new global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker();

    internal static object? Cast(object value) => (global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker)value;

    internal static object? TypeOf() => typeof(global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker);

    [global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Tag]
    internal static void Tagged() { }

    [Link(typeof(global::Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker))]
    internal static void Linked() { }

    [Named("Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata.Marker")]
    internal static void Named() { }

    [Named("System.String")]
    internal static void NamedOutside() { }

    [Named("Darkraise.Tests.Data.Guards.Acceptance.Positions.Sql.Members")]
    internal static void NamedAllowed() { }
}
