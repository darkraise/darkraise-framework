using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Remote.Sample;

/// <summary>
/// The line that a person is typing, as bytes that are erased when it is disposed. Each change returns what the terminal has to
/// show for it, for the caller to show or, with a password, not to.
/// </summary>
internal sealed class TypedLine : IDisposable
{
    // No server takes a longer password. What is typed beyond is not taken, and the terminal rings.
    private const int Most = 1024;

    private const string TakeBack = "\b \b";

    // Pinned, so that the garbage collector leaves no copy behind.
    private readonly byte[] _bytes = GC.AllocateArray<byte>(Most, pinned: true);
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();

    public int Length { get; private set; }

    public string Add(byte key)
    {
        // Another control character, such as the start of an arrow key.
        if (key < 0x20)
        {
            return "";
        }

        if (Length == Most)
        {
            return "\a";
        }

        _bytes[Length++] = key;
        char[] shown = new char[2];
        return new string(shown, 0, _decoder.GetChars(_bytes, Length - 1, 1, shown, 0));
    }

    /// <summary>Takes back the last character, whose first byte is the last one that does not go on with another.</summary>
    public string Erase()
    {
        if (Length == 0)
        {
            return "";
        }

        do
        {
            Length--;
        } while (Length > 0 && (_bytes[Length] & 0xC0) == 0x80);
        return TakeBack;
    }

    public string Clear()
    {
        var shown = new StringBuilder();
        while (Length > 0)
        {
            shown.Append(Erase());
        }

        return shown.ToString();
    }

    public RemoteSecret ToSecret() => new(_bytes.AsSpan(0, Length));

    public void Dispose() => CryptographicOperations.ZeroMemory(_bytes);
}
