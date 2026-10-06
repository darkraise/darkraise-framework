using Darkraise.Imaging.Editor.Input;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

public sealed class UnavailableTests
{
    [Theory]
    [InlineData("while transforming", "Save isn't available while transforming.")]
    [InlineData(null, "Save isn't available right now.")]
    public void MessagesNameTheCommandAndTheReason(string? reason, string expected) =>
        Assert.Equal(expected, Unavailable.Message(CommandId.Save, reason));
}
