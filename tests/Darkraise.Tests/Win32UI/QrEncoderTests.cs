namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;

public class QrEncoderTests
{
    [Fact]
    public void Encode_MatchesReferenceVectors_BitExact()
    {
        foreach (var v in QrKnownAnswers.All)
        {
            var m = QrEncoder.Encode(v.Text, v.Ecc);
            Assert.Equal(v.Size, m.Size);
            for (int y = 0; y < v.Size; y++)
            {
                var actual = string.Concat(Enumerable.Range(0, v.Size).Select(x => m[x, y] ? '1' : '0'));
                Assert.Equal(v.Rows[y], actual);
            }
        }
    }

    [Fact]
    public void Encode_SizeIs17Plus4xVersion()
    {
        // "HELLO" fits v1 → 21; a 100-char string forces v6 → 41.
        Assert.Equal(21, QrEncoder.Encode("HELLO", QrEcc.M).Size);
        Assert.Equal(41, QrEncoder.Encode(new string('X', 100), QrEcc.M).Size);
    }

    [Fact]
    public void Encode_PlacesThreeFinderPatterns()
    {
        var m = QrEncoder.Encode("HELLO", QrEcc.M);
        foreach (var (ox, oy) in new[] { (0, 0), (m.Size - 7, 0), (0, m.Size - 7) })
        {
            // finder = 7x7 dark ring with dark 3x3 center; corners dark, the (1,1) inset light.
            Assert.True(m[ox, oy]);
            Assert.True(m[ox + 6, oy]);
            Assert.False(m[ox + 1, oy + 1]);
            Assert.True(m[ox + 3, oy + 3]);
        }
    }

    [Fact]
    public void Encode_TimingRowAlternates()
    {
        var m = QrEncoder.Encode("HELLO", QrEcc.M);
        // Row 6 between the finders alternates dark/light.
        for (int x = 8; x < m.Size - 8; x++)
            Assert.Equal(x % 2 == 0, m[x, 6]);
    }

    [Fact]
    public void Encode_OverCapacity_Throws()
    {
        Assert.Throws<System.ArgumentException>(() => QrEncoder.Encode(new string('A', 5000), QrEcc.H));
    }
}
