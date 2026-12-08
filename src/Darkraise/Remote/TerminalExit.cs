using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>How the far end of a terminal channel ended. Both values are null when the endpoint reported neither.</summary>
/// <param name="ExitCode">The exit status the far end reported, or null when it reported none.</param>
/// <param name="Signal">
/// The name of the signal that ended the far end, or null when it reported none. The far end supplied this text and it
/// is untrusted: escape its control characters before showing or logging it.
/// </param>
[Experimental("DRREMOTE001")]
public readonly record struct TerminalExit(int? ExitCode = null, string? Signal = null);
