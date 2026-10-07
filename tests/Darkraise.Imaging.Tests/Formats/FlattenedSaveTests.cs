using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// A save that writes a flattened copy beside the .dfp (modder-adoption spec §3.2, D-MA10).
[Collection("VerificationHooks")]
public sealed class FlattenedSaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void SaveRefusedException_IsAnImagingException_CarryingTheReason()
    {
        var ex = new SaveRefusedException("The texture is too large for the game.");

        Assert.IsAssignableFrom<ImagingException>(ex);
        Assert.Equal("The texture is too large for the game.", ex.Message);
    }

    [Fact]
    public void DfpSaveOptions_WriteNoFlattenedCopy_ByDefault()
    {
        Func<FlattenedImage, CancellationToken, string?> write = (_, _) => "fp";

        Assert.Null(new DfpSaveOptions().WriteFlattened);
        var options = new DfpSaveOptions { WriteFlattened = write };
        Assert.Same(write, options.WriteFlattened);
        Assert.Equal(2048, options.PreviewMaxEdge);
        Assert.Equal(new SizeI(2, 1), new FlattenedImage(new SizeI(2, 1), new byte[8]).Size);
    }
}
