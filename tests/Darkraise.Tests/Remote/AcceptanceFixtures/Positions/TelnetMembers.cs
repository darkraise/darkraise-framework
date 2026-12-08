namespace Darkraise.Tests.Remote.Acceptance.Positions.Telnet;

#pragma warning disable CS0649
internal sealed class Members
{
    internal static global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase? Field;

    internal static global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase? Property => null;

    internal static event EventHandler<global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyArgs>? Occurred
    {
        add { }
        remove { }
    }

    internal static void ParameterSignature(global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase? key) { }

    internal static global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase? ReturnSignature() => null;

    internal static int Local()
    {
        global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase? local = null;
        int first = local is null ? 1 : 2;
        return first + (local is null ? 1 : 0);
    }

    internal static void Constraint<T>()
        where T : global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase { }

    internal static void Catch()
    {
        try
        {
            _ = Environment.TickCount;
        }
        catch (global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyException) { }
    }

    internal static void Call() => global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.Marker.Touch();

    internal static object? Creation() => new global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase();

    internal static object? Cast(object value) => (global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase)value;

    internal static object? TypeOf() => typeof(global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase);

    [global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.Tag]
    internal static void Tagged() { }

    [Link(typeof(global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase))]
    internal static void Linked() { }

    [Named("Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.Marker")]
    internal static void Named() { }

    [Named("System.String")]
    internal static void NamedOutside() { }

    [Named("Darkraise.Tests.Remote.Acceptance.Positions.Telnet.Members")]
    internal static void NamedAllowed() { }
}
