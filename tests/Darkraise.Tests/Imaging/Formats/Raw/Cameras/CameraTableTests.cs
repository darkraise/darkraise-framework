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

    // Rows of dcraw's table, whose names the files spell otherwise.
    [Theory]
    [InlineData("Panasonic", "DMC-TZ100", 7790)]
    [InlineData("Panasonic", "DC-TZ200D", 7790)]
    [InlineData("Panasonic", "DC-FZ82", 8550)]
    [InlineData("Panasonic", "DC-GX850", 7610)]
    [InlineData("Panasonic", "DC-GX7MK3", 7564)]
    [InlineData("Panasonic", "DMC-GX80", 7771)]
    [InlineData("Panasonic", "DMC-GX7MK2", 7771)]
    [InlineData("Panasonic", "DMC-FZ2000", 7386)]
    [InlineData("Panasonic", "DMC-LX15", 7790)]
    [InlineData("Leica", "C-Lux", 7790)]
    [InlineData("Leica", "V-LUX 1", 7906)]
    [InlineData("Leica", "D-LUX 3", 8048)]
    [InlineData("Olympus", "E-M1MarkII", 9383)]
    [InlineData("Olympus", "SP-560UZ", 10915)]
    [InlineData("Pentax", "K100D", 11095)]
    [InlineData("Pentax", "K-1 Mark II", 8596)]
    public void A_model_is_found_whatever_name_it_is_sold_under(string make, string model, int first)
    {
        Assert.True(CameraTable.TryFind(make, model, out CameraEntry entry));

        Assert.Equal(first / 10_000.0, entry.Matrix[0]);
    }

    // Rows of LibRaw's table alone; those of the last nine cover a camera that dcraw has a longer row for, or follow a comment.
    [Theory]
    [InlineData("Olympus", "SP565UZ", 11856)]
    [InlineData("Olympus", "E-M1MarkIII", 11896)]
    [InlineData("Olympus", "E-M5MarkIII", 11896)]
    [InlineData("Olympus", "E-M10MarkIV", 9476)]
    [InlineData("Leica", "D-Lux 7", 8585)]
    [InlineData("Leica", "V-Lux 5", 9803)]
    [InlineData("Panasonic", "DC-FZ10002", 9803)]
    [InlineData("Panasonic", "DC-TZ95D", 12194)]
    [InlineData("Panasonic", "DC-G90", 9657)]
    [InlineData("Pentax", "K-3 II", 7415)]
    [InlineData("Leica", "M (Typ 262)", 7199)]
    [InlineData("Leica", "TL", 6295)]
    [InlineData("Sony", "ILCE-6000", 5991)]
    [InlineData("Sony", "ILCE-6500", 5973)]
    [InlineData("Leica", "S3", 5092)]
    [InlineData("Phase One", "IQ250", 10325)]
    [InlineData("Phase One", "IQ3 100MP", 10999)]
    [InlineData("Sigma", "DP2", 13100)]
    public void A_newer_model_is_found_where_LibRaws_rows_are(string make, string model, int first)
    {
        Assert.SkipUnless(CameraTable.TryFind("Kodak", "PIXPRO AZ901", out _), "The build has no rows of LibRaw's table.");
        Assert.True(CameraTable.TryFind(make, model, out CameraEntry entry));

        Assert.Equal(first / 10_000.0, entry.Matrix[0]);
    }

    // LibRaw states the D1's matrix without the scale that NikonGains takes off its balance, and the GX20's in a comment.
    [Theory]
    [InlineData("Nikon", "D1", 16772)]
    [InlineData("Samsung", "GX20", 9427)]
    public void A_model_keeps_dcraws_row_where_LibRaws_does_not_fit(string make, string model, int first)
    {
        Assert.True(CameraTable.TryFind(make, model, out CameraEntry entry));

        Assert.True(entry.HasMatrix);
        Assert.Equal(first / 10_000.0, entry.Matrix[0]);
    }

    // The GX10 is no GX-1.
    [Theory]
    [InlineData("Samsung", "GX10")]
    [InlineData("Nokia", "9")]
    [InlineData("Canon", "EOS")]
    [InlineData("", "")]
    public void An_unknown_model_has_none(string make, string model) => Assert.False(CameraTable.TryFind(make, model, out _));
}
