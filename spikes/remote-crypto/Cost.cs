using System.Diagnostics;
using System.Globalization;
using System.Text;
using RemoteCryptoSpike.Curve;

namespace RemoteCryptoSpike;

/// <summary>
/// The <c>cost</c> command: per-operation times as JSON. Each operation runs one warm-up batch and five measured
/// batches of at least half a second; <c>--cold</c> times the first call of each operation and nothing else.
/// </summary>
internal static class Cost
{
    private const double BatchSeconds = 0.5;
    private const int Batches = 5;

    public static int Run(ReadOnlySpan<string> args)
    {
        bool cold = args.Length == 1 && args[0] == "--cold";
        if (args.Length != 0 && !cold)
        {
            Console.Error.WriteLine("usage: cost [--cold]");
            return 2;
        }

        var json = new StringBuilder("{\"ops\":[");
        bool first = true;
        foreach ((string name, Action operation) in Operations())
        {
            (double median, double min, double max) = cold ? MeasureCold(operation) : Measure(operation);
            json.Append(first ? "" : ",");
            json.Append(CultureInfo.InvariantCulture, $"{{\"op\":\"{name}\",\"medianMicros\":{median:0.###},");
            json.Append(CultureInfo.InvariantCulture, $"\"minMicros\":{min:0.###},\"maxMicros\":{max:0.###}}}");
            first = false;
        }

        json.Append("]}");
        Console.WriteLine(json.ToString());
        return 0;
    }

    private static List<(string Name, Action Operation)> Operations()
    {
        byte[] scalar = Bytes(32, 1);
        byte[] peer = new byte[32];
        X25519.PublicKey(Bytes(32, 2), peer);
        byte[] output = new byte[32];

        byte[] seed = Bytes(32, 3);
        byte[] publicKey = new byte[Ed25519.PublicKeySize];
        Ed25519.PublicKey(seed, publicKey);
        byte[] message = Bytes(64, 4);
        byte[] signature = new byte[Ed25519.SignatureSize];
        Ed25519.Sign(seed, publicKey, message, signature);
        byte[] scratch = new byte[Ed25519.SignatureSize];

        return
        [
            ("x25519-51.keygen", () => X25519.PublicKey(scalar, output)),
            ("x25519-51.agree", () => X25519.ScalarMult51(scalar, peer, output)),
            ("x25519-26.keygen", () => X25519.PublicKey26(scalar, output)),
            ("x25519-26.agree", () => X25519.ScalarMult26(scalar, peer, output)),
            ("ed25519.sign", () => Ed25519.Sign(seed, publicKey, message, scratch)),
            (
                "ed25519.verify",
                () =>
                {
                    if (!Ed25519.Verify(publicKey, message, signature))
                    {
                        throw new InvalidOperationException("The cost run's own signature did not verify.");
                    }
                }
            ),
        ];
    }

    private static (double Median, double Min, double Max) MeasureCold(Action operation)
    {
        long start = Stopwatch.GetTimestamp();
        operation();
        double micros = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        return (micros, micros, micros);
    }

    private static (double Median, double Min, double Max) Measure(Action operation)
    {
        // The batch length doubles until one batch takes long enough; that search is also the warm-up.
        long iterations = 1;
        while (RunBatch(operation, iterations) < BatchSeconds)
        {
            iterations *= 2;
        }

        RunBatch(operation, iterations);

        double[] micros = new double[Batches];
        for (int batch = 0; batch < Batches; batch++)
        {
            micros[batch] = RunBatch(operation, iterations) * 1e6 / iterations;
        }

        Array.Sort(micros);
        return (micros[Batches / 2], micros[0], micros[^1]);
    }

    private static double RunBatch(Action operation, long iterations)
    {
        long start = Stopwatch.GetTimestamp();
        for (long i = 0; i < iterations; i++)
        {
            operation();
        }

        return Stopwatch.GetElapsedTime(start).TotalSeconds;
    }

    // Fixed, distinct inputs: the measurement does not depend on a random source.
    private static byte[] Bytes(int length, byte salt)
    {
        byte[] bytes = new byte[length];
        for (int i = 0; i < length; i++)
        {
            bytes[i] = (byte)(i * 31 + salt * 97 + 5);
        }

        return bytes;
    }
}
