using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>One question of a server in a keyboard-interactive login.</summary>
[Experimental("DRREMOTE001")]
public sealed class SshInteractivePrompt
{
    /// <summary>Creates the prompt.</summary>
    /// <param name="text">The server's words, which may be empty.</param>
    /// <param name="echo">Whether the answer may be seen while it is typed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public SshInteractivePrompt(string text, bool echo)
    {
        ArgumentNullException.ThrowIfNull(text);
        Text = text;
        Echo = echo;
    }

    /// <summary>
    /// The question, such as <c>Password: </c>. This is untrusted text as it came:
    /// <see cref="RemoteText.Escape(string, int, bool)"/> makes it fit to be shown in a terminal or logged.
    /// </summary>
    public string Text { get; }

    /// <summary>Whether the answer may be seen while it is typed. False for a password: hide what is typed then.</summary>
    public bool Echo { get; }
}
