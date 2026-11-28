using System.Buffers;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Xml.Linq;
using Darkraise.Imaging.Codecs.Dct;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Kernels;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Imaging.Tests.Codecs.Gif;
using Darkraise.IO;
using Darkraise.IO.Bits;
using Darkraise.IO.Compression;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the shared-codec-primitives spec, written from its statements (A<n> -> a<n>_...).
internal static class Acc
{
    public static readonly Assembly Core = typeof(ImagingException).Assembly;

    public static string Repo() => Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));

    public static int Bit(byte[] data, long index, bool msb)
    {
        if (index >= data.Length * 8L)
            return 0;
        int shift = msb ? 7 - (int)(index & 7) : (int)(index & 7);
        return (data[index >> 3] >> shift) & 1;
    }

    public static uint Value(byte[] data, long position, int n, bool msb)
    {
        ulong value = 0;
        for (int k = 0; k < n; k++)
        {
            ulong bit = (ulong)Bit(data, position + k, msb);
            value = msb ? (value << 1) | bit : value | (bit << k);
        }
        return (uint)value;
    }

    public static byte[] Pack(List<bool> bits, bool msb, bool padOnes = false)
    {
        var bytes = new byte[(bits.Count + 7) / 8];
        for (int i = 0; i < bytes.Length * 8; i++)
        {
            bool bit = i < bits.Count ? bits[i] : padOnes;
            if (bit)
                bytes[i >> 3] |= (byte)(msb ? 0x80 >> (i & 7) : 1 << (i & 7));
        }
        return bytes;
    }

    public static void AddMsb(List<bool> bits, ulong value, int n)
    {
        for (int i = n - 1; i >= 0; i--)
            bits.Add(((value >> i) & 1) != 0);
    }

    public static void AddLsb(List<bool> bits, ulong value, int n)
    {
        for (int i = 0; i < n; i++)
            bits.Add(((value >> i) & 1) != 0);
    }

    public static byte[] RandomBytes(int seed, int length)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    public static ContainerLimits Limits(
        int nesting = 8,
        int chain = 64,
        long value = 1 << 24,
        long total = 1 << 26,
        int entries = 65_535
    ) => new(nesting, chain, value, total, entries);

    public static void LittleEndian(Span<byte> d, ulong v, int size)
    {
        for (int i = 0; i < size; i++)
            d[i] = (byte)(v >> (8 * i));
    }

    public static void Ordered(Span<byte> d, ulong v, int size, bool little)
    {
        for (int i = 0; i < size; i++)
            d[little ? i : size - 1 - i] = (byte)(v >> (8 * i));
    }
}

public sealed class SharedCodecPrimitivesAcceptanceBits
{
    [Fact]
    public void a1_msb_reader_matches_bit_by_bit_reference()
    {
        var rng = new Random(1001);
        for (int round = 0; round < 300; round++)
        {
            byte[] data = Acc.RandomBytes(round, 1 + rng.Next(80));
            long total = data.Length * 8L;
            long pos = 0;
            var r = new MsbBitReader(data);
            for (int step = 0; step < 400 && pos + 32 <= total; step++)
            {
                int n = rng.Next(33);
                switch (rng.Next(5))
                {
                    case 0:
                        Assert.Equal(Acc.Value(data, pos, n, true), r.Read(n));
                        pos += n;
                        break;
                    case 1:
                        Assert.Equal(Acc.Value(data, pos, n, true), r.Peek(n));
                        Assert.Equal(total - pos, r.BitsRemaining);
                        Assert.Equal(Acc.Value(data, pos, n, true), r.Read(n));
                        pos += n;
                        break;
                    case 2:
                        r.Skip(n);
                        pos += n;
                        break;
                    case 3:
                        r.AlignToByte();
                        pos = (pos + 7) / 8 * 8;
                        Assert.Equal((int)(pos / 8), r.BytePosition);
                        break;
                    default:
                        Assert.Equal(Acc.Value(data, pos, n, true), r.Peek(n));
                        Assert.Equal(Acc.Value(data, pos, n, true), r.Peek(n));
                        break;
                }
                Assert.Equal(total - pos, r.BitsRemaining);
                Assert.Equal(0, r.OverrunBits);
            }
        }
    }

    [Fact]
    public void a1_lsb_reader_matches_bit_by_bit_reference()
    {
        var rng = new Random(1002);
        for (int round = 0; round < 300; round++)
        {
            byte[] data = Acc.RandomBytes(5000 + round, 1 + rng.Next(80));
            long total = data.Length * 8L;
            long pos = 0;
            var r = new LsbBitReader(data);
            for (int step = 0; step < 400 && pos + 32 <= total; step++)
            {
                int n = rng.Next(33);
                switch (rng.Next(5))
                {
                    case 0:
                        Assert.Equal(Acc.Value(data, pos, n, false), r.Read(n));
                        pos += n;
                        break;
                    case 1:
                        Assert.Equal(Acc.Value(data, pos, n, false), r.Peek(n));
                        Assert.Equal(total - pos, r.BitsRemaining);
                        Assert.Equal(Acc.Value(data, pos, n, false), r.Read(n));
                        pos += n;
                        break;
                    case 2:
                        r.Skip(n);
                        pos += n;
                        break;
                    case 3:
                        r.AlignToByte();
                        pos = (pos + 7) / 8 * 8;
                        Assert.Equal((int)(pos / 8), r.BytePosition);
                        break;
                    default:
                        Assert.Equal(Acc.Value(data, pos, n, false), r.Peek(n));
                        break;
                }
                Assert.Equal(total - pos, r.BitsRemaining);
                Assert.Equal(0, r.OverrunBits);
            }
        }
    }

    [Fact]
    public void a1_every_width_zero_to_thirty_two_reads_the_reference_value()
    {
        byte[] data = Acc.RandomBytes(77, 64);
        for (int n = 0; n <= 32; n++)
        {
            var msb = new MsbBitReader(data);
            var lsb = new LsbBitReader(data);
            for (long pos = 0; pos + n <= data.Length * 8L; pos += Math.Max(n, 1))
            {
                Assert.Equal(Acc.Value(data, pos, n, true), msb.Read(n));
                Assert.Equal(Acc.Value(data, pos, n, false), lsb.Read(n));
            }
        }
    }

    private static uint[] ExpGolombValues()
    {
        var values = new List<uint>();
        for (uint v = 0; v <= 300; v++)
            values.Add(v);
        for (int k = 2; k <= 31; k++)
        {
            uint p = 1u << k;
            values.Add(p - 2);
            values.Add(p - 1);
            values.Add(p);
        }
        values.Add(uint.MaxValue - 3);
        values.Add(uint.MaxValue - 2);
        values.Add(uint.MaxValue - 1);
        return [.. values];
    }

    private static byte[] ExpGolombStream(uint[] values)
    {
        var bits = new List<bool>();
        foreach (uint v in values)
        {
            ulong x = (ulong)v + 1;
            int length = 64 - BitOperations.LeadingZeroCount(x);
            for (int i = 0; i < length - 1; i++)
                bits.Add(false);
            Acc.AddMsb(bits, x, length);
        }
        return Acc.Pack(bits, true);
    }

    [Fact]
    public void a1_exp_golomb_reads_every_value_from_zero_to_two_pow_32_minus_2()
    {
        uint[] values = ExpGolombValues();
        Assert.Contains(uint.MaxValue - 1, values);
        byte[] stream = ExpGolombStream(values);

        var ue = new MsbBitReader(stream);
        foreach (uint v in values)
            Assert.Equal(v, ue.ReadUe());

        var se = new MsbBitReader(stream);
        foreach (uint k in values)
        {
            int expected = (k & 1) == 1 ? (int)((k + 1L) / 2) : -(int)(k / 2L);
            Assert.Equal(expected, se.ReadSe());
        }
    }

    [Fact]
    public void a2_reading_past_the_end_yields_zero_bits_counted_as_overrun_and_never_throws()
    {
        byte[] data = [0xAB, 0xCD];
        var msb = new MsbBitReader(data);
        var lsb = new LsbBitReader(data);
        Assert.Equal(0xABCDu, msb.Read(16));
        Assert.Equal(0xCDABu, lsb.Read(16));
        Assert.Equal(0, msb.OverrunBits);
        Assert.Equal(0, lsb.OverrunBits);

        Assert.Equal(0u, msb.Read(5));
        Assert.Equal(0u, lsb.Read(5));
        Assert.Equal(5, msb.OverrunBits);
        Assert.Equal(5, lsb.OverrunBits);
        Assert.Equal(0u, msb.Read(32));
        Assert.Equal(0u, lsb.Peek(32));
        msb.Skip(100);
        lsb.Skip(100);
        Assert.Equal(5 + 32 + 100, msb.OverrunBits);
        Assert.Equal(5 + 100, lsb.OverrunBits);

        var part = new MsbBitReader(data);
        Assert.Equal(0xABCu << 4, part.Read(12) << 4);
        Assert.Equal(0xD0u, part.Read(8));
        Assert.Equal(4, part.OverrunBits);

        var empty = new MsbBitReader(ReadOnlySpan<byte>.Empty);
        Assert.Equal(0u, empty.Read(8));
        Assert.Equal(8, empty.OverrunBits);
    }

    [Fact]
    public void a2_jpeg_mode_unstuffs_ff00_and_stops_at_a_marker()
    {
        byte[] data = [0x12, 0xFF, 0x00, 0x34, 0xFF, 0xFF, 0xFF, 0xD0, 0x56];
        var r = new MsbBitReader(data, ByteStuffing.Jpeg);
        Assert.Equal(0x12u, r.Read(8));
        Assert.Equal(0xFFu, r.Read(8));
        Assert.Equal(0x34u, r.Read(8));
        Assert.Equal(0u, r.Read(8));
        Assert.Equal(0xD0, r.Marker);
        Assert.Equal(6, r.MarkerPosition);
        Assert.Equal(8, r.OverrunBits);
        Assert.Equal(0u, r.Read(16));
        Assert.Equal(24, r.OverrunBits);
        Assert.Equal(0xD0, r.Marker);
        Assert.Equal(6, r.MarkerPosition);
    }

    [Fact]
    public void a2_jpeg_mode_a_lone_trailing_ff_is_not_data()
    {
        var r = new MsbBitReader(new byte[] { 0xAB, 0xFF }, ByteStuffing.Jpeg);
        Assert.Equal(0xABu, r.Read(8));
        Assert.Equal(0u, r.Read(8));
        Assert.Equal(8, r.OverrunBits);
        Assert.Equal(-1, r.Marker);
    }

    [Fact]
    public void a2_exp_golomb_prefix_over_31_zeros_is_malformed()
    {
        byte[] thirtyTwoZeros = [0, 0, 0, 0, 0x80];
        Assert.Throws<MalformedFileException>(() =>
        {
            var r = new MsbBitReader(thirtyTwoZeros);
            r.ReadUe();
        });
        Assert.Throws<MalformedFileException>(() =>
        {
            var r = new MsbBitReader(thirtyTwoZeros);
            r.ReadSe();
        });
        Assert.Throws<MalformedFileException>(() =>
        {
            var r = new MsbBitReader(new byte[3]);
            r.ReadUe();
        });

        var ok = new List<bool>();
        for (int i = 0; i < 31; i++)
            ok.Add(false);
        ok.Add(true);
        for (int i = 0; i < 31; i++)
            ok.Add(false);
        var reader = new MsbBitReader(Acc.Pack(ok, true));
        Assert.Equal(int.MaxValue, (int)reader.ReadUe());
    }

    [Fact]
    public void a3_writers_round_trip_with_the_readers_in_both_bit_orders()
    {
        var rng = new Random(303);
        for (int round = 0; round < 100; round++)
        {
            int count = 1 + rng.Next(200);
            var widths = new int[count];
            var values = new uint[count];
            for (int i = 0; i < count; i++)
            {
                widths[i] = rng.Next(33);
                uint mask = widths[i] == 32 ? uint.MaxValue : (1u << widths[i]) - 1;
                values[i] = (uint)rng.NextInt64(0, 1L << 32) & mask;
            }

            var msbOut = new ArrayBufferWriter<byte>();
            var msbWriter = new MsbBitWriter(msbOut);
            var lsbOut = new ArrayBufferWriter<byte>();
            var lsbWriter = new LsbBitWriter(lsbOut);
            for (int i = 0; i < count; i++)
            {
                msbWriter.Write(values[i], widths[i]);
                lsbWriter.Write(values[i], widths[i]);
            }
            msbWriter.PadToByte(false);
            msbWriter.Flush();
            lsbWriter.PadToByte(false);
            lsbWriter.Flush();

            var msb = new MsbBitReader(msbOut.WrittenSpan);
            var lsb = new LsbBitReader(lsbOut.WrittenSpan);
            for (int i = 0; i < count; i++)
            {
                Assert.Equal(values[i], msb.Read(widths[i]));
                Assert.Equal(values[i], lsb.Read(widths[i]));
            }
            Assert.Equal(0, msb.OverrunBits);
            Assert.Equal(0, lsb.OverrunBits);
        }
    }

    [Fact]
    public void a3_jpeg_writer_stuffs_a_zero_after_each_ff_and_pads_with_ones()
    {
        var output = new ArrayBufferWriter<byte>();
        var writer = new MsbBitWriter(output, ByteStuffing.Jpeg);
        writer.Write(0xFF, 8);
        writer.Write(0x12, 8);
        writer.Write(0xFF, 8);
        writer.Write(0xFF, 8);
        writer.PadToByte(false);
        writer.Flush();
        Assert.Equal(new byte[] { 0xFF, 0x00, 0x12, 0xFF, 0x00, 0xFF, 0x00 }, output.WrittenSpan.ToArray());

        var padded = new ArrayBufferWriter<byte>();
        var w2 = new MsbBitWriter(padded, ByteStuffing.Jpeg);
        w2.Write(0b111, 3);
        w2.PadToByte(true);
        w2.Flush();
        Assert.Equal(new byte[] { 0xFF, 0x00 }, padded.WrittenSpan.ToArray());

        var plain = new ArrayBufferWriter<byte>();
        var w3 = new MsbBitWriter(plain);
        w3.Write(0b100, 3);
        w3.PadToByte(true);
        w3.Flush();
        Assert.Equal(new byte[] { 0b1001_1111 }, plain.WrittenSpan.ToArray());

        var lsbOut = new ArrayBufferWriter<byte>();
        var w4 = new LsbBitWriter(lsbOut);
        w4.Write(0b101, 3);
        w4.PadToByte(true);
        w4.Flush();
        Assert.Equal(new byte[] { 0b1111_1101 }, lsbOut.WrittenSpan.ToArray());

        byte[] payload = Acc.RandomBytes(9, 400);
        for (int i = 0; i < payload.Length; i += 3)
            payload[i] = 0xFF;
        var round = new ArrayBufferWriter<byte>();
        var w5 = new MsbBitWriter(round, ByteStuffing.Jpeg);
        foreach (byte b in payload)
            w5.Write(b, 8);
        w5.PadToByte(true);
        w5.Flush();
        var reader = new MsbBitReader(round.WrittenSpan, ByteStuffing.Jpeg);
        foreach (byte b in payload)
            Assert.Equal((uint)b, reader.Read(8));
        Assert.Equal(-1, reader.Marker);
    }
}

