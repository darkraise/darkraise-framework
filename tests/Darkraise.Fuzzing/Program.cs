using Darkraise.Imaging.Testing.Fuzzing;
using SharpFuzz;

namespace Darkraise.Fuzzing;

internal static class Program
{
    public static int Main(string[] args) => FuzzCli.Main(args, Console.Out, Console.Error, RunCampaign);

    private static void RunCampaign(string id)
    {
        FuzzTarget target = FuzzTargets.Find(id) ?? throw new ArgumentException($"unknown target: {id}", nameof(id));
        FuzzOracle? oracle = null;
        Fuzzer.LibFuzzer.Run(input =>
        {
            // Created on the first callback, never earlier: the oracle's worker runs instrumented code, which needs
            // the trace map Run sets up.
            oracle ??= new FuzzOracle();
            FuzzVerdict verdict = oracle.Evaluate(target, input.ToArray(), FuzzOracle.RunDeadline);
            if (verdict.Kind != FuzzKind.Pass)
                throw new FuzzFindingException(verdict);
        });
    }
}
