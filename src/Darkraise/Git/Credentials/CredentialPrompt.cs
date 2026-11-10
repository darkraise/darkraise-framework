using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Git.Credentials;

public enum CredentialPromptKind
{
    Username,
    Password,
    Passphrase,
    Confirmation,
    Other,
}

public sealed record CredentialPrompt(string OperationId, string Text, CredentialPromptKind Kind);

// The host's UI. Return null to cancel; honour the token, which is cancelled on timeout and when the server closes.
public interface IGitCredentialPrompt
{
    Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken);
}

// Wire format: the helper sends two strings (operation id, prompt text); the server answers with a status byte
// (1 = answered, 0 = cancelled) and one string. A string is a little-endian Int32 byte count and UTF-8 bytes.
internal static class AskpassProtocol
{
    internal const int MaxStringBytes = 64 * 1024;
    internal const byte Answered = 1;
    internal const byte Cancelled = 0;

    internal static async Task WriteStringAsync(Stream stream, string value, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > MaxStringBytes)
            throw new InvalidDataException("An askpass message is too long.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<string> ReadStringAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 0 or > MaxStringBytes)
            throw new InvalidDataException("An askpass message has an invalid length.");
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    // git asks "Username for '<url>': " and "Password for '<url>': "; ssh asks "<user>@<host>'s password: ",
    // "Enter passphrase for key '<path>': " and "... continue connecting (yes/no/[fingerprint])? ".
    internal static CredentialPromptKind Classify(string text)
    {
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith("Username", StringComparison.OrdinalIgnoreCase))
            return CredentialPromptKind.Username;
        // Before the passphrase check: git's password prompt quotes a URL, which may contain "passphrase".
        if (trimmed.StartsWith("Password", StringComparison.OrdinalIgnoreCase))
            return CredentialPromptKind.Password;
        if (
            trimmed.Contains("passphrase", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Enter PIN", StringComparison.OrdinalIgnoreCase)
        )
            return CredentialPromptKind.Passphrase;
        if (trimmed.Contains("password:", StringComparison.OrdinalIgnoreCase))
            return CredentialPromptKind.Password;
        if (
            trimmed.Contains("(yes/no", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("continue connecting", StringComparison.OrdinalIgnoreCase)
        )
            return CredentialPromptKind.Confirmation;
        return CredentialPromptKind.Other;
    }
}