public sealed class SharedCodecPrimitivesAcceptanceCompression
{
    private static void Encode(HuffmanDecodeTable table, byte[] lengths, BitOrder order, int[] message)
    {
        uint[] codes = HuffmanCodeBuilder.CanonicalCodes(lengths, order);
        var output = new ArrayBufferWriter<byte>();
        if (order == BitOrder.Msb)
        {
            var w = new MsbBitWriter(output);
            foreach (int s in message)
                w.Write(codes[s], lengths[s]);
            w.PadToByte(false);
            w.Flush();
            var r = new MsbBitReader(output.WrittenSpan);
            foreach (int s in message)
                Assert.Equal(s, table.Decode(ref r));
        }
        else
        {
            var w = new LsbBitWriter(output);
            foreach (int s in message)
                w.Write(codes[s], lengths[s]);
            w.PadToByte(false);
            w.Flush();
            var r = new LsbBitReader(output.WrittenSpan);
            foreach (int s in message)
                Assert.Equal(s, table.Decode(ref r));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    public void a4_tables_decode_random_messages_encoded_with_canonical_codes(int maxLength)
    {
        var rng = new Random(400 + maxLength);
        int n = Math.Min(1 << maxLength, 40);
        var frequencies = new long[n];
        for (int s = 0; s < n; s++)
            frequencies[s] = rng.Next(1, 1000);
        // A skewed tail forces long codes where the limit allows them.
        for (int s = 0; s < Math.Min(n, 12); s++)
            frequencies[s] = 1L << Math.Min(s * 2, 40);

        byte[] lengths = HuffmanCodeBuilder.BuildLengths(frequencies, maxLength);
        Assert.All(lengths, l => Assert.InRange((int)l, 1, maxLength));

        var message = new int[800];
        for (int i = 0; i < message.Length; i++)
            message[i] = rng.Next(n);

        Encode(HuffmanDecodeTable.FromLengths(lengths, BitOrder.Msb, maxLength, false), lengths, BitOrder.Msb, message);
        Encode(HuffmanDecodeTable.FromLengths(lengths, BitOrder.Lsb, maxLength, false), lengths, BitOrder.Lsb, message);

        var bits = new byte[16];
        foreach (byte l in lengths)
            bits[l - 1]++;
        byte[] huffval = [.. Enumerable.Range(0, n).OrderBy(s => lengths[s]).ThenBy(s => s).Select(s => (byte)s)];
        Encode(HuffmanDecodeTable.FromJpeg(bits, huffval, true), lengths, BitOrder.Msb, message);
    }

    [Fact]
    public void a4_a_single_symbol_table_decodes_its_symbol_consuming_no_bits()
    {
        byte[] lengths = [0, 0, 1, 0];
        var data = new byte[] { 0xFF, 0x00 };
        var msbTable = HuffmanDecodeTable.FromLengths(lengths, BitOrder.Msb, 15, false);
        var lsbTable = HuffmanDecodeTable.FromLengths(lengths, BitOrder.Lsb, 15, false);
        var msb = new MsbBitReader(data);
        var lsb = new LsbBitReader(data);
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(2, msbTable.Decode(ref msb));
            Assert.Equal(2, lsbTable.Decode(ref lsb));
        }
        Assert.Equal(16, msb.BitsRemaining);
        Assert.Equal(16, lsb.BitsRemaining);
        Assert.Equal(0xFFu, msb.Read(8));
    }

    [Fact]
    public void a5_over_subscribed_lengths_fail_the_build()
    {
        foreach (BitOrder order in new[] { BitOrder.Msb, BitOrder.Lsb })
        {
            Assert.Throws<MalformedFileException>(() => HuffmanDecodeTable.FromLengths(new byte[] { 1, 1, 1 }, order, 15, false));
            Assert.Throws<MalformedFileException>(() => HuffmanDecodeTable.FromLengths(new byte[] { 1, 1, 1 }, order, 15, true));
            Assert.Throws<MalformedFileException>(() =>
                HuffmanDecodeTable.FromLengths(new byte[] { 2, 2, 2, 2, 2 }, order, 15, true)
            );
        }
        var bits = new byte[16];
        bits[0] = 3;
        Assert.Throws<MalformedFileException>(() => HuffmanDecodeTable.FromJpeg(bits, new byte[] { 1, 2, 3 }, true));
    }

    [Fact]
    public void a5_incomplete_tables_fail_unless_allowed_and_then_throw_on_an_unassigned_code()
    {
        byte[] lengths = [1, 2];
        foreach (BitOrder order in new[] { BitOrder.Msb, BitOrder.Lsb })
        {
            Assert.Throws<MalformedFileException>(() => HuffmanDecodeTable.FromLengths(lengths, order, 15, false));
            HuffmanDecodeTable table = HuffmanDecodeTable.FromLengths(lengths, order, 15, true);
            Assert.Throws<MalformedFileException>(() =>
            {
                byte[] ones = [0xFF, 0xFF];
                if (order == BitOrder.Msb)
                {
                    var r = new MsbBitReader(ones);
                    table.Decode(ref r);
                }
                else
                {
                    var r = new LsbBitReader(ones);
                    table.Decode(ref r);
                }
            });
        }

        var bits = new byte[16];
        bits[1] = 1;
        Assert.Throws<MalformedFileException>(() => HuffmanDecodeTable.FromJpeg(bits, new byte[] { 7 }, false));
        HuffmanDecodeTable jpeg = HuffmanDecodeTable.FromJpeg(bits, new byte[] { 7 }, true);
        var zero = new MsbBitReader(new byte[] { 0x00 });
        Assert.Equal(7, jpeg.Decode(ref zero));
        Assert.Throws<MalformedFileException>(() =>
        {
            var r = new MsbBitReader(new byte[] { 0xC0 });
            jpeg.Decode(ref r);
        });
    }

    private static long Optimum(long[] frequencies, int maxLength)
    {
        int n = frequencies.Length;
        long best = long.MaxValue;
        long one = 1L << maxLength;

        void Search(int i, long kraft, long cost)
        {
            if (cost >= best)
                return;
            if (i == n)
            {
                best = cost;
                return;
            }
            for (int l = 1; l <= maxLength; l++)
            {
                long k = kraft + (1L << (maxLength - l));
                if (k <= one)
                    Search(i + 1, k, cost + (frequencies[i] * l));
            }
        }

        Search(0, 0, 0);
        return best;
    }

    [Fact]
    public void a6_build_lengths_is_limited_complete_optimal_and_deterministic()
    {
        var rng = new Random(606);
        int cases = 0;
        for (int maxLength = 3; maxLength <= 6; maxLength++)
        {
            for (int n = 2; n <= 8; n++)
            {
                if (n > 1 << maxLength)
                    continue;
                for (int rep = 0; rep < 2; rep++)
                {
                    var f = new long[n];
                    for (int s = 0; s < n; s++)
                        f[s] = rng.Next(5) == 0 ? 0 : rng.Next(1, 200);
                    if (f.Count(x => x > 0) < 2)
                        continue;
                    byte[] lengths = HuffmanCodeBuilder.BuildLengths(f, maxLength);
                    byte[] again = HuffmanCodeBuilder.BuildLengths(f, maxLength);
                    Assert.Equal(lengths, again);

                    long kraft = 0;
                    long cost = 0;
                    for (int s = 0; s < n; s++)
                    {
                        if (f[s] == 0)
                        {
                            Assert.Equal(0, lengths[s]);
                            continue;
                        }
                        Assert.InRange((int)lengths[s], 1, maxLength);
                        kraft += 1L << (16 - lengths[s]);
                        cost += f[s] * lengths[s];
                    }
                    Assert.Equal(1L << 16, kraft);
                    long[] used = [.. f.Where(x => x > 0)];
                    Assert.Equal(Optimum(used, maxLength), cost);
                    cases++;
                }
            }
        }
        Assert.True(cases > 40);
    }

    [Fact]
    public void a6_build_lengths_with_a_tight_limit_still_stays_within_it()
    {
        var f = new long[16];
        for (int s = 0; s < f.Length; s++)
            f[s] = 1L << s;
        byte[] lengths = HuffmanCodeBuilder.BuildLengths(f, 5);
        Assert.All(lengths, l => Assert.InRange((int)l, 1, 5));
        long kraft = lengths.Sum(l => 1L << (16 - l));
        Assert.Equal(1L << 16, kraft);
        Assert.Equal(lengths, HuffmanCodeBuilder.BuildLengths(f, 5));
    }

    private static readonly byte[] QmDecisions = Convert.FromHexString(
        "00020051000000C00352872AAAAAAAAA82C02000FCD79EF674EAABF7697EE74C"
    );

    private static readonly byte[] QmCoded = Convert.FromHexString(
        "655B5144F7969D517855BFFF00FC5184C7CEF93900287D46708ECBC0F6FFD9"
    );

    private static byte[] QmDecode(ReadOnlySpan<byte> input, int decisions, out bool overrun, out int marker)
    {
        var decoder = new QmDecoder(input);
        byte state = 0;
        var bits = new byte[(decisions + 7) / 8];
        for (int i = 0; i < decisions; i++)
            bits[i >> 3] |= (byte)(decoder.Decode(ref state) << (7 - (i & 7)));
        overrun = decoder.Overrun;
        marker = decoder.Marker;
        return bits;
    }

    [Fact]
    public void a7_qm_decoder_decodes_the_t81_annex_k4_test_sequence()
    {
        byte[] bits = QmDecode(QmCoded, 256, out _, out _);
        Assert.Equal(QmDecisions, bits);
    }

    [Fact]
    public void a7_bool_coder_round_trips_random_bits_at_random_probabilities()
    {
        var rng = new Random(707);
        for (int round = 0; round < 20; round++)
        {
            int count = 1 + rng.Next(3000);
            var bits = new bool[count];
            var probabilities = new int[count];
            for (int i = 0; i < count; i++)
            {
                probabilities[i] = rng.Next(1, 256);
                bits[i] = rng.Next(256) >= probabilities[i];
            }
            var output = new ArrayBufferWriter<byte>();
            var encoder = new BoolEncoder(output);
            for (int i = 0; i < count; i++)
                encoder.WriteBool(bits[i], probabilities[i]);
            encoder.WriteLiteral(0xA5C3u, 16);
            encoder.WriteLiteral(0x1FFFFFFFu, 29);
            encoder.Flush();

            var decoder = new BoolDecoder(output.WrittenSpan);
            for (int i = 0; i < count; i++)
                Assert.Equal(bits[i], decoder.ReadBool(probabilities[i]));
            Assert.Equal(0xA5C3u, decoder.ReadLiteral(16));
            Assert.Equal(0x1FFFFFFFu, decoder.ReadLiteral(29));
        }
    }

    // RFC 6386 section 7.3's reference decoder, transcribed from the RFC's text.
    private sealed class RfcBoolDecoder(byte[] input)
    {
        private int _position;
        private uint _value = ((uint)Next(input, 0) << 8) | Next(input, 1);
        private uint _range = 255;
        private int _bitCount;

        private static byte Next(byte[] data, int i) => i < data.Length ? data[i] : (byte)0;

        public bool ReadBool(int probability)
        {
            if (_position == 0)
                _position = 2;
            uint split = 1 + (((_range - 1) * (uint)probability) >> 8);
            uint bigSplit = split << 8;
            bool retval;
            if (_value >= bigSplit)
            {
                retval = true;
                _range -= split;
                _value -= bigSplit;
            }
            else
            {
                retval = false;
                _range = split;
            }
            while (_range < 128)
            {
                _value <<= 1;
                _range <<= 1;
                if (++_bitCount == 8)
                {
                    _bitCount = 0;
                    _value |= Next(input, _position++);
                }
            }
            return retval;
        }
    }

    [Fact]
    public void a7_bool_decoder_reads_the_reference_decoders_vectors_exactly()
    {
        byte[] eighty = [0x80, 0, 0, 0];
        var d = new BoolDecoder(eighty);
        Assert.Equal(0x80u, d.ReadLiteral(8));
        byte[] forty = [0x40, 0, 0, 0];
        d = new BoolDecoder(forty);
        Assert.Equal(0x40u, d.ReadLiteral(8));
        d = new BoolDecoder(new byte[4]);
        Assert.Equal(0u, d.ReadLiteral(24));

        var rng = new Random(717);
        for (int round = 0; round < 50; round++)
        {
            byte[] data = Acc.RandomBytes(round, 200);
            data[0] &= 0x7F; // the RFC's encoder never produces a first value above range << 8
            var reference = new RfcBoolDecoder(data);
            var decoder = new BoolDecoder(data);
            for (int i = 0; i < 1000; i++)
            {
                int p = rng.Next(1, 256);
                Assert.Equal(reference.ReadBool(p), decoder.ReadBool(p));
            }
        }
    }

    [Fact]
    public void a8_qm_decoder_keeps_decoding_truncated_or_marker_ended_input_without_throwing()
    {
        _ = QmDecode(QmCoded.AsSpan(0, 10), 400, out bool overrun, out int marker);
        Assert.True(overrun);
        Assert.Equal(-1, marker);

        _ = QmDecode(ReadOnlySpan<byte>.Empty, 400, out overrun, out _);
        Assert.True(overrun);

        int end = QmCoded.AsSpan().IndexOf(new byte[] { 0xFF, 0xD9 }) + 2;
        byte[] bits = QmDecode(QmCoded.AsSpan(0, end), 256 + 200, out _, out marker);
        Assert.Equal(0xD9, marker);
        Assert.Equal(QmDecisions, bits.AsSpan(0, 32).ToArray());
    }

    [Fact]
    public void a8_bool_decoder_fills_with_zeros_reports_overrun_and_never_throws()
    {
        var empty = new BoolDecoder(ReadOnlySpan<byte>.Empty);
        for (int i = 0; i < 100; i++)
            Assert.False(empty.ReadBool(128));
        Assert.True(empty.Overrun);

        byte[] data = [0x12, 0x34, 0x56];
        var decoder = new BoolDecoder(data);
        for (int i = 0; i < 500; i++)
            decoder.ReadBool(1 + (i % 255));
        Assert.True(decoder.Overrun);
        Assert.Equal(0u, new BoolDecoder(new byte[2]).ReadLiteral(32));
    }

    private static byte[] LzwEncode(LzwOptions options, byte[] data)
    {
        var output = new ArrayBufferWriter<byte>();
        var encoder = new LzwEncoder(options, output);
        encoder.Encode(data);
        encoder.Finish();
        return output.WrittenSpan.ToArray();
    }

    private static byte[][] LzwInputs(int minimumCodeSize)
    {
        int symbols = 1 << minimumCodeSize;
        var rng = new Random(900 + minimumCodeSize);
        var random = new byte[30_000];
        for (int i = 0; i < random.Length; i++)
            random[i] = (byte)rng.Next(symbols);
        var run = new byte[6000];
        Array.Fill(run, (byte)(symbols - 1));
        var alternating = new byte[3001];
        for (int i = 0; i < alternating.Length; i++)
            alternating[i] = (byte)(i % 2 == 0 ? 0 : 1);
        var kwkwk = new byte[] { 1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0 };
        return [random, run, alternating, kwkwk, [0], [], [1, 0]];
    }

    [Fact]
    public void a9_encoder_and_decoder_round_trip_for_every_option_combination()
    {
        foreach (BitOrder order in new[] { BitOrder.Msb, BitOrder.Lsb })
        foreach (int early in new[] { 0, 1 })
            for (int min = 2; min <= 8; min++)
            {
                var options = new LzwOptions(order, early, min);
                foreach (byte[] data in LzwInputs(min))
                {
                    byte[] encoded = LzwEncode(options, data);
                    var output = new byte[data.Length + 16];
                    LzwResult result = new LzwDecoder(options).Decode(encoded, output);
                    Assert.Equal(LzwStatus.End, result.Status);
                    Assert.Equal(data.Length, result.Written);
                    Assert.Equal(data, output.AsSpan(0, result.Written).ToArray());
                }
            }
    }

    [Fact]
    public void a9_a_decode_fed_in_sub_block_sized_pieces_gives_the_same_bytes()
    {
        foreach (BitOrder order in new[] { BitOrder.Msb, BitOrder.Lsb })
        foreach (int early in new[] { 0, 1 })
        {
            var options = new LzwOptions(order, early, 8);
            byte[] data = Acc.RandomBytes(55, 40_000);
            for (int i = 0; i < data.Length; i += 7)
                data[i] = (byte)(i % 3);
            byte[] encoded = LzwEncode(options, data);

            var decoder = new LzwDecoder(options);
            var output = new byte[data.Length + 16];
            int written = 0;
            LzwStatus last = LzwStatus.InputExhausted;
            for (int offset = 0; offset < encoded.Length; offset += 255)
            {
                ReadOnlySpan<byte> piece = encoded.AsSpan(offset, Math.Min(255, encoded.Length - offset));
                LzwResult result = decoder.Decode(piece, output.AsSpan(written));
                written += result.Written;
                last = result.Status;
                Assert.NotEqual(LzwStatus.Corrupt, last);
            }
            Assert.Equal(LzwStatus.End, last);
            Assert.Equal(data, output.AsSpan(0, written).ToArray());
        }
    }

    [Fact]
    public void a10_a_code_above_the_next_free_code_is_corrupt_and_keeps_the_bytes_before_it()
    {
        var bits = new List<bool>();
        Acc.AddLsb(bits, 4, 3);
        Acc.AddLsb(bits, 1, 3);
        Acc.AddLsb(bits, 7, 3);
        Acc.AddLsb(bits, 0, 3);
        var output = new byte[16];
        LzwResult result = new LzwDecoder(LzwOptions.Gif(2)).Decode(Acc.Pack(bits, false), output);
        Assert.Equal(LzwStatus.Corrupt, result.Status);
        Assert.Equal(1, result.Written);
        Assert.Equal(1, output[0]);
    }

    [Fact]
    public void a10_output_full_never_writes_past_the_output()
    {
        byte[] data = Acc.RandomBytes(10, 300);
        byte[] encoded = LzwEncode(LzwOptions.Gif(8), data);
        var buffer = new byte[80];
        Array.Fill(buffer, (byte)0xEE);
        LzwResult result = new LzwDecoder(LzwOptions.Gif(8)).Decode(encoded, buffer.AsSpan(0, 50));
        Assert.Equal(LzwStatus.OutputFull, result.Status);
        Assert.Equal(50, result.Written);
        Assert.Equal(data.AsSpan(0, 50).ToArray(), buffer.AsSpan(0, 50).ToArray());
        Assert.All(buffer.Skip(50), b => Assert.Equal(0xEE, b));
    }

    [Fact]
    public void a10_input_exhausted_keeps_the_bytes_decoded_so_far()
    {
        var bits = new List<bool>();
        foreach (int code in new[] { 8, 1, 2, 3 })
            Acc.AddLsb(bits, (ulong)code, 4);
        var output = new byte[16];
        LzwResult result = new LzwDecoder(LzwOptions.Gif(3)).Decode(Acc.Pack(bits, false), output);
        Assert.Equal(LzwStatus.InputExhausted, result.Status);
        Assert.Equal(3, result.Written);
        Assert.Equal(new byte[] { 1, 2, 3 }, output.AsSpan(0, 3).ToArray());
    }

    [Fact]
    public void a10_a_full_table_without_a_clear_keeps_decoding_at_twelve_bits()
    {
        var rng = new Random(1010);
        const int count = 6000;
        var literals = new byte[count];
        rng.NextBytes(literals);
        var bits = new List<bool>();
        int width = 9;
        int available = 258;
        Acc.AddLsb(bits, 256, width);
        for (int i = 0; i < count; i++)
        {
            Acc.AddLsb(bits, literals[i], width);
            if (i >= 1 && available < 4096)
            {
                available++;
                if (available == 1 << width && width < 12)
                    width++;
            }
        }
        Assert.Equal(12, width);
        Acc.AddLsb(bits, 257, width);

        var output = new byte[count + 16];
        LzwResult result = new LzwDecoder(LzwOptions.Gif(8)).Decode(Acc.Pack(bits, false), output);
        Assert.Equal(LzwStatus.End, result.Status);
        Assert.Equal(count, result.Written);
        Assert.Equal(literals, output.AsSpan(0, count).ToArray());
    }

    [Fact]
    public void a10_it_decodes_a_gif_stream_of_minimum_code_size_one()
    {
        var bits = new List<bool>();
        Acc.AddLsb(bits, 2, 2);
        Acc.AddLsb(bits, 1, 2);
        var output = new byte[16];
        LzwResult result = new LzwDecoder(LzwOptions.Gif(1)).Decode(Acc.Pack(bits, false), output);
        Assert.NotEqual(LzwStatus.Corrupt, result.Status);
        Assert.True(result.Written >= 1);
        Assert.Equal(1, output[0]);
    }

    [Fact]
    public void a11_gif_encode_matches_the_goldens_recorded_before_gif_lzw_was_deleted()
    {
        // SHA-256 recorded from the encoder before GIF moved onto the shared LZW (git history of GifEncodeGoldenTests).
        var goldens = new (string Name, string Hash)[]
        {
            ("three-frames-loop", "60cc902ee2acf7c3064e1cae0adb0fc59f377ead31fded76797ed6ff1448f43f"),
            ("three-frames-once", "f6d4eab3d56065c847a089c3333ab27767fd50b727ae0c06b9515825a9db075c"),
            // Re-recorded per spec FR1/A11: GifLzw wrote this file's first-frame End code one bit narrow; old hash
            // 00f08dbfdad1a0f1365590c644da74e9105ad9032935950819f64da6124efff5.
            ("two-frames", "2f245a3636e389b46f0e2893bd45c84df06e09a88922660e295b523dca46ecdb"),
            ("still", "8443fc7015c4d7b27ed76d2d8b01a42a5276a1d359a7e2075c4d0fd1a4636985"),
            ("noisy", "a71e1ea881b08728f2dc8d74b83b8255d2670f26572e1986503dc90cb6d579a2"),
        };
        foreach ((string name, string hash) in goldens)
        {
            byte[] file = name switch
            {
                "three-frames-loop" or "three-frames-once" => GifCodecTests.Write(
                    new Darkraise.Imaging.Primitives.SizeI(GifCodecTests.W, GifCodecTests.H),
                    name == "three-frames-loop",
                    false,
                    (GifCodecTests.Frame(1), 10),
                    (GifCodecTests.Frame(2), 4),
                    (GifCodecTests.Frame(3), 100)
                ),
                "two-frames" => GifCodecTests.Write(
                    new Darkraise.Imaging.Primitives.SizeI(5, 4),
                    true,
                    false,
                    (
                        GifCodecTests.Bgra(
                            5,
                            4,
                            (x, y) => x == 2 && y == 1 ? GifCodecTests.Colour(0, 0) : GifCodecTests.Colour(x % 3)
                        ),
                        3
                    ),
                    (
                        GifCodecTests.Bgra(
                            5,
                            4,
                            (x, y) => (x + y) % 5 == 0 ? GifCodecTests.Colour(100 + y, 127) : GifCodecTests.Colour((10 * y) + x)
                        ),
                        4
                    )
                ),
                "still" => GifCodecTests.Write(
                    new Darkraise.Imaging.Primitives.SizeI(3, 3),
                    false,
                    false,
                    (GifCodecTests.Bgra(3, 3, (x, y) => GifCodecTests.Colour((y * 3) + x)), 0)
                ),
                _ => NoisyGif(),
            };
            Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant());
        }
    }

    private static byte[] NoisyGif()
    {
        var random = new Random(1234);
        byte[] pixels = GifCodecTests.Bgra(200, 150, (_, _) => GifCodecTests.Colour(random.Next(200)));
        return GifCodecTests.Write(new Darkraise.Imaging.Primitives.SizeI(200, 150), false, false, (pixels, 2));
    }

