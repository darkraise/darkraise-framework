using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Sample;

/// <summary>
/// The command <c>connect</c>: a shell on a host that is named as for <c>ssh</c>, by the user's own files and with the questions
/// that an application puts to its user.
/// </summary>
/// <param name="arguments">The command line.</param>
/// <param name="terminal">The terminal that the shell and the questions share.</param>
/// <param name="files">The files of the user, for what the command line does not name.</param>
/// <param name="passwords">What remembers the password of the host, or null, for which every password is asked for.</param>
internal sealed class Connect(ConnectArguments arguments, ITerminal terminal, UserFiles files, IPasswordMemory? passwords = null)
{
    /// <summary>The exit code of <c>ssh</c> for everything but the end of the shell itself.</summary>
    private const int NoStatus = 255;

    private const byte EndOfInput = 0x04;

    // What Legacy allows and Modern does not, for whoever is asked about it.
    private static readonly string WeakNames = string.Join(
        ", ",
        SshAlgorithms
            .Legacy.KeyExchanges.Except(SshAlgorithms.Modern.KeyExchanges)
            .Select(SshAlgorithms.NameOf)
            .Concat(SshAlgorithms.Legacy.HostKeys.Except(SshAlgorithms.Modern.HostKeys).Select(SshAlgorithms.NameOf))
            .Concat(SshAlgorithms.Legacy.Ciphers.Except(SshAlgorithms.Modern.Ciphers).Select(SshAlgorithms.NameOf))
            .Concat(SshAlgorithms.Legacy.Macs.Except(SshAlgorithms.Modern.Macs).Select(SshAlgorithms.NameOf))
    );

    /// <summary>Connects, and runs the shell to its end.</summary>
    /// <param name="cancellationToken">Ends the connection, whatever it is doing.</param>
    /// <returns>The status of the shell, or 255.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        // Ctrl+C at a question cancels it too.
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var questions = new Questions(terminal, cancel);
        SshResolvedHost? host = null;
        try
        {
            host = await ResolveAsync(questions, cancel.Token);
            // They are disposed in the other order: the shell, then its connection and those to the jump hosts.
            await using SshConnection connection = await ConnectAsync(host, questions, cancel.Token);
            Describe(connection.Info, questions);
            if (passwords is not null)
            {
                await passwords.KeepAsync(host, connection.Info.AuthenticationAttempts, questions, cancel.Token);
            }

            host.ShellOptions.Terminal.Size = terminal.Size;
            await using SshShell shell = await connection.OpenShellAsync(host.ShellOptions, cancel.Token);
            TerminalExit exit = await RunShellAsync(shell, host.ShellOptions.Terminal.Size, cancel.Token);
            if (exit.ExitCode is { } status)
            {
                return status;
            }

            questions.Say(
                exit.Signal is { } signal
                    ? $"The shell was ended by the signal {RemoteText.Escape(signal)}."
                    : "The shell has ended without a status."
            );
        }
        catch (Exception) when (cancel.IsCancellationRequested)
        {
            // Whatever it was, it comes of the cancel.
            await questions.EndAsync();
            questions.Say("cancelled");
            await DropRefusedAsync(host, null, questions);
        }
        catch (Exception failure)
        {
            await questions.EndAsync();
            Describe(failure, questions);
            await DropRefusedAsync(host, failure is SshAuthenticationException refused ? refused.Attempts : [], questions);
        }

