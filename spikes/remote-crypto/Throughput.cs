using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RemoteCryptoSpike.Cipher;

namespace RemoteCryptoSpike;

/// <summary>
/// The <c>throughput</c> command: MiB/s of sealing and opening 32,768-byte packets in the OpenSSH construction, for
/// every ChaCha20 path the process can run with each Poly1305 candidate, and of the platform's AEAD on the same
/// buffers. A rate is the median of five batches of 1 GiB, after a shorter batch that lets the JIT finish.
/// </summary>
internal static class Throughput
{
    private const int PayloadSize = 32768;
    private const int BatchPackets = (1 << 30) / PayloadSize;
    private const int WarmUpPackets = BatchPackets / 8;
    private const int Batches = 5;

    private static readonly (ChaChaPath Path, string Name)[] Paths =
    [
        (ChaChaPath.Scalar, "scalar"),
        (ChaChaPath.V128, "v128"),
        (ChaChaPath.V256, "v256"),
    ];

    private static readonly (Poly1305Candidate Poly, string Name)[] Candidates =
    [
        (Poly1305Candidate.L64, "64"),
        (Poly1305Candidate.L26, "26"),
        (Poly1305Candidate.Vec, "vec"),
    ];

    public static int Run(ReadOnlySpan<string> args)
    {
        if (args.Length != 0)
        {
            Console.Error.WriteLine("usage: throughput");
            return 2;
        }

        byte[] key = Bytes(OpenSshChaChaPoly.KeySize, 1);
        byte[] payload = Bytes(PayloadSize, 2);
        byte[] packet = new byte[PayloadSize + OpenSshChaChaPoly.Overhead];
        byte[] opened = new byte[PayloadSize];

        var json = new StringBuilder("{\"rows\":[");
        bool first = true;
        foreach ((ChaChaPath path, string pathName) in Paths)
        {
            if (!ChaCha20.CanRun(path))
            {
                continue;
            }

            foreach ((Poly1305Candidate poly, string polyName) in Candidates)
            {
                double seal = Measure(sequenceNumber => OpenSshChaChaPoly.Seal(key, sequenceNumber, payload, packet, path, poly));

                OpenSshChaChaPoly.Seal(key, 0, payload, packet, path, poly);
                double open = Measure(_ =>
                {
                    if (!OpenSshChaChaPoly.Open(key, 0, packet, opened, path, poly))
                    {
                        throw new InvalidOperationException("The throughput run's own packet did not open.");
                    }
                });

                Append(json, ref first, $"{pathName}+{polyName}", seal, open);
            }
        }

        if (ChaCha20Poly1305.IsSupported)
        {
            using var platform = new ChaCha20Poly1305(key.AsSpan(0, ChaCha20.KeySize));
            byte[] nonce = new byte[12];
            byte[] tag = new byte[OpenSshChaChaPoly.TagSize];
            byte[] ciphertext = new byte[PayloadSize];
            double seal = Measure(sequenceNumber =>
            {
                BitConverter.TryWriteBytes(nonce, sequenceNumber);
                platform.Encrypt(nonce, payload, ciphertext, tag);
            });

            nonce.AsSpan().Clear();
            platform.Encrypt(nonce, payload, ciphertext, tag);
            double open = Measure(_ => platform.Decrypt(nonce, ciphertext, tag, opened));
            Append(json, ref first, "platform", seal, open);
        }

        json.Append("]}");
        Console.WriteLine(json.ToString());
        return 0;
    }

    private static void Append(StringBuilder json, ref bool first, string combo, double seal, double open)
    {
        json.Append(first ? "" : ",");
        json.Append(CultureInfo.InvariantCulture, $"{{\"combo\":\"{combo}\",\"sealMiBs\":{seal:0.#},\"openMiBs\":{open:0.#}}}");
        first = false;
    }

    private static double Measure(Action<uint> packetOperation)
    {
        RunBatch(packetOperation, WarmUpPackets);

        double[] rates = new double[Batches];
        for (int batch = 0; batch < Batches; batch++)
        {
            rates[batch] = BatchPackets * (PayloadSize / 1048576.0) / RunBatch(packetOperation, BatchPackets);
        }

        Array.Sort(rates);
        return rates[Batches / 2];
    }

    private static double RunBatch(Action<uint> packetOperation, int packets)
    {
        long start = Stopwatch.GetTimestamp();
        for (uint sequenceNumber = 0; sequenceNumber < packets; sequenceNumber++)
        {
            packetOperation(sequenceNumber);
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
