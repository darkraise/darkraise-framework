using Darkraise.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

public class CameraTableTests
{
    // Rows both tables state alike, so that the file of LibRaw's rows does not change them.
    [Theory]
    [InlineData("Canon", "EOS 5D Mark II", 0, 0x3CF0, 4716)]
    [InlineData("Canon", "EOS 5D", 0, 0xE6C, 6347)]
    [InlineData("Nikon", "D300", 0, 0, 9030)]
    [InlineData("CANON", "eos 5d mark ii", 0, 0x3CF0, 4716)]
    public void A_model_finds_its_longest_row(string make, string model, int black, int white, int first)
    {
        Assert.True(CameraTable.TryFind(make, model, out CameraEntry entry));

        Assert.Equal((black, white, 9), (entry.Black, entry.White, entry.Matrix.Length));
        Assert.Equal(first / 10_000.0, entry.Matrix[0]);
    }

    [Theory]
    [InlineData("Nokia", "9")]
    [InlineData("Canon", "EOS")]
    [InlineData("", "")]
    public void An_unknown_model_has_none(string make, string model) => Assert.False(CameraTable.TryFind(make, model, out _));
}