    [Fact]
    public void a11_the_sub_block_writer_never_holds_more_than_one_block_and_no_gif_lzw_type_remains()
    {
        var rng = new Random(111);
        var indices = new byte[60_000];
        for (int i = 0; i < indices.Length; i++)
            indices[i] = (byte)rng.Next(4);
        using var stream = new MemoryStream();
        var writer = new GifSubBlockWriter(stream);
        var encoder = new LzwEncoder(LzwOptions.Gif(2), writer);
        encoder.Encode(indices);
        encoder.Finish();
        writer.Complete();
        Assert.InRange(writer.PeakBuffered, 0, 255);

        byte[] framed = stream.ToArray();
        int position = 0;
        var payload = new List<byte>();
        while (framed[position] != 0)
        {
            int size = framed[position];
            payload.AddRange(framed.AsSpan(position + 1, size).ToArray());
            position += 1 + size;
            if (framed[position] != 0)
                Assert.Equal(255, size);
        }
        Assert.Equal(framed.Length - 1, position);
        var decoded = new byte[indices.Length + 16];
        LzwResult result = new LzwDecoder(LzwOptions.Gif(2)).Decode([.. payload], decoded);
        Assert.Equal(LzwStatus.End, result.Status);
        Assert.Equal(indices, decoded.AsSpan(0, result.Written).ToArray());

        Assert.DoesNotContain(
            Acc.Core.GetTypes(),
            t => t.Name.Contains("GifLzw", StringComparison.Ordinal) || t.Name.Contains("BitPacker", StringComparison.Ordinal)
        );
    }
}

public sealed class SharedCodecPrimitivesAcceptanceKernels
{
    private delegate void IdctFn(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<short> multipliers,
        Span<byte> output,
        int stride
    );

    private delegate void BlockFn(Span<int> block);

    private static void FillCoefficients(Random rng, short[] c, short[] q, int mode)
    {
        for (int i = 0; i < 64; i++)
        {
            q[i] = (short)(mode == 3 ? rng.Next(1, 32768) : rng.Next(1, 300));
            c[i] = mode switch
            {
                0 => (short)(rng.Next(5) == 0 ? rng.Next(-1023, 1024) : 0),
                1 => (short)rng.Next(-2047, 2048),
                2 => (short)(i == 0 ? rng.Next(-2047, 2048) : 0),
                _ => (short)rng.Next(short.MinValue, short.MaxValue + 1),
            };
        }
    }

    [Fact]
    public void a12_idct_scalar_v128_and_v256_agree_over_100000_blocks()
    {
        IdctFn[] paths = [JpegIdct.Islow8x8Scalar, JpegIdct.Islow8x8V128, JpegIdct.Islow8x8V256, JpegIdct.Islow8x8];
        var rng = new Random(1201);
        var c = new short[64];
        var q = new short[64];
        var outputs = new byte[paths.Length][];
        for (int i = 0; i < outputs.Length; i++)
            outputs[i] = new byte[64];
        for (int block = 0; block < 100_000; block++)
        {
            FillCoefficients(rng, c, q, block % 4);
            if (block % 17 == 0)
            {
                Array.Fill(c, (short)0);
                c[0] = (short)rng.Next(-2047, 2048);
            }
            for (int p = 0; p < paths.Length; p++)
                paths[p](c, q, outputs[p], 8);
            for (int p = 1; p < paths.Length; p++)
                Assert.True(outputs[0].AsSpan().SequenceEqual(outputs[p]), $"path {p} differs on block {block}");
        }
    }

    [Fact]
    public void a12_idct_edge_inputs_agree_across_paths()
    {
        IdctFn[] paths = [JpegIdct.Islow8x8Scalar, JpegIdct.Islow8x8V128, JpegIdct.Islow8x8V256];
        var c = new short[64];
        var q = new short[64];
        foreach (int magnitude in new[] { 1023, 2047 })
        foreach (int multiplier in new[] { 1, 2, 17, 255, 1000, 32767 })
        foreach (int sign in new[] { -1, 1 })
        {
            Array.Fill(q, (short)multiplier);
            for (int pattern = 0; pattern < 4; pattern++)
            {
                for (int i = 0; i < 64; i++)
                    c[i] = (short)(
                        sign
                        * magnitude
                        * (
                            pattern switch
                            {
                                0 => i == 0 ? 1 : 0,
                                1 => 1,
                                2 => i % 2 == 0 ? 1 : -1,
                                _ => i < 8 ? 1 : 0,
                            }
                        )
                    );
                var reference = new byte[64];
                paths[0](c, q, reference, 8);
                for (int p = 1; p < paths.Length; p++)
                {
                    var other = new byte[64];
                    paths[p](c, q, other, 8);
                    Assert.Equal(reference, other);
                }
            }
        }
    }

    [Fact]
    public void a12_fdct_and_quantize_agree_across_paths_over_100000_blocks()
    {
        BlockFn[] fdct = [JpegFdct.Islow8x8Scalar, JpegFdct.Islow8x8V128, JpegFdct.Islow8x8V256, JpegFdct.Islow8x8];
        var rng = new Random(1202);
        var table = new ushort[64];
        var divisors = new int[256];
        for (int block = 0; block < 100_000; block++)
        {
            var samples = new int[64];
            for (int i = 0; i < 64; i++)
                samples[i] = block % 5 == 0 ? rng.Next(-30000, 30001) : rng.Next(-128, 128);
            if (block % 11 == 0)
                Array.Fill(samples, rng.Next(-128, 128));
            int[][] results = new int[fdct.Length][];
            for (int p = 0; p < fdct.Length; p++)
            {
                results[p] = (int[])samples.Clone();
                fdct[p](results[p]);
            }
            for (int p = 1; p < fdct.Length; p++)
                Assert.True(results[0].AsSpan().SequenceEqual(results[p]), $"fdct path {p} differs on block {block}");

            for (int i = 0; i < 64; i++)
                table[i] = (ushort)rng.Next(1, 256);
            JpegFdct.ComputeDivisors(table, divisors);
            var scalar = new short[64];
            var v128 = new short[64];
            var v256 = new short[64];
            var dispatched = new short[64];
            int[] input = results[0];
            JpegFdct.QuantizeScalar(input, divisors, scalar);
            JpegFdct.QuantizeV128(input, divisors, v128);
            JpegFdct.QuantizeV256(input, divisors, v256);
            JpegFdct.Quantize(input, divisors, dispatched);
            Assert.True(scalar.AsSpan().SequenceEqual(v128), $"quantize v128 differs on block {block}");
            Assert.True(scalar.AsSpan().SequenceEqual(v256), $"quantize v256 differs on block {block}");
            Assert.True(scalar.AsSpan().SequenceEqual(dispatched), $"quantize dispatch differs on block {block}");
        }
    }

    [Fact]
    public void a12_ycbcr_rgb_conversions_agree_across_paths_for_every_layout_and_odd_widths()
    {
        var rng = new Random(1203);
        long pixels = 0;
        while (pixels < 100_000)
        {
            int width = rng.Next(1, 71);
            pixels += width;
            byte[] y = Acc.RandomBytes(rng.Next(), width);
            byte[] cb = Acc.RandomBytes(rng.Next(), width);
            byte[] cr = Acc.RandomBytes(rng.Next(), width);
            if (rng.Next(7) == 0)
            {
                Array.Fill(y, (byte)255);
                Array.Fill(cb, (byte)rng.Next(256));
            }
            foreach (RgbLayout layout in new[] { RgbLayout.Rgb, RgbLayout.Rgba, RgbLayout.Bgra })
            {
                int pixel = layout == RgbLayout.Rgb ? 3 : 4;
                var scalar = new byte[width * pixel];
                var v128 = new byte[width * pixel];
                var v256 = new byte[width * pixel];
                var dispatched = new byte[width * pixel];
                JpegColor.YCbCrToRgbScalar(y, cb, cr, scalar, width, layout);
                JpegColor.YCbCrToRgbV128(y, cb, cr, v128, width, layout);
                JpegColor.YCbCrToRgbV256(y, cb, cr, v256, width, layout);
                JpegColor.YCbCrToRgb(y, cb, cr, dispatched, width, layout);
                Assert.Equal(scalar, v128);
                Assert.Equal(scalar, v256);
                Assert.Equal(scalar, dispatched);
                if (layout != RgbLayout.Rgb)
                {
                    for (int i = 0; i < width; i++)
                        Assert.Equal(255, scalar[(i * 4) + 3]);
                }

                var rgb = scalar;
                var ys = new byte[width];
                var cbs = new byte[width];
                var crs = new byte[width];
                var y128 = new byte[width];
                var cb128 = new byte[width];
                var cr128 = new byte[width];
                var y256 = new byte[width];
                var cb256 = new byte[width];
                var cr256 = new byte[width];
                JpegColor.RgbToYCbCrScalar(rgb, width, layout, ys, cbs, crs);
                JpegColor.RgbToYCbCrV128(rgb, width, layout, y128, cb128, cr128);
                JpegColor.RgbToYCbCrV256(rgb, width, layout, y256, cb256, cr256);
                Assert.Equal(ys, y128);
                Assert.Equal(cbs, cb128);
                Assert.Equal(crs, cr128);
                Assert.Equal(ys, y256);
                Assert.Equal(cbs, cb256);
                Assert.Equal(crs, cr256);
            }
        }
    }

    [Fact]
    public void a12_up_and_downsampling_agree_across_paths_for_odd_widths_and_row_ends()
    {
        var rng = new Random(1204);
        long samples = 0;
        while (samples < 100_000)
        {
            int width = rng.Next(2, 90);
            samples += width * 4L;
            byte[] a = Acc.RandomBytes(rng.Next(), width);
            byte[] b = Acc.RandomBytes(rng.Next(), width);
            if (rng.Next(9) == 0)
            {
                Array.Fill(a, (byte)255);
                Array.Fill(b, (byte)0);
            }

            var s1 = new byte[width * 2];
            var v1 = new byte[width * 2];
            var w1 = new byte[width * 2];
            JpegResample.UpsampleH2V1FancyScalar(a, width, s1);
            JpegResample.UpsampleH2V1FancyV128(a, width, v1);
            JpegResample.UpsampleH2V1FancyV256(a, width, w1);
            Assert.Equal(s1, v1);
            Assert.Equal(s1, w1);

            var s2 = new byte[width * 2];
            var v2 = new byte[width * 2];
            var w2 = new byte[width * 2];
            JpegResample.UpsampleH2V2FancyScalar(a, b, width, s2);
            JpegResample.UpsampleH2V2FancyV128(a, b, width, v2);
            JpegResample.UpsampleH2V2FancyV256(a, b, width, w2);
            Assert.Equal(s2, v2);
            Assert.Equal(s2, w2);

            byte[] wide = Acc.RandomBytes(rng.Next(), width * 2);
            byte[] wide2 = Acc.RandomBytes(rng.Next(), width * 2);
            var d1 = new byte[width];
            var d1a = new byte[width];
            var d1b = new byte[width];
            JpegResample.DownsampleH2V1Scalar(wide, width, d1);
            JpegResample.DownsampleH2V1V128(wide, width, d1a);
            JpegResample.DownsampleH2V1V256(wide, width, d1b);
            Assert.Equal(d1, d1a);
            Assert.Equal(d1, d1b);

            var d2 = new byte[width];
            var d2a = new byte[width];
            var d2b = new byte[width];
            JpegResample.DownsampleH2V2Scalar(wide, wide2, width, d2);
            JpegResample.DownsampleH2V2V128(wide, wide2, width, d2a);
            JpegResample.DownsampleH2V2V256(wide, wide2, width, d2b);
            Assert.Equal(d2, d2a);
            Assert.Equal(d2, d2b);
        }
    }

    [Fact]
    public void a12_ycbcr_matrix_agrees_across_paths_for_every_depth_standard_and_range()
    {
        var rng = new Random(1205);
        foreach (int bits in new[] { 8, 10, 12, 16 })
        foreach (YCbCrStandard standard in Enum.GetValues<YCbCrStandard>())
        foreach (bool full in new[] { false, true })
        foreach (bool alpha in new[] { false, true })
        {
            int width = rng.Next(900, 1100);
            var y = new ushort[width];
            var cb = new ushort[width];
            var cr = new ushort[width];
            for (int i = 0; i < width; i++)
            {
                y[i] = (ushort)rng.Next(1 << bits);
                cb[i] = (ushort)rng.Next(1 << bits);
                cr[i] = (ushort)rng.Next(1 << bits);
            }
            int per = alpha ? 4 : 3;
            var s8 = new byte[width * per];
            var a8 = new byte[width * per];
            var b8 = new byte[width * per];
            var d8 = new byte[width * per];
            YCbCrMatrix.ConvertScalar(y, cb, cr, bits, standard, full, s8, width, alpha);
            YCbCrMatrix.ConvertV128(y, cb, cr, bits, standard, full, a8, width, alpha);
            YCbCrMatrix.ConvertV256(y, cb, cr, bits, standard, full, b8, width, alpha);
            YCbCrMatrix.Convert(y, cb, cr, bits, standard, full, d8, width, alpha);
            Assert.Equal(s8, a8);
            Assert.Equal(s8, b8);
            Assert.Equal(s8, d8);

            var s16 = new ushort[width * per];
            var a16 = new ushort[width * per];
            var b16 = new ushort[width * per];
            YCbCrMatrix.ConvertScalar(y, cb, cr, bits, standard, full, s16, width, alpha);
            YCbCrMatrix.ConvertV128(y, cb, cr, bits, standard, full, a16, width, alpha);
            YCbCrMatrix.ConvertV256(y, cb, cr, bits, standard, full, b16, width, alpha);
            Assert.Equal(s16, a16);
            Assert.Equal(s16, b16);
        }
    }

    private static PixelFormat Rgb(SampleType type, AlphaMode alpha, ChannelOrder order, bool alphaFirst = false) =>
        new(ColorModel.Rgb, type, alpha, order, alphaFirst);

    [Fact]
    public void a12_pixel_converter_8_bit_permutations_gray_expansion_and_depth_changes_agree_across_paths()
    {
        PixelFormat rgb8 = PixelFormat.Rgb8;
        PixelFormat rgba8 = PixelFormat.Rgba8;
        PixelFormat bgra8 = PixelFormat.Bgra8;
        PixelFormat argb8 = Rgb(SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Rgb, true);
        PixelFormat abgr8 = Rgb(SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Bgr, true);
        PixelFormat bgr8 = Rgb(SampleType.UInt8, AlphaMode.None, ChannelOrder.Bgr);
        (PixelFormat From, PixelFormat To)[] pairs =
        [
            (rgb8, bgra8),
            (rgb8, rgba8),
            (rgba8, bgra8),
            (bgra8, rgba8),
            (bgra8, rgb8),
            (rgba8, argb8),
            (argb8, abgr8),
            (abgr8, bgr8),
            (bgr8, rgb8),
            (PixelFormat.Gray8, rgb8),
            (PixelFormat.Gray8, bgra8),
            (PixelFormat.GrayAlpha8, rgba8),
            (rgb8, PixelFormat.Rgb16),
            (PixelFormat.Rgb16, rgb8),
            (PixelFormat.Gray8, PixelFormat.Gray16),
            (PixelFormat.Gray16, PixelFormat.Gray8),
            (rgba8, PixelFormat.Rgba16),
            (PixelFormat.Bgra16, bgra8),
        ];
        var rng = new Random(1206);
        foreach ((PixelFormat from, PixelFormat to) in pairs)
        {
            Assert.True(PixelConverter.CanConvert(from, to));
            long total = 0;
            while (total < 100_000)
            {
                int width = rng.Next(1, 98);
                int rows = 20;
                total += (long)width * rows;
                int sourceStride = (width * from.BytesPerPixel(0)) + rng.Next(0, 5);
                int targetStride = (width * to.BytesPerPixel(0)) + rng.Next(0, 5);
                byte[] source = Acc.RandomBytes(rng.Next(), sourceStride * rows);
                var scalar = new byte[targetStride * rows];
                var v128 = new byte[targetStride * rows];
                var v256 = new byte[targetStride * rows];
                var dispatched = new byte[targetStride * rows];
                Array.Fill(scalar, (byte)0x5A);
                Array.Fill(v128, (byte)0x5A);
                Array.Fill(v256, (byte)0x5A);
                Array.Fill(dispatched, (byte)0x5A);
                PixelConverter.ConvertRowsScalar(from, source, sourceStride, to, scalar, targetStride, width, rows);
                PixelConverter.ConvertRowsV128(from, source, sourceStride, to, v128, targetStride, width, rows);
                PixelConverter.ConvertRowsV256(from, source, sourceStride, to, v256, targetStride, width, rows);
                PixelConverter.ConvertRows(from, source, sourceStride, to, dispatched, targetStride, width, rows);
                Assert.True(scalar.AsSpan().SequenceEqual(v128), $"{from} -> {to}: v128 differs");
                Assert.True(scalar.AsSpan().SequenceEqual(v256), $"{from} -> {to}: v256 differs");
                Assert.True(scalar.AsSpan().SequenceEqual(dispatched), $"{from} -> {to}: dispatch differs");
            }
        }
    }

    [Fact]
    public void a12_isa_specific_helpers_run_both_branches_and_assert_the_isa()
    {
        System.Runtime.InteropServices.Architecture architecture = RuntimeInformation.ProcessArchitecture;
        if (architecture == System.Runtime.InteropServices.Architecture.X64)
        {
            Assert.True(Sse2.IsSupported, "Sse2 must be supported on x64");
            Assert.True(Ssse3.IsSupported, "Ssse3 must be supported on x64");
            Assert.True(Avx2.IsSupported, "Avx2 must be supported on x64");
        }
        else if (architecture == System.Runtime.InteropServices.Architecture.Arm64)
        {
            Assert.True(AdvSimd.IsSupported, "AdvSimd must be supported on arm64");
        }

        var rng = new Random(1207);
        var shorts = new short[32];
        var other = new short[32];
        var bytes = new byte[64];
        var indices = new byte[64];
        for (int round = 0; round < 100_000; round++)
        {
            for (int i = 0; i < 32; i++)
            {
                shorts[i] = (short)rng.Next(short.MinValue, short.MaxValue + 1);
                other[i] = (short)rng.Next(short.MinValue, short.MaxValue + 1);
            }
            if (round % 50 == 0)
            {
                Array.Fill(shorts, short.MinValue);
                Array.Fill(other, short.MinValue);
            }
            Vector128<short> a128 = Vector128.Create<short>(shorts.AsSpan(0, 8));
            Vector128<short> b128 = Vector128.Create<short>(other.AsSpan(0, 8));
            Assert.Equal(SimdOps.MultiplyAddAdjacentPortable(a128, b128), SimdOps.MultiplyAddAdjacentIsa(a128, b128));
            Vector256<short> a256 = Vector256.Create<short>(shorts.AsSpan(0, 16));
            Vector256<short> b256 = Vector256.Create<short>(other.AsSpan(0, 16));
            Assert.Equal(SimdOps.MultiplyAddAdjacentPortable(a256, b256), SimdOps.MultiplyAddAdjacentIsa(a256, b256));

            rng.NextBytes(bytes);
            rng.NextBytes(indices);
            Vector128<byte> x128 = Vector128.Create<byte>(bytes.AsSpan(0, 16));
            Vector128<byte> i128 = Vector128.Create<byte>(indices.AsSpan(0, 16));
            Assert.Equal(SimdOps.ShufflePortable(x128, i128), SimdOps.ShuffleIsa(x128, i128));
            Vector256<byte> x256 = Vector256.Create<byte>(bytes.AsSpan(0, 32));
            Vector256<byte> i256 = Vector256.Create<byte>(indices.AsSpan(0, 32));
            Assert.Equal(SimdOps.ShufflePortable(x256, i256), SimdOps.ShuffleIsa(x256, i256));
        }
    }

