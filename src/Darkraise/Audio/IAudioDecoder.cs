using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio;

/// <summary>Decodes one audio format. A decoder is stateless and safe to call from several threads at once.</summary>
public interface IAudioDecoder
{
    /// <summary>The format the decoder reads.</summary>
    AudioFormatInfo Format { get; }

    /// <summary>Whether the decoder takes a file that starts with <paramref name="header"/> and has <paramref name="extension"/>.</summary>
    /// <param name="header">The file's first bytes, up to 16.</param>
    /// <param name="extension">The file's extension with its dot, such as <c>.wav</c>, or null.</param>
    /// <returns>True when the decoder recognises the file.</returns>
    bool CanDecode(ReadOnlySpan<byte> header, string? extension);

    /// <summary>
    /// Reads the file's headers and opens a stream of its samples. The stream reads <paramref name="source"/> until it
    /// is disposed and does not dispose it.
    /// </summary>
    /// <param name="source">The file's bytes.</param>
    /// <param name="options">The limits the decode enforces.</param>
    /// <param name="cancellationToken">Stops the open.</param>
    /// <returns>The stream, at frame 0.</returns>
    /// <exception cref="FileFormatException">The file is malformed, passes a limit or needs what the decoder lacks.</exception>
    /// <exception cref="OperationCanceledException">The open was cancelled.</exception>
    AudioStream Open(IByteSource source, AudioDecodeOptions options, CancellationToken cancellationToken = default);
}

/// <summary>An audio format.</summary>
/// <param name="Id">A short id, such as <c>wav</c>.</param>
/// <param name="Name">A display name.</param>
/// <param name="Extensions">The file extensions, with their dots.</param>
public sealed record AudioFormatInfo(string Id, string Name, IReadOnlyList<string> Extensions);
