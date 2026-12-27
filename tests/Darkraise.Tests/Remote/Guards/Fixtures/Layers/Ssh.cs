namespace Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh;

internal sealed class Marker;

// One reference into every other fixture namespace; the layer table decides which of them are violations.
internal static class Calls
{
    internal static object ToRoot() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Marker();

    internal static object ToCryptography() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Cryptography.Marker();

    internal static object ToConnections() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Connections.Marker();

    internal static object ToSshTransport() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh.Transport.Marker();

    internal static object ToSshTransportKex() =>
        new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh.Transport.Kex.Marker();

    internal static object ToSshKeys() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh.Keys.Marker();

    internal static object ToSshKnownHosts() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh.KnownHosts.Marker();

    internal static object ToSshAgent() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh.Agent.Marker();

    internal static object ToSshAuthentication() =>
        new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh.Authentication.Marker();

    internal static object ToSshChannels() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh.Channels.Marker();

    internal static object ToSshForwarding() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh.Forwarding.Marker();

    internal static object ToSshConfiguration() =>
        new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Ssh.Configuration.Marker();

    internal static object ToSftp() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Sftp.Marker();

    internal static object ToTelnet() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Layers.Telnet.Marker();

    internal static object ToLogging() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Core.Logging.Marker();

    internal static object ToEntities() => new global::Darkraise.Tests.Remote.Guards.Fixtures.Core.Entities.Marker();
}