    private static double C(int k) => k == 0 ? 1 / Math.Sqrt(2) : 1;

    // Orthonormal 8x8 DCT pair in doubles: index = row * 8 + column.
    private static double[] Forward(double[] samples)
    {
        var f = new double[64];
        for (int v = 0; v < 8; v++)
        for (int u = 0; u < 8; u++)
        {
            double sum = 0;
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                sum +=
                    samples[(y * 8) + x]
                    * Math.Cos(((2 * x) + 1) * u * Math.PI / 16)
                    * Math.Cos(((2 * y) + 1) * v * Math.PI / 16);
            f[(v * 8) + u] = 0.25 * C(u) * C(v) * sum;
        }
        return f;
    }

    private static double[] Inverse(double[] coefficients)
    {
        var s = new double[64];
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            double sum = 0;
            for (int v = 0; v < 8; v++)
            for (int u = 0; u < 8; u++)
                sum +=
                    C(u)
                    * C(v)
                    * coefficients[(v * 8) + u]
                    * Math.Cos(((2 * x) + 1) * u * Math.PI / 16)
                    * Math.Cos(((2 * y) + 1) * v * Math.PI / 16);
            s[(y * 8) + x] = 0.25 * sum;
        }
        return s;
    }

    [Fact]
    public void a13_idct_8_and_12_bit_are_within_one_of_the_double_precision_reference()
    {
        var rng = new Random(1301);
        int checkedBlocks = 0;
        for (int block = 0; block < 400; block++)
        {
            var spatial = new double[64];
            for (int i = 0; i < 64; i++)
                spatial[i] = rng.Next(-110, 111);
            double[] f = Forward(spatial);
            var c = new short[64];
            var ones = new short[64];
            var wide = new int[64];
            for (int i = 0; i < 64; i++)
            {
                c[i] = (short)Math.Round(f[i]);
                ones[i] = 1;
                wide[i] = 1;
            }
            double[] reference = Inverse([.. c.Select(x => (double)x)]);
            if (reference.Any(r => r + 128 < 0.5 || r + 128 > 254.5))
                continue;
            checkedBlocks++;

            var actual = new byte[64];
            JpegIdct.Islow8x8Scalar(c, ones, actual, 8);
            for (int i = 0; i < 64; i++)
                Assert.InRange(Math.Abs(actual[i] - (reference[i] + 128)), 0, 1.0 + 0.5);

            var scaled = new double[64];
            var c12 = new short[64];
            for (int i = 0; i < 64; i++)
                scaled[i] = spatial[i] * 12;
            double[] f12 = Forward(scaled);
            for (int i = 0; i < 64; i++)
                c12[i] = (short)Math.Round(f12[i]);
            double[] ref12 = Inverse([.. c12.Select(x => (double)x)]);
            var out12 = new short[64];
            JpegIdct.Islow8x8Bits12(c12, wide, out12, 8);
            for (int i = 0; i < 64; i++)
                Assert.InRange(Math.Abs(out12[i] - (ref12[i] + 2048)), 0, 1.5);
        }
        Assert.True(checkedBlocks > 100);
    }

    [Fact]
    public void a13_fdct_is_within_one_of_eight_times_the_orthonormal_dct()
    {
        var rng = new Random(1302);
        for (int block = 0; block < 300; block++)
        {
            var samples = new int[64];
            var spatial = new double[64];
            for (int i = 0; i < 64; i++)
            {
                samples[i] = rng.Next(-128, 128);
                spatial[i] = samples[i];
            }
            double[] f = Forward(spatial);
            JpegFdct.Islow8x8Scalar(samples);
            for (int i = 0; i < 64; i++)
                Assert.InRange(Math.Abs(samples[i] - (8 * f[i])), 0, 1.5);
        }
    }

    [Fact]
    public void a13_reduced_idcts_keep_a_dc_only_block_within_one_of_dc_over_eight()
    {
        foreach (int dc in new[] { -1000, -333, -8, 0, 7, 100, 777, 1016 })
        foreach (int q in new[] { 1, 3, 16 })
        {
            var c = new short[64];
            c[0] = (short)Math.Clamp(dc, -2047, 2047);
            var m = new short[64];
            Array.Fill(m, (short)q);
            // A13 covers results in range; out of range, libjpeg's RANGE_MASK wrap applies, which the goldens pin.
            double expected = 128 + (c[0] * q / 8.0);
            if (expected is < 0 or > 255)
                continue;
            var out4 = new byte[16];
            var out2 = new byte[4];
            var out1 = new byte[1];
            JpegIdct.Islow4x4(c, m, out4, 4);
            JpegIdct.Islow2x2(c, m, out2, 2);
            JpegIdct.Islow1x1(c, m, out1, 1);
            Assert.All(out4, v => Assert.InRange(Math.Abs(v - expected), 0, 1.5));
            Assert.All(out2, v => Assert.InRange(Math.Abs(v - expected), 0, 1.5));
            Assert.All(out1, v => Assert.InRange(Math.Abs(v - expected), 0, 1.5));
        }
    }

    // A test-only scalar reference of jpeg_idct_islow with 64-bit intermediates (jidctint.c, CONST_BITS 13, PASS1_BITS 2).
    private static byte[] ReferenceIslow(short[] coefficients, short[] multipliers)
    {
        const int ConstBits = 13;
        const int Pass1 = 2;
        long Fix(double x) => (long)Math.Floor((x * (1 << ConstBits)) + 0.5);
        long f0298 = Fix(0.298631336),
            f0390 = Fix(0.390180644),
            f0541 = Fix(0.541196100),
            f0765 = Fix(0.765366865),
            f0899 = Fix(0.899976223),
            f1175 = Fix(1.175875602),
            f1501 = Fix(1.501321110),
            f1847 = Fix(1.847759065),
            f1961 = Fix(1.961570560),
            f2053 = Fix(2.053119869),
            f2562 = Fix(2.562915447),
            f3072 = Fix(3.072711026);
        long Descale(long x, int n) => (x + (1L << (n - 1))) >> n;

        void OneD(long[] d, int start, int step, int shift, long[] result, int resultStart, int resultStep)
        {
            long z2 = d[start + (2 * step)],
                z3 = d[start + (6 * step)];
            long z1 = (z2 + z3) * f0541;
            long tmp2 = z1 + (z3 * -f1847);
            long tmp3 = z1 + (z2 * f0765);
            z2 = d[start];
            z3 = d[start + (4 * step)];
            long tmp0 = (z2 + z3) << ConstBits;
            long tmp1 = (z2 - z3) << ConstBits;
            long tmp10 = tmp0 + tmp3,
                tmp13 = tmp0 - tmp3,
                tmp11 = tmp1 + tmp2,
                tmp12 = tmp1 - tmp2;
            tmp0 = d[start + (7 * step)];
            tmp1 = d[start + (5 * step)];
            tmp2 = d[start + (3 * step)];
            tmp3 = d[start + step];
            z1 = tmp0 + tmp3;
            z2 = tmp1 + tmp2;
            z3 = tmp0 + tmp2;
            long z4 = tmp1 + tmp3;
            long z5 = (z3 + z4) * f1175;
            tmp0 *= f0298;
            tmp1 *= f2053;
            tmp2 *= f3072;
            tmp3 *= f1501;
            z1 *= -f0899;
            z2 *= -f2562;
            z3 *= -f1961;
            z4 *= -f0390;
            z3 += z5;
            z4 += z5;
            tmp0 += z1 + z3;
            tmp1 += z2 + z4;
            tmp2 += z2 + z3;
            tmp3 += z1 + z4;
            result[resultStart] = Descale(tmp10 + tmp3, shift);
            result[resultStart + (7 * resultStep)] = Descale(tmp10 - tmp3, shift);
            result[resultStart + resultStep] = Descale(tmp11 + tmp2, shift);
            result[resultStart + (6 * resultStep)] = Descale(tmp11 - tmp2, shift);
            result[resultStart + (2 * resultStep)] = Descale(tmp12 + tmp1, shift);
            result[resultStart + (5 * resultStep)] = Descale(tmp12 - tmp1, shift);
            result[resultStart + (3 * resultStep)] = Descale(tmp13 + tmp0, shift);
            result[resultStart + (4 * resultStep)] = Descale(tmp13 - tmp0, shift);
        }

        var input = new long[64];
        for (int i = 0; i < 64; i++)
            input[i] = (long)coefficients[i] * multipliers[i];
        var workspace = new long[64];
        for (int column = 0; column < 8; column++)
            OneD(input, column, 8, ConstBits - Pass1, workspace, column, 8);
        var output = new byte[64];
        var row = new long[8];
        for (int r = 0; r < 8; r++)
        {
            OneD(workspace, r * 8, 1, ConstBits + Pass1 + 3, row, 0, 1);
            for (int c = 0; c < 8; c++)
            {
                long m = row[c] & 1023;
                output[(r * 8) + c] = (byte)(
                    m < 128 ? m + 128
                    : m < 512 ? 255
                    : m < 896 ? 0
                    : m - 896
                );
            }
        }
        return output;
    }

    [Fact]
    public void a13_shipped_islow_equals_a_64_bit_reference_within_the_bound_b_of_1173()
    {
        var rng = new Random(1303);
        var c = new short[64];
        var q = new short[64];
        var actual = new byte[64];
        for (int block = 0; block < 20_000; block++)
        {
            for (int i = 0; i < 64; i++)
            {
                q[i] = (short)rng.Next(1, 9);
                int limit = 1173 / q[i];
                c[i] = (short)(block % 3 == 0 ? (rng.Next(2) == 0 ? -limit : limit) : rng.Next(-limit, limit + 1));
            }
            JpegIdct.Islow8x8Scalar(c, q, actual, 8);
            Assert.Equal(ReferenceIslow(c, q), actual);
        }
    }

    [Fact]
    public void a13_colour_kernels_are_within_one_of_double_precision_at_8_and_12_bits()
    {
        var rng = new Random(1304);
        for (int round = 0; round < 40; round++)
        {
            int width = 400;
            byte[] y = Acc.RandomBytes(rng.Next(), width);
            byte[] cb = Acc.RandomBytes(rng.Next(), width);
            byte[] cr = Acc.RandomBytes(rng.Next(), width);
            var rgb = new byte[width * 3];
            JpegColor.YCbCrToRgbScalar(y, cb, cr, rgb, width, RgbLayout.Rgb);
            for (int i = 0; i < width; i++)
            {
                double r = y[i] + (1.402 * (cr[i] - 128));
                double g = y[i] - (0.344136 * (cb[i] - 128)) - (0.714136 * (cr[i] - 128));
                double b = y[i] + (1.772 * (cb[i] - 128));
                Assert.InRange(Math.Abs(rgb[i * 3] - Math.Clamp(r, 0, 255)), 0, 1.01);
                Assert.InRange(Math.Abs(rgb[(i * 3) + 1] - Math.Clamp(g, 0, 255)), 0, 1.01);
                Assert.InRange(Math.Abs(rgb[(i * 3) + 2] - Math.Clamp(b, 0, 255)), 0, 1.01);
            }

            var yy = new byte[width];
            var cbb = new byte[width];
            var crr = new byte[width];
            JpegColor.RgbToYCbCrScalar(rgb, width, RgbLayout.Rgb, yy, cbb, crr);
            for (int i = 0; i < width; i++)
            {
                double r = rgb[i * 3],
                    g = rgb[(i * 3) + 1],
                    b = rgb[(i * 3) + 2];
                Assert.InRange(Math.Abs(yy[i] - Math.Clamp((0.299 * r) + (0.587 * g) + (0.114 * b), 0, 255)), 0, 1.01);
                Assert.InRange(
                    Math.Abs(cbb[i] - Math.Clamp((-0.168736 * r) - (0.331264 * g) + (0.5 * b) + 128, 0, 255)),
                    0,
                    1.01
                );
                Assert.InRange(Math.Abs(crr[i] - Math.Clamp((0.5 * r) - (0.418688 * g) - (0.081312 * b) + 128, 0, 255)), 0, 1.01);
            }

            var y12 = new ushort[width];
            var cb12 = new ushort[width];
            var cr12 = new ushort[width];
            for (int i = 0; i < width; i++)
            {
                y12[i] = (ushort)rng.Next(4096);
                cb12[i] = (ushort)rng.Next(4096);
                cr12[i] = (ushort)rng.Next(4096);
            }
            var out12 = new ushort[width * 3];
            JpegColor.YCbCrToRgb(y12, cb12, cr12, out12, width, RgbLayout.Rgb, 12);
            for (int i = 0; i < width; i++)
            {
                double r = y12[i] + (1.402 * (cr12[i] - 2048));
                double b = y12[i] + (1.772 * (cb12[i] - 2048));
                Assert.InRange(Math.Abs(out12[i * 3] - Math.Clamp(r, 0, 4095)), 0, 1.01);
                Assert.InRange(Math.Abs(out12[(i * 3) + 2] - Math.Clamp(b, 0, 4095)), 0, 1.01);
            }
        }
    }

    [Fact]
    public void a13_fancy_h2v1_upsampling_is_within_one_of_the_triangle_filter()
    {
        var rng = new Random(1305);
        for (int round = 0; round < 200; round++)
        {
            int width = rng.Next(2, 60);
            byte[] input = Acc.RandomBytes(rng.Next(), width);
            var output = new byte[width * 2];
            JpegResample.UpsampleH2V1FancyScalar(input, width, output);
            Assert.Equal(input[0], output[0]);
            Assert.Equal(input[width - 1], output[(width * 2) - 1]);
            for (int i = 1; i < width; i++)
                Assert.InRange(Math.Abs(output[2 * i] - (((3.0 * input[i]) + input[i - 1]) / 4)), 0, 1.0);
            for (int i = 0; i < width - 1; i++)
                Assert.InRange(Math.Abs(output[(2 * i) + 1] - (((3.0 * input[i]) + input[i + 1]) / 4)), 0, 1.0);
        }
    }

    private static double[] YccReference(int y, int cb, int cr, int bits, YCbCrStandard standard, bool full)
    {
        (double kr, double kb) = standard switch
        {
            YCbCrStandard.Bt601 => (0.299, 0.114),
            YCbCrStandard.Bt709 => (0.2126, 0.0722),
            _ => (0.2627, 0.0593),
        };
        double kg = 1 - kr - kb;
        double scale = 1 << (bits - 8);
        double yn = full ? y / ((256 * scale) - 1) : (y - (16 * scale)) / (219 * scale);
        double cbn = full ? (cb - (128 * scale)) / ((256 * scale) - 1) : (cb - (128 * scale)) / (224 * scale);
        double crn = full ? (cr - (128 * scale)) / ((256 * scale) - 1) : (cr - (128 * scale)) / (224 * scale);
        double r = yn + (2 * (1 - kr) * crn);
        double b = yn + (2 * (1 - kb) * cbn);
        double g = (yn - (kr * r) - (kb * b)) / kg;
        return [Math.Clamp(r, 0, 1), Math.Clamp(g, 0, 1), Math.Clamp(b, 0, 1)];
    }

    [Fact]
    public void a14_ycbcr_matrix_is_within_one_of_the_double_reference_and_exact_at_black_white_and_neutral()
    {
        var rng = new Random(1401);
        foreach (int bits in new[] { 8, 10, 12, 16 })
        foreach (YCbCrStandard standard in Enum.GetValues<YCbCrStandard>())
        foreach (bool full in new[] { false, true })
        {
            int max = (1 << bits) - 1;
            int centre = 1 << (bits - 1);
            int width = 600;
            var y = new ushort[width];
            var cb = new ushort[width];
            var cr = new ushort[width];
            for (int i = 0; i < width; i++)
            {
                y[i] = (ushort)rng.Next(max + 1);
                cb[i] = (ushort)rng.Next(max + 1);
                cr[i] = (ushort)rng.Next(max + 1);
            }
            var out8 = new byte[width * 3];
            var out16 = new ushort[width * 3];
            YCbCrMatrix.Convert(y, cb, cr, bits, standard, full, out8, width, false);
            YCbCrMatrix.Convert(y, cb, cr, bits, standard, full, out16, width, false);
            for (int i = 0; i < width; i++)
            {
                double[] r = YccReference(y[i], cb[i], cr[i], bits, standard, full);
                for (int k = 0; k < 3; k++)
                {
                    Assert.InRange(Math.Abs(out8[(i * 3) + k] - (r[k] * 255)), 0, 1.0 + 0.5);
                    Assert.InRange(Math.Abs(out16[(i * 3) + k] - (r[k] * 65535)), 0, 1.0 + 0.5);
                }
            }

            int black = full ? 0 : 16 << (bits - 8);
            int white = full ? max : 235 << (bits - 8);
            ushort[] lumas = [(ushort)black, (ushort)white];
            ushort[] chroma = [(ushort)centre, (ushort)centre];
            var corners8 = new byte[6];
            var corners16 = new ushort[6];
            YCbCrMatrix.Convert(lumas, chroma, chroma, bits, standard, full, corners8, 2, false);
            YCbCrMatrix.Convert(lumas, chroma, chroma, bits, standard, full, corners16, 2, false);
            Assert.Equal(new byte[] { 0, 0, 0, 255, 255, 255 }, corners8);
            Assert.Equal(new ushort[] { 0, 0, 0, 65535, 65535, 65535 }, corners16);

            var ramp = new ushort[max + 1 > 4096 ? 4096 : max + 1];
            for (int i = 0; i < ramp.Length; i++)
                ramp[i] = (ushort)(i * (max + 1) / ramp.Length);
            var centres = new ushort[ramp.Length];
            Array.Fill(centres, (ushort)centre);
            var grey8 = new byte[ramp.Length * 3];
            var grey16 = new ushort[ramp.Length * 3];
            YCbCrMatrix.Convert(ramp, centres, centres, bits, standard, full, grey8, ramp.Length, false);
            YCbCrMatrix.Convert(ramp, centres, centres, bits, standard, full, grey16, ramp.Length, false);
            for (int i = 0; i < ramp.Length; i++)
            {
                Assert.Equal(grey8[i * 3], grey8[(i * 3) + 1]);
                Assert.Equal(grey8[i * 3], grey8[(i * 3) + 2]);
                Assert.Equal(grey16[i * 3], grey16[(i * 3) + 1]);
                Assert.Equal(grey16[i * 3], grey16[(i * 3) + 2]);
            }
        }
    }
}

public sealed class SharedCodecPrimitivesAcceptancePixelConverter
{
    private static byte[] Convert(PixelFormat from, byte[] source, PixelFormat to, int width = 1)
    {
        var destination = new byte[width * to.BytesPerPixel(0)];
        PixelConverter.ConvertRows(from, source, source.Length, to, destination, destination.Length, width, 1);
        return destination;
    }

    private static PixelFormat Fmt(
        ColorModel model,
        SampleType sample,
        AlphaMode alpha = AlphaMode.None,
        ChannelOrder order = ChannelOrder.None,
        bool alphaFirst = false,
        bool inverted = false
    ) => new(model, sample, alpha, order, alphaFirst, PixelLayout.Interleaved, null, inverted);

