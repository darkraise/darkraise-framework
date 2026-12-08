using System.Diagnostics;
using RemoteCryptoSpike.Curve;
using RemoteCryptoSpike.Kem;

namespace RemoteCryptoSpike;

/// <summary>
/// The <c>warm</c> command: calls every entry of <c>entries.txt</c> long enough for the JIT to emit each tier it
/// has for the units, so a listing taken around the run holds them all.
/// </summary>
internal static class Warm
{
    private const double SecondsPerEntry = 3;
    private const int CallsBeforePause = 100;

    public static int Run()
    {
        byte[] scalar = Bytes(32, 1);
        byte[] point = Bytes(32, 2);
        byte[] shared = new byte[X25519.Size];

        byte[] d = Bytes(MlKem768.SeedSize, 5);
        byte[] z = Bytes(MlKem768.SeedSize, 6);
        byte[] m = Bytes(MlKem768.SeedSize, 7);
        byte[] ek = new byte[MlKem768.EncapsulationKeySize];
        byte[] dk = new byte[MlKem768.DecapsulationKeySize];
        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] k = new byte[MlKem768.SharedSecretSize];

        Loop(() => X25519.ScalarMult51(scalar, point, shared));
        Loop(() => X25519.ScalarMult26(scalar, point, shared));
        Loop(() => MlKem768.KeyGen(d, z, ek, dk));
        Loop(() => MlKem768.Encaps(ek, m, c, k));
        Loop(() => MlKem768.Decaps(dk, c, k));

        Console.WriteLine("warm: ok");
        return 0;
    }

    private static void Loop(Action entry)
    {
        long start = Stopwatch.GetTimestamp();
        long calls = 0;
        do
        {
            entry();
            calls++;

            // The runtime promotes a method only once no new one has been compiled for its tiering delay (100 ms).
            if (calls == CallsBeforePause)
            {
                Thread.Sleep(200);
            }
        } while (calls <= CallsBeforePause || Stopwatch.GetElapsedTime(start).TotalSeconds < SecondsPerEntry);
    }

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
