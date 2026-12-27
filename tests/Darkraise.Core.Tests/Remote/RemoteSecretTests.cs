using System.Runtime.CompilerServices;
using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public sealed class RemoteSecretTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("hunter2", "68756e74657232")]
    [InlineData("pässwörd", "70c3a4737377c3b67264")]
    [InlineData("\U0001F511", "f09f9491")]
    public void Text_is_held_in_utf_8(string text, string bytes)
    {
        using RemoteSecret secret = RemoteSecret.FromText(text);

        Assert.Equal(bytes, Convert.ToHexStringLower(secret.Span));
        Assert.Equal(bytes.Length / 2, secret.Length);
    }

    // U+FFFD in its place would make one secret of many texts. The message of the encoder quotes the character.
    [Theory]
    [InlineData("a\uD83D")]
    [InlineData("\uDD11b")]
    public void Text_with_half_a_surrogate_pair_is_refused_and_not_quoted(string text)
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() => RemoteSecret.FromText(text));

        Assert.Equal("text", refused.ParamName);
        Assert.Null(refused.InnerException);
        Assert.DoesNotContain("D83D", refused.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DD11", refused.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_secret_holds_a_copy_of_the_bytes_it_was_given()
    {
        byte[] password = [1, 2, 3];
        using var secret = new RemoteSecret(password);

        Array.Clear(password);

        Assert.Equal([1, 2, 3], secret.Span.ToArray());
        Assert.Equal(3, secret.Length);
    }

    [Fact]
    public void Dispose_clears_the_buffer_and_ends_the_secret()
    {
        var secret = new RemoteSecret([1, 2, 3]);
        ReadOnlySpan<byte> held = secret.Span;

        secret.Dispose();

        Assert.Equal([0, 0, 0], held.ToArray());
        Assert.Throws<ObjectDisposedException>(() => secret.Span.Length);
        secret.Dispose();
    }

    // A pinned array counts as the oldest generation from the start; one that a collection may move starts in the youngest.
    [Fact]
    public void The_buffer_is_never_moved()
    {
        using var fromBytes = new RemoteSecret([1]);
        using RemoteSecret fromText = RemoteSecret.FromText("a");

        Assert.Equal(GC.MaxGeneration, GC.GetGeneration(BytesOf(fromBytes)));
        Assert.Equal(GC.MaxGeneration, GC.GetGeneration(BytesOf(fromText)));
    }

    [Fact]
    public void ToString_does_not_show_the_secret()
    {
        using RemoteSecret secret = RemoteSecret.FromText("hunter2");

        Assert.DoesNotContain("hunter2", secret.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("68756e74657232", secret.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_bytes")]
    private static extern ref byte[] BytesOf(RemoteSecret secret);
}
