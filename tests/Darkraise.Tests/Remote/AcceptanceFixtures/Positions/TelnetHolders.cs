namespace Darkraise.Tests.Remote.Acceptance.Positions.Telnet;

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

internal sealed class BaseHolder : global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase;

internal sealed class InterfaceHolder : global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.IKeyContract;

internal sealed class ConstraintHolder<T>
    where T : global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.KeyBase;

[global::Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys.Tag]
internal sealed class AttributeHolder;
