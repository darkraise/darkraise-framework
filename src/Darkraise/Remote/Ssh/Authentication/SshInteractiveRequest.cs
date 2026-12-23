using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>What a server asks in a keyboard-interactive login (RFC 4256): some words, and any number of questions.</summary>
/// <remarks>
/// <para>
/// Show <see cref="Endpoint"/> and <see cref="UserName"/> beside the server's words, as OpenSSH does with <c>(user@host)</c> in
/// front of each prompt. They come from the connect's options, while everything else here says whatever the server likes, and
/// on the way through a jump host two servers ask through the same code.
/// </para>
/// <para>
/// A server may ask several times in one attempt: for a password, then for a code, then for nothing, with a request that has
/// words and no prompts.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshInteractiveRequest
{
    /// <summary>Creates the request.</summary>
    /// <param name="endpoint">The host that asks.</param>
    /// <param name="userName">The user who logs in.</param>
    /// <param name="attempt">Which attempt of the login this belongs to, from 1.</param>
    /// <param name="name">The server's title, which is often empty.</param>
    /// <param name="instruction">The server's explanation, which is often empty.</param>
    /// <param name="prompts">The questions, which are copied. There may be none.</param>
    /// <exception cref="ArgumentNullException">An argument or one of the prompts is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="userName"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="attempt"/> is below 1.</exception>
    public SshInteractiveRequest(
        RemoteEndpoint endpoint,
        string userName,
        int attempt,
        string name,
        string instruction,
        IReadOnlyList<SshInteractivePrompt> prompts
    )
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentException.ThrowIfNullOrEmpty(userName);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(instruction);
        ArgumentNullException.ThrowIfNull(prompts);
        SshInteractivePrompt[] copy = [.. prompts];
        foreach (SshInteractivePrompt prompt in copy)
        {
            ArgumentNullException.ThrowIfNull(prompt, nameof(prompts));
        }

        Endpoint = endpoint;
        UserName = userName;
        Attempt = attempt;
        Name = name;
        Instruction = instruction;
        Prompts = Array.AsReadOnly(copy);
    }

    /// <summary>The host that asks, as the connect's options name it.</summary>
    public RemoteEndpoint Endpoint { get; }

    /// <summary>The user who logs in, as the connect's options name them.</summary>
    public string UserName { get; }

    /// <summary>
    /// Which attempt of the login this belongs to, from 1. Above 1 the answers of the attempt before were not enough, as a rule
    /// because the server refused them. A callback that has only stored answers returns null then: the server counts every
    /// refusal and may lock the account.
    /// </summary>
    public int Attempt { get; }

    /// <summary>
    /// The server's title for the questions, often empty. This is untrusted text as it came:
    /// <see cref="RemoteText.Escape(string, int, bool)"/> makes it fit to be shown in a terminal or logged.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// What the server says about the questions, often empty and often of several lines. This is untrusted text as it came:
    /// <c>RemoteText.Escape(text, int.MaxValue, keepLineBreaks: true)</c> makes it fit to be shown in a terminal, line breaks and
    /// all, where <see cref="RemoteText.Escape(string, int, bool)"/> keeps 256 characters by default.
    /// </summary>
    public string Instruction { get; }

    /// <summary>The questions, in the order in which they are answered. Without any there is only something to show.</summary>
    public IReadOnlyList<SshInteractivePrompt> Prompts { get; }
}
