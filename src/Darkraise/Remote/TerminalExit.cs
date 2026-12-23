using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>How the far end of a terminal channel ended. Both values are null when the endpoint reported neither.</summary>
/// <param name="ExitCode">
/// The exit status the far end reported, or null when it reported none. A status is 32 bits without a sign on the wire, so
/// one of 2,147,483,648 or more is negative here, the number <c>Process.ExitCode</c> shows on Windows.
/// </param>
/// <param name="Signal">
/// The name of the signal that ended the far end, without <c>SIG</c> (<c>TERM</c>), or null when it reported none. The far
/// end chose this text. Its control characters are escaped, so it can be shown and logged as it is.
/// </param>
[Experimental("DRREMOTE001")]
public readonly record struct TerminalExit(int? ExitCode = null, string? Signal = null);