    private static IEnumerable<PixelFormat> AllFormats()
    {
        foreach (SampleType sample in Enum.GetValues<SampleType>())
        foreach (AlphaMode alpha in Enum.GetValues<AlphaMode>())
        {
            yield return Fmt(ColorModel.Gray, sample, alpha);
            yield return Fmt(ColorModel.Cmyk, sample, alpha);
            yield return Fmt(ColorModel.Cmyk, sample, alpha, inverted: true);
            yield return Fmt(ColorModel.YCbCr, sample, alpha);
            yield return Fmt(ColorModel.Lab, sample, alpha);
            foreach (ChannelOrder order in new[] { ChannelOrder.Rgb, ChannelOrder.Bgr })
            {
                yield return Fmt(ColorModel.Rgb, sample, alpha, order);
                if (alpha != AlphaMode.None)
                    yield return Fmt(ColorModel.Rgb, sample, alpha, order, true);
            }
        }
        yield return PixelFormat.YCbCr444Planar8;
        yield return PixelFormat.YCbCr422Planar8;
        yield return PixelFormat.YCbCr420Planar8;
    }

    private static bool ExpectedSource(PixelFormat f) =>
        f.Layout == PixelLayout.Interleaved
        && (
            f.ColorModel is ColorModel.Gray or ColorModel.Rgb
            || (
                f.ColorModel == ColorModel.Cmyk
                && f.AlphaMode == AlphaMode.None
                && f.SampleType is SampleType.UInt8 or SampleType.UInt16
            )
        );

    private static bool ExpectedTarget(PixelFormat f) =>
        f.Layout == PixelLayout.Interleaved && f.ColorModel is ColorModel.Gray or ColorModel.Rgb;

    [Fact]
    public void a15_can_convert_is_true_for_exactly_the_pairs_the_spec_lists()
    {
        PixelFormat[] formats = [.. AllFormats()];
        Assert.True(formats.Length > 100);
        int supported = 0;
        foreach (PixelFormat source in formats)
        foreach (PixelFormat target in formats)
        {
            bool expected = ExpectedSource(source) && ExpectedTarget(target);
            Assert.True(expected == PixelConverter.CanConvert(source, target), $"{source} -> {target}: expected {expected}");
            if (expected)
                supported++;
        }
        Assert.True(supported > 1000);
    }

    [Fact]
    public void a15_colour_to_gray_uses_the_bt601_weights_in_integer_arithmetic()
    {
        Assert.Equal(new byte[] { 255 }, Convert(PixelFormat.Rgb8, [255, 255, 255], PixelFormat.Gray8));
        Assert.Equal(new byte[] { 0 }, Convert(PixelFormat.Rgb8, [0, 0, 0], PixelFormat.Gray8));
        Assert.Equal(new[] { (byte)((19595 * 255 + 32768) >> 16) }, Convert(PixelFormat.Rgb8, [255, 0, 0], PixelFormat.Gray8));
        Assert.Equal(new[] { (byte)((38470 * 255 + 32768) >> 16) }, Convert(PixelFormat.Rgb8, [0, 255, 0], PixelFormat.Gray8));
        Assert.Equal(new[] { (byte)((7471 * 255 + 32768) >> 16) }, Convert(PixelFormat.Rgb8, [0, 0, 255], PixelFormat.Gray8));
        Assert.Equal(new byte[] { 76 }, Convert(PixelFormat.Rgb8, [255, 0, 0], PixelFormat.Gray8));
        Assert.Equal(new byte[] { 150 }, Convert(PixelFormat.Rgb8, [0, 255, 0], PixelFormat.Gray8));
        Assert.Equal(new byte[] { 29 }, Convert(PixelFormat.Rgb8, [0, 0, 255], PixelFormat.Gray8));

        ushort[] sample16 = [65535, 1234, 40000];
        byte[] source = MemoryMarshal.AsBytes<ushort>(sample16).ToArray();
        byte[] actual = Convert(PixelFormat.Rgb16, source, PixelFormat.Gray16);
        long weighted = ((19595L * 65535) + (38470L * 1234) + (7471L * 40000) + 32768) >> 16;
        Assert.Equal((ushort)weighted, MemoryMarshal.Read<ushort>(actual));

        float[] floats = [1f, 0f, 0.5f, 1f];
        byte[] floatSource = MemoryMarshal.AsBytes<float>(floats).ToArray();
        byte[] grayFloat = Convert(PixelFormat.RgbaFloat, floatSource, Fmt(ColorModel.Gray, SampleType.Float32));
        Assert.InRange(Math.Abs(MemoryMarshal.Read<float>(grayFloat) - ((0.299 * 1) + (0.587 * 0) + (0.114 * 0.5))), 0, 1e-5);
    }

    [Fact]
    public void a15_alpha_depth_and_float_rules_follow_the_spec_formulas()
    {
        PixelFormat premultiplied = Fmt(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Rgb);
        Assert.Equal(new byte[] { 100, 50, 25, 128 }, Convert(PixelFormat.Rgba8, [200, 100, 50, 128], premultiplied));
        Assert.Equal(new byte[] { 199, 100, 50, 128 }, Convert(premultiplied, [100, 50, 25, 128], PixelFormat.Rgba8));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Convert(premultiplied, [9, 9, 9, 0], PixelFormat.Rgba8));
        Assert.Equal(new byte[] { 40, 50, 60, 77 }, Convert(premultiplied, [40, 50, 60, 77], premultiplied));
        Assert.Equal(new byte[] { 200, 100, 50 }, Convert(PixelFormat.Rgba8, [200, 100, 50, 128], PixelFormat.Rgb8));
        Assert.Equal(new byte[] { 1, 2, 3, 255 }, Convert(PixelFormat.Rgb8, [1, 2, 3], PixelFormat.Rgba8));
        Assert.Equal(new byte[] { 7, 7, 7, 200 }, Convert(PixelFormat.GrayAlpha8, [7, 200], PixelFormat.Rgba8));
        Assert.Equal(new byte[] { 9, 8, 7, 255 }, Convert(PixelFormat.Rgb8, [7, 8, 9], PixelFormat.Bgra8));

        byte[] wide = Convert(PixelFormat.Rgb8, [0, 255, 51], PixelFormat.Rgb16);
        Assert.Equal(new ushort[] { 0, 65535, 51 * 257 }, MemoryMarshal.Cast<byte, ushort>(wide).ToArray());

        float[] values = [0.5f, 0.25f, 0.75f, float.NaN, 2f, -1f, 1f, 0f];
        byte[] source = MemoryMarshal.AsBytes<float>(values).ToArray();
        PixelFormat floatRgb = Fmt(ColorModel.Rgb, SampleType.Float32, AlphaMode.None, ChannelOrder.Rgb);
        byte[] narrowed = Convert(floatRgb, source.AsSpan(0, 12).ToArray(), PixelFormat.Rgb8);
        Assert.Equal(new byte[] { 128, 64, 191 }, narrowed);
        byte[] clamped = Convert(floatRgb, source.AsSpan(12, 12).ToArray(), PixelFormat.Rgb8);
        Assert.Equal(new byte[] { 0, 255, 0 }, clamped);

        byte[] toFloat = Convert(PixelFormat.Rgb8, [255, 51, 0], floatRgb);
        float[] converted = MemoryMarshal.Cast<byte, float>(toFloat).ToArray();
        Assert.InRange(Math.Abs(converted[0] - 1f), 0, 1e-6);
        Assert.InRange(Math.Abs(converted[1] - 0.2f), 0, 1e-6);
        Assert.Equal(0f, converted[2]);

        float[] outside = [1.5f, -0.25f, 0.5f];
        byte[] keep = Convert(floatRgb, MemoryMarshal.AsBytes<float>(outside).ToArray(), floatRgb);
        Assert.Equal(outside, MemoryMarshal.Cast<byte, float>(keep).ToArray());
    }

    [Fact]
    public void a15_cmyk_converts_through_rgb_with_plain_and_inverted_samples()
    {
        Assert.Equal(new byte[] { 204, 255, 255 }, Convert(PixelFormat.Cmyk8, [51, 0, 0, 0], PixelFormat.Rgb8));
        Assert.Equal(new byte[] { 163, 204, 204 }, Convert(PixelFormat.Cmyk8, [51, 0, 0, 51], PixelFormat.Rgb8));
        Assert.Equal(new byte[] { 0, 0, 0 }, Convert(PixelFormat.Cmyk8, [0, 0, 0, 255], PixelFormat.Rgb8));
        PixelFormat inverted = Fmt(ColorModel.Cmyk, SampleType.UInt8, inverted: true);
        Assert.Equal(new byte[] { 204, 255, 255 }, Convert(inverted, [204, 255, 255, 255], PixelFormat.Rgb8));
        Assert.Equal(new byte[] { 163, 204, 204 }, Convert(inverted, [204, 255, 255, 204], PixelFormat.Rgb8));
        Assert.Equal(new byte[] { 255 }, Convert(PixelFormat.Cmyk8, [0, 0, 0, 0], PixelFormat.Gray8));
        Assert.Equal(
            new[] { (byte)(((38470 * 255) + (7471 * 255) + 32768) >> 16) },
            Convert(PixelFormat.Cmyk8, [255, 0, 0, 0], PixelFormat.Gray8)
        );
    }

    [Fact]
    public void a16_planar_ycbcr_and_lab_sources_and_cmyk_ycbcr_and_lab_targets_throw_naming_both_formats()
    {
        PixelFormat lab = new(ColorModel.Lab, SampleType.UInt8);
        PixelFormat yCbCr = new(ColorModel.YCbCr, SampleType.UInt8);
        (PixelFormat From, PixelFormat To)[] pairs =
        [
            (PixelFormat.YCbCr420Planar8, PixelFormat.Rgba8),
            (PixelFormat.YCbCr444Planar8, PixelFormat.Gray8),
            (yCbCr, PixelFormat.Rgba8),
            (lab, PixelFormat.Rgba8),
            (PixelFormat.Rgba8, PixelFormat.Cmyk8),
            (PixelFormat.Gray8, PixelFormat.Cmyk16),
            (PixelFormat.Rgba8, yCbCr),
            (PixelFormat.Rgba8, lab),
            (PixelFormat.Rgb8, PixelFormat.YCbCr420Planar8),
        ];
        foreach ((PixelFormat from, PixelFormat to) in pairs)
        {
            Assert.False(PixelConverter.CanConvert(from, to));
            var error = Assert.Throws<NotSupportedException>(() =>
                PixelConverter.ConvertRows(from, new byte[256], 64, to, new byte[256], 64, 1, 1)
            );
            Assert.Contains(from.ToString(), error.Message, StringComparison.Ordinal);
            Assert.Contains(to.ToString(), error.Message, StringComparison.Ordinal);
        }
    }
}

internal sealed record TEntry(ushort Tag, ushort Type, long Count, byte[] Data);

internal static class Tif
{
    public static int TypeSize(ushort type) =>
        type switch
        {
            1 or 2 or 6 or 7 => 1,
            3 or 8 => 2,
            4 or 9 or 11 or 13 => 4,
            _ => 8,
        };

    // One IFD right after the header, its out-of-line values after it, the next-IFD field as given.
    public static byte[] Single(bool le, bool big, TEntry[] entries, long next = 0)
    {
        int header = big ? 16 : 8;
        int countSize = big ? 8 : 2;
        int entrySize = big ? 20 : 12;
        int nextSize = big ? 8 : 4;
        int inline = big ? 8 : 4;
        int ifdSize = countSize + (entrySize * entries.Length) + nextSize;
        var values = new List<byte>();
        var file = new byte[header + ifdSize];
        file[0] = file[1] = le ? (byte)'I' : (byte)'M';
        Acc.Ordered(file.AsSpan(2), big ? 43UL : 42UL, 2, le);
        if (big)
        {
            Acc.Ordered(file.AsSpan(4), 8, 2, le);
            Acc.Ordered(file.AsSpan(8), 16, 8, le);
        }
        else
        {
            Acc.Ordered(file.AsSpan(4), 8, 4, le);
        }
        int at = header;
        Acc.Ordered(file.AsSpan(at), (ulong)entries.Length, countSize, le);
        at += countSize;
        foreach (TEntry e in entries)
        {
            Acc.Ordered(file.AsSpan(at), e.Tag, 2, le);
            Acc.Ordered(file.AsSpan(at + 2), e.Type, 2, le);
            Acc.Ordered(file.AsSpan(at + 4), (ulong)e.Count, big ? 8 : 4, le);
            int valueField = at + (big ? 12 : 8);
            if (e.Data.Length <= inline)
            {
                e.Data.CopyTo(file.AsSpan(valueField));
            }
            else
            {
                if ((values.Count & 1) == 1)
                    values.Add(0);
                Acc.Ordered(file.AsSpan(valueField), (ulong)(header + ifdSize + values.Count), inline, le);
                values.AddRange(e.Data);
            }
            at += entrySize;
        }
        Acc.Ordered(file.AsSpan(at), (ulong)next, nextSize, le);
        return [.. file, .. values];
    }

    public static byte[] Encode(bool le, int size, params ulong[] values)
    {
        var data = new byte[size * values.Length];
        for (int i = 0; i < values.Length; i++)
            Acc.Ordered(data.AsSpan(i * size), values[i], size, le);
        return data;
    }
}

public sealed class SharedCodecPrimitivesAcceptanceTiff
{
    private static TiffReader Open(
        byte[] file,
        int baseOffset = 0,
        ContainerLimits? limits = null,
        TiffHeaderRules? rules = null
    ) => TiffReader.Open(ByteSource.FromMemory(file), baseOffset, limits ?? Acc.Limits(), rules ?? TiffHeaderRules.Tiff);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void a17_every_field_type_reads_inline_and_by_offset_in_both_byte_orders_and_flavours(bool le, bool big)
    {
        var rng = new Random(1700);
        ushort[] types = big
            ? [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 16, 17, 18]
            : [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13];
        foreach (ushort type in types)
        foreach (int count in new[] { 1, 2, 3, 9 })
        foreach (int basePad in new[] { 0, 37 })
        {
            int size = Tif.TypeSize(type);
            int elements = type is 5 or 10 ? count * 2 : count;
            int elementSize = type is 5 or 10 ? 4 : size;
            var raw = new ulong[elements];
            for (int i = 0; i < elements; i++)
            {
                ulong mask = elementSize == 8 ? ulong.MaxValue : (1UL << (8 * elementSize)) - 1;
                raw[i] = ((ulong)rng.NextInt64() ^ ((ulong)rng.NextInt64() << 1)) & mask;
            }
            if (type == 2)
                for (int i = 0; i < raw.Length; i++)
                    raw[i] = (ulong)rng.Next(65, 91);
            if (type == 11)
                for (int i = 0; i < raw.Length; i++)
                    raw[i] = (uint)BitConverter.SingleToInt32Bits(rng.Next(-1000, 1000) / 8f);
            if (type == 12)
                for (int i = 0; i < raw.Length; i++)
                    raw[i] = (ulong)BitConverter.DoubleToInt64Bits(rng.Next(-1000, 1000) / 8.0);

            byte[] data = Tif.Encode(le, elementSize, raw);
            byte[] file = [.. new byte[basePad], .. Tif.Single(le, big, [new TEntry(0x0100, type, count, data)])];
            using IByteSource source = ByteSource.FromMemory(file);
            TiffReader reader = TiffReader.Open(source, basePad, Acc.Limits(), TiffHeaderRules.Tiff);
            Assert.Equal(le, reader.LittleEndian);
            Assert.Equal(big, reader.IsBigTiff);
            TiffIfd ifd = reader.ReadIfd(reader.FirstIfdOffset);
            TiffEntry entry = Assert.Single(ifd.Entries);
            Assert.Equal(data.Length <= (big ? 8 : 4), entry.IsInline);
            Assert.Equal(0L, ifd.NextOffset);
            Assert.False(ifd.NextOffsetMissing);
            Assert.Equal(data, reader.ReadBytes(entry));

            switch (type)
            {
                case 1 or 3 or 4 or 13 or 16 or 18:
                    Assert.Equal(raw, reader.ReadUInt64s(entry));
                    break;
                case 6 or 8 or 9 or 17:
                    long[] signed = raw.Select(v =>
                            size switch
                            {
                                1 => (long)(sbyte)v,
                                2 => (long)(short)v,
                                4 => (long)(int)v,
                                _ => (long)v,
                            }
                        )
                        .ToArray();
                    Assert.Equal(signed, reader.ReadInt64s(entry));
                    Assert.Equal(signed.Select(v => (double)v), reader.ReadDoubles(entry));
                    break;
                case 5:
                    Assert.Equal(
                        Enumerable.Range(0, count).Select(i => ((long)raw[2 * i], (long)raw[(2 * i) + 1])),
                        reader.ReadRationals(entry)
                    );
                    break;
                case 10:
                    Assert.Equal(
                        Enumerable.Range(0, count).Select(i => ((long)(int)raw[2 * i], (long)(int)raw[(2 * i) + 1])),
                        reader.ReadRationals(entry)
                    );
                    break;
                case 11:
                    Assert.Equal(raw.Select(v => (double)BitConverter.Int32BitsToSingle((int)v)), reader.ReadDoubles(entry));
                    break;
                case 12:
                    Assert.Equal(raw.Select(v => BitConverter.Int64BitsToDouble((long)v)), reader.ReadDoubles(entry));
                    break;
                case 2:
                    Assert.Equal(new string(raw.Select(v => (char)v).ToArray()), reader.ReadAscii(entry));
                    break;
            }
        }
    }

    [Fact]
    public void a17_sub_ifd_exif_gps_and_interoperability_pointers_and_a_chain_read_from_writer_output()
    {
        foreach (bool le in new[] { true, false })
        {
            var writer = new TiffIfdWriter(le);
            TiffIfdBuilder ifd0 = writer.AddIfd();
            ifd0.Add(0x0100, 3, [640]);
            ifd0.AddSubIfd(330).Add(0x0100, 3, [10]);
            ifd0.AddSubIfd(330).Add(0x0100, 3, [20]);
            TiffIfdBuilder exif = ifd0.AddSubIfd(34665);
            exif.Add(0x829D, 4, [1]);
            exif.AddSubIfd(40965).Add(0x0001, 1, [3]);
            ifd0.AddSubIfd(34853).Add(0x0001, 1, [7]);
            writer.AddIfd().Add(0x0100, 3, [160]);
            writer.AddIfd().Add(0x0100, 3, [161]);

            TiffLayout layout = writer.Layout(8);
            var file = new byte[layout.TotalSize];
            writer.WriteTo(file, true);
            using IByteSource source = ByteSource.FromMemory(file);
            TiffReader reader = TiffReader.Open(source, 0, Acc.Limits(), TiffHeaderRules.Tiff);
            IReadOnlyList<TiffIfd> chain = reader.ReadChain();
            Assert.Equal(3, chain.Count);
            Assert.False(reader.LoopDetected);
            Assert.Equal(new ulong[] { 160 }, reader.ReadUInt64s(chain[1].Find(0x0100)!.Value));
            Assert.Equal(new ulong[] { 161 }, reader.ReadUInt64s(chain[2].Find(0x0100)!.Value));

            IReadOnlyList<TiffIfd> subs = reader.ReadSubIfds(chain[0].Find(330)!.Value);
            Assert.Equal(2, subs.Count);
            Assert.Equal(new ulong[] { 10 }, reader.ReadUInt64s(subs[0].Find(0x0100)!.Value));
            Assert.Equal(new ulong[] { 20 }, reader.ReadUInt64s(subs[1].Find(0x0100)!.Value));
            TiffIfd exifIfd = Assert.Single(reader.ReadSubIfds(chain[0].Find(34665)!.Value));
            TiffIfd interop = Assert.Single(reader.ReadSubIfds(exifIfd.Find(40965)!.Value));
            Assert.Equal(new ulong[] { 3 }, reader.ReadUInt64s(interop.Find(0x0001)!.Value));
            TiffIfd gps = Assert.Single(reader.ReadSubIfds(chain[0].Find(34853)!.Value));
            Assert.Equal(new ulong[] { 7 }, reader.ReadUInt64s(gps.Find(0x0001)!.Value));
        }
    }

