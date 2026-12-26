using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// Makes the options of a connection of what <c>ssh_config</c> files say about a host, so that a host the user reaches with
/// <c>ssh name</c> is reached by the same name here: its address, its jump hosts, its keys, its algorithms and its forwards.
/// </summary>
/// <remarks>
/// <para>
/// It opens no connection. The files are read again for each host, so a change to them counts at once. What they do not set keeps
/// the module's default, not OpenSSH's.
/// </para>
/// <para>
/// This module does not apply every option of OpenSSH. Where leaving a line out could send the connection elsewhere, offer an
/// algorithm that the file excludes, or check the key of the host less, the host is not resolved: the
/// <see cref="SshConfigurationException"/> names every such line, <c>ProxyCommand</c> above all. Every other line that is not
/// applied is in <see cref="SshResolvedHost.NotApplied"/>. The README of the module lists the options.
/// </para>
/// <para>
/// The algorithms are those of <see cref="Transport.SshAlgorithms.Modern"/>, changed by the lines that name some. One that
/// <see cref="Transport.SshAlgorithms.Legacy"/> alone holds is allowed where such a line of the user's file writes its name out,
/// as <c>HostKeyAlgorithms +ssh-rsa</c> does: there the user makes the exception for that host. A pattern never stands for one,
/// and a line allows nothing that it does not name, so the connect to a host that needs more still ends in an
/// <see cref="Transport.SshAlgorithmException"/>, or, where it is the login that needs <c>ssh-rsa</c>, in an
/// <see cref="Authentication.SshAuthenticationException"/>, whose message does not name it. A
/// <c>RequiredRSASize</c> of the user's file counts from 1,024 on. Each line that allows such an algorithm, or an RSA key of
/// less than 2,048 bits, is logged as a warning.
/// </para>
/// <para>
/// The system's file allows nothing of that, because nobody who uses the application made the exception. <c>ssh</c> makes no such
/// difference, so it may reach an old server that is refused here. The names of such algorithms are left out of a line of that
/// file, a line that names nothing else leaves the module's own list in force, and a <c>RequiredRSASize</c> of less than 2,048
/// counts as 2,048. The line is in <see cref="SshResolvedHost.NotApplied"/>. A line that adds such a name with <c>+</c> or
/// <c>^</c>, that has nothing else to offer, or that asks for such a size is logged as a warning too, which says how the user or
/// the application allows it for one server. A plain list with other names is not, because the policies that RHEL and Fedora ship
/// have some in it for every host. <see cref="SshConfiguration"/> says which file is whose.
/// </para>
/// <para>
/// One resolver serves the whole application, from any thread and with any number of calls at once. Make one, because the hosts
/// that it resolves share what is asked about a host key: when several connections go through one new jump host, the application
/// is asked about its key once.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshHostResolver
{
    private const string Refusal = "RefuseConnection";

    private readonly SshConfiguration _configuration;
    private readonly SshHostResolverTrust _trust = new();

    /// <summary>Makes a resolver over <c>ssh_config</c> files.</summary>
    /// <param name="configuration">
    /// The files, or null for those OpenSSH reads for the current user. Its <see cref="SshConfiguration.Limits"/> also become
    /// those of the connections.
    /// </param>
    public SshHostResolver(SshConfiguration? configuration = null) => _configuration = configuration ?? new SshConfiguration();

    /// <summary>
    /// The logger for the lines that <see cref="AllowUnapplied"/> lets pass, for those that name what only an old server needs,
    /// for the certificates beside key files that are of no use, for the <c>known_hosts</c> files and for the connections, or
    /// null, the default, for none. It must not block.
    /// </summary>
    public ISimpleLogger? Logger { get; init; }

    /// <summary>
    /// Asked about a host key that the <c>known_hosts</c> files do not trust, as <see cref="KnownHostsVerifier"/> asks. Null, the
    /// default, rejects such a key.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Without <c>StrictHostKeyChecking</c> it is asked about the key of a new host and about one that has changed. With
    /// <c>ask</c> a key that has changed is rejected without a question, and with <c>yes</c> or <c>BatchMode yes</c> nobody is
    /// asked at all. With <c>accept-new</c>, <c>no</c> and <c>off</c> the key of a new host is stored without a question, and one
    /// that has changed is rejected.
    /// </para>
    /// <para>
    /// Those three words have an exception, which <c>ssh</c> does not make. Where a <c>@cert-authority</c> line covers a new
    /// host that has shown no certificate, or one that does not count, its key is not stored unasked: this is asked, and told the
    /// <see cref="HostKeyPrompt.CertificateProblem"/>. Without it, or with <c>BatchMode yes</c>, the key is rejected. A line
    /// <c>@cert-authority *</c> covers every host.
    /// </para>
    /// <para>
    /// The <see cref="HostKeyContext.Endpoint"/> that it is asked about is the host the key belongs to and the port it was
    /// reached on. Where a file gives the host a <c>HostKeyAlias</c>, it is the alias with port 22, under which the key is looked
    /// up and stored.
    /// </para>
    /// </remarks>
    public Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? ConfirmHostKey { get; init; }

    /// <summary>
    /// Told when a key that was to be remembered could not be stored, as for <see cref="KnownHostsVerifier.WriteFailed"/>. Null,
    /// the default, tells nobody.
    /// </summary>
    public Action<KnownHostsWriteFailure>? KnownHostsWriteFailed { get; init; }

    /// <summary>
    /// Gives the passphrase of a key file, as for <see cref="SshPublicKeyAuthentication"/>. Null, the default, passes over a
    /// file that needs one, and so does <c>BatchMode yes</c>.
    /// </summary>
    public Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? AskPassphrase { get; init; }

    /// <summary>
    /// Gives the password of the user, as for <see cref="SshPasswordAuthentication"/>. Null, the default, does not log in with a
    /// password, and neither does <c>BatchMode yes</c>.
    /// </summary>
    public Func<SshPasswordRequest, CancellationToken, ValueTask<RemoteSecret?>>? AskPassword { get; init; }

    /// <summary>
    /// Asked for a new password when the server says that the old one has expired, as for
    /// <see cref="SshPasswordAuthentication.ChangePassword"/>. Null, the default, gives the method up then.
    /// </summary>
    public Func<SshPasswordChangeRequest, CancellationToken, ValueTask<RemoteSecret?>>? ChangePassword { get; init; }

    /// <summary>
    /// Answers the questions of a server, as for <see cref="SshKeyboardInteractiveAuthentication"/>. Null, the default, does not
    /// log in that way, and neither does <c>BatchMode yes</c>.
    /// </summary>
    public Func<SshInteractiveRequest, CancellationToken, ValueTask<IReadOnlyList<RemoteSecret>?>>? AnswerPrompts { get; init; }

    /// <summary>
    /// Told when the SSH agent is asked to sign with a security key, whose user may have to touch it, as for
    /// <see cref="SshAgentAuthentication.SecurityKeyWait"/>. Null, the default, tells nobody, and the login waits all the same.
    /// </summary>
    public Action<SshSecurityKeyWait>? SecurityKeyWait { get; init; }

    /// <summary>
    /// Whether a host is resolved although a line that must not be passed over is not applied. The default is false.
    /// </summary>
    /// <remarks>
    /// With true each such line is logged as a warning, and the module's own default takes its place: with a <c>ProxyCommand</c>
    /// the connection goes straight to the host. Each is in <see cref="SshResolvedHost.NotApplied"/> too, with
    /// <see cref="SshUnappliedDirective.IsSecurityRelevant"/>. <c>RefuseConnection</c> stops the resolver all the same.
    /// </remarks>
    public bool AllowUnapplied { get; init; }

    /// <summary>Resolves a host by the name that a person would give to <c>ssh</c>.</summary>
    /// <param name="host">The name: an alias of the files, a host name or an address.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What to connect with. The work is done on the thread pool.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="host"/> is no name that <see cref="SshConfigurationQuery"/> takes.
    /// </exception>
    /// <exception cref="SshConfigurationException">
    /// As for <see cref="ResolveAsync(SshConfigurationQuery, CancellationToken)"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SshResolvedHost> ResolveAsync(string host, CancellationToken cancellationToken = default) =>
        ResolveAsync(new SshConfigurationQuery(host), cancellationToken);

    /// <summary>Resolves a host.</summary>
    /// <remarks>
    /// The key files that the files name are looked at, because their public halves pick the keys of the SSH agent that are
    /// offered first. The certificates are read too: those of the <c>CertificateFile</c> lines or, without such a line, those
    /// beside the key files. No passphrase is asked for, and the agent is not asked for anything yet.
    /// </remarks>
    /// <param name="query">The host, and what a command line of <c>ssh</c> would say of it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What to connect with. The work is done on the thread pool.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
    /// <exception cref="SshConfigurationException">
    /// <para>
    /// A file could not be read, or a line in effect for the host or for one of its jump hosts is malformed. The jump hosts go in
    /// a circle, or are more than <see cref="RemoteLimits.MaxJumpHosts"/>.
    /// </para>
    /// <para>
    /// Or lines that must not be passed over are not applied: they are in <see cref="SshConfigurationException.NotApplied"/>, all
    /// of them. <see cref="AllowUnapplied"/> lets them pass, but for a <c>RefuseConnection</c>, whose text is in the message.
    /// </para>
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SshResolvedHost> ResolveAsync(SshConfigurationQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return ConfigurationMachine.WaitAsync(
            Task.Run(() => ResolveHereAsync(query, cancellationToken), cancellationToken),
            cancellationToken
        );
    }

    private async Task<SshResolvedHost> ResolveHereAsync(SshConfigurationQuery query, CancellationToken cancellationToken)
    {
        List<SshHostResolverLines> chain = await ReadChainAsync(query, cancellationToken).ConfigureAwait(false);
        List<SshConnectionOptions> options = [];
        IReadOnlyList<SshForwardRequest> forwards = [];
        (SshShellOptions Shell, SshCommandOptions CommandOptions, string? Command) session = (
            new SshShellOptions(),
            new SshCommandOptions(),
            null
        );
        foreach (SshHostResolverLines lines in chain)
        {
            SshAgentConnector? agent = SshHostResolverAgents.ReadIdentityAgent(lines);
            options.Add(await MakeOptionsAsync(lines, options.LastOrDefault(), agent, cancellationToken).ConfigureAwait(false));

            // What is left at the end is the last host's, the one that was asked for.
            forwards = SshHostResolverForwards.Read(lines);
            session = SshHostResolverShell.Read(lines, agent, cancellationToken);
        }

        List<SshUnappliedDirective> notApplied = [.. chain.SelectMany(static lines => lines.NotApplied)];
        Judge(notApplied);
        foreach (string warning in chain.SelectMany(static lines => lines.Warnings).Distinct())
        {
            RemoteDiagnostics.Log(Logger, LogLevel.Warning, warning);
        }

        return new SshResolvedHost(
            options[^1],
            options[..^1].AsReadOnly(),
            forwards,
            session.Shell,
            session.CommandOptions,
            session.Command,
            notApplied.AsReadOnly()
        );
    }

    // The hosts in the order in which they are dialled, the one that was asked for last.
    private async Task<List<SshHostResolverLines>> ReadChainAsync(
        SshConfigurationQuery query,
        CancellationToken cancellationToken
    )
    {
        int most = _configuration.Limits.MaxJumpHosts;
        List<SshHostResolverLines> chain = [await ReadAsync(query, isJumpHost: false, cancellationToken).ConfigureAwait(false)];

        // The first host of a list is dialled as its own lines say, which may name jump hosts again.
        while (chain[0].Find("ProxyJump") is { } jump && !ConfigurationCheck.IsNone(jump.Arguments[0]))
        {
            IReadOnlyList<(string? User, string Host, int? Port)> hops =
                ConfigurationValues.ReadJump(jump.Arguments[0]) ?? throw SshHostResolverLines.Refuse(jump);
            if (hops.Count > most - (chain.Count - 1))
            {
                throw ConfigurationText.Fail(
                    jump,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{nameof(RemoteLimits.MaxJumpHosts)} is {most}; the way to the host has more jump hosts."
                    )
                );
            }

            List<SshHostResolverLines> read = [];
            foreach ((string? user, string host, int? port) in hops)
            {
                var hop = new SshConfigurationQuery(host)
                {
                    UserName = user,
                    Port = port,
                    SessionType = SshSessionType.None,
                    Jump = read.Count == 0 ? null : TakeFront(jump, read.Count),
                };
                read.Add(await ReadAsync(hop, isJumpHost: true, cancellationToken).ConfigureAwait(false));
            }

            chain.InsertRange(0, read);
            RequireNoCircle(chain, jump);
        }

        return chain;
    }

    private async Task<SshHostResolverLines> ReadAsync(
        SshConfigurationQuery query,
        bool isJumpHost,
        CancellationToken cancellationToken
    )
    {
        SshHostConfiguration read = await _configuration.EvaluateHereAsync(query, cancellationToken).ConfigureAwait(false);
        return new SshHostResolverLines(read, _configuration.Machine, _configuration.Limits, isJumpHost);
    }

    // The ProxyJump of a host in the middle of a list: the part of the list in front of it, as `ssh -J` gives it to the ssh that
    // dials the host. Its values are in place already, so what looks like a token in one is none.
    private static SshDirective TakeFront(SshDirective jump, int count)
    {
        string front = string.Join(',', jump.Arguments[0].Split(',').Take(count));
        return jump with { Arguments = [front.Replace("%", "%%", StringComparison.Ordinal)] };
    }

    private static void RequireNoCircle(List<SshHostResolverLines> chain, SshDirective jump)
    {
        HashSet<(string Host, int Port, string UserName)> seen = [];
        foreach (SshHostResolverLines lines in chain)
        {
            SshHostConfiguration one = lines.Configuration;
            if (!seen.Add((one.HostName, one.Port, one.UserName)))
            {
                throw ConfigurationText.Fail(
                    jump,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"the jump hosts go in a circle: {RemoteText.Escape(one.HostName)} port {one.Port} is on the way twice."
                    )
                );
            }
        }
    }

    private async Task<SshConnectionOptions> MakeOptionsAsync(
        SshHostResolverLines lines,
        SshConnectionOptions? jumpHost,
        SshAgentConnector? agent,
        CancellationToken cancellationToken
    )
    {
        SshHostConfiguration read = lines.Configuration;
        RequireTarget(read);
        var options = new SshConnectionOptions(
            read.HostName,
            read.UserName,
            _trust.Read(lines, ConfirmHostKey, KnownHostsWriteFailed, Logger)
        )
        {
            Port = read.Port,
            Authentication = await SshHostResolverLogin.ReadAsync(this, lines, agent, cancellationToken).ConfigureAwait(false),
            Algorithms = SshHostResolverAlgorithms.Read(lines),
            Route = SshHostResolverRoute.Read(lines, jumpHost),
            Limits = lines.Limits,
            Logger = Logger,
        };
        SshHostResolverTimes.Apply(lines, options);
        return options;
    }

    // The names in the files are checked as they are read. What is left is the one that was asked for, when it stands for itself,
    // and the name of the local user.
    private static void RequireTarget(SshHostConfiguration read)
    {
        string host = RemoteText.Escape(read.HostName);
        try
        {
            _ = new RemoteEndpoint(read.HostName, read.Port);
        }
        catch (ArgumentException error)
        {
            throw new SshConfigurationException($"The files name no host for {host}, and it cannot be one itself.", [], error);
        }

        if (read.UserName.Length == 0)
        {
            throw new SshConfigurationException($"The files name no user for {host}, and the local one has no name.", []);
        }
    }

    // Stops at the lines that must not be passed over, or says of each that it was.
    private void Judge(List<SshUnappliedDirective> notApplied)
    {
        List<SshUnappliedDirective> relevant = notApplied.FindAll(static one => one.IsSecurityRelevant);
        List<SshUnappliedDirective> refusals = relevant.FindAll(static one => one.Directive.Keyword == Refusal);
        List<SshUnappliedDirective> stopping = AllowUnapplied ? refusals : relevant;
        if (stopping.Count > 0)
        {
            // What a file says to whoever tries comes before what this module lacks.
            string message = Describe(refusals.Count > 0 ? refusals[0] : stopping[0]);
            string others =
                stopping.Count == 1
                    ? ""
                    : string.Create(CultureInfo.InvariantCulture, $" More such lines: {stopping.Count - 1}.");
            throw new SshConfigurationException(message + others, stopping.AsReadOnly());
        }

        foreach (SshUnappliedDirective passed in relevant)
        {
            RemoteDiagnostics.Log(Logger, LogLevel.Warning, Describe(passed));
        }
    }

    private static string Describe(SshUnappliedDirective one)
    {
        string line = ConfigurationText.At(one.Directive.File, one.Directive.Line);
        return one.Directive.Keyword == Refusal
            ? $"{line}: {one.Reason}"
            : $"{line}: {RemoteText.Escape(one.Directive.Keyword)} is not applied to {RemoteText.Escape(one.Host)}. {one.Reason}";
    }
}
