using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

// The algorithms of a host: what the files say, worked on the module's own lists. What SshAlgorithms.Legacy alone holds comes in
// where a line of the user's file writes its name out, and in no other way: there the user makes the exception for that host. The
// system's file is not the user's word, so it allows nothing of the kind.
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
        SshAlgorithms algorithms = modern with
        {
            KeyExchanges =
                ReadList<SshKeyExchangeAlgorithm>(
                    lines,
                    "KexAlgorithms",
                    modern.KeyExchanges,
                    SshAlgorithmNames.NameOf,
                    SshAlgorithmNames.TryParse,
                    isLegacy: SshAlgorithms.IsLegacy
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
                ReadList<SshMacAlgorithm>(
                    lines,
                    "MACs",
                    modern.Macs,
                    SshAlgorithmNames.NameOf,
                    SshAlgorithmNames.TryParse,
                    isLegacy: SshAlgorithms.IsLegacy
                ) ?? modern.Macs,
            HostKeys = hostKeys,
            HostCertificates = hostCertificates,
            AuthoritySignatures = ReadAuthorities(lines),
            UserKeys = userKeys,
            UserCertificates = userCertificates,
            MinimumRsaKeySize = ReadRsaKeySize(lines, modern.MinimumRsaKeySize),
        };
        WarnOfOld(lines, "KexAlgorithms", algorithms.KeyExchanges.Where(SshAlgorithms.IsLegacy).Select(SshAlgorithms.NameOf));
        WarnOfOld(lines, "MACs", algorithms.Macs.Where(SshAlgorithms.IsLegacy).Select(SshAlgorithms.NameOf));
        WarnOfOld(lines, "HostKeyAlgorithms", algorithms.HostKeys.Where(SshAlgorithms.IsLegacy).Select(SshAlgorithms.NameOf));
        WarnOfOld(
            lines,
            "PubkeyAcceptedAlgorithms",
            algorithms.UserKeys.Where(SshAlgorithms.IsLegacy).Select(SshAlgorithms.NameOf)
        );
        if (algorithms.MinimumRsaKeySize < modern.MinimumRsaKeySize)
        {
            WarnOfOld(
                lines,
                "RequiredRSASize",
                [string.Create(CultureInfo.InvariantCulture, $"RSA keys of {algorithms.MinimumRsaKeySize} bits")]
            );
        }

        return algorithms;
    }

    // One warning for a line, whatever number of names it brings in. The module's own lists hold nothing of the kind, so the line
    // is there whenever something of it is allowed.
    private static void WarnOfOld(SshHostResolverLines lines, string keyword, IEnumerable<string> allowed)
    {
        string names = string.Join(", ", allowed);
        if (names.Length > 0 && lines.Find(keyword) is { } directive)
        {
            lines.Warn(directive, $"allows what only an old server needs: {names}.");
        }
    }

    // The same for a line of the system's file, which allows nothing of what it names. It says who can, and how for one server:
    // the line as it stands would allow all that it names, and for every host.
    private static void WarnOfRefused(SshHostResolverLines lines, SshDirective directive, string names, string advised) =>
        lines.Warn(
            directive,
            $"names what only an old server needs: {names}. A file of the system cannot allow that. What one server needs can be "
                + $"allowed for it in the user's own file, as \"{directive.Keyword} {advised}\" under its Host block, or by the "
                + $"application with {nameof(SshAlgorithms)}.{nameof(SshAlgorithms.Legacy)}."
        );

    // One list names the algorithms of plain keys and those of certificates, and the module has a list for each. A file that
    // names those of one kind alone leaves the other list empty. Null for the certificates lets them follow the keys. A pattern
    // does not stand for an algorithm of old servers, for whoever wrote `ssh-*` need not have thought of one.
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
            all:
            [
                .. Certificates(SshSignatureAlgorithms.ForCertificates),
                .. Keys(Enum.GetValues<SshSignatureAlgorithm>().Where(static algorithm => !SshAlgorithms.IsLegacy(algorithm))),
            ],
            isLegacy: static one => !one.IsCertificate && SshAlgorithms.IsLegacy(one.Algorithm)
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
    // the file, never more. So is one that `isLegacy` holds for in a file of the system. A list that is empty for want of such a
    // name does not stop the resolver, because the module's own is the stronger one.
    private static List<T>? ReadList<T>(
        SshHostResolverLines lines,
        string keyword,
        IReadOnlyList<T> modern,
        Func<T, string> nameOf,
        Parser<T> tryParse,
        IReadOnlyList<T>? all = null,
        Func<T, bool>? isLegacy = null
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
        List<string> refused = [];
        List<string> unknown = [];
        foreach (string name in names)
        {
            if (!tryParse(name, out T algorithm))
            {
                unknown.Add(name);
            }
            else if (!directive.IsFromUserFile && isLegacy is not null && isLegacy(algorithm))
            {
                refused.Add(name);
            }
            else
            {
                known.Add(algorithm);
            }
        }

        if (known.Count == 0 && refused.Count == 0)
        {
            lines.Report(directive, "It leaves no algorithm that this module has.");
            return null;
        }

        List<string> reasons = [];
        if (refused.Count > 0)
        {
            string old = string.Join(", ", refused);
            reasons.Add($"A file of the system cannot allow what only an old server needs: {old}.");

            // The policies of RHEL and Fedora name some in plain lists, for every host. There a warning would say nothing, so it
            // comes only where somebody meant the exception.
            if (known.Count == 0 || directive.Arguments[0] is ['+' or '^', ..])
            {
                WarnOfRefused(lines, directive, old, $"+{refused[0]}");
            }
        }

        if (unknown.Count > 0)
        {
            reasons.Add($"This module does not have {RemoteText.EscapeShort(string.Join(", ", unknown))}, and goes without.");
        }

        if (known.Count == 0)
        {
            reasons.Add("Nothing else is left of the line, so the module's own list stays in force.");
        }

        if (reasons.Count > 0)
        {
            lines.Report(directive, string.Join(' ', reasons), isStricter: true);
        }

        return known.Count == 0 ? null : known;
    }

    // A size between the least of the two profiles is the user's exception, as the name of an old algorithm is. The system's file
    // can only ask for more than the module does.
    private static int ReadRsaKeySize(SshHostResolverLines lines, int modern)
    {
        if (lines.Find("RequiredRSASize") is not { } directive || lines.ReadCount("RequiredRSASize") is not { } size)
        {
            return modern;
        }

        int least = directive.IsFromUserFile ? SshAlgorithms.Legacy.MinimumRsaKeySize : modern;
        if (size < least)
        {
            string shorter = string.Create(CultureInfo.InvariantCulture, $"RSA keys of less than {least} bits");
            if (directive.IsFromUserFile)
            {
                lines.Report(directive, $"This module does not take {shorter}.", isStricter: true);
            }
            else
            {
                lines.Report(directive, $"A file of the system cannot allow {shorter}.", isStricter: true);
                int advised = Math.Max(size, SshAlgorithms.Legacy.MinimumRsaKeySize);
                WarnOfRefused(lines, directive, shorter, advised.ToString(CultureInfo.InvariantCulture));
            }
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
