using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

public sealed class CheckTests
{
    [Fact]
    public async Task Failed_checks_name_what_was_expected()
    {
        BehaviourFailedException unequal = Assert.Throws<BehaviourFailedException>(() => Check.Equal(16, 15, "major version"));
        Assert.Equal("major version: expected 16, actual 15", unequal.Message);

        BehaviourFailedException untrue = Assert.Throws<BehaviourFailedException>(() => Check.True(false, "server answered"));
        Assert.Equal("server answered", untrue.Message);

        BehaviourFailedException nothing = await Assert.ThrowsAsync<BehaviourFailedException>(() =>
            Check.ThrowsAsync<FormatException>(() => Task.CompletedTask, "bad bytes")
        );
        Assert.Equal("bad bytes: expected FormatException, nothing was thrown", nothing.Message);

        BehaviourFailedException another = await Assert.ThrowsAsync<BehaviourFailedException>(() =>
            Check.ThrowsAsync<FormatException>(() => throw new InvalidOperationException("closed"), "bad bytes")
        );
        Assert.Equal("bad bytes: expected FormatException, InvalidOperationException was thrown", another.Message);

        Check.Equal(1, 1, "x");
        Check.Equal("a", "a", "x");
        Check.True(true, "x");
        FormatException thrown = new("short");
        Assert.Same(thrown, await Check.ThrowsAsync<FormatException>(() => Task.FromException(thrown), "x"));
    }
}
