using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Remote;

/// <summary>
/// A password or a passphrase, as the bytes that are sent or hashed. The secret owns its buffer, and disposing it clears
/// the buffer. It may be empty.
/// </summary>
/// <remarks>
/// <para>
/// A secret that an application passes to the module, in options or as an argument, stays its own to dispose. One that a
/// callback of the application returns is the module's, which disposes it as soon as it is used or not needed. Only
/// <c>ProxyCredentials</c> takes over the one that it is made with.
/// </para>
/// <para>
/// Any thread may read or dispose a secret. <see cref="object.ToString"/> gives the type's name, never the secret.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class RemoteSecret : IDisposable
{
    // The replacement character would make one secret of two texts, and a password that no other client could type.
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Pinned: a garbage collection that moved the array would leave a copy of it behind.
    private readonly byte[] _bytes;
    private int _disposed;

    /// <summary>Creates a secret from a copy of its bytes. The caller clears what it copied from.</summary>
    /// <param name="utf8">The secret, which for a password is its text in UTF-8.</param>
    public RemoteSecret(ReadOnlySpan<byte> utf8)
        : this(utf8.Length)
    {
        utf8.CopyTo(_bytes);
    }

    private RemoteSecret(int length) => _bytes = GC.AllocateUninitializedArray<byte>(length, pinned: true);

    /// <summary>The number of bytes.</summary>
    public int Length => _bytes.Length;

    /// <summary>The bytes. <see cref="Dispose"/> clears them, also in a span that was taken before.</summary>
    /// <remarks>
    /// Where another thread may dispose the secret, whoever copies the bytes reads this property once more afterwards: it
    /// throws when they were cleared meanwhile.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The secret is disposed.</exception>
    public ReadOnlySpan<byte> Span
    {
        get
        {
            // A full fence, which a volatile read is not: the read after a copy must not see the state from before it.
            ObjectDisposedException.ThrowIf(Interlocked.CompareExchange(ref _disposed, 0, 0) != 0, this);
            return _bytes;
        }
    }

    /// <summary>
    /// Creates a secret from text, which it holds in UTF-8. It makes no other copy of the text, whose own place is the
    /// caller's to clear.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The secret, which the caller disposes.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="text"/> holds half of a surrogate pair, which UTF-8 cannot carry.
    /// </exception>
    public static RemoteSecret FromText(ReadOnlySpan<char> text)
    {
        int length;
        try
        {
            length = Strict.GetByteCount(text);
        }
        catch (EncoderFallbackException)
        {
            // Its message quotes a character of the secret, so it does not become the inner exception.
            throw new ArgumentException("The text holds half of a surrogate pair, which UTF-8 cannot carry.", nameof(text));
        }

        var secret = new RemoteSecret(length);
        Strict.GetBytes(text, secret._bytes);
        return secret;
    }

    /// <summary>Clears the buffer. Later calls do nothing.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            CryptographicOperations.ZeroMemory(_bytes);
        }
    }
}