    [Fact]
    public void a17_a_next_ifd_field_past_the_end_reads_as_zero_and_sets_next_offset_missing()
    {
        byte[] whole = Tif.Single(true, false, [new TEntry(0x0100, 1, 1, [5])]);
        byte[] cut = whole.AsSpan(0, whole.Length - 4).ToArray();
        TiffIfd ifd = Open(cut).ReadIfd(8);
        Assert.Equal(0L, ifd.NextOffset);
        Assert.True(ifd.NextOffsetMissing);
        Assert.Single(ifd.Entries);

        TiffIfd intact = Open(whole).ReadIfd(8);
        Assert.False(intact.NextOffsetMissing);
    }

    [Fact]
    public void a17_header_rules_accept_exactly_the_byte_orders_and_magics_given()
    {
        byte[] ii42 = Tif.Single(true, false, []);
        byte[] mm42 = Tif.Single(false, false, []);
        byte[] ii43 = Tif.Single(true, true, []);
        byte[] mm43 = Tif.Single(false, true, []);
        foreach (byte[] file in new[] { ii42, mm42, ii43, mm43 })
            Open(file, rules: TiffHeaderRules.Tiff);

        var littleClassic = new TiffHeaderRules(true, false, true, false, []);
        Open(ii42, rules: littleClassic);
        Assert.Throws<MalformedFileException>(() => Open(mm42, rules: littleClassic));
        Assert.Throws<MalformedFileException>(() => Open(ii43, rules: littleClassic));

        byte[] dcp = [.. ii42];
        dcp[2] = 0x52;
        dcp[3] = 0x43;
        Open(dcp, rules: TiffHeaderRules.Dcp);
        Assert.Throws<MalformedFileException>(() => Open(dcp, rules: TiffHeaderRules.Tiff));
        Open(dcp, rules: new TiffHeaderRules(true, true, true, true, [0x4352]));

        var plain = Assert.Throws<MalformedFileException>(() => Open(ii42, rules: TiffHeaderRules.Dcp));
        Assert.Contains("0x002A", plain.Message, StringComparison.Ordinal);
        Assert.Contains("2", plain.Message, StringComparison.Ordinal);
        Assert.Throws<MalformedFileException>(() => Open(mm42, rules: TiffHeaderRules.Dcp));
        Assert.Throws<MalformedFileException>(() => Open(ii43, rules: TiffHeaderRules.Dcp));
        Assert.Throws<MalformedFileException>(() => Open(mm43, rules: TiffHeaderRules.Dcp));

        byte[] badSize = [.. ii43];
        badSize[4] = 4;
        Assert.Throws<MalformedFileException>(() => Open(badSize));
        byte[] badReserved = [.. ii43];
        badReserved[6] = 1;
        Assert.Throws<MalformedFileException>(() => Open(badReserved));
    }

    private static byte[] RawClassic(params (long Offset, long Next)[] ifds)
    {
        // Empty IFDs (0 entries) at the given offsets, each pointing at its next.
        long end = ifds.Max(i => i.Offset) + 6;
        var file = new byte[end];
        file[0] = file[1] = (byte)'I';
        file[2] = 42;
        file[4] = (byte)ifds[0].Offset;
        foreach ((long offset, long next) in ifds)
            Acc.LittleEndian(file.AsSpan((int)offset + 2), (ulong)next, 4);
        return file;
    }

    [Fact]
    public void a18_a_visited_next_ifd_ends_the_chain_without_an_exception_and_sets_loop_detected()
    {
        TiffReader loop = Open(RawClassic((8, 14), (14, 8)));
        IReadOnlyList<TiffIfd> chain = loop.ReadChain();
        Assert.Equal(2, chain.Count);
        Assert.True(loop.LoopDetected);

        TiffReader self = Open(RawClassic((8, 8)));
        Assert.Single(self.ReadChain());
        Assert.True(self.LoopDetected);

        TiffReader fine = Open(RawClassic((8, 14), (14, 0)));
        Assert.Equal(2, fine.ReadChain().Count);
        Assert.False(fine.LoopDetected);
    }

    [Fact]
    public void a18_a_revisited_sub_ifd_offset_is_skipped()
    {
        // IFD0 at 8 holds a SubIFDs entry (330, LONG x 2) whose pointers are at 26; a sub-IFD sits at 34.
        var file = new byte[40];
        file[0] = file[1] = (byte)'I';
        file[2] = 42;
        file[4] = 8;
        file[8] = 1;
        Acc.LittleEndian(file.AsSpan(10), 330, 2);
        Acc.LittleEndian(file.AsSpan(12), 4, 2);
        Acc.LittleEndian(file.AsSpan(14), 2, 4);
        Acc.LittleEndian(file.AsSpan(18), 26, 4);
        Acc.LittleEndian(file.AsSpan(26), 34, 4);
        Acc.LittleEndian(file.AsSpan(30), 34, 4);

        TiffReader reader = Open(file);
        TiffIfd ifd0 = Assert.Single(reader.ReadChain());
        IReadOnlyList<TiffIfd> subs = reader.ReadSubIfds(ifd0.Find(330)!.Value);
        Assert.Single(subs);
        Assert.Equal(34L, subs[0].Offset);

        Acc.LittleEndian(file.AsSpan(30), 8, 4);
        TiffReader second = Open(file);
        second.ReadChain();
        IReadOnlyList<TiffIfd> again = second.ReadSubIfds(second.ReadIfd(8).Find(330)!.Value);
        Assert.Single(again);
        Assert.Equal(34L, again[0].Offset);
    }

    [Fact]
    public void a19_tiff_counts_past_the_source_are_malformed_and_caps_are_limit_exceeded()
    {
        byte[] shortFile = [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 100, 0];
        var past = Assert.Throws<MalformedFileException>(() => Open(shortFile).ReadIfd(8));
        Assert.Contains("IFD at 8", past.Message, StringComparison.Ordinal);

        byte[] three = Tif.Single(true, false, [new TEntry(1, 1, 1, [1]), new TEntry(2, 1, 1, [1]), new TEntry(3, 1, 1, [1])]);
        Assert.Throws<ImageLimitExceededException>(() => Open(three, limits: Acc.Limits(entries: 2)).ReadIfd(8));
        Assert.Equal(3, Open(three, limits: Acc.Limits(entries: 3)).ReadIfd(8).Entries.Count);

        byte[] outOfRange = Tif.Single(true, false, [new TEntry(0x0111, 4, 1000, new byte[4])]);
        var entryOutside = Open(outOfRange).ReadIfd(8).Entries[0];
        // The entry's stored value points at an offset the file does not hold.
        byte[] pointing = [.. outOfRange];
        Acc.LittleEndian(pointing.AsSpan(8 + 2 + 8), 100_000, 4);
        TiffReader reader = Open(pointing);
        TiffEntry entry = reader.ReadIfd(8).Entries[0];
        Assert.Equal(entryOutside.Tag, entry.Tag);
        var range = Assert.Throws<MalformedFileException>(() => reader.ReadUInt64s(entry));
        Assert.Contains("0x0111", range.Message, StringComparison.Ordinal);
        Assert.Throws<MalformedFileException>(() => reader.ReadIfd(8).ValidateValueRanges());

        byte[] chain = Tif.Single(true, false, [new TEntry(1, 1, 1, [1])], next: 26);
        byte[] second = Tif.Single(true, false, [new TEntry(1, 1, 1, [1])], next: 44);
        byte[] third = Tif.Single(true, false, [new TEntry(1, 1, 1, [1])]);
        byte[] chained = [.. chain, .. second.AsSpan(8).ToArray(), .. third.AsSpan(8).ToArray()];
        Assert.Equal(3, Open(chained).ReadChain().Count);
        Assert.Throws<ImageLimitExceededException>(() => Open(chained, limits: Acc.Limits(chain: 2)).ReadChain());
    }

    [Fact]
    public void a19_value_caps_refuse_before_allocating_and_every_array_is_reported_through_the_hook()
    {
        byte[] file = Tif.Single(
            true,
            false,
            [new TEntry(0x0100, 1, 200, new byte[200]), new TEntry(0x0101, 4, 10, new byte[40])]
        );
        var reported = new List<long>();
        AllocationHook.Requested = bytes => reported.Add(bytes);
        try
        {
            TiffReader reader = Open(file, limits: Acc.Limits(value: 1000));
            TiffIfd ifd = reader.ReadIfd(8);
            reported.Clear();

            Assert.Equal(200, reader.ReadBytes(ifd.Find(0x0100)!.Value).Length);
            Assert.Contains(200L, reported);
            reported.Clear();
            Assert.Equal(10, reader.ReadUInt64s(ifd.Find(0x0101)!.Value).Length);
            Assert.Contains(80L, reported);
            reported.Clear();

            Assert.Throws<ImageLimitExceededException>(() => reader.ReadUInt64s(ifd.Find(0x0100)!.Value));
            Assert.Empty(reported);

            TiffReader tight = Open(file, limits: Acc.Limits(value: 1000, total: 330));
            TiffIfd tightIfd = tight.ReadIfd(8);
            reported.Clear();
            Assert.Equal(200, tight.ReadBytes(tightIfd.Find(0x0100)!.Value).Length);
            reported.Clear();
            Assert.Throws<ImageLimitExceededException>(() => tight.ReadBytes(tightIfd.Find(0x0100)!.Value));
            Assert.Empty(reported);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    public void a19_overlapping_ifds_under_one_mebibyte_are_refused_at_max_total_bytes()
    {
        const int Entries = 65_535;
        const int Chain = 300;
        long firstNext = 8 + 2 + (12L * Entries);
        var file = new byte[firstNext + (4 * Chain)];
        file[0] = file[1] = (byte)'I';
        file[2] = 42;
        file[4] = 8;
        for (int k = 0; k < Chain; k++)
        {
            file[8 + (4 * k)] = 0xFF;
            file[9 + (4 * k)] = 0xFF;
            Acc.LittleEndian(file.AsSpan((int)(firstNext + (4 * k))), k == Chain - 1 ? 0UL : (ulong)(12 + (4 * k)), 4);
        }
        Assert.True(file.Length < 1 << 20);

        var reported = new List<long>();
        AllocationHook.Requested = bytes => reported.Add(bytes);
        try
        {
            TiffReader reader = Open(file, limits: Acc.Limits(chain: 1000, value: 1 << 26, total: 8 << 20));
            Assert.Throws<ImageLimitExceededException>(() => reader.ReadChain());
            Assert.True(reported.Sum() <= 8 << 20, $"reported {reported.Sum()} bytes");
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    public void a19_nesting_cancellation_and_a_type_mismatch_are_refused()
    {
        var writer = new TiffIfdWriter(true);
        TiffIfdBuilder root = writer.AddIfd();
        root.Add(0x0100, 3, [1]);
        root.AddAscii(0x010E, "hello world");
        root.AddSubIfd(330).AddSubIfd(34665).Add(0x0100, 3, [2]);
        TiffLayout layout = writer.Layout(8);
        var file = new byte[layout.TotalSize];
        writer.WriteTo(file, true);

        TiffReader reader = Open(file, limits: Acc.Limits(nesting: 1));
        TiffIfd ifd0 = Assert.Single(reader.ReadChain());
        TiffIfd sub = Assert.Single(reader.ReadSubIfds(ifd0.Find(330)!.Value));
        Assert.Throws<ImageLimitExceededException>(() => reader.ReadSubIfds(sub.Find(34665)!.Value));

        TiffReader types = Open(file);
        TiffIfd ifd = types.ReadIfd(types.FirstIfdOffset);
        var mismatch = Assert.Throws<MalformedFileException>(() => types.ReadAscii(ifd.Find(0x0100)!.Value));
        Assert.Contains("0x0100", mismatch.Message, StringComparison.Ordinal);
        Assert.Contains("ReadAscii", mismatch.Message, StringComparison.Ordinal);
        Assert.Contains("3", mismatch.Message, StringComparison.Ordinal);
        Assert.Throws<MalformedFileException>(() => types.ReadRationals(ifd.Find(0x0100)!.Value));
        Assert.Equal("hello world", types.ReadAscii(ifd.Find(0x010E)!.Value));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            TiffReader.Open(ByteSource.FromMemory(file), 0, Acc.Limits(), TiffHeaderRules.Tiff, cts.Token)
        );
        using var later = new CancellationTokenSource();
        TiffReader live = TiffReader.Open(ByteSource.FromMemory(file), 0, Acc.Limits(), TiffHeaderRules.Tiff, later.Token);
        later.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => live.ReadChain());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void a20_writer_output_reads_back_sorted_aligned_and_laid_out_as_reported(bool le)
    {
        var writer = new TiffIfdWriter(le);
        TiffIfdBuilder ifd0 = writer.AddIfd();
        ifd0.AddAscii(0x0132, "2024:01:01 00:00:00");
        ifd0.Add(0x0100, 3, [640]);
        ifd0.Add(0x0101, 4, [480]);
        ifd0.AddAscii(0x010F, "Maker");
        ifd0.Add(0x0102, 3, [8, 8, 8]);
        ifd0.AddRationals(0x011A, 5, [(72, 1)]);
        TiffIfdBuilder exif = ifd0.AddSubIfd(34665);
        exif.AddRationals(0x829A, 5, [(1, 125)]);
        TiffIfdBuilder second = writer.AddIfd();
        second.Add(0x0100, 3, [160]);

        TiffLayout layout = writer.Layout(8);
        Assert.Equal(3, layout.IfdOffsets.Count);
        var buffer = new byte[layout.TotalSize + 16];
        Array.Fill(buffer, (byte)0xAA);
        writer.WriteTo(buffer, true);
        Assert.All(buffer.Skip((int)layout.TotalSize), b => Assert.Equal(0xAA, b));

        using IByteSource source = ByteSource.FromMemory(buffer.AsMemory(0, (int)layout.TotalSize));
        TiffReader reader = TiffReader.Open(source, 0, Acc.Limits(), TiffHeaderRules.Tiff);
        IReadOnlyList<TiffIfd> chain = reader.ReadChain();
        Assert.Equal(2, chain.Count);
        Assert.Equal(layout.IfdOffsets[0], chain[0].Offset);
        Assert.Equal(layout.IfdOffsets[2], chain[1].Offset);
        Assert.Equal(
            new ushort[] { 0x0100, 0x0101, 0x0102, 0x010F, 0x011A, 0x0132, 34665 },
            chain[0].Entries.Select(e => e.Tag).ToArray()
        );
        Assert.Equal(new ulong[] { 640 }, reader.ReadUInt64s(chain[0].Find(0x0100)!.Value));
        Assert.Equal(new ulong[] { 480 }, reader.ReadUInt64s(chain[0].Find(0x0101)!.Value));
        Assert.Equal(new ulong[] { 8, 8, 8 }, reader.ReadUInt64s(chain[0].Find(0x0102)!.Value));
        Assert.Equal("Maker", reader.ReadAscii(chain[0].Find(0x010F)!.Value));
        Assert.Equal("2024:01:01 00:00:00", reader.ReadAscii(chain[0].Find(0x0132)!.Value));
        Assert.Equal(new[] { (72L, 1L) }, reader.ReadRationals(chain[0].Find(0x011A)!.Value));
        TiffIfd exifIfd = Assert.Single(reader.ReadSubIfds(chain[0].Find(34665)!.Value));
        Assert.Equal(layout.IfdOffsets[1], exifIfd.Offset);
        Assert.Equal(new[] { (1L, 125L) }, reader.ReadRationals(exifIfd.Find(0x829A)!.Value));

        Assert.True(chain[0].Find(0x0100)!.Value.IsInline);
        Assert.True(chain[0].Find(0x0101)!.Value.IsInline);
        Assert.False(chain[0].Find(0x0102)!.Value.IsInline);
        foreach (TiffEntry entry in chain[0].Entries.Where(e => !e.IsInline && e.Tag != 34665))
        {
            Assert.Equal(0UL, entry.ValueOrOffset % 2);
            Assert.Equal(layout.ValueOffsets[(0, entry.Tag)], (long)entry.ValueOrOffset);
        }

        long nextField0 = layout.NextFieldOffsets[0];
        Assert.Equal(layout.IfdOffsets[0] + 2 + (12 * chain[0].Entries.Count), nextField0);
        uint stored = le
            ? BitConverter.ToUInt32(buffer, (int)nextField0)
            : System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan((int)nextField0));
        Assert.Equal((uint)layout.IfdOffsets[2], stored);
        Assert.Equal(0L, chain[1].NextOffset);
    }

    [Fact]
    public void a20_pinned_values_land_at_their_offsets_odd_ones_included_and_a_grown_ifd0_moves_after_the_pin()
    {
        byte[] note = Enumerable.Range(1, 30).Select(i => (byte)i).ToArray();
        bool before = false;
        bool after = false;
        foreach (long pin in new long[] { 120, 121 })
            for (int extra = 0; extra < 14; extra++)
            {
                var writer = new TiffIfdWriter(true);
                TiffIfdBuilder ifd0 = writer.AddIfd();
                ifd0.AddBytes(0x927C, 7, note);
                for (int i = 0; i < extra; i++)
                    ifd0.Add((ushort)(0x0200 + i), 4, [(ulong)i]);
                ifd0.Pin(0x927C, pin);

                TiffLayout layout = writer.Layout(8);
                Assert.Equal(pin, layout.ValueOffsets[(0, 0x927C)]);
                var file = new byte[layout.TotalSize];
                writer.WriteTo(file, true);
                Assert.Equal(note, file.AsSpan((int)pin, note.Length).ToArray());

                long size = 2 + (12L * (extra + 1)) + 4;
                if (layout.IfdOffsets[0] == 8)
                {
                    Assert.True(8 + size <= pin, "IFD0 was placed over the pin");
                    before = true;
                }
                else
                {
                    Assert.True(layout.IfdOffsets[0] >= pin + note.Length, "IFD0 was placed over the pin");
                    Assert.Equal(0L, layout.IfdOffsets[0] % 2);
                    after = true;
                }

                using IByteSource source = ByteSource.FromMemory(file);
                TiffReader reader = TiffReader.Open(source, 0, Acc.Limits(), TiffHeaderRules.Tiff);
                TiffIfd read = Assert.Single(reader.ReadChain());
                Assert.Equal(extra + 1, read.Entries.Count);
                Assert.Equal(note, reader.ReadBytes(read.Find(0x927C)!.Value));
            }
        Assert.True(before && after);
    }

    [Fact]
    public void a20_layout_fails_for_a_pin_over_the_header_below_the_start_or_over_another_pin()
    {
        TiffIfdWriter Make(long firstPin, long secondPin)
        {
            var writer = new TiffIfdWriter(true);
            TiffIfdBuilder ifd0 = writer.AddIfd();
            ifd0.AddBytes(0x927C, 7, new byte[20]);
            ifd0.AddBytes(0x927D, 7, new byte[20]);
            ifd0.Pin(0x927C, firstPin);
            if (secondPin >= 0)
                ifd0.Pin(0x927D, secondPin);
            return writer;
        }

        Assert.Throws<InvalidOperationException>(() => Make(4, -1).Layout(8));
        Assert.Throws<InvalidOperationException>(() => Make(50, -1).Layout(100));
        Assert.Throws<InvalidOperationException>(() => Make(200, 210).Layout(8));
        Make(200, 220).Layout(8);
    }

    [Fact]
    public void a20_set_values_with_a_new_count_or_type_a_duplicate_tag_or_mistyped_values_throw()
    {
        var writer = new TiffIfdWriter(true);
        TiffIfdBuilder ifd0 = writer.AddIfd();
        ifd0.Add(0x0111, 4, [0, 0, 0]);
        ifd0.AddRationals(0x011A, 5, [(1, 1)]);
        ifd0.AddAscii(0x010F, "x");

        Assert.Throws<InvalidOperationException>(() => writer.SetValues(0x0111, [1, 2]));
        Assert.Throws<InvalidOperationException>(() => writer.SetValues(0x0111, [1, 2, 3, 4]));
        Assert.Throws<InvalidOperationException>(() => writer.SetValues(0x011A, [1UL]));
        Assert.Throws<InvalidOperationException>(() => writer.SetValues(0x010F, [1UL]));
        Assert.Throws<InvalidOperationException>(() => writer.SetValues(0x7777, [1UL]));
        Assert.Throws<ArgumentException>(() => ifd0.Add(0x0111, 4, [1]));
        Assert.Throws<ArgumentException>(() => ifd0.AddAscii(0x010F, "again"));
        Assert.Throws<ArgumentException>(() => ifd0.Add(0x0112, 3, [70_000]));
        Assert.Throws<ArgumentException>(() => ifd0.Add(0x0113, 1, [256]));
        Assert.Throws<ArgumentException>(() => ifd0.AddAscii(0x0114, "café"));

        TiffLayout layout = writer.Layout(8);
        writer.SetValues(0x0111, [100, 200, 300]);
        var file = new byte[layout.TotalSize];
        writer.WriteTo(file, true);
        using IByteSource source = ByteSource.FromMemory(file);
        TiffReader reader = TiffReader.Open(source, 0, Acc.Limits(), TiffHeaderRules.Tiff);
        TiffIfd read = Assert.Single(reader.ReadChain());
        Assert.Equal(new ulong[] { 100, 200, 300 }, reader.ReadUInt64s(read.Find(0x0111)!.Value));
    }
}

internal static class Boxes
{
    public static byte[] U16(int v) => [(byte)(v >> 8), (byte)v];

    public static byte[] U32(long v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];

    public static byte[] U64(long v) => [.. U32(v >> 32), .. U32(v & 0xFFFFFFFF)];

    public static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    public static byte[] Ascii(string text) => System.Text.Encoding.ASCII.GetBytes(text);

    public static byte[] Box(string type, params byte[][] parts)
    {
        byte[] payload = Cat(parts);
        return Cat(U32(8 + payload.Length), Ascii(type), payload);
    }

    public static byte[] Full(string type, int version, int flags, params byte[][] parts) =>
        Box(type, [(byte)version, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags], Cat(parts));

    public static byte[] Chunk(string id, byte[] data, bool pad = true)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Ascii(id));
        bytes.AddRange(
            new[] { (byte)data.Length, (byte)(data.Length >> 8), (byte)(data.Length >> 16), (byte)(data.Length >> 24) }
        );
        bytes.AddRange(data);
        if ((data.Length & 1) == 1 && pad)
            bytes.Add(0);
        return [.. bytes];
    }

