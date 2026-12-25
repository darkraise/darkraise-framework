using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Remote.Ssh;

// The forwards of a host.
[Experimental("DRREMOTE001")]
internal static class SshHostResolverForwards
{
    // The lines of a jump host, and those that ClearAllForwardings drops, are only held to the rules.
    public static IReadOnlyList<SshForwardRequest> Read(SshHostResolverLines lines)
    {
        bool isOpen = lines.ReadFlag("GatewayPorts", otherwise: false);
        bool replacesSockets = lines.ReadFlag("StreamLocalBindUnlink", otherwise: false);
        bool isDropped = lines.ReadFlag("ClearAllForwardings", otherwise: false) || lines.IsJumpHost;
        List<SshForwardRequest> forwards = [];
        foreach (SshDirective directive in lines.Configuration.Directives)
        {
            if (directive.Keyword is not ("LocalForward" or "RemoteForward" or "DynamicForward"))
            {
                continue;
            }

            SshForwardRequest? forward = ReadOne(directive, isOpen);
            if (isDropped)
            {
                continue;
            }

            if (forward is null)
            {
                lines.Report(directive, "This module is no SOCKS server for programs on the other side.");
            }
            else
            {
                bool isSocketHere = forward.Kind != SshForwardKind.Remote && forward.Listen.Path is not null;
                forwards.Add(isSocketHere ? forward with { ReplaceSocketFile = replacesSockets } : forward);
            }
        }

        return forwards;
    }

    // Null for a RemoteForward that has no target, with which ssh becomes a SOCKS server for the other side.
    private static SshForwardRequest? ReadOne(SshDirective directive, bool isOpen)
    {
        bool isRemote = directive.Keyword == "RemoteForward";

        // GatewayPorts is about listeners on this side alone.
        SshForwardAddress listen = ReadListen(directive, isOpen && !isRemote, takesAnyPort: isRemote);
        if (directive.Keyword == "DynamicForward")
        {
            return SshHostResolverLines.Require(directive, () => SshForwardRequest.Dynamic(listen));
        }

        if (directive.Arguments.Count < 2)
        {
            return null;
        }

        SshForwardAddress target = ReadTarget(directive);
        return SshHostResolverLines.Require(
            directive,
            () => isRemote ? SshForwardRequest.Remote(listen, target) : SshForwardRequest.Local(listen, target)
        );
    }

    // An empty address and `*` are every address, whatever the option says of those that are left out.
    private static SshForwardAddress ReadListen(SshDirective directive, bool isOpen, bool takesAnyPort)
    {
        if (!ConfigurationValues.TryReadForwardEnd(directive.Arguments[0], out string? host, out int port, out string? path))
        {
            throw SshHostResolverLines.Refuse(directive);
        }

        if (path is not null)
        {
            return SshHostResolverLines.Require(directive, () => SshForwardAddress.UnixSocket(path));
        }

        if (port == 0 && !takesAnyPort)
        {
            throw SshHostResolverLines.Refuse(directive);
        }

        return host switch
        {
            null when !isOpen => SshForwardAddress.Loopback(port),
            null or "" or "*" => SshForwardAddress.Any(port),
            { } address => SshHostResolverLines.Require(directive, () => SshForwardAddress.Tcp(address, port)),
        };
    }

    private static SshForwardAddress ReadTarget(SshDirective directive)
    {
        if (!ConfigurationValues.TryReadForwardEnd(directive.Arguments[1], out string? host, out int port, out string? path))
        {
            throw SshHostResolverLines.Refuse(directive);
        }

        if (path is not null)
        {
            return SshHostResolverLines.Require(directive, () => SshForwardAddress.UnixSocket(path));
        }

        return host is null || port == 0
            ? throw SshHostResolverLines.Refuse(directive)
            : SshHostResolverLines.Require(directive, () => SshForwardAddress.Tcp(host, port));
    }
}
