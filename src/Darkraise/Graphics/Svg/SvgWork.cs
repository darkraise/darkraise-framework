using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Graphics.Svg;

/// <summary>What one drawing of a document has cost so far, against its limits.</summary>
internal sealed class SvgWork(SvgLimits limits, CancellationToken cancellationToken) : IDisposable
{
    private const long StepsPerTokenCheck = 65_536;

    private int _elements;
    private int _text;
    private int _attributes;
    private readonly List<PixelBuffer> _kept = [];
    private long _pixels;
    private long _done;
    private long _nextCheck;

    internal SvgLimits Limits => limits;

    internal CancellationToken CancellationToken => cancellationToken;

    /// <summary>Counts an element of the file, a copy a <c>use</c> makes, or an object of the picture.</summary>
    internal void AddElement()
    {
        if (++_elements > limits.MaxElements)
            throw Spent($"The SVG document has more than {limits.MaxElements} elements with their copies.");
        Charge(16);
    }

    /// <summary>Counts an attribute that an element keeps until the drawing is done.</summary>
    internal void AddAttribute()
    {
        const int MaxAttributes = 1 << 22;
        if (++_attributes > MaxAttributes)
            throw Spent($"The SVG document's elements have more than {MaxAttributes} attributes with their copies.");
        Charge(8);
    }

    /// <summary>Refuses a document that would use up the stack; for a method that calls itself.</summary>
    internal static void CheckStack()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new ImageLimitExceededException("The SVG document nests its parts too deep for the thread's stack.");
    }

    /// <summary>Counts characters of the document's text, which are kept until the drawing is done.</summary>
    internal void AddText(int characters)
    {
        const int MaxText = 1 << 24;
        if (characters > MaxText - _text)
            throw Spent($"The SVG document has more than {MaxText} characters of text with their copies.");
        _text += characters;
        Charge(characters);
    }

    /// <summary>Whether a limit of the whole drawing was passed, and not only one of a picture in it.</summary>
    internal bool IsSpent { get; private set; }

    /// <summary>How many pixels the pictures in the document may still have.</summary>
    internal long PixelsLeft => Math.Max(1, limits.MaxImagePixels - _pixels);

    internal void AddPixels(long count)
    {
        _pixels += count;
        Charge(count);
    }

    /// <summary>How many pixels the pictures of the filters at work and the tiles kept for patterns have together.</summary>
    internal long FilterPixels
    {
        get;
        set
        {
            if (value > limits.MaxFilterPixels)
                throw Spent($"The filters of the SVG document work on more than {limits.MaxFilterPixels} pixels at once.");
            field = value;
        }
    }

    /// <summary>Keeps a picture until the drawing is done.</summary>
    internal void Keep(PixelBuffer pixels) => _kept.Add(pixels);

    public void Dispose() => _kept.ForEach(pixels => pixels.Dispose());

    /// <summary>Counts steps: a pixel of a layer, a value of a filter, a rule tried on an element.</summary>
    internal void Charge(long steps)
    {
        if (steps > limits.MaxWork - _done)
            throw Spent($"Drawing the SVG document takes more than {limits.MaxWork} steps.");
        _done += steps;
        if (_done < _nextCheck)
            return;
        cancellationToken.ThrowIfCancellationRequested();
        _nextCheck = _done + StepsPerTokenCheck;
    }

    private ImageLimitExceededException Spent(string message)
    {
        IsSpent = true;
        return new ImageLimitExceededException(message);
    }
}
