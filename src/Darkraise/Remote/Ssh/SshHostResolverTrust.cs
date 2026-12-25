using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Remote.Ssh;

// Who judges the host keys. A resolver keeps one verifier for each set of files and rules, because the connects that share one
// ask once about a key: two hosts behind one new jump host show the same.
[Experimental("DRREMOTE001")]
internal sealed class SshHostResolverTrust
{
    private readonly ConcurrentDictionary<Rules, KnownHostsVerifier> _verifiers = new();

    // What becomes of a key that the files do not trust.
    private enum Answers
    {
        // The application is asked about each.
        Ask,

        // It is asked about that of a new host. That of a known host has changed, and is rejected.
        AskAboutNew,

        // That of a new host is stored. A host that an authority covers should have shown a certificate that counts, so it is
        // not simply new: the application is asked about it.
        StoreNew,

        // The same without a question, so that the key of a host which an authority covers is rejected.
        StoreNewUnasked,

        Reject,
    }

    public IHostKeyVerifier Read(
        SshHostResolverLines lines,
        Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? confirm,
        Action<KnownHostsWriteFailure>? writeFailed,
        ISimpleLogger? logger
    )
    {
        // Any user of a Windows machine can make the folder of the system's files where OpenSSH is not installed.
        ConfigurationMachine machine = lines.Machine;
        string? systemDirectory = machine.IsWindows ? null : machine.SystemDirectory;
        KnownHostsFile?[] own = Open(lines, "UserKnownHostsFile", machine.UserDirectory, "known_hosts");
        KnownHostsFile?[] system = Open(lines, "GlobalKnownHostsFile", systemDirectory, "ssh_known_hosts");

        // A first file that is none takes no key, and the second does not stand in for it.
        KnownHostsFile? written = own.FirstOrDefault();
        KnownHostsFile[] others = [.. own.Skip(1).Concat(system).OfType<KnownHostsFile>()];
        var rules = new Rules(
            written?.Path,
            string.Join('\0', others.Select(static file => file.Path)),
            lines.ReadFlag("HashKnownHosts", otherwise: false),
            ReadAnswers(lines)
        );
        KnownHostsVerifier verifier = _verifiers.GetOrAdd(
            rules,
            _ => new KnownHostsVerifier(written, PromptOf(rules.Answers, confirm))
            {
                HashNewHosts = rules.HashesHosts,
                Logger = logger,
                ReadOnlyFiles = others,
                WriteFailed = writeFailed,
            }
        );
        return lines.Find("HostKeyAlias") is { } alias
            ? new ConfiguredHostKeyVerifier(verifier, new RemoteEndpoint(alias.Arguments[0], 22))
            : verifier;
    }

    // The files of an option, or the two that it has by default in a directory. Null stands for a name that is no file.
    private static KnownHostsFile?[] Open(SshHostResolverLines lines, string keyword, string? directory, string name)
    {
        if (lines.Find(keyword) is { } directive)
        {
            return
            [
                .. directive.Arguments.Select(path =>
                    IsNoFile(path) ? null : SshHostResolverLines.Require(directive, () => new KnownHostsFile(path, lines.Limits))
                ),
            ];
        }

        return directory is null
            ? []
            :
            [
                new KnownHostsFile(lines.Machine.Join(directory, name), lines.Limits),
                new KnownHostsFile(lines.Machine.Join(directory, $"{name}2"), lines.Limits),
            ];
    }

    // The two devices are what people name to keep no file. A write to one would fail, or replace it.
    private static bool IsNoFile(string path) =>
        ConfigurationCheck.IsNone(path) || path == "/dev/null" || ConfigurationValues.IsWord(path, "NUL");

    private static Answers ReadAnswers(SshHostResolverLines lines)
    {
        string? strict = lines.ReadWord("StrictHostKeyChecking", "yes", "true", "ask", "accept-new", "no", "false", "off");
        if (strict is "no" or "false" or "off" && lines.Find("StrictHostKeyChecking") is { } directive)
        {
            lines.Report(directive, "This module rejects a key that has changed all the same.", isStricter: true);
        }

        Answers answers = strict switch
        {
            null => Answers.Ask,
            "ask" => Answers.AskAboutNew,
            "yes" or "true" => Answers.Reject,
            _ => Answers.StoreNew,
        };
        if (!lines.ReadFlag("BatchMode", otherwise: false))
        {
            return answers;
        }

        return answers == Answers.StoreNew ? Answers.StoreNewUnasked : Answers.Reject;
    }

    private static Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? PromptOf(
        Answers answers,
        Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? confirm
    ) =>
        answers switch
        {
            Answers.Ask => confirm,
            Answers.AskAboutNew when confirm is not null => (prompt, cancellationToken) =>
                prompt.Status == HostKeyStatus.Unknown
                    ? confirm(prompt, cancellationToken)
                    : ValueTask.FromResult(HostKeyAnswer.Reject),
            Answers.StoreNew => (prompt, cancellationToken) => StoreNewAsync(prompt, confirm, cancellationToken),
            Answers.StoreNewUnasked => static (prompt, cancellationToken) =>
                StoreNewAsync(prompt, confirm: null, cancellationToken),
            _ => null,
        };

    private static ValueTask<HostKeyAnswer> StoreNewAsync(
        HostKeyPrompt prompt,
        Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? confirm,
        CancellationToken cancellationToken
    ) =>
        prompt switch
        {
            { Status: HostKeyStatus.Unknown, CertificateProblem: null } => ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember),
            { Status: HostKeyStatus.Unknown } when confirm is not null => confirm(prompt, cancellationToken),
            _ => ValueTask.FromResult(HostKeyAnswer.Reject),
        };

    private readonly record struct Rules(string? Written, string ReadOnly, bool HashesHosts, Answers Answers);
}
