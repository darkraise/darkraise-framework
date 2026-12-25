using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

// The algorithms of a host: what the files say, worked on the module's own lists.
[Experimental("DRREMOTE001")]
internal static class SshHostResolverAlgorithms
{
    // OpenSSH has no longer ones, and neither has the module.
    private const int LargestRsaKeySize = 16_384;

    private delegate bool Parser<T>(string name, out T algorithm);

    public static SshAlgorithms Read(SshHostResolverLines lines)
    {
        SshAlgorithms modern = SshAlgorithms.Modern;
        return modern with
        {
            KeyExchanges = ReadList<SshKeyExchangeAlgorithm>(
                lines,
                "KexAlgorithms",
                modern.KeyExchanges,
                SshAlgorithmNames.NameOf,
                SshAlgorithmNames.TryParse
            ),
            Ciphers = ReadList<SshCipherAlgorithm>(
                lines,
                "Ciphers",
                modern.Ciphers,
                SshAlgorithmNames.NameOf,
                SshAlgorithmNames.TryParse
            ),
            Macs = ReadList<SshMacAlgorithm>(lines, "MACs", modern.Macs, SshAlgorithmNames.NameOf, SshAlgorithmNames.TryParse),
            HostKeys = ReadSignatures(lines, "HostKeyAlgorithms", modern.HostKeys),
            UserKeys = ReadSignatures(lines, "PubkeyAcceptedAlgorithms", modern.UserKeys),
            MinimumRsaKeySize = ReadRsaKeySize(lines, modern.MinimumRsaKeySize),
        };
    }

    // The only two options whose lists may hold wildcards.
    private static IReadOnlyList<SshSignatureAlgorithm> ReadSignatures(
        SshHostResolverLines lines,
        string keyword,
        IReadOnlyList<SshSignatureAlgorithm> modern
    ) =>
        ReadList(
            lines,
            keyword,
            modern,
            SshSignatureAlgorithms.NameOf,
            SshSignatureAlgorithms.TryParse,
            all: Enum.GetValues<SshSignatureAlgorithm>()
        );

    // `all` is what a wildcard may stand for, null when the option takes names only. A name the module does not have is dropped:
    // what is left offers less than the file, never more.
    private static IReadOnlyList<T> ReadList<T>(
        SshHostResolverLines lines,
        string keyword,
        IReadOnlyList<T> modern,
        Func<T, string> nameOf,
        Parser<T> tryParse,
        T[]? all = null
    )
        where T : struct, Enum
    {
        if (lines.Find(keyword) is not { } directive)
        {
            return modern;
        }

        IReadOnlyList<string> names = ConfigurationValues.Assemble(
            directive.Arguments[0],
            [.. modern.Select(nameOf)],
            [.. (all ?? []).Select(nameOf)],
            wildcards: all is not null
        );
        List<T> known = [];
        List<string> unknown = [];
        foreach (string name in names)
        {
            if (tryParse(name, out T algorithm))
            {
                known.Add(algorithm);
            }
            else
            {
                unknown.Add(name);
            }
        }

        if (known.Count == 0)
        {
            lines.Report(directive, "It leaves no algorithm that this module has.");
            return modern;
        }

        if (unknown.Count > 0)
        {
            lines.Report(
                directive,
                $"This module does not have {RemoteText.Escape(string.Join(", ", unknown))}, and goes without.",
                isStricter: true
            );
        }

        return known;
    }

    private static int ReadRsaKeySize(SshHostResolverLines lines, int least)
    {
        if (lines.ReadCount("RequiredRSASize") is not { } size)
        {
            return least;
        }

        if (size < least && lines.Find("RequiredRSASize") is { } directive)
        {
            lines.Report(directive, $"This module takes no RSA key of less than {least} bits.", isStricter: true);
        }

        return Math.Clamp(size, least, LargestRsaKeySize);
    }
}
