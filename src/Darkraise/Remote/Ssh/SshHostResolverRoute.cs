using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Remote.Ssh;

// The way to a host: through the jump host before it, or straight from this machine, from the address that the files name.
[Experimental("DRREMOTE001")]
internal static class SshHostResolverRoute
{
    public static ConnectionRoute Read(SshHostResolverLines lines, SshConnectionOptions? jumpHost)
    {
        AddressFamily family = lines.ReadWord("AddressFamily", "any", "inet", "inet6") switch
        {
            "inet" => AddressFamily.InterNetwork,
            "inet6" => AddressFamily.InterNetworkV6,
            _ => AddressFamily.Unspecified,
        };
        if (jumpHost is not null)
        {
            // The jump host looks the name up and connects, so what is said of this machine's sockets has no effect.
            return new SshJumpRoute(jumpHost);
        }

        IPAddress? local = ReadLocalAddress(lines, family);
        return family == AddressFamily.Unspecified && local is null
            ? ConnectionRoute.Direct
            : new DirectRoute { AddressFamily = family, LocalAddress = local };
    }

    private static IPAddress? ReadLocalAddress(SshHostResolverLines lines, AddressFamily family)
    {
        if (lines.Find("BindAddress") is { } address)
        {
            string text = address.Arguments[0];
            if (!ConfigurationCheck.IsHost(text) || new RemoteEndpoint(text, 1).Address is not { } literal)
            {
                lines.Report(address, "This module binds to an address and does not look a name up for it.");
                return null;
            }

            return IsOf(literal, family)
                ? literal
                : throw ConfigurationText.Fail(address, "the address is not of the family that AddressFamily names.");
        }

        if (lines.Find("BindInterface") is not { } device)
        {
            return null;
        }

        IPAddress[] addresses = [.. AddressesOf(lines, device).Where(one => IsOf(one, family))];
        IPAddress? best = Array.Find(addresses, static one => !IsLocalOnly(one)) ?? addresses.FirstOrDefault();
        if (best is null)
        {
            lines.Report(device, "No interface of this name is up and has an address to connect from.");
        }

        return best;
    }

    private static IReadOnlyList<IPAddress> AddressesOf(SshHostResolverLines lines, SshDirective device)
    {
        try
        {
            return lines.Machine.LocalAddresses(device.Arguments[0]);
        }
        catch (NetworkInformationException error)
        {
            throw ConfigurationText.Fail(device, "the addresses of this machine could not be read.", error);
        }
    }

    private static bool IsOf(IPAddress address, AddressFamily family) =>
        family == AddressFamily.Unspecified || address.AddressFamily == family;

    // An address of the loopback or of the link alone, which reaches few hosts.
    private static bool IsLocalOnly(IPAddress address) =>
        IPAddress.IsLoopback(address)
        || address.IsIPv6LinkLocal
        || (address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes() is [169, 254, ..]);
}
