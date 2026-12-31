using Darkraise.Imaging;

namespace Darkraise.Archives;

/// <summary>An archive or an entry of it is encrypted, and it has no password or a wrong one.</summary>
public sealed class ArchivePasswordException : FileFormatException
{
    internal ArchivePasswordException(string message, bool isWrong)
        : base(message) => IsWrong = isWrong;

    /// <summary>Whether a password was given. A damaged file looks the same as a wrong password.</summary>
    public bool IsWrong { get; }

    internal static ArchivePasswordException Of(string? password) =>
        password is null
            ? new("The archive needs a password.", isWrong: false)
            : new("The password is wrong, or the archive is damaged.", isWrong: true);
}
