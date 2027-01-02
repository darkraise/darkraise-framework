using System.Globalization;

namespace Darkraise.Inference.Files;

/// <summary>
/// The name of a GGUF model, which lies in one file or in parts such as <c>model-00002-of-00003.gguf</c>. All parts of a model
/// have the same one.
/// </summary>
/// <param name="Stem">The path without the number of the part and the extension.</param>
/// <param name="Extension">The extension with its dot.</param>
/// <param name="Parts">The number of parts, or 0 when the name says none.</param>
internal readonly record struct GgufName(string Stem, string Extension, int Parts)
{
    private const int NumberLength = 5;
    private const string Before = "-";
    private const string Between = "-of-";

    internal static bool IsGguf(string path) => Path.GetExtension(path).Equals(".gguf", StringComparison.OrdinalIgnoreCase);

    internal static GgufName Parse(string path)
    {
        string extension = Path.GetExtension(path),
            stem = path[..^extension.Length];
        int length = Before.Length + NumberLength + Between.Length + NumberLength;
        if (Path.GetFileName(stem.AsSpan()).Length > length)
        {
            ReadOnlySpan<char> tail = stem.AsSpan(stem.Length - length);
            if (
                tail.StartsWith(Before, StringComparison.Ordinal)
                && tail[(Before.Length + NumberLength)..].StartsWith(Between, StringComparison.Ordinal)
                && TryRead(tail.Slice(Before.Length, NumberLength), out int part)
                && TryRead(tail[^NumberLength..], out int parts)
                && part >= 1
                && part <= parts
            )
                return new GgufName(stem[..^length], extension, parts);
        }

        return new GgufName(stem, extension, 0);
    }

    /// <summary>The name of the model, without a folder.</summary>
    internal string Model => Path.GetFileName(Stem);

    /// <summary>The paths of all files of the model, in their order.</summary>
    internal IEnumerable<string> Files
    {
        get
        {
            GgufName name = this;
            return Parts == 0
                ? [Stem + Extension]
                : Enumerable
                    .Range(1, Parts)
                    .Select(part =>
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"{name.Stem}{Before}{part:00000}{Between}{name.Parts:00000}{name.Extension}"
                        )
                    );
        }
    }

    private static bool TryRead(ReadOnlySpan<char> digits, out int number) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out number);
}