    public static byte[] Riff(params byte[][] chunks)
    {
        byte[] body = Cat(chunks);
        return Cat(
            Ascii("RIFF"),
            [(byte)(body.Length + 4), (byte)((body.Length + 4) >> 8), (byte)((body.Length + 4) >> 16), 0],
            Ascii("WEBP"),
            body
        );
    }
}

public sealed class SharedCodecPrimitivesAcceptanceRiffAndIso
{
    private static byte[] Filled(int length, byte value = 0) => Enumerable.Repeat(value, length).ToArray();

    private static byte[] WebpFile(
        out (string Id, long Offset, long Size)[] expected,
        out (string Id, long Offset, long Size)[] sub
    )
    {
        byte[] alph = Boxes.Chunk("ALPH", Filled(5, 1));
        byte[] vp8 = Boxes.Chunk("VP8 ", Filled(8, 2));
        byte[] anmfData = Boxes.Cat(Filled(16), alph, vp8);
        byte[] vp8x = Boxes.Chunk("VP8X", Filled(10));
        byte[] anim = Boxes.Chunk("ANIM", Filled(6));
        byte[] anmf = Boxes.Chunk("ANMF", anmfData);
        byte[] exif = Boxes.Chunk("EXIF", Filled(3, 9));
        byte[] file = Boxes.Riff(vp8x, anim, anmf, exif);
        long at = 12;
        expected =
        [
            ("VP8X", at + 8, 10),
            ("ANIM", at + vp8x.Length + 8, 6),
            ("ANMF", at + vp8x.Length + anim.Length + 8, anmfData.Length),
            ("EXIF", at + vp8x.Length + anim.Length + anmf.Length + 8, 3),
        ];
        long anmfStart = expected[2].Offset + 16;
        sub = [("ALPH", anmfStart + 8, 5), ("VP8 ", anmfStart + alph.Length + 8, 8)];
        return file;
    }

    private static (string, long, long)[] Read(RiffReader reader) =>
        [.. reader.Chunks().Select(c => (c.FourCc, c.DataOffset, c.Size))];

    [Fact]
    public void a21_riff_yields_every_chunk_including_odd_sizes_and_anmf_sub_chunks()
    {
        byte[] file = WebpFile(out var expected, out var sub);
        using IByteSource source = ByteSource.FromMemory(file);
        RiffReader reader = RiffReader.Open(source, Acc.Limits());
        Assert.False(reader.IsTruncated);
        Assert.Equal(expected, Read(reader));
        RiffChunk anmf = reader.Chunks().Single(c => c.FourCc == "ANMF");
        var nested = reader
            .ChunksIn(anmf.DataOffset + 16, anmf.Size - 16)
            .Select(c => (c.FourCc, c.DataOffset, c.Size))
            .ToArray();
        Assert.Equal(sub, nested);
    }

    [Fact]
    public void a21_riff_tolerates_a_missing_final_pad_and_ignores_data_past_the_declared_size()
    {
        byte[] file = WebpFile(out var expected, out _);
        byte[] noPad = file.AsSpan(0, file.Length - 1).ToArray();
        using (IByteSource source = ByteSource.FromMemory(noPad))
        {
            RiffReader reader = RiffReader.Open(source, Acc.Limits());
            Assert.Equal(expected, Read(reader));
        }

        byte[] junk = [.. file, .. Boxes.Chunk("JUNK", Filled(12, 7)), 1, 2, 3];
        using (IByteSource source = ByteSource.FromMemory(junk))
        {
            RiffReader reader = RiffReader.Open(source, Acc.Limits());
            Assert.False(reader.IsTruncated);
            Assert.Equal(expected, Read(reader));
        }
    }

    [Fact]
    public void a21_riff_sets_is_truncated_and_fails_only_on_reaching_the_cut_chunk()
    {
        byte[] file = WebpFile(out var expected, out _);
        long anmfData = expected[2].Offset;
        byte[] cut = file.AsSpan(0, (int)anmfData + 20).ToArray();
        using IByteSource source = ByteSource.FromMemory(cut);
        RiffReader reader = RiffReader.Open(source, Acc.Limits());
        Assert.True(reader.IsTruncated);
        var seen = new List<string>();
        Assert.Throws<MalformedFileException>(() =>
        {
            foreach (RiffChunk chunk in reader.Chunks())
                seen.Add(chunk.FourCc);
        });
        Assert.Equal(new[] { "VP8X", "ANIM" }, seen);

        byte[] boundary = file.AsSpan(0, (int)expected[1].Offset + 6).ToArray();
        using IByteSource clean = ByteSource.FromMemory(boundary);
        RiffReader atBoundary = RiffReader.Open(clean, Acc.Limits());
        Assert.True(atBoundary.IsTruncated);
        Assert.Equal(new[] { "VP8X", "ANIM" }, atBoundary.Chunks().Select(c => c.FourCc).ToArray());
    }

    [Fact]
    public void a19_riff_refuses_rifx_rf64_cancellation_and_a_chunk_past_the_source()
    {
        foreach (string magic in new[] { "RIFX", "RF64" })
        {
            byte[] file = Boxes.Cat(Boxes.Ascii(magic), [4, 0, 0, 0], Boxes.Ascii("WEBP"));
            using IByteSource source = ByteSource.FromMemory(file);
            Assert.Throws<UnsupportedFormatException>(() => RiffReader.Open(source, Acc.Limits()));
        }

        byte[] ok = WebpFile(out _, out _);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using IByteSource cancelled = ByteSource.FromMemory(ok);
        Assert.ThrowsAny<OperationCanceledException>(() => RiffReader.Open(cancelled, Acc.Limits(), cts.Token));

        byte[] lie = Boxes.Cat(
            Boxes.Ascii("RIFF"),
            [100, 0, 0, 0],
            Boxes.Ascii("WEBP"),
            Boxes.Ascii("VP8 "),
            [0xE8, 3, 0, 0],
            new byte[10]
        );
        using IByteSource past = ByteSource.FromMemory(lie);
        RiffReader reader = RiffReader.Open(past, Acc.Limits());
        var error = Assert.Throws<MalformedFileException>(() => reader.Chunks().ToList());
        Assert.Contains("VP8 ", error.Message, StringComparison.Ordinal);
    }

    private static IsoBmffReader IsoOpen(byte[] file, ContainerLimits? limits = null) =>
        IsoBmffReader.Open(ByteSource.FromMemory(file), limits ?? Acc.Limits());

    [Fact]
    public void a22_box_headers_read_32_bit_64_bit_to_end_sizes_and_uuid_boxes()
    {
        byte[] ftyp = Boxes.Box("ftyp", Boxes.Ascii("heic"), new byte[4]);
        byte[] wide = Boxes.Cat(Boxes.U32(1), Boxes.Ascii("free"), Boxes.U64(16 + 3), [1, 2, 3]);
        byte[] uuid = Boxes.Cat(
            Boxes.U32(8 + 16 + 2),
            Boxes.Ascii("uuid"),
            Enumerable.Range(1, 16).Select(i => (byte)i).ToArray(),
            [7, 8]
        );
        byte[] toEnd = Boxes.Cat(Boxes.U32(0), Boxes.Ascii("mdat"), [1, 2, 3, 4, 5]);
        IReadOnlyList<IsoBox> boxes = IsoOpen([.. ftyp, .. wide, .. uuid, .. toEnd]).TopLevel();
        Assert.Equal(new[] { "ftyp", "free", "uuid", "mdat" }, boxes.Select(b => b.TypeName).ToArray());
        Assert.Equal(16L, boxes[0].Size);
        Assert.Equal(16L, boxes[1].HeaderSize);
        Assert.Equal(19L, boxes[1].Size);
        Assert.Equal(3L, boxes[1].PayloadSize);
        Assert.Equal(24L, boxes[2].HeaderSize);
        Assert.NotNull(boxes[2].UserType);
        Assert.Equal(2L, boxes[2].PayloadSize);
        Assert.Equal(13L, boxes[3].Size);
        Assert.Equal(5L, boxes[3].PayloadSize);
    }

