using Darkraise.IO.Bits;
using Darkraise.IO.Compression;
using Xunit;

namespace Darkraise.Tests.IO.Compression;

public sealed class HuffmanCodeBuilderTests
{
    [Fact]
    public void Lengths_are_optimal_bounded_and_complete()
    {
        var random = new Random(3);
        for (int vector = 0; vector < 500; vector++)
        {
            var frequencies = new long[random.Next(1, 9)];
            for (int s = 0; s < frequencies.Length; s++)
                frequencies[s] = random.Next(4) == 0 ? 0 : random.Next(1, 1000);
            long[] usedFrequencies = [.. frequencies.Where(f => f > 0)];
            int used = usedFrequencies.Length;
            int minimumLength = used <= 1 ? 1 : (int)Math.Ceiling(Math.Log2(used));
            int maxLength = random.Next(minimumLength, 17);

            byte[] lengths = HuffmanCodeBuilder.BuildLengths(frequencies, maxLength);

            Assert.Equal(frequencies.Length, lengths.Length);
            for (int s = 0; s < frequencies.Length; s++)
            {
                Assert.True(lengths[s] <= maxLength);
                Assert.Equal(frequencies[s] == 0, lengths[s] == 0);
            }
            if (used >= 2)
            {
                long kraft = 0;
                foreach (byte length in lengths)
                    if (length > 0)
                        kraft += 1L << (16 - length);
                Assert.Equal(1L << 16, kraft);
            }
            long cost = 0;
            for (int s = 0; s < frequencies.Length; s++)
                cost += frequencies[s] * lengths[s];
            if (used >= 2)
                Assert.Equal(ExhaustiveMinimumCost(usedFrequencies, maxLength), cost);
            Assert.Equal(lengths, HuffmanCodeBuilder.BuildLengths(frequencies, maxLength));
        }
    }

    [Fact]
    public void Alphabets_that_cannot_fit_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HuffmanCodeBuilder.BuildLengths([1, 1, 1], 1));
        Assert.Throws<ArgumentException>(() => HuffmanCodeBuilder.CanonicalCodes([1, 1, 1], BitOrder.Msb));
    }

    [Fact]
    public void Canonical_codes_follow_symbol_order()
    {
        byte[] lengths = [2, 1, 3, 3];

        Assert.Equal([0b10u, 0b0u, 0b110u, 0b111u], HuffmanCodeBuilder.CanonicalCodes(lengths, BitOrder.Msb));
        Assert.Equal([0b01u, 0b0u, 0b011u, 0b111u], HuffmanCodeBuilder.CanonicalCodes(lengths, BitOrder.Lsb));

        byte[] single = HuffmanCodeBuilder.BuildLengths([0, 7, 0], 4);

        Assert.Equal([0, 1, 0], single);
        Assert.Equal(0u, HuffmanCodeBuilder.CanonicalCodes(single, BitOrder.Msb)[1]);
    }

    // The cheapest complete code: shorter lengths go to more frequent symbols, so non-decreasing length sequences over
    // the frequencies sorted high to low cover every optimum, and no complete code over n symbols is longer than n - 1.
    private static long ExhaustiveMinimumCost(long[] usedFrequencies, int maxLength)
    {
        long[] sorted = [.. usedFrequencies.OrderDescending()];
        int limit = Math.Min(maxLength, sorted.Length - 1);
        long best = long.MaxValue;
        Search(0, 1, 0, 0);
        return best;

        void Search(int index, int shortest, long kraft, long cost)
        {
            if (kraft > 1L << 16)
                return;
            if (index == sorted.Length)
            {
                if (kraft == 1L << 16)
                    best = Math.Min(best, cost);
                return;
            }
            for (int length = shortest; length <= limit; length++)
                Search(index + 1, length, kraft + (1L << (16 - length)), cost + sorted[index] * length);
        }
    }
}
