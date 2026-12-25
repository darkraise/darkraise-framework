using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Configuration;

/// <summary>A line of an <c>ssh_config</c> file that is in effect for a host.</summary>
/// <param name="Keyword">
/// The option as the manual spells it, whatever the file wrote. One OpenSSH does not know is as it was written.
/// </param>
/// <param name="Arguments">Its arguments, without quotes and escapes and with their tokens replaced.</param>
/// <param name="File">The file it stands in.</param>
/// <param name="Line">The number of its line, from 1.</param>
/// <remarks>
/// Its texts are those of the file, control characters included: pass each through
/// <see cref="RemoteText.Escape(string, int, bool)"/> before showing or logging it. The arguments of a <c>SetEnv</c> line may
/// hold a secret. Two are equal only when they share the same list object: lists that hold the same are not equal.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record SshDirective(string Keyword, IReadOnlyList<string> Arguments, string File, int Line)
{
    // Whether it stands in the file that was read as the user's or in one that such a file includes, at any depth. A line that
    // nobody says this of counts as one of the system's, which may allow less.
    internal bool IsFromUserFile { get; init; }
}
