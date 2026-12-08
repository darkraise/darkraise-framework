using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RemoteCryptoSpike.Curve;
using RemoteCryptoSpike.Kem;

namespace RemoteCryptoSpike;

/// <summary>
/// The <c>cost</c> command: per-operation times as JSON. Each operation runs one warm-up batch and five measured
/// batches of at least half a second; <c>--cold</c> times the first call of each operation and nothing else, with
/// inputs that are constants or an earlier operation's output, so no kernel has run before its first timed call.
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
        foreach ((string name, Action operation) in Operations(cold))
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

    private static List<(string Name, Action Operation)> Operations(bool cold)
    {
        byte[] scalar = Bytes(32, 1);
        byte[] peer = Bytes(32, 2);
        byte[] output = new byte[32];

        // RFC 8032 section 7.1, test 1: a key pair and a signature that need no call to make.
        byte[] seed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
        byte[] publicKey = Convert.FromHexString("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        byte[] message = [];
        byte[] signature = Convert.FromHexString(
            "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b"
        );
        if (!cold)
        {
            X25519.PublicKey(Bytes(32, 2), peer);
            seed = Bytes(32, 3);
            Ed25519.PublicKey(seed, publicKey);
            message = Bytes(64, 4);
            Ed25519.Sign(seed, publicKey, message, signature);
        }

        byte[] scratch = new byte[Ed25519.SignatureSize];

        List<(string Name, Action Operation)> operations =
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

        AddMlKem(operations, cold);
        return operations;
    }

    private static void AddMlKem(List<(string Name, Action Operation)> operations, bool cold)
    {
        byte[] d = Bytes(MlKem768.SeedSize, 5);
        byte[] z = Bytes(MlKem768.SeedSize, 6);
        byte[] m = Bytes(MlKem768.SeedSize, 7);
        byte[] ek = new byte[MlKem768.EncapsulationKeySize];
        byte[] dk = new byte[MlKem768.DecapsulationKeySize];
        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] k = new byte[MlKem768.SharedSecretSize];
        byte[] scratchKey = new byte[MlKem768.EncapsulationKeySize];
        byte[] scratchSecret = new byte[MlKem768.DecapsulationKeySize];
        byte[] scratchText = new byte[MlKem768.CiphertextSize];
        byte[] scratch = new byte[MlKem768.SharedSecretSize];
        if (cold)
        {
            // Each operation's first call makes the next one's input.
            operations.Add(("mlkem768.keygen", () => MlKem768.KeyGen(d, z, ek, dk)));
            operations.Add(("mlkem768.encap", () => MlKem768.Encaps(ek, m, c, k)));
        }
        else
        {
            MlKem768.KeyGen(d, z, ek, dk);
            MlKem768.Encaps(ek, m, c, k);
            operations.Add(("mlkem768.keygen", () => MlKem768.KeyGen(d, z, scratchKey, scratchSecret)));
            operations.Add(("mlkem768.encap", () => MlKem768.Encaps(ek, m, scratchText, scratch)));
        }

        operations.Add(
            (
                "mlkem768.decap",
                () =>
                {
                    MlKem768.Decaps(dk, c, scratch);
                    if (!scratch.AsSpan().SequenceEqual(k))
                    {
                        throw new InvalidOperationException("The cost run's own ciphertext did not decapsulate.");
                    }
                }
            )
        );

        if (!MLKem.IsSupported)
        {
            return;
        }

        // The platform key is kept for the run; the process ends with it.
        byte[] platformText = new byte[MlKem768.CiphertextSize];
        if (cold)
        {
            MLKem? first = null;
            operations.Add(("mlkem768-platform.keygen", () => first = MLKem.GenerateKey(MLKemAlgorithm.MLKem768)));
            operations.Add(("mlkem768-platform.encap", () => first!.Encapsulate(platformText, scratch)));
            operations.Add(("mlkem768-platform.decap", () => first!.Decapsulate(platformText, scratch)));
            return;
        }

        MLKem platform = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        platform.Encapsulate(platformText, scratch);
        operations.Add(("mlkem768-platform.keygen", () => MLKem.GenerateKey(MLKemAlgorithm.MLKem768).Dispose()));
        operations.Add(("mlkem768-platform.encap", () => platform.Encapsulate(scratchText, scratch)));
        operations.Add(("mlkem768-platform.decap", () => platform.Decapsulate(platformText, scratch)));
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
