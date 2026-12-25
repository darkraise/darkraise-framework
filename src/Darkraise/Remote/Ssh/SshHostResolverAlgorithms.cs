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
        (IReadOnlyList<SshSignatureAlgorithm> hostKeys, IReadOnlyList<SshSignatureAlgorithm>? hostCertificates) = ReadSignatures(
            lines,
            "HostKeyAlgorithms",
            modern.HostKeys,
            modern.HostCertificatesInEffect
        );
        (IReadOnlyList<SshSignatureAlgorithm> userKeys, IReadOnlyList<SshSignatureAlgorithm>? userCertificates) = ReadSignatures(
            lines,
            "PubkeyAcceptedAlgorithms",
            modern.UserKeys,
            modern.UserCertificatesInEffect
        );
        return modern with
        {
            KeyExchanges =
                ReadList<SshKeyExchangeAlgorithm>(
                    lines,
                    "KexAlgorithms",
                    modern.KeyExchanges,
                    SshAlgorithmNames.NameOf,
                    SshAlgorithmNames.TryParse
                ) ?? modern.KeyExchanges,
            Ciphers =
                ReadList<SshCipherAlgorithm>(
                    lines,
                    "Ciphers",
                    modern.Ciphers,
                    SshAlgorithmNames.NameOf,
                    SshAlgorithmNames.TryParse
                ) ?? modern.Ciphers,
            Macs =
                ReadList<SshMacAlgorithm>(lines, "MACs", modern.Macs, SshAlgorithmNames.NameOf, SshAlgorithmNames.TryParse)
                ?? modern.Macs,
            HostKeys = hostKeys,
            HostCertificates = hostCertificates,
            AuthoritySignatures = ReadAuthorities(lines),
            UserKeys = userKeys,
            UserCertificates = userCertificates,
            MinimumRsaKeySize = ReadRsaKeySize(lines, modern.MinimumRsaKeySize),
        };
    }

    // One list names the algorithms of plain keys and those of certificates, and the module has a list for each. A file that
    // names those of one kind alone leaves the other list empty. Null for the certificates lets them follow the keys.
    private static (IReadOnlyList<SshSignatureAlgorithm> Keys, IReadOnlyList<SshSignatureAlgorithm>? Certificates) ReadSignatures(
        SshHostResolverLines lines,
        string keyword,
        IReadOnlyList<SshSignatureAlgorithm> modernKeys,
        IReadOnlyList<SshSignatureAlgorithm> modernCertificates
    )
    {
        List<Signature>? known = ReadList<Signature>(
            lines,
            keyword,
            [.. Certificates(modernCertificates), .. Keys(modernKeys)],
            Signature.NameOf,
            Signature.TryParse,
            all: [.. Certificates(SshSignatureAlgorithms.ForCertificates), .. Keys(Enum.GetValues<SshSignatureAlgorithm>())]
        );
        if (known is null)
        {
            return (modernKeys, null);
        }

        return (Take(known, isCertificate: false), Take(known, isCertificate: true));

        static SshSignatureAlgorithm[] Take(List<Signature> entries, bool isCertificate) =>
            [.. entries.Where(one => one.IsCertificate == isCertificate).Select(static one => one.Algorithm)];

        static IEnumerable<Signature> Certificates(IEnumerable<SshSignatureAlgorithm> algorithms) =>
            algorithms.Select(static algorithm => new Signature(algorithm, IsCertificate: true));

        static IEnumerable<Signature> Keys(IEnumerable<SshSignatureAlgorithm> algorithms) =>
            algorithms.Select(static algorithm => new Signature(algorithm, IsCertificate: false));
    }

    // What an authority may have signed the certificate of a host with. It is set for every host, because OpenSSH's list does not
    // follow HostKeyAlgorithms and the module's own would.
    private static IReadOnlyList<SshSignatureAlgorithm> ReadAuthorities(SshHostResolverLines lines)
    {
        IReadOnlyList<SshSignatureAlgorithm> all = SshSignatureAlgorithms.ForCertificates;
        return ReadList<SshSignatureAlgorithm>(
                lines,
                "CASignatureAlgorithms",
                all,
                SshSignatureAlgorithms.NameOf,
                TryParseAuthority,
                all
            ) ?? all;
    }

    private static bool TryParseAuthority(string name, out SshSignatureAlgorithm algorithm) =>
        SshSignatureAlgorithms.TryParse(name, out algorithm) && SshSignatureAlgorithms.ForCertificates.Contains(algorithm);

    // Null without the option, and when it leaves nothing. `all` is what a wildcard may stand for, null when the option takes
    // names only: those of signatures alone take one. A name the module does not have is dropped: what is left offers less than
    // the file, never more.
    private static List<T>? ReadList<T>(
        SshHostResolverLines lines,
        string keyword,
        IReadOnlyList<T> modern,
        Func<T, string> nameOf,
        Parser<T> tryParse,
        IReadOnlyList<T>? all = null
    )
        where T : struct
    {
        if (lines.Find(keyword) is not { } directive)
        {
            return null;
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
            return null;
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

    // An entry of a list that names algorithms of plain keys and of certificates.
    private readonly record struct Signature(SshSignatureAlgorithm Algorithm, bool IsCertificate)
    {
        public static string NameOf(Signature signature) =>
            signature.IsCertificate
                ? SshSignatureAlgorithms.CertificateNameOf(signature.Algorithm)
                : SshSignatureAlgorithms.NameOf(signature.Algorithm);

        public static bool TryParse(string name, out Signature signature)
        {
            bool isKnown = SshSignatureAlgorithms.TryParse(name, out SshSignatureAlgorithm algorithm, out bool isCertificate);
            signature = new Signature(algorithm, isCertificate);
            return isKnown;
        }
    }
}