        return NoStatus;
    }

    // On every way out, for a refused password that stays would go out again at the next connect, until the account is locked.
    private Task DropRefusedAsync(
        SshResolvedHost? host,
        IReadOnlyList<SshAuthenticationAttempt>? attempts,
        Questions questions
    ) => passwords is not null && host is not null ? passwords.DropRefusedAsync(host, attempts, questions) : Task.CompletedTask;

    private async Task<SshResolvedHost> ResolveAsync(Questions questions, CancellationToken cancellationToken)
    {
        SshConfiguration configuration = arguments.Configuration is { } file ? new SshConfiguration(file) : files.Configuration();
        SshResolvedHost? host = null;
        // An application has one resolver for all its connects. This program makes one connect.
        var resolver = new SshHostResolver(configuration)
        {
            ConfirmHostKey = questions.ConfirmHostKeyAsync,
            KnownHostsWriteFailed = questions.ShowWriteFailure,
            AskPassphrase = questions.AskPassphraseAsync,
            AskPassword = (request, token) =>
                passwords is not null && host is not null && IsOfTarget(request, host)
                    ? passwords.AskAsync(host, request, questions, token)
                    : questions.AskPasswordAsync(request, token),
            AnswerPrompts = questions.AnswerPromptsAsync,
            SecurityKeyWait = questions.ShowSecurityKeyWait,
        };

        // It throws at a line that must not be passed over. The others that are not applied are only named.
        host = await resolver.ResolveAsync(arguments.Host, cancellationToken);
        foreach (SshUnappliedDirective line in host.NotApplied)
        {
            questions.Say(Describe(line));
        }

        // What the shell draws is for the terminal that this program runs in, unless the files say otherwise.
        if (
            terminal.TerminalType is { } type
            && !NamesTerminal(await configuration.EvaluateAsync(arguments.Host, cancellationToken))
        )
        {
            host.ShellOptions.Terminal.TerminalType = type;
        }

        if (host.Forwards.Count > 0)
        {
            questions.Say($"The files ask for {host.Forwards.Count} forwards. This program opens none.");
        }

        if (host.RemoteCommand is not null && host.ShellOptions.Command is null)
        {
            questions.Say("The files ask for a command without a terminal. This program opens a shell in its place.");
        }

        SshConnectionOptions[] hops = [.. host.JumpHosts, host.Options];
        foreach (SshConnectionOptions hop in hops)
        {
            hop.Banner = questions.ShowBanner;
        }

        if (arguments.KnownHosts is { } path)
        {
            // One for all hosts of the way, because they share the file.
            var verifier = new KnownHostsVerifier(new KnownHostsFile(path), questions.ConfirmHostKeyAsync)
            {
                WriteFailed = questions.ShowWriteFailure,
            };
            foreach (SshConnectionOptions hop in hops)
            {
                hop.HostKeyVerifier = verifier;
            }
        }

        // A key or an agent of the command line takes the place of those of the files, so that a server which hangs up after
        // a few keys is not offered the others first.
        List<SshAuthenticationMethod> named = [];
        if (arguments.KeyFile is { } key)
        {
            named.Add(new SshPublicKeyAuthentication([key], questions.AskPassphraseAsync));
        }

        if (arguments.Agent is { } agent)
        {
            named.Add(new SshAgentAuthentication(agent) { SecurityKeyWait = questions.ShowSecurityKeyWait });
        }

        if (named.Count > 0)
        {
            host.Options.Authentication =
            [
                .. named,
                .. host.Options.Authentication.Where(static method =>
                    method is not (SshPublicKeyAuthentication or SshAgentAuthentication)
                ),
            ];
        }

        // Of the host that was asked for alone. A jump host gets it from its own block of the ssh_config file.
        if (arguments.IsLegacy)
        {
            host.Options.Algorithms = SshAlgorithms.Legacy;
        }

        return host;
    }

    // Whether SetEnv has a TERM, which the resolver has taken then. The first line of a keyword counts.
    private static bool NamesTerminal(SshHostConfiguration files) =>
        files
            .Directives.FirstOrDefault(static line => line.Keyword.Equals("SetEnv", StringComparison.OrdinalIgnoreCase))
            ?.Arguments.Any(static variable =>
                variable.StartsWith("TERM=", StringComparison.Ordinal) && variable.Length > "TERM=".Length
            ) == true;

    // Asks once about an old host, where weak algorithms would help or might. Nothing stores the answer: it may be an old server,
    // or somebody on the way to it who wants the person to give in, and that is another question at each connect.
    private async Task<SshConnection> ConnectAsync(SshResolvedHost host, Questions questions, CancellationToken cancellationToken)
    {
        SshConnectionOptions options = host.Options;
        SshAlgorithms allowed;
        try
        {
            return await SshConnection.ConnectAsync(options, cancellationToken);
        }
        catch (SshAlgorithmException refused) when (refused.LegacyWouldHelp && IsTarget(refused, options))
        {
            questions.Say(refused.Message);
            questions.Say($"Weak algorithms would reach it: {WeakNames}, and RSA keys from 1,024 bits.");
            allowed = SshAlgorithms.Legacy;
        }
        catch (SshAuthenticationException refused) when (refused.LegacyMightHelp && IsTarget(refused, options))
        {
            questions.Say(refused.Message);
            await DropRefusedAsync(host, refused.Attempts, questions);
            questions.Say("It may take a key by the weak algorithm ssh-rsa alone, which signs with SHA-1.");
            allowed = options.Algorithms with { UserKeys = [.. options.Algorithms.UserKeys, SshSignatureAlgorithm.RsaSha1] };
        }

        questions.Say("The host may be old, or somebody on the way to it wants you to give in.");
        if (!await questions.ConfirmAsync("Allow that for this one connect?", cancellationToken))
        {
            throw new RemoteException("Nothing weak was allowed, and the host has nothing else.", isTransient: false);
        }

        options.Algorithms = allowed;
        return await SshConnection.ConnectAsync(options, cancellationToken);
    }

    // The exception of a jump host names that one, and a yes would weaken the wrong connection.
    private static bool IsTarget(RemoteException refused, SshConnectionOptions options) =>
        refused.Endpoint == new RemoteEndpoint(options.Host, options.Port);

    // Nobody says what became of a password at a jump host, so only that of the target is remembered. A jump host that looks like
    // the target, by the same private address in two networks, would get the target's: nothing is remembered then.
    private static bool IsOfTarget(SshPasswordRequest request, SshResolvedHost host)
    {
        return IsAt(host.Options) && !host.JumpHosts.Any(IsAt);

        bool IsAt(SshConnectionOptions options) =>
            request.UserName == options.UserName && request.Endpoint == new RemoteEndpoint(options.Host, options.Port);
    }

    private static void Describe(SshConnectionInfo info, Questions questions)
    {
        string cipher = SshAlgorithms.NameOf(info.CipherToServer);
        string mac = info.MacToServer is { } algorithm ? $" with {SshAlgorithms.NameOf(algorithm)}" : "";
        questions.Say($"Connected to {RemoteText.Escape(info.ServerIdentification)}");
        questions.Say(
            $"    host key  {info.HostKey.KeyType} {info.HostKey.Fingerprint}, by {SshAlgorithms.NameOf(info.HostKeyAlgorithm)}"
        );
        questions.Say($"    keys by   {SshAlgorithms.NameOf(info.KeyExchange)}, then {cipher}{mac}");
        questions.Say($"    login by  {info.AuthenticationMethod}");
        if (info.UsesLegacy)
        {
            string names = info.LegacyAlgorithms.Count > 0 ? string.Join(", ", info.LegacyAlgorithms) : "a short RSA key";
            questions.Say($"    WEAK      {names}");
        }
    }

    // Lines without a stack trace. The module escapes what its messages quote.
    private static void Describe(Exception failure, Questions questions)
    {
        questions.Say(
            failure is RemoteException
                ? failure.Message
                : $"{failure.GetType().Name}: {RemoteText.Escape(failure.Message, keepLineBreaks: true)}"
        );
        switch (failure)
        {
            case SshConfigurationException refused:
                foreach (SshUnappliedDirective line in refused.NotApplied)
                {
                    questions.Say(Describe(line));
                }

                break;
            case SshHostKeyException { Status: HostKeyStatus.Changed }:
                questions.Say(
                    "Somebody may be in between. Whoever knows why the key has changed takes the old one out of the file."
                );
                break;
            case SshAlgorithmException { LegacyWouldHelp: true, Endpoint: { } host }:
                questions.Say(
                    $"Nobody is asked about a jump host: the block of {RemoteText.Escape(host.Host)} in the ssh_config file allows it."
                );
                break;
        }
    }

    // As it stands in the file, whose author chose it.
    private static string Describe(SshUnappliedDirective line)
    {
        string keyword = RemoteText.Escape(line.Directive.Keyword);
        return $"{RemoteText.Escape(line.Directive.File)} line {line.Directive.Line}: {keyword} is not applied. {line.Reason}";
    }

    // Three flows: what the shell writes, which ends all of them, what is typed, and the size of the window.
    private async Task<TerminalExit> RunShellAsync(SshShell shell, TerminalSize size, CancellationToken cancellationToken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using (terminal.EnterRawMode(dropsInput: false))
        {
            Task input = SendInputAsync(shell, end.Token);
            Task sizes = SendSizesAsync(shell, size, end.Token);
            try
            {
                byte[] buffer = new byte[32 * 1024];
                while (await shell.ReadAsync(buffer, cancellationToken) is > 0 and int count)
                {
                    await terminal.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                }
            }
            finally
            {
                await end.CancelAsync();
                await Task.WhenAll(input, sizes);
            }
        }

        return await shell.Completion.WaitAsync(cancellationToken);
    }

    // Ctrl+C is a key like any other here, and the shell on the host acts on it.
    private async Task SendInputAsync(SshShell shell, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[4 * 1024];
        byte last = (byte)'\n';
        try
        {
            while (await terminal.ReadAsync(buffer, cancellationToken) is > 0 and int count)
            {
                last = buffer[count - 1];
                await shell.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
            }

            // A terminal has no end of its input. Ctrl+D at the start of a line is what a person types for it.
            byte[] over = last is (byte)'\n' or (byte)'\r' ? [EndOfInput] : [(byte)'\n', EndOfInput];
            await shell.WriteAsync(over, cancellationToken);
        }
        catch (Exception error) when (IsEndOfShell(error))
        {
            // The flow that reads the shell's output says so.
        }
    }

    private async Task SendSizesAsync(SshShell shell, TerminalSize size, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                size = await terminal.WaitForSizeAsync(size, cancellationToken);
                await shell.ResizeAsync(size, cancellationToken);
            }
        }
        catch (Exception error) when (IsEndOfShell(error)) { }
    }

    private static bool IsEndOfShell(Exception error) =>
        error is IOException or OperationCanceledException or ObjectDisposedException;
}
