namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

public class PilAntialiasTests
{
    [Fact]
    public void Resize_MatchesPil117OnEveryVector()
    {
        using var doc = KleiVectors.Load("pil-antialias.json");
        foreach (var c in doc.RootElement.EnumerateArray())
        {
            int w = KleiVectors.Int(c, "w"),
                h = KleiVectors.Int(c, "h"),
                tw = KleiVectors.Int(c, "tw"),
                th = KleiVectors.Int(c, "th");
            byte[] expected = KleiVectors.Bytes(c, "dst"),
                actual = PilAntialias.Resize(KleiVectors.Bytes(c, "src"), w, h, tw, th);
            int diff = Enumerable.Range(0, expected.Length).FirstOrDefault(i => expected[i] != actual[i], -1);
            Assert.True(
                diff < 0,
                $"{w}x{h}->{tw}x{th}: byte {diff} is {(diff < 0 ? 0 : actual[diff])}, PIL wrote {(diff < 0 ? 0 : expected[diff])}"
            );
        }
    }
}
