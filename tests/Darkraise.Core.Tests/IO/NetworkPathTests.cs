using Darkraise.IO;

namespace Darkraise.Tests.IO;

public sealed class NetworkPathTests
{
    [Theory]
    [InlineData(@"\\server\share\x.nef")]
    [InlineData("//server/share/x.nef")]
    [InlineData(@"\/server\share\x.nef")]
    [InlineData(@"/\server/share/x.nef")]
    [InlineData(@"///server/share/x.nef")]
    [InlineData(@"\\10.0.0.1\share\x.nef")]
    [InlineData(@"\\server@SSL\DavWWWRoot\x.nef")]
    [InlineData(@"\\server@SSL@8443\DavWWWRoot\x.nef")]
    [InlineData(@"\\server@80\x.nef")]
    [InlineData(@"  \\server\share\x.nef")]
    [InlineData(@"\\?\UNC\server\share\x.nef")]
    [InlineData(@"\\?\unc\server\share\x.nef")]
    [InlineData("//?/UNC/server/share/x.nef")]
    [InlineData(@"\\.\UNC\server\share\x.nef")]
    [InlineData(@"\??\UNC\server\share\x.nef")]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\server\share\x.nef")]
    [InlineData(@"\\?\Volume{6b3b1f0e-0000-0000-0000-100000000000}\x.nef")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\.\C:")]
    [InlineData(@"\\.\C:\..\UNC\server\share\x.nef")]
    [InlineData("//?/C:/a/../../UNC/server/share/x.nef")]
    [InlineData(@"\\.\C:\.. \UNC\server\share\x.nef")]
    [InlineData("file://server/share/x.nef")]
    [InlineData("file:///C:/photos/x.nef")]
    [InlineData(@"FILE:\\server\share\x.nef")]
    public void APathThatMayLeaveTheComputer_IsNetwork(string path) => Assert.True(NetworkPath.IsNetwork(path));

    [Theory]
    [InlineData(@"C:\photos\x.nef")]
    [InlineData("z:/photos/x.nef")]
    [InlineData(@"C:\\server\share\x.nef")]
    [InlineData(@"\\?\C:\photos\x.nef")]
    [InlineData(@"\\.\C:\photos\x.nef")]
    [InlineData("//?/d:/photos/.hidden/x.nef")]
    [InlineData(@"\??\C:\photos\x.nef")]
    [InlineData("/home/me/photos/x.nef")]
    [InlineData(@"\photos\x.nef")]
    [InlineData(@"C:x.nef")]
    [InlineData(@"photos\x.nef")]
    [InlineData(@"..\x.nef")]
    [InlineData("files/x.nef")]
    [InlineData("")]
    public void AnyOtherPath_IsLocal(string path) => Assert.False(NetworkPath.IsNetwork(path));
}