    [Fact]
    public void a19_iso_boxes_refuse_bad_sizes_depth_payload_caps_and_cancellation()
    {
        Assert.Throws<MalformedFileException>(() => IsoOpen([0, 0, 0, 4, (byte)'f', (byte)'r', (byte)'e', (byte)'e']).TopLevel());
        Assert.Throws<MalformedFileException>(() =>
            IsoOpen([0, 0, 0, 100, (byte)'f', (byte)'r', (byte)'e', (byte)'e', 0, 0, 0, 0]).TopLevel()
        );

        byte[] nested = Boxes.Box("aaaa", Boxes.Box("bbbb", Boxes.Box("cccc", new byte[4])));
        IsoBmffReader shallow = IsoOpen(nested, Acc.Limits(nesting: 1));
        IsoBox a = shallow.TopLevel()[0];
        IsoBox b = shallow.Children(a)[0];
        Assert.Throws<ImageLimitExceededException>(() => shallow.Children(b));
        IsoBmffReader deep = IsoOpen(nested, Acc.Limits(nesting: 8));
        Assert.Single(deep.Children(deep.Children(deep.TopLevel()[0])[0]));

        IsoBmffReader payload = IsoOpen(Boxes.Box("data", new byte[100]), Acc.Limits(value: 50));
        Assert.Throws<ImageLimitExceededException>(() => payload.ReadPayload(payload.TopLevel()[0]));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            IsoBmffReader.Open(ByteSource.FromMemory(nested), Acc.Limits(), cts.Token)
        );
    }

    private static byte[] Hdlr() => Boxes.Full("hdlr", 0, 0, new byte[4], Boxes.Ascii("pict"), new byte[12], [0]);

    private static byte[] HeifFile(int itemTwoMethod = 0, int itemTwoDataRef = 0)
    {
        byte[] grid = [0, 0, 1, 2, 0x03, 0x00, 0x02, 0x00];
        byte[] mdatPayload = [0xAA, 0xBB, 0xCC, 0xDD, 0, 0, 0, 0, 0, 0, 0xEE, 0xFF, 0x11];
        byte[] ftyp = Boxes.Box("ftyp", Boxes.Ascii("heic"), new byte[4]);

        byte[] Meta(long mdatOffset) =>
            Boxes.Full(
                "meta",
                0,
                0,
                Hdlr(),
                Boxes.Full("pitm", 0, 0, Boxes.U16(2)),
                Boxes.Full(
                    "iinf",
                    0,
                    0,
                    Boxes.U16(2),
                    Boxes.Full("infe", 2, 1, Boxes.U16(1), Boxes.U16(0), Boxes.Ascii("grid"), [0]),
                    Boxes.Full("infe", 3, 0, Boxes.U32(2), Boxes.U16(0), Boxes.Ascii("av01"), Boxes.Ascii("primary"), [0])
                ),
                Boxes.Full(
                    "iloc",
                    1,
                    0,
                    [0x44, 0x00],
                    Boxes.U16(2),
                    Boxes.U16(1),
                    Boxes.U16(1),
                    Boxes.U16(0),
                    Boxes.U16(1),
                    Boxes.U32(0),
                    Boxes.U32(8),
                    Boxes.U16(2),
                    Boxes.U16(itemTwoMethod),
                    Boxes.U16(itemTwoDataRef),
                    Boxes.U16(2),
                    Boxes.U32(mdatOffset),
                    Boxes.U32(4),
                    Boxes.U32(mdatOffset + 10),
                    Boxes.U32(3)
                ),
                Boxes.Full("iref", 0, 0, Boxes.Box("dimg", Boxes.U16(1), Boxes.U16(1), Boxes.U16(2))),
                Boxes.Box(
                    "iprp",
                    Boxes.Box(
                        "ipco",
                        Boxes.Full("ispe", 0, 0, Boxes.U32(768), Boxes.U32(512)),
                        Boxes.Full("pixi", 0, 0, [3, 8, 8, 8]),
                        Boxes.Box("irot", [1]),
                        Boxes.Full("auxC", 0, 0, Boxes.Ascii("urn:mpeg:mpegB:cicp:systems:auxiliary:alpha"), [0]),
                        Boxes.Box("av1C", [0x81, 0, 0, 0])
                    ),
                    Boxes.Full("ipma", 0, 0, Boxes.U32(1), Boxes.U16(2), [4, 0x81, 0x02, 0x03, 0x85])
                ),
                Boxes.Box("idat", grid)
            );

        long mdatAt = ftyp.Length + Meta(0).Length + 8;
        return Boxes.Cat(ftyp, Meta(mdatAt), Boxes.Box("mdat", mdatPayload));
    }

    [Fact]
    public void a22_heif_meta_resolves_items_extents_references_properties_and_a_grid()
    {
        IsoBmffReader reader = IsoOpen(HeifFile());
        IsoBox metaBox = reader.TopLevel().Single(b => b.TypeName == "meta");
        HeifMeta meta = HeifMeta.Read(reader, metaBox);

        Assert.Equal(2u, meta.PrimaryItemId);
        Assert.Equal(2, meta.Items.Count);
        HeifItem grid = meta.Find(1)!;
        HeifItem primary = meta.Find(2)!;
        Assert.Equal("grid", grid.Type);
        Assert.True(grid.Hidden);
        Assert.Equal("av01", primary.Type);
        Assert.Equal("primary", primary.Name);
        Assert.False(primary.Hidden);
        Assert.Equal(1, grid.ConstructionMethod);
        Assert.Equal(0, primary.ConstructionMethod);
        Assert.Equal(2, primary.Extents.Count);

        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0x11 }, meta.ReadItemData(primary));
        Assert.Equal(new byte[] { 0, 0, 1, 2, 3, 0, 2, 0 }, meta.ReadItemData(grid));
        Assert.Equal(new HeifGrid(2, 3, 768, 512), meta.ReadGrid(grid));

        HeifReference dimg = Assert.Single(grid.References);
        Assert.Equal("dimg", dimg.Type);
        Assert.Equal(new uint[] { 2 }, dimg.To.ToArray());

        Assert.Equal(4, primary.Properties.Count);
        Assert.Equal(new[] { 1, 2, 3, 5 }, primary.Properties.Select(p => p.Index).ToArray());
        Assert.Equal(new[] { true, false, false, true }, primary.Properties.Select(p => p.Essential).ToArray());
        Assert.Equal(new HeifIspe(768, 512), primary.Properties[0].Property);
        Assert.Equal(new byte[] { 8, 8, 8 }, Assert.IsType<HeifPixi>(primary.Properties[1].Property).BitsPerChannel.ToArray());
        Assert.IsType<HeifIrot>(primary.Properties[2].Property);
        Assert.IsType<HeifOtherProperty>(primary.Properties[3].Property);
    }

    [Fact]
    public void a19_heif_refuses_construction_method_two_a_data_reference_and_too_many_items()
    {
        IsoBmffReader method2 = IsoOpen(HeifFile(itemTwoMethod: 2));
        IsoBox metaA = method2.TopLevel().Single(b => b.TypeName == "meta");
        Assert.Throws<UnsupportedFormatException>(() => HeifMeta.Read(method2, metaA));

        IsoBmffReader dataRef = IsoOpen(HeifFile(itemTwoDataRef: 1));
        IsoBox metaB = dataRef.TopLevel().Single(b => b.TypeName == "meta");
        Assert.Throws<UnsupportedFormatException>(() => HeifMeta.Read(dataRef, metaB));

        IsoBmffReader many = IsoOpen(HeifFile(), Acc.Limits(chain: 1));
        IsoBox metaC = many.TopLevel().Single(b => b.TypeName == "meta");
        Assert.Throws<ImageLimitExceededException>(() => HeifMeta.Read(many, metaC));
    }

    private static byte[] TrackFile(bool stz2, bool co64, int sttsSamples = 3, int stscFirstChunk2 = 2)
    {
        byte[] sizes = stz2
            ? Boxes.Full("stz2", 0, 0, [0, 0, 0, 16], Boxes.U32(3), Boxes.U16(100), Boxes.U16(200), Boxes.U16(300))
            : Boxes.Full("stsz", 0, 0, Boxes.U32(0), Boxes.U32(3), Boxes.U32(100), Boxes.U32(200), Boxes.U32(300));
        byte[] chunks = co64
            ? Boxes.Full("co64", 0, 0, Boxes.U32(2), Boxes.U64(1000), Boxes.U64(5000))
            : Boxes.Full("stco", 0, 0, Boxes.U32(2), Boxes.U32(1000), Boxes.U32(5000));
        byte[] stbl = Boxes.Box(
            "stbl",
            Boxes.Full("stsd", 0, 0, Boxes.U32(1), Boxes.Box("avc1", new byte[8])),
            Boxes.Full("stts", 0, 0, Boxes.U32(2), Boxes.U32(sttsSamples - 1), Boxes.U32(100), Boxes.U32(1), Boxes.U32(50)),
            Boxes.Full("ctts", 0, 0, Boxes.U32(1), Boxes.U32(3), Boxes.U32(10)),
            Boxes.Full(
                "stsc",
                0,
                0,
                Boxes.U32(2),
                Boxes.U32(1),
                Boxes.U32(2),
                Boxes.U32(1),
                Boxes.U32(stscFirstChunk2),
                Boxes.U32(1),
                Boxes.U32(1)
            ),
            sizes,
            chunks,
            Boxes.Full("stss", 0, 0, Boxes.U32(1), Boxes.U32(1))
        );
        byte[] trak = Boxes.Box(
            "trak",
            Boxes.Full("tkhd", 0, 0, new byte[8], Boxes.U32(7), new byte[4], Boxes.U32(3000), new byte[60]),
            Boxes.Box(
                "mdia",
                Boxes.Full("mdhd", 0, 0, new byte[8], Boxes.U32(1000), Boxes.U32(3000), new byte[4]),
                Boxes.Full("hdlr", 0, 0, new byte[4], Boxes.Ascii("vide"), new byte[12], [0]),
                Boxes.Box("minf", stbl)
            )
        );
        return Boxes.Box("moov", trak);
    }

    private static IsoTrack ReadTrack(byte[] file, ContainerLimits? limits = null)
    {
        IsoBmffReader reader = IsoOpen(file, limits);
        IsoBox moov = reader.TopLevel()[0];
        return IsoTrack.Read(reader, reader.Children(moov).Single(b => b.TypeName == "trak"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void a22_track_samples_carry_offset_size_times_composition_offset_and_sync_flag(bool stz2, bool co64)
    {
        IsoTrack track = ReadTrack(TrackFile(stz2, co64));
        Assert.Equal(7u, track.TrackId);
        Assert.Equal(1000u, track.Timescale);
        Assert.Equal(3000UL, track.Duration);
        Assert.Equal("vide", track.Handler);
        Assert.Equal(3L, track.SampleCount);
        Assert.Single(track.SampleEntries);

        var expected = new[]
        {
            new IsoSample(0, 1000, 100, 0, 100, 10, true),
            new IsoSample(1, 1100, 200, 100, 100, 10, false),
            new IsoSample(2, 5000, 300, 200, 50, 10, false),
        };
        for (int i = 0; i < 3; i++)
            Assert.Equal(expected[i], track.Sample(i));
        Assert.Equal(expected, track.Samples().ToArray());
    }

    [Fact]
    public void a22_a_track_declaring_four_billion_samples_answers_sample_i_within_a_small_allocation()
    {
        const uint Count = uint.MaxValue;
        byte[] stbl = Boxes.Box(
            "stbl",
            Boxes.Full("stsd", 0, 0, Boxes.U32(1), Boxes.Box("avc1", new byte[8])),
            Boxes.Full("stts", 0, 0, Boxes.U32(1), Boxes.U32(Count), Boxes.U32(1)),
            Boxes.Full("stsc", 0, 0, Boxes.U32(1), Boxes.U32(1), Boxes.U32(Count), Boxes.U32(1)),
            Boxes.Full("stsz", 0, 0, Boxes.U32(7), Boxes.U32(Count)),
            Boxes.Full("stco", 0, 0, Boxes.U32(1), Boxes.U32(100))
        );
        byte[] file = Boxes.Box(
            "moov",
            Boxes.Box(
                "trak",
                Boxes.Full("tkhd", 0, 0, new byte[8], Boxes.U32(1), new byte[4], Boxes.U32(0), new byte[60]),
                Boxes.Box(
                    "mdia",
                    Boxes.Full("mdhd", 0, 0, new byte[8], Boxes.U32(1), Boxes.U32(0), new byte[4]),
                    Boxes.Full("hdlr", 0, 0, new byte[4], Boxes.Ascii("vide"), new byte[12], [0]),
                    Boxes.Box("minf", stbl)
                )
            )
        );
        Assert.True(file.Length < 600);
        var reported = new List<long>();
        AllocationHook.Requested = bytes => reported.Add(bytes);
        try
        {
            IsoTrack track = ReadTrack(file, Acc.Limits(value: 1 << 20, total: 1 << 20));
            Assert.Equal((long)Count, track.SampleCount);
            IsoSample last = track.Sample(Count - 1L);
            Assert.Equal(7L, last.Size);
            Assert.Equal(100L + (7L * (Count - 1L)), last.Offset);
            Assert.Equal(Count - 1L, last.DecodeTime);
            IsoSample middle = track.Sample(Count / 2);
            Assert.Equal(100L + (7L * (Count / 2)), middle.Offset);
            Assert.True(reported.Sum() < 65_536, $"allocated {reported.Sum()} bytes");
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    public void a22_tables_that_disagree_are_malformed()
    {
        Assert.Throws<MalformedFileException>(() => ReadTrack(TrackFile(false, false, sttsSamples: 4)));
        Assert.Throws<MalformedFileException>(() => ReadTrack(TrackFile(false, false, stscFirstChunk2: 3)));
    }
}

public sealed class SharedCodecPrimitivesAcceptanceStructure
{
    private static readonly string[] IoNamespaces =
    [
        "Darkraise.IO.Bits",
        "Darkraise.IO.Compression",
        "Darkraise.IO.Containers",
        "Darkraise.Imaging.Codecs.Dct",
    ];

    private static Type[] WithNested(Type type) => [type, .. type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)];

    private static Type Named(string name) => Acc.Core.GetTypes().Single(t => t.Name == name && !t.IsNested);

    [Fact]
    public void a23_the_consumers_read_through_the_shared_tiff_and_riff_readers()
    {
        foreach (string name in new[] { "DcpReader", "CameraProfileStore", "DocumentFormatSniffer" })
        {
            IEnumerable<Type> referenced = WithNested(Named(name)).SelectMany(t => IlTypeReferences.Of(t));
            Assert.Contains(typeof(TiffReader), referenced);
        }
        Type webp = Named("WebPContainer");
        Assert.Contains(typeof(RiffReader), WithNested(webp).SelectMany(t => IlTypeReferences.Of(t)));
        Assert.DoesNotContain(
            webp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static),
            m => m.Name == "Walk"
        );
        Assert.All(
            Acc.Core.GetTypes().Where(t => t.Name == "RiffChunk"),
            t => Assert.Equal("Darkraise.IO.Containers", t.Namespace)
        );
    }

    [Fact]
    public void a23_a_profile_over_the_entry_cap_is_still_malformed_from_dcp_reader()
    {
        int entries = FormatCaps.DcpIfdEntries + 1;
        var file = new byte[8 + 2 + (12 * entries) + 4];
        file[0] = file[1] = (byte)'I';
        file[2] = 0x52;
        file[3] = 0x43;
        file[4] = 8;
        Acc.LittleEndian(file.AsSpan(8), (ulong)entries, 2);
        var error = Assert.Throws<MalformedFileException>(() => DcpReader.Read(new ReadOnlySpan<byte>(file)));
        Assert.Contains(
            entries.ToString(System.Globalization.CultureInfo.InvariantCulture),
            error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void a24_no_primitive_type_is_public()
    {
        Type[] types =
        [
            .. Acc.Core.GetTypes().Where(t => t.Namespace is not null && IoNamespaces.Contains(t.Namespace)),
            .. Acc.Core.GetTypes().Where(t => t.Namespace == "Darkraise.IO" && t.Name == "AllocationHook"),
            .. new[]
            {
                "JpegColor",
                "JpegResample",
                "YCbCrMatrix",
                "SimdSupport",
                "SimdOps",
                "SimdWidth",
                "YCbCrStandard",
                "RgbLayout",
            }.Select(n => Acc.Core.GetTypes().Single(t => t.Name == n && t.Namespace == "Darkraise.Imaging.Pixels")),
        ];
        Assert.True(types.Length > 40);
        Assert.Contains(types, t => t.Name == "TiffReader");
        Assert.Contains(types, t => t.Name == "JpegIdct");
        Assert.All(types, t => Assert.False(t.IsVisible, $"{t.FullName} is public"));
    }

    [Fact]
    public void a24_the_module_boundary_test_lists_every_io_namespace_in_the_module()
    {
        string text = File.ReadAllText(
            Path.Combine(Acc.Repo(), "tests", "Darkraise.Tests", "Imaging", "Architecture", "CodecModuleBoundaryTests.cs")
        );
        Assert.Contains("Darkraise.IO", text, StringComparison.Ordinal);
        Assert.Contains("StartsWith", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("tiff-ifd", "TiffIfdTarget")]
    [InlineData("riff", "RiffTarget")]
    [InlineData("isobmff", "IsoBmffTarget")]
    public void a25_each_container_target_is_registered_with_its_limits_budgets_store_and_sources(string id, string typeName)
    {
        FuzzTarget target = Assert.IsType<FuzzTarget>(FuzzTargets.Find(id));
        Assert.Equal(id, target.Id);
        Assert.False(target.SelfTest);
        Assert.Equal(8_388_608L, target.Budgets.MaxRequest);
        Assert.Equal(67_108_864L, target.Budgets.IdentifyBudget);
        Assert.Equal(67_108_864L, target.Budgets.BufferBudget);
        Assert.Equal(268_435_456L, target.Budgets.HeapCeiling);

        Type targetType = typeof(FuzzTargets).Assembly.GetTypes().Single(t => t.Name == typeName);
        PropertyInfo limits = targetType.GetProperty(
            "Limits",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
        )!;
        Assert.Equal(new ContainerLimits(16, 256, 8_388_608, 67_108_864, 4_096), (ContainerLimits)limits.GetValue(null)!);

        Assert.False(string.IsNullOrEmpty(target.Dictionary));
        Assert.True(File.Exists(VerificationAssets.Path(Path.Combine("fuzz", id, target.Dictionary!))));
        string corpus = VerificationAssets.Path(Path.Combine("fuzz", id, "corpus"));
        Assert.NotEmpty(Directory.EnumerateFiles(corpus));
        Assert.NotEmpty(target.SourcePaths);
        foreach (string source in target.SourcePaths)
        {
            string path = Path.Combine(Acc.Repo(), source.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path) || Directory.Exists(path), $"{source} does not exist");
        }
        Assert.Contains(target.SourcePaths, p => p.Contains("AllocationHook", StringComparison.Ordinal));
        Assert.Contains(target.SourcePaths, p => p.Contains("ContainerLimits", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("tiff-ifd")]
    [InlineData("riff")]
    [InlineData("isobmff")]
    public void a25_every_committed_seed_and_corpus_file_replays_as_pass(string id)
    {
        FuzzTarget target = Assert.IsType<FuzzTarget>(FuzzTargets.Find(id));
        int replayed = 0;
        using var oracle = new FuzzOracle();
        foreach (string part in new[] { "corpus", "repros" })
        {
            string directory = VerificationAssets.Path(Path.Combine("fuzz", id, part));
            if (!Directory.Exists(directory))
                continue;
            foreach (
                string file in Directory
                    .EnumerateFiles(directory)
                    .Where(f => !Path.GetFileName(f).StartsWith('.'))
                    .Order(StringComparer.Ordinal)
            )
            {
                FuzzVerdict verdict = oracle.Evaluate(target, File.ReadAllBytes(file), FuzzOracle.TheoryDeadline);
                Assert.True(verdict.Kind == FuzzKind.Pass, $"{Path.GetFileName(file)}: {verdict.Kind} {verdict.Message}");
                replayed++;
            }
        }
        Assert.True(replayed > 0);
    }

    [Fact]
    public void a25_the_fuzz_job_passes_seeds_only_for_png_decode_and_the_workflow_test_pins_it()
    {
        string[] lines = File.ReadAllLines(Path.Combine(Acc.Repo(), ".github", "workflows", "ci.yml"));
        string[] seeded = [.. lines.Where(l => l.Contains("--seeds", StringComparison.Ordinal))];
        Assert.NotEmpty(seeded);
        Assert.All(seeded, l => Assert.Contains("png-decode", l, StringComparison.Ordinal));
        string pins = File.ReadAllText(Path.Combine(Acc.Repo(), "tools", "tests", "test_workflows.py"));
        Assert.Contains("--seeds", pins, StringComparison.Ordinal);
        Assert.Contains("png-decode", pins, StringComparison.Ordinal);

        string peak = File.ReadAllText(
            Path.Combine(Acc.Repo(), "tests", "Darkraise.Tests", "Imaging", "Fuzzing", "ContainerTargetTests.cs")
        );
        Assert.Contains("peak", peak, StringComparison.OrdinalIgnoreCase);
        foreach (string id in new[] { "tiff-ifd", "riff", "isobmff" })
            Assert.Contains(id, peak, StringComparison.Ordinal);
    }

    [Fact]
    public void a27_the_bench_project_sets_the_v3_instruction_set_for_linux_and_windows_x64_only()
    {
        XDocument project = XDocument.Load(
            Path.Combine(Acc.Repo(), "tests", "Darkraise.Benchmarks", "Darkraise.Benchmarks.csproj")
        );
        XElement setting = Assert.Single(project.Descendants("IlcInstructionSet"));
        Assert.Equal("x86-64-v3", setting.Value);
        string condition = setting.Parent!.Attribute("Condition")!.Value;
        Assert.Contains("'linux-x64'", condition, StringComparison.Ordinal);
        Assert.Contains("'win-x64'", condition, StringComparison.Ordinal);
        Assert.DoesNotContain("osx", condition, StringComparison.Ordinal);
        Assert.DoesNotContain("arm", condition, StringComparison.Ordinal);
    }

    [Fact]
    public void a27_run_checks_the_v3_cpu_flags_before_listing_and_only_on_x86_64()
    {
        string source = File.ReadAllText(Path.Combine(Acc.Repo(), "tools", "benchmarks", "run.py"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        string flags = source.Split('\n').Single(l => l.StartsWith("V3_FLAGS", StringComparison.Ordinal));
        foreach (string flag in new[] { "avx2", "bmi1", "bmi2", "fma", "abm", "movbe" })
            Assert.Contains($"\"{flag}\"", flags, StringComparison.Ordinal);

        int start = source.IndexOf("def run(args):", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = source.IndexOf("\ndef ", start + 1, StringComparison.Ordinal);
        string body = end < 0 ? source[start..] : source[start..end];
        int check = body.IndexOf("missing_v3_flags()", StringComparison.Ordinal);
        int list = body.IndexOf("\"list\"", StringComparison.Ordinal);
        Assert.True(check >= 0 && list >= 0 && check < list, "the flag check must precede darkraise-bench list");
        Assert.Contains("errors", body[check..list], StringComparison.Ordinal);

        int helper = source.IndexOf("def missing_v3_flags", StringComparison.Ordinal);
        string helperBody = source[helper..source.IndexOf("\ndef ", helper + 1, StringComparison.Ordinal)];
        Assert.Contains("platform.machine()", helperBody, StringComparison.Ordinal);
        Assert.Contains("x86_64", helperBody, StringComparison.Ordinal);
        Assert.Contains("return []", helperBody, StringComparison.Ordinal);
    }

    [Fact]
    public void a30_core_has_no_package_reference_and_no_native_import()
    {
        string project = File.ReadAllText(Path.Combine(Acc.Repo(), "src", "Darkraise", "Darkraise.csproj"));
        Assert.DoesNotContain("PackageReference", project, StringComparison.Ordinal);
        Assert.DoesNotContain("COMReference", project, StringComparison.Ordinal);
        string[] natives =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(Acc.Repo(), "src", "Darkraise"), "*.cs", SearchOption.AllDirectories)
                .Where(f =>
                    !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                )
                .Where(f =>
                    File.ReadAllText(f).Contains("[DllImport", StringComparison.Ordinal)
                    || File.ReadAllText(f).Contains("[LibraryImport", StringComparison.Ordinal)
                ),
        ];
        Assert.Empty(natives);
    }

    [Fact]
    public void a31_every_ported_file_names_its_origin_release_tag_and_the_attestation()
    {
        (string Path, string Origin, string Tag)[] ported =
        [
            ("IO/Compression/QmDecoder.cs", "libjpeg-turbo", "3.1.4.1"),
            ("IO/Compression/BoolDecoder.cs", "rfc6386", "RFC 6386"),
            ("IO/Compression/BoolEncoder.cs", "rfc6386", "RFC 6386"),
            ("Imaging/Codecs/Dct/JpegIdct.cs", "libjpeg-turbo", "3.1.4.1"),
            ("Imaging/Codecs/Dct/JpegIdct.Reduced.cs", "libjpeg-turbo", "3.1.4.1"),
            ("Imaging/Codecs/Dct/JpegIdct.Vector.cs", "libjpeg-turbo", "3.1.4.1"),
            ("Imaging/Codecs/Dct/JpegFdct.cs", "libjpeg-turbo", "3.1.4.1"),
            ("Imaging/Codecs/Dct/JpegFdct.Vector.cs", "libjpeg-turbo", "3.1.4.1"),
            ("Imaging/Pixels/JpegColor.cs", "libjpeg-turbo", "3.1.4.1"),
            ("Imaging/Pixels/JpegColor.Vector.cs", "libjpeg-turbo", "3.1.4.1"),
            ("Imaging/Pixels/JpegResample.cs", "libjpeg-turbo", "3.1.4.1"),
            ("Imaging/Pixels/JpegResample.Vector.cs", "libjpeg-turbo", "3.1.4.1"),
        ];
        foreach ((string path, string origin, string tag) in ported)
        {
            string header = string.Join(
                '\n',
                File.ReadLines(System.IO.Path.Combine(Acc.Repo(), "src", "Darkraise", path)).Take(6)
            );
            Assert.Contains("Origin:", header, StringComparison.Ordinal);
            Assert.Contains(origin, header, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(tag, header, StringComparison.Ordinal);
            Assert.Contains("2026-11-24", header, StringComparison.Ordinal);
        }

        string notices = File.ReadAllText(System.IO.Path.Combine(Acc.Repo(), "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("libjpeg-turbo", notices, StringComparison.Ordinal);
        Assert.Contains("RFC 6386", notices, StringComparison.Ordinal);
    }

    [Fact]
    public void a32_the_public_detected_level_maps_the_internal_one_and_the_module_never_references_kernels()
    {
        Assert.Equal(SimdSupport.Detected.ToString(), KernelDispatch.DetectedLevel.ToString());
        Assert.Equal((int)SimdSupport.Detected, (int)KernelDispatch.DetectedLevel);

        var offenders = new List<string>();
        foreach (Type type in Acc.Core.GetTypes())
        {
            string ns = type.Namespace ?? string.Empty;
            bool inModule =
                ns == "Darkraise.IO"
                || ns.StartsWith("Darkraise.IO.", StringComparison.Ordinal)
                || ns == "Darkraise.Imaging.Pixels"
                || ns.StartsWith("Darkraise.Imaging.Codecs", StringComparison.Ordinal);
            if (!inModule)
                continue;
            foreach (Type referenced in IlTypeReferences.Of(type))
            {
                if (referenced.Namespace == "Darkraise.Imaging.Kernels")
                    offenders.Add($"{type.FullName} -> {referenced.FullName}");
            }
        }
        Assert.True(offenders.Count == 0, string.Join("\n", offenders));
    }
}
