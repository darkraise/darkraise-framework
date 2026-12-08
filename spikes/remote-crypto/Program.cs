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
            "vectors" => Vectors(),
            _ => Unknown(args[0]),
        };
    }

    private static int Vectors()
    {
        Console.WriteLine("vectors: ok");
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"unknown command: {command}");
        return 2;
    }
}
