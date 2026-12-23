using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// What a command that has run to its end left behind. A status other than 0 is a result like any other and no exception.
/// </summary>
[Experimental("DRREMOTE001")]
public sealed class SshCommandResult
{
    /// <summary>Creates the result.</summary>
    /// <param name="exit">How the command ended.</param>
    /// <param name="output">What it wrote to its standard output.</param>
    /// <param name="error">What it wrote to its standard error.</param>
    /// <param name="isTruncated">Whether one of the two is only the beginning of what the command wrote.</param>
    public SshCommandResult(TerminalExit exit, ReadOnlyMemory<byte> output, ReadOnlyMemory<byte> error, bool isTruncated = false)
    {
        Exit = exit;
        Output = output;
        Error = error;
        IsTruncated = isTruncated;
    }

    /// <summary>
    /// How the command ended: with a status, or by a signal. Both are null when the server closed the channel without saying.
    /// </summary>
    public TerminalExit Exit { get; }

    /// <summary>
    /// What the command wrote to its standard output, in the encoding it chose. It is the host's text: whoever shows it in a
    /// terminal lets the host write there.
    /// </summary>
    public ReadOnlyMemory<byte> Output { get; }

    /// <summary>What the command wrote to its standard error. It is the host's text as well.</summary>
    public ReadOnlyMemory<byte> Error { get; }

    /// <summary>
    /// Whether <see cref="SshCommandOptions.MaxOutputLength"/> cut <see cref="Output"/> or <see cref="Error"/>. The command
    /// itself ran to its end.
    /// </summary>
    public bool IsTruncated { get; }
}
