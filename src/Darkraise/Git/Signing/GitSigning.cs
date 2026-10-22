using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Signing;

// git's %G? letters: G good, B bad, U good with unknown validity, X good but expired, Y good by an expired key,
// R good by a revoked key, E cannot be checked (key or tool missing), N no signature.
public enum SignatureStatus
{
    None,
    Good,
    Bad,
    UnknownValidity,
    Expired,
    ExpiredKey,
    Revoked,
    CannotCheck,
}

// Signer is %GS (a GPG user id or the SSH principal matched in gpg.ssh.allowedSignersFile); KeyId is %GK (a GPG key
// id or an SSH key fingerprint). Both are null when git prints nothing.
public sealed record CommitSignature(string Sha, SignatureStatus Status, string? Signer, string? KeyId);

public static class GitSigning
{
    // Verifies each commit with the user's gpg or ssh-keygen setup; keys are full SHAs as git prints them. SSH
    // signatures read as None while gpg.ssh.allowedSignersFile is unset (git prints an error and "N").
    public static async Task<IReadOnlyDictionary<string, CommitSignature>> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> shas,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(shas);
        if (shas.Count == 0)
            return new Dictionary<string, CommitSignature>(StringComparer.Ordinal);

        var input = new StringBuilder();
        foreach (var sha in shas)
        {
            // Full object ids only: --stdin reads a line starting with '-' as an option, "HEAD", "^x" or "a..b" would
            // read other commits than the keys promise, and a shorter hex string that is also a ref name means the ref.
            if (sha is null || sha.Length != layout.ObjectIdHexLength || !sha.All(char.IsAsciiHexDigit))
                throw new ArgumentException($"'{sha}' is not a full commit id.", nameof(shas));
            input.Append(sha).Append('\n');
        }

        // --no-show-signature keeps log.showSignature from printing verification text into the records.
        var run = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    ["log", "--no-show-signature", "--stdin", "--no-walk=unsorted", "-z", "--format=%H%x00%G?%x00%GS%x00%GK"]
                )
                {
                    StandardInput = Encoding.UTF8.GetBytes(input.ToString()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!run.Success)
            throw new GitCommandException(run);
        return Parse(run.OutputText);
    }

    // -z ends each record with NUL and the format puts NUL between its four fields, so the output is a flat list of
    // fields in groups of four.
    internal static IReadOnlyDictionary<string, CommitSignature> Parse(string output)
    {
        var signatures = new Dictionary<string, CommitSignature>(StringComparer.Ordinal);
        if (output.Length == 0)
            return signatures;

        var fields = output.Split('\0');
        var count = fields.Length - (output.EndsWith('\0') ? 1 : 0);
        if (count % 4 != 0)
            throw new FormatException($"Unexpected signature output: {output}");

        for (var i = 0; i < count; i += 4)
        {
            var status =
                fields[i + 1].Length == 1
                    ? MapStatus(fields[i + 1][0])
                    : throw new FormatException($"Unexpected signature status '{fields[i + 1]}'.");
            signatures[fields[i]] = new CommitSignature(
                fields[i],
                status,
                fields[i + 2].Length == 0 ? null : fields[i + 2],
                fields[i + 3].Length == 0 ? null : fields[i + 3]
            );
        }
        return signatures;
    }

    internal static SignatureStatus MapStatus(char code) =>
        code switch
        {
            'G' => SignatureStatus.Good,
            'B' => SignatureStatus.Bad,
            'U' => SignatureStatus.UnknownValidity,
            'X' => SignatureStatus.Expired,
            'Y' => SignatureStatus.ExpiredKey,
            'R' => SignatureStatus.Revoked,
            'E' => SignatureStatus.CannotCheck,
            'N' => SignatureStatus.None,
            _ => throw new FormatException($"Unexpected signature status '{code}'."),
        };
}
