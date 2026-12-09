namespace Darkraise.Tests.Remote.Behaviour;

// The servers carry per-source connection penalties and limits, so behaviour tests take turns against them.
[CollectionDefinition("RemoteServers")]
public sealed class RemoteServersDefinition;
