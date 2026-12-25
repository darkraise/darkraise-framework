using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;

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

        // The two long words are about certificates of the host, which change nothing here.
        string? keys = lines.ReadWord("PubkeyAuthentication", "yes", "true", "unbound", "host-bound", "no", "false");
        List<SshAuthenticationMethod> methods = [];
        string order = lines.Find("PreferredAuthentications")?.Arguments[0] ?? DefaultOrder;
        foreach (string name in order.Split(',').Distinct())
        {
            switch (name)
            {
                case "publickey" when keys is not ("no" or "false"):
                    SshHostResolverKeyFiles files = await SshHostResolverKeyFiles
                        .ReadAsync(lines, cancellationToken)
                        .ConfigureAwait(false);
                    AddAgent(methods, agent, files, takesNamedKeysOnly);
                    if (files.Paths.Count > 0)
                    {
                        methods.Add(new SshPublicKeyAuthentication(files.Paths, asks ? resolver.AskPassphrase : null));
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

    // Without a public half there is nothing to pick keys by, and an OnlyKeys of null would mean every key of the agent.
    private static void AddAgent(
        List<SshAuthenticationMethod> methods,
        SshAgentConnector? agent,
        SshHostResolverKeyFiles files,
        bool takesNamedKeysOnly
    )
    {
        if (agent is null)
        {
            return;
        }

        if (files.PublicHalves.Count > 0)
        {
            methods.Add(new SshAgentAuthentication(agent) { OnlyKeys = files.PublicHalves });
        }

        if (!takesNamedKeysOnly)
        {
            methods.Add(new SshAgentAuthentication(agent));
        }
    }
}
