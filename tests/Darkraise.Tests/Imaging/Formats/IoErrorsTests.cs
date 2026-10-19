using Darkraise.Imaging.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

[Portable]
public sealed class IoErrorsTests
{
    [Theory]
    [InlineData("Windows", unchecked((int)0x80070070), "DiskFull")]
    [InlineData("Windows", unchecked((int)0x80070027), "DiskFull")]
    [InlineData("Windows", unchecked((int)0x80070020), "InUse")]
    [InlineData("Windows", unchecked((int)0x80070021), "InUse")]
    [InlineData("Windows", unchecked((int)0x80070005), "Other")]
    [InlineData("Windows", 28, "Other")]
    [InlineData("Linux", 28, "DiskFull")]
    [InlineData("Linux", 11, "InUse")]
    [InlineData("Linux", 35, "Other")]
    [InlineData("Linux", unchecked((int)0x80070070), "Other")]
    [InlineData("Bsd", 28, "DiskFull")]
    [InlineData("Bsd", 35, "InUse")]
    [InlineData("Bsd", 11, "Other")]
    [InlineData("Linux", 122, "DiskFull")]
    [InlineData("Linux", 69, "Other")]
    [InlineData("Bsd", 69, "DiskFull")]
    [InlineData("Bsd", 122, "Other")]
    [InlineData("Windows", 122, "Other")]
    public void Classify_ReadsTheHResultTheWayThePlatformWritesIt(string platform, int hResult, string expected) =>
        Assert.Equal(Enum.Parse<IoFailure>(expected), IoErrors.Classify(hResult, Enum.Parse<IoPlatform>(platform)));

    [Theory]
    [InlineData("Windows", 0x70, "DiskFull")]
    [InlineData("Windows", 0x27, "DiskFull")]
    [InlineData("Windows", 0x20, "InUse")]
    [InlineData("Linux", 28, "DiskFull")]
    [InlineData("Linux", 11, "InUse")]
    [InlineData("Bsd", 35, "InUse")]
    [InlineData("Linux", 122, "DiskFull")]
    [InlineData("Bsd", 69, "DiskFull")]
    public void ToHResult_GivesTheShapeClassifyReads(string platform, int nativeError, string expected)
    {
        var os = Enum.Parse<IoPlatform>(platform);

        Assert.Equal(Enum.Parse<IoFailure>(expected), IoErrors.Classify(IoErrors.ToHResult(nativeError, os), os));
    }

    [Fact]
    public void ToHResult_WrapsAWin32Error_AndLeavesAnErrnoBare()
    {
        Assert.Equal(unchecked((int)0x80070070), IoErrors.ToHResult(0x70, IoPlatform.Windows));
        Assert.Equal(28, IoErrors.ToHResult(28, IoPlatform.Linux));
        Assert.Equal(28, IoErrors.ToHResult(28, IoPlatform.Bsd));
    }

    [Fact]
    public void DiskFullError_ClassifiesAsDiskFull_OnThisOs()
    {
        var injected = new IOException("injected", IoErrors.ToHResult(IoErrors.DiskFullError));

        Assert.Equal(IoFailure.DiskFull, IoErrors.Classify(injected));
    }

    // The real thing, on whichever OS runs the test: a second exclusive open of a held file.
    [Fact]
    public void ASecondExclusiveOpen_ClassifiesAsInUse()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-ioerrors-{Guid.NewGuid():N}.lock");
        try
        {
            using var first = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

            var ex = Assert.ThrowsAny<IOException>(() =>
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None).Dispose()
            );

            Assert.Equal(IoFailure.InUse, IoErrors.Classify(ex));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AWriteToAFullDevice_ClassifiesAsDiskFull()
    {
        Assert.SkipUnless(File.Exists("/dev/full"), "this OS has no /dev/full");

        var ex = Assert.ThrowsAny<IOException>(() =>
        {
            using var full = new FileStream("/dev/full", FileMode.Open, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0);
            full.Write([1, 2, 3, 4]);
            full.Flush();
        });

        Assert.Equal(IoFailure.DiskFull, IoErrors.Classify(ex));
    }
}
