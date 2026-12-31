using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Pixels;
using Darkraise.Remote.Cryptography;

namespace Darkraise.AotTests.Modules;

// The Remote module's vector kernels: an answer of RFC 8439 for the scalar body, and the scalar body for the other paths.
internal static partial class SimdChecks
{
    private static void RegisterCryptography(List<Check> checks)
    {
        checks.Add(new(CryptographyChecks.Module, "simd ChaCha20.Xor", ChaCha20Xor));
        checks.Add(new(CryptographyChecks.Module, "simd Poly1305.Blocks", Poly1305Blocks));
        checks.Add(new(CryptographyChecks.Module, "KernelAcceleration finds this build's vectors", CryptographyWidth));
    }

    // The kernels give one answer at every width, so nothing else would show that they had stopped taking the widest. The
    // two enums count alike.
    private static void CryptographyWidth(CheckContext context) =>
        context.Require(
            (int)KernelAcceleration.Width == (int)SimdSupport.Detected,
            $"KernelAcceleration.Width is {KernelAcceleration.Width} where SimdSupport.Detected is {SimdSupport.Detected}"
        );

    // Section 2.3.2, then every length up to two runs of the 256-bit path and a tail. The low word of the counter wraps in
    // front of each lane in turn.
    private static void ChaCha20Xor(CheckContext context)
    {
        const string label = "ChaCha20.Xor";
        uint[] published = new uint[ChaCha20.StateWords];
        ChaCha20.SetKey(published, [.. Enumerable.Range(0, ChaCha20.KeySize).Select(i => (byte)i)]);
        published[12] = 1;
        published[13] = 0x09000000;
        published[14] = 0x4a000000;
        byte[] block = new byte[ChaCha20.BlockSize];
        ChaCha20.XorScalar(published, block, block);
        CryptographyChecks.Expect(
            context,
            label + ": the keystream block of RFC 8439",
            "10f1e7e4d13b5915500fdd1fa32071c4c7d1f4c733c068030422aa9ac3d46c4e"
                + "d2826446079faa0914c2d705d98b02a2b5129cd1de164eb9cbd083e8a2503c4e",
            block
        );

        Random random = context.Random(5101);
        foreach (int length in SimdHarness.Lengths(8 * ChaCha20.BlockSize))
        {
            uint[] start = SimdHarness.Integers<uint>(random, ChaCha20.StateWords);
            start[12] = uint.MaxValue - (uint)(length % 8);
            byte[] input = SimdHarness.Integers<byte>(random, length);
            byte[][] outputs = new byte[4][];
            uint[][] states = new uint[4][];
            for (int path = 0; path < 4; path++)
            {
                Guarded<uint> state = Guarded<uint>.Copy(start);
                Guarded<byte> source = Guarded<byte>.Copy(input);
                Guarded<byte> destination = Guarded<byte>.Zeroed(length);
                switch (path)
                {
                    case 0:
                        ChaCha20.XorScalar(state.Body, source.Body, destination.Body);
                        break;
                    case 1:
                        ChaCha20.XorV128(state.Body, source.Body, destination.Body);
                        break;
                    case 2:
                        ChaCha20.XorV256(state.Body, source.Body, destination.Body);
                        break;
                    default:
                        ChaCha20.Xor(state.Body, source.Body, destination.Body);
                        break;
                }

                SimdHarness.Intact(context, label, PathWidth(path), destination);
                SimdHarness.Intact(context, label, PathWidth(path), state);
                SimdHarness.Unchanged(context, label, PathWidth(path), source, input);
                outputs[path] = destination.Body.ToArray();
                states[path] = state.Body.ToArray();
            }

            AgreeAll(context, $"{label} ({length} bytes)", outputs);
            AgreeAll(context, $"{label}, the state ({length} bytes)", states);
        }
    }

    // Section 2.5.2, then up to 32 blocks behind a first one, which leaves an accumulator for every path to start from. The
    // kernel has no 256-bit form. A key and a message of ones fill the limbs as far as they go. The tags are compared and
    // not the accumulators, whose limbs may differ for one value.
    private static void Poly1305Blocks(CheckContext context)
    {
        const string label = "Poly1305.Blocks";
        byte[] tag = new byte[Poly1305.TagSize];
        Poly1305 published = default;
        published.Init(Convert.FromHexString("85d6be7857556d337f4452fe42d506a80103808afb0db2fd4abff6af4149f51b"));
        published.Update("Cryptographic Forum Research Group"u8);
        published.Finish(tag);
        CryptographyChecks.Expect(context, label + ": the tag of RFC 8439", "a8061dc1305136c6c22b8baf0c0127a9", tag);

        Random random = context.Random(5102);
        foreach (bool ones in (bool[])[false, true])
        {
            for (int blocks = 0; blocks <= 32; blocks++)
            {
                byte[] key = new byte[Poly1305.KeySize];
                byte[] message = new byte[(1 + blocks) * Poly1305.BlockSize];
                random.NextBytes(key);
                random.NextBytes(message);
                if (ones)
                {
                    key.AsSpan().Fill(0xFF);
                    message.AsSpan().Fill(0xFF);
                }

                SimdWidth[] widths = [SimdWidth.Scalar, SimdWidth.V128, SimdSupport.Detected];
                byte[][] tags = new byte[widths.Length][];
                for (int path = 0; path < widths.Length; path++)
                {
                    Guarded<byte> source = Guarded<byte>.Copy(message);
                    ReadOnlySpan<byte> rest = source.Body[Poly1305.BlockSize..];
                    Poly1305 mac = default;
                    mac.Init(key);
                    mac.BlocksScalar(source.Body[..Poly1305.BlockSize]);
                    switch (path)
                    {
                        case 0:
                            mac.BlocksScalar(rest);
                            break;
                        case 1:
                            mac.BlocksV128(rest);
                            break;
                        default:
                            mac.Blocks(rest);
                            break;
                    }

                    SimdHarness.Unchanged(context, label, widths[path], source, message);
                    tags[path] = new byte[Poly1305.TagSize];
                    mac.Finish(tags[path]);
                }

                string run = $"{label} ({blocks} blocks{(ones ? " of ones" : "")})";
                SimdHarness.Agree<byte>(context, run, widths[1], tags[0], tags[1], NaNRule.BitExact);
                SimdHarness.Agree<byte>(context, run + " (dispatched)", widths[2], tags[0], tags[2], NaNRule.BitExact);
            }
        }
    }
}
