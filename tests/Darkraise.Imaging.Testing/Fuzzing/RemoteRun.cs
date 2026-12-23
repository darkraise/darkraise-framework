using Darkraise.Data.Drivers;
using Darkraise.Remote;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>What the targets of the Remote module share: their prefix, sources, budgets, verdict and buffer accounting.</summary>
/// <remarks>
/// Nothing here runs code of the module before a target's first input: a campaign instruments that code, and it may run
/// only once the fuzzer's trace map exists. A target builds its limits and peers inside its run for the same reason.
/// </remarks>
internal static class RemoteRun
{
    internal const string Prefix = "Darkraise.Remote";

    // The root files that every parser of the module goes through, and the harness. A target adds its own file, the folders
    // it runs and each other root file it uses; never the whole of src/Darkraise/Remote, whose README would count as code.
    internal static readonly string[] SharedSources =
    [
        "src/Darkraise/Remote/RemoteBuffers.cs",
        "src/Darkraise/Remote/RemoteEndpoint.cs",
        "src/Darkraise/Remote/RemoteException.cs",
        "src/Darkraise/Remote/RemoteLimits.cs",
        "src/Darkraise/Remote/RemoteProtocolException.cs",
        "src/Darkraise/Remote/RemoteText.cs",
        "src/Darkraise/Remote/WireBuffer.cs",
        "src/Darkraise/Remote/WireReader.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteRun.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
    ];

    /// <summary>
    /// The budgets of a target whose largest buffer request is <paramref name="maxRequest"/> bytes, in the ratios the
    /// database drivers' targets use. The last two count every byte of a run, given back or not, so a target that takes
    /// many small messages measures a peak input before it settles on them.
    /// </summary>
    internal static FuzzBudgets Budgets(long maxRequest) => new(maxRequest, 4 * maxRequest, 10 * maxRequest, 24 * maxRequest);

    /// <summary>
    /// What a malformed input may end in: a failure of the module's own family. It is an <see cref="IOException"/>, but any
    /// other <see cref="IOException"/> is a finding.
    /// </summary>
    internal static bool IsExpected(Exception error) => error is RemoteException;

    /// <summary>
    /// Runs <paramref name="run"/> with each buffer the module requests counted by the oracle, which listens on the database
    /// drivers' hook of this thread. Everything the run does stays on the thread it is called on.
    /// </summary>
    internal static void Counted(Action run)
    {
        RemoteBuffers.RequestedForTests = static bytes => DatabaseBuffers.RequestedForTests?.Invoke(bytes);
        try
        {
            run();
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }
    }
}
