using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh;

// The ways to log in to a host, in the order in which they are tried. A server counts the keys it refuses, and hangs up after a
// few: so the keys of the agent that the files name come before its others.
[Experimental("DRREMOTE001")]
internal static class SshHostResolverLogin
{
    private const string DefaultOrder = "publickey,keyboard-interactive,password";
    private const int DefaultPrompts = 3;

    // `resolver` has the callbacks of the application. A method without its callback is left out.
    public static async Task<IReadOnlyList<SshAuthenticationMethod>> ReadAsync(
        SshHostResolver resolver,
        SshHostResolverLines lines,
        SshAgentConnector? agent,
        CancellationToken cancellationToken
    )
    {
        bool asks = !lines.ReadFlag("BatchMode", otherwise: false);
        int prompts = lines.ReadCount("NumberOfPasswordPrompts") ?? DefaultPrompts;
        bool takesPasswords = lines.ReadFlag("PasswordAuthentication", otherwise: true) && asks && prompts > 0;
        bool takesAnswers = lines.ReadFlag("KbdInteractiveAuthentication", otherwise: true) && asks && prompts > 0;
        bool takesNamedKeysOnly = lines.ReadFlag("IdentitiesOnly", otherwise: false);

        // The two long words say whether the login is bound to the host's key. It always is here, where the server knows how.
        string? keys = lines.ReadWord("PubkeyAuthentication", "yes", "true", "unbound", "host-bound", "no", "false");
        List<SshAuthenticationMethod> methods = [];
        string order = lines.Find("PreferredAuthentications")?.Arguments[0] ?? DefaultOrder;
        foreach (string name in order.Split(',').Distinct())
        {
            switch (name)
            {
                case "publickey" when keys is not ("no" or "false"):
                    SshHostResolverKeyFiles files = await SshHostResolverKeyFiles
                        .ReadAsync(
                            lines,
                            (directive, reason) => lines.Report(directive, reason),
                            resolver.Logger,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    Func<CancellationToken, Task<SshLoginFiles>> readAgain = token =>
                        ReadAgainAsync(lines, resolver.Logger, token);
                    AddAgent(methods, agent, files.PublicHalves, takesNamedKeysOnly, readAgain, resolver.SecurityKeyWait);
                    if (files.Paths.Count > 0)
                    {
                        methods.Add(
                            new SshPublicKeyAuthentication(files.Paths, asks ? resolver.AskPassphrase : null)
                            {
                                // With it the login looks for no certificate itself, even when the lines name none. Without it
                                // the login looks beside each file, and a certificate says there which key an old file holds, so
                                // that nobody is asked for a passphrase to learn that.
                                ReadFiles = files.AreCertificatesNamed ? readAgain : null,
                            }
                        );
                    }

                    break;
                case "keyboard-interactive" when takesAnswers && resolver.AnswerPrompts is { } answer:
                    methods.Add(new SshKeyboardInteractiveAuthentication(answer) { MaxAttempts = prompts });
                    break;
                case "password" when takesPasswords && resolver.AskPassword is { } password:
                    methods.Add(
                        new SshPasswordAuthentication(password)
                        {
                            MaxAttempts = prompts,
                            ChangePassword = resolver.ChangePassword,
                        }
                    );
                    break;
            }
        }

        return methods;
    }

    // What the files hold at a login. What is wrong with a line was reported as the host was resolved, or has come since, and then
    // only the log hears of it: the login goes on without the file.
    private static async Task<SshLoginFiles> ReadAgainAsync(
        SshHostResolverLines lines,
        ISimpleLogger? logger,
        CancellationToken cancellationToken
    )
    {
        SshHostResolverKeyFiles files = await SshHostResolverKeyFiles
            .ReadAsync(lines, PassOver, logger, cancellationToken)
            .ConfigureAwait(false);
        return new SshLoginFiles(files.PublicHalves, files.Certificates);

        void PassOver(SshDirective directive, string reason) =>
            RemoteDiagnostics.Log(
                logger,
                LogLevel.Debug,
                $"The {directive.Keyword} {ConfigurationText.Show(directive.Arguments[0])} is passed over. {reason}"
            );
    }

    // Which methods there are is settled here, and what they use is read again at each login. Without a public half there is
    // nothing to pick keys by, and an OnlyKeys of null would mean every key of the agent.
    private static void AddAgent(
        List<SshAuthenticationMethod> methods,
        SshAgentConnector? agent,
        IReadOnlyList<SshPublicKey> publicHalves,
        bool takesNamedKeysOnly,
        Func<CancellationToken, Task<SshLoginFiles>> readFiles,
        Action<SshSecurityKeyWait>? wait
    )
    {
        if (agent is null)
        {
            return;
        }

        if (publicHalves.Count > 0)
        {
            methods.Add(MakeAgentMethod(publicHalves));
        }

        if (!takesNamedKeysOnly)
        {
            methods.Add(MakeAgentMethod(onlyKeys: null));
        }

        SshAgentAuthentication MakeAgentMethod(IReadOnlyList<SshPublicKey>? onlyKeys) =>
            new(agent)
            {
                OnlyKeys = onlyKeys,
                ReadFiles = readFiles,
                SecurityKeyWait = wait,
            };
    }
}
