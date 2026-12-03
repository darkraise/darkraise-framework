using Darkraise.Settings;

namespace Darkraise.Tests.Settings;

public sealed class SettingsUserFolderNameTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    public void UserFolderName_RejectsANameThatIsNotOnePathSegment(string name)
    {
        AssertRejected(name);
    }

    // Not an InlineData row: a NUL inside a serialized theory row is fragile in test discovery.
    [Fact]
    public void UserFolderName_RejectsANulCharacter()
    {
        AssertRejected("a\0b");
    }

    private static void AssertRejected(string name)
    {
        var options = new SettingsOptions { UserFolderName = "Kept" };

        var ex = Assert.Throws<ArgumentException>(() =>
        {
            options.UserFolderName = name;
        });

        Assert.Equal("value", ex.ParamName);
        Assert.Equal("Kept", options.UserFolderName);
    }

    [Fact]
    public void UserFolderName_AcceptsAPlainNameAndNull()
    {
        var options = new SettingsOptions { UserFolderName = "Darkraise.Probe-1" };
        Assert.Equal("Darkraise.Probe-1", options.UserFolderName);

        options.UserFolderName = null;
        Assert.Null(options.UserFolderName);
    }
}
