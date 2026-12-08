using RemoteCryptoSpike.Vectors;

namespace RemoteCryptoSpike;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            return Unknown("(none)");
        }

        return args[0] switch
        {
            "probe" => Probe.Run(),
            "vectors" => Vectors(args.AsSpan(1)),
            "cost" => Cost.Run(args.AsSpan(1)),
            "throughput" => Throughput.Run(args.AsSpan(1)),
            "warm" => Warm.Run(),
            _ => Unknown(args[0]),
        };
    }

    private static int Vectors(ReadOnlySpan<string> args)
    {
        CurveVectors.Register();
        CipherVectors.Register();
        MlKemVectors.Register();
        return VectorRunner.Run(args);
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"unknown command: {command}");
        return 2;
    }
}
