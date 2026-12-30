namespace Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Authentication.Methods;

internal static class Marker
{
    internal static void Touch() { }
}

internal static class Caller
{
    internal static void To_Root() => global::Darkraise.Tests.Remote.Acceptance.Layers.Marker.Touch();

    internal static void To_Cryptography() => global::Darkraise.Tests.Remote.Acceptance.Layers.Cryptography.Marker.Touch();

    internal static void To_Connections() => global::Darkraise.Tests.Remote.Acceptance.Layers.Connections.Marker.Touch();

    internal static void To_SshTransport() => global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Transport.Marker.Touch();

    internal static void To_SshKeys() => global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Keys.Marker.Touch();

    internal static void To_SshKnownHosts() => global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.KnownHosts.Marker.Touch();

    internal static void To_SshAgent() => global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Agent.Marker.Touch();

    internal static void To_SshAuthentication() =>
        global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Authentication.Marker.Touch();

    internal static void To_SshChannels() => global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Channels.Marker.Touch();

    internal static void To_SshForwarding() => global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Forwarding.Marker.Touch();

    internal static void To_SshConfiguration() =>
        global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Configuration.Marker.Touch();

    internal static void To_Ssh() => global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Marker.Touch();

    internal static void To_Sftp() => global::Darkraise.Tests.Remote.Acceptance.Layers.Sftp.Marker.Touch();

    internal static void To_Telnet() => global::Darkraise.Tests.Remote.Acceptance.Layers.Telnet.Marker.Touch();

    internal static void To_CryptographyCurves() =>
        global::Darkraise.Tests.Remote.Acceptance.Layers.Cryptography.Curves.Marker.Touch();

    internal static void To_ConnectionsProxies() =>
        global::Darkraise.Tests.Remote.Acceptance.Layers.Connections.Proxies.Marker.Touch();

    internal static void To_SshTransportPackets() =>
        global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Transport.Packets.Marker.Touch();

    internal static void To_SshKeysParsers() => global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Keys.Parsers.Marker.Touch();

    internal static void To_SshAuthenticationMethods() =>
        global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Authentication.Methods.Marker.Touch();

    internal static void To_SshSessions() => global::Darkraise.Tests.Remote.Acceptance.Layers.Ssh.Sessions.Marker.Touch();

    internal static void To_SftpTransfers() => global::Darkraise.Tests.Remote.Acceptance.Layers.Sftp.Transfers.Marker.Touch();

    internal static void To_TelnetOptions() => global::Darkraise.Tests.Remote.Acceptance.Layers.Telnet.Options.Marker.Touch();

    internal static void To_Logging() => global::Darkraise.Tests.Remote.Acceptance.Core.Logging.Marker.Touch();

    internal static void To_Entities() => global::Darkraise.Tests.Remote.Acceptance.Core.Entities.Marker.Touch();

    internal static void To_DependencyInjection() =>
        global::Darkraise.Tests.Remote.Acceptance.Core.DependencyInjection.Marker.Touch();
}
