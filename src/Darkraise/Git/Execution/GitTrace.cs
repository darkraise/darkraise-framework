using System.Diagnostics;

namespace Darkraise.Git.Execution;

// A host's trace listener that throws must not escape the catch block, timer callback or cleanup step that traces: it
// would skip the work after the trace, strand a counted slot or end the process from a thread-pool thread.
internal static class GitTrace
{
    internal static void Warning(string message)
    {
        try
        {
            Trace.TraceWarning(message);
        }
        catch (Exception)
        {
            // Swallowed by design.
        }
    }

    internal static void Information(string message)
    {
        try
        {
            Trace.TraceInformation(message);
        }
        catch (Exception)
        {
            // Swallowed by design.
        }
    }
}
