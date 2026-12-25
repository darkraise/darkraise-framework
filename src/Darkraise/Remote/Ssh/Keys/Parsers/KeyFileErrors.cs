using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// What the readers of key files refuse a file with. Names out of the file are escaped and cut, because they may be anything.
[Experimental("DRREMOTE001")]
internal static class KeyFileErrors
{
    private const int MaxNameLength = 64;

    public static SshKeyException Malformed(string message, Exception? innerException = null) =>
        new(message, SshKeyError.Malformed, innerException);

    // `what` says what the file names, as in "The encryption of the key file", and `name` is the word for it, the file's own or,
    // for an object identifier, the module's. `advice`, where there is any to give, is a sentence that tells the user what to do
    // with the file.
    public static SshKeyException Unsupported(string what, ReadOnlySpan<byte> name, string? advice = null) =>
        NotSupported(what, RemoteText.Escape(name, MaxNameLength), advice);

    public static SshKeyException Unsupported(string what, string name, string? advice = null) =>
        NotSupported(what, RemoteText.Escape(name, MaxNameLength), advice);

    // `limit` is the name of a member of RemoteLimits, `value` what it holds, and `found` what the file has or asks for.
    public static SshKeyException TooLarge(string limit, long value, string found) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{limit} is {value}; {found}."), SshKeyError.TooLarge);

    public static SshKeyException PassphraseRequired() =>
        new("The key file is encrypted, and no passphrase was given for it.", SshKeyError.PassphraseRequired);

    public static SshKeyException WrongPassphrase(Exception? innerException = null) =>
        new("The passphrase does not open the key file.", SshKeyError.WrongPassphrase, innerException);

    private static SshKeyException NotSupported(string what, string escaped, string? advice) =>
        new(
            advice is null ? $"{what} is not supported: {escaped}." : $"{what} is not supported: {escaped}. {advice}",
            SshKeyError.Unsupported
        );
}
