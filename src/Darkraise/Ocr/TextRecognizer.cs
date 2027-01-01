using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Ocr.Recognition;

namespace Darkraise.Ocr;

/// <summary>
/// Reads the text of pictures with the models of Tesseract 4 and 5, one for each language (<c>*.traineddata</c>). Several
/// threads may use one at the same time.
/// </summary>
public sealed class TextRecognizer
{
    private const long MaxModelBytes = 1L << 28;

    private readonly LineReader[] _models;

    private TextRecognizer(LineReader[] models) => _models = models;

    /// <summary>Reads the models of the languages that the pictures are in.</summary>
    /// <param name="paths">The files. Each line is read with every one, and the surest text counts.</param>
    /// <exception cref="FileFormatException">A file is damaged, or has no model that can be used.</exception>
    /// <exception cref="IOException">A file cannot be read.</exception>
    public static TextRecognizer Open(params IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Create([.. paths.Select(ReadModel)]);
    }

    /// <summary>Takes the models of the languages that the pictures are in.</summary>
    /// <param name="models">The content of the files. Each line is read with every one, and the surest text counts.</param>
    /// <exception cref="FileFormatException">A model is damaged, or cannot be used.</exception>
    public static TextRecognizer Create(params IReadOnlyList<ReadOnlyMemory<byte>> models)
    {
        ArgumentNullException.ThrowIfNull(models);
        if (models.Count == 0)
            throw new ArgumentException("At least one model is needed.", nameof(models));
        if (models.Any(model => model.Length > MaxModelBytes))
            throw new LimitExceededException("The model is larger than any OCR model is.");
        return new TextRecognizer([.. models.Select(model => new LineReader(model))]);
    }

    /// <summary>Finds the text of a picture.</summary>
    /// <param name="picture">The picture. Where it is transparent, it is taken as white.</param>
    /// <param name="options">What is known about it; null for the defaults.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="LimitExceededException">The picture is larger than the options allow, or has more than four million specks.</exception>
    /// <exception cref="UnsupportedFormatException">The pixels cannot be made grey.</exception>
    public RecognizedPage Read(
        PixelBuffer picture,
        TextRecognizerOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(picture);
        options ??= new TextRecognizerOptions();
        if (Math.BigMul(picture.Width, picture.Height) > options.MaxPixels)
            throw new LimitExceededException($"The picture has more than {options.MaxPixels} pixels.");
        return new PageReader(_models, options, cancellationToken).Read(picture);
    }

    private static ReadOnlyMemory<byte> ReadModel(string path)
    {
        if (new FileInfo(path).Length > MaxModelBytes)
            throw new LimitExceededException("The file is larger than any OCR model is.");
        return File.ReadAllBytes(path);
    }
}
