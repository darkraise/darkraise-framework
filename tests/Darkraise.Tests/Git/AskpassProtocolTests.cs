using Darkraise.Git.Credentials;

namespace Darkraise.Tests.Git;

public sealed class AskpassProtocolTests
{
    [Fact]
    public async Task Strings_round_trip_with_a_length_prefix()
    {
        using var stream = new MemoryStream();

        await AskpassProtocol.WriteStringAsync(stream, "op-1", CancellationToken.None);
        await AskpassProtocol.WriteStringAsync(stream, "Mật khẩu cho 'https://ví dụ': ", CancellationToken.None);
        await AskpassProtocol.WriteStringAsync(stream, "", CancellationToken.None);
        stream.Position = 0;

        Assert.Equal(new byte[] { 4, 0, 0, 0 }, stream.ToArray()[..4]);
        Assert.Equal("op-1", await AskpassProtocol.ReadStringAsync(stream, CancellationToken.None));
        Assert.Equal("Mật khẩu cho 'https://ví dụ': ", await AskpassProtocol.ReadStringAsync(stream, CancellationToken.None));
        Assert.Equal("", await AskpassProtocol.ReadStringAsync(stream, CancellationToken.None));
    }

    [Fact]
    public async Task Oversized_and_truncated_messages_are_rejected()
    {
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            AskpassProtocol.WriteStringAsync(output, new string('x', AskpassProtocol.MaxStringBytes + 1), CancellationToken.None)
        );

        using var oversized = new MemoryStream([0xFF, 0xFF, 0xFF, 0x7F]);
        await Assert.ThrowsAsync<InvalidDataException>(() => AskpassProtocol.ReadStringAsync(oversized, CancellationToken.None));

        using var truncated = new MemoryStream([5, 0, 0, 0, (byte)'a']);
        await Assert.ThrowsAsync<EndOfStreamException>(() => AskpassProtocol.ReadStringAsync(truncated, CancellationToken.None));
    }

    // The first four are what git 2.53 and the two OpenSSH builds printed in the 2026-10-06 probes; the rest are
    // OpenSSH's own prompt strings.
    [Theory]
    [InlineData("Username for 'http://127.0.0.1:18751': ", CredentialPromptKind.Username)]
    [InlineData("Password for 'http://alice@127.0.0.1:18751': ", CredentialPromptKind.Password)]
    [InlineData("Enter passphrase for \"k\": ", CredentialPromptKind.Passphrase)]
    [InlineData("Enter passphrase: ", CredentialPromptKind.Passphrase)]
    [InlineData("Enter passphrase for key '/c/Users/me/.ssh/id_ed25519': ", CredentialPromptKind.Passphrase)]
    [InlineData("git@example.com's password: ", CredentialPromptKind.Password)]
    [InlineData("Enter PIN for ECDSA-SK key /c/Users/me/.ssh/id_ecdsa_sk: ", CredentialPromptKind.Passphrase)]
    [InlineData(
        "The authenticity of host 'example.com (192.0.2.1)' can't be established.\nED25519 key fingerprint is SHA256:abc.\nAre you sure you want to continue connecting (yes/no/[fingerprint])? ",
        CredentialPromptKind.Confirmation
    )]
    [InlineData("Allow this?", CredentialPromptKind.Other)]
    // Not printed by any tool: a URL naming a passphrase, and a lower-case PIN prompt.
    [InlineData("Password for 'https://h/passphrase': ", CredentialPromptKind.Password)]
    [InlineData("Enter pin for token: ", CredentialPromptKind.Passphrase)]
    public void Prompts_are_classified(string text, CredentialPromptKind expected)
    {
        Assert.Equal(expected, AskpassProtocol.Classify(text));
    }
}
