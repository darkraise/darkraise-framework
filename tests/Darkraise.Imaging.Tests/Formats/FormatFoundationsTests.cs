using Darkraise.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class FormatFoundationsTests
{
    [Fact]
    public void FormatExceptions_DeriveFromFileFormatBase_AndEngineBase()
    {
        var ex = new MalformedFileException("manifest exceeds 64 MiB cap");
        Assert.IsAssignableFrom<FileFormatException>(ex);
        Assert.IsAssignableFrom<ImagingException>(ex);
    }

    [Fact]
    public void UnsupportedVersion_NamesBothVersions()
    {
        var ex = new UnsupportedFormatVersionException(fileMinReader: 3, readerSupports: 1);
        Assert.Contains("3", ex.Message);
        Assert.Contains("1", ex.Message);
    }

    [Fact]
    public void ImportWarning_CarriesKindAndLayerName()
    {
        var w = new ImportWarning(
            ImportWarningKind.DevelopSourceMissing,
            "RAW source not found",
            "Background"
        );
        Assert.Equal(ImportWarningKind.DevelopSourceMissing, w.Kind);
        Assert.Equal("Background", w.LayerName);
    }
}
