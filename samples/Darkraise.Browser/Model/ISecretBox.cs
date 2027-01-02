namespace Darkraise.Browser.Model;

/// <summary>Encrypts what the profile keeps so that only this user of this computer reads it. Members may be called from any thread.</summary>
public interface ISecretBox
{
    /// <summary>Encrypts bytes.</summary>
    /// <param name="content">The bytes.</param>
    /// <returns>What to write to the disk.</returns>
    /// <exception cref="IOException">The system cannot encrypt now; nothing is written then.</exception>
    byte[] Close(ReadOnlySpan<byte> content);

    /// <summary>Decrypts what <see cref="Close"/> gave.</summary>
    /// <param name="closed">The encrypted bytes, from a file that may be damaged.</param>
    /// <returns>The bytes, or null when they are not this user's or are damaged.</returns>
    byte[]? Open(ReadOnlySpan<byte> closed);
}
