using System.Globalization;
using System.Text;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;

namespace Darkraise.Web;

/// <summary>
/// The outlines of an inline svg's text as path data, and the advances of its letters, kept for the next paint: an inline
/// svg is written again at each. All are let go together past a number of characters.
/// </summary>
internal sealed class SvgTextOutlines(ITextMeasurer measurer)
{
    private const int MostHeld = 4 * 1024 * 1024;

    private readonly Dictionary<(FontHandle Font, string Text, TextSpacing Spacing), float[]> _advances = [];
    private readonly Dictionary<Run, string?> _paths = [];
    private int _held;
    private int _version;

    // What an entry takes beside its characters: a page can move single spaces to new places without end.
    private const int CharactersPerEntry = 64;

    /// <summary>A run of letters in one font, where its baseline starts and how far its outlines are scaled.</summary>
    internal readonly record struct Run(FontHandle Font, string Text, TextSpacing Spacing, float X, float Y, float Scale);

    internal int Count => _paths.Count + _advances.Count;

    internal ITextMeasurer Measurer { get; } = measurer;

    internal float[] Advances(FontHandle font, string text, TextSpacing spacing)
    {
        Renew();
        if (_advances.TryGetValue((font, text, spacing), out float[]? known))
            return known;
        float[] carets = new float[text.Length + 1];
        Measurer.MeasureRun(font, text, carets, out _);
        float[] advances = new float[text.Length];
        bool[]? kept = spacing.KeptTogether(text);
        int next = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (i == next)
                next += Characters.LengthAt(text, i);
            advances[i] = carets[i + 1] - carets[i] + spacing.After(text[i], takesLetter: i + 1 == next && kept?[i] is not true);
        }
        Hold(3 * text.Length);
        return _advances[(font, text, spacing)] = advances;
    }

    /// <summary>
    /// The path data of a run, cut where it passes the most characters it may have; null when the measurer gives no outlines.
    /// </summary>
    internal string? PathOf(Run run, int most)
    {
        Renew();
        if (_paths.TryGetValue(run, out string? known))
            return known;
        var path = new PathWriter(run, most);
        string? data = Measurer.TryWriteOutline(run.Font, run.Text, Advances(run.Font, run.Text, run.Spacing), path)
            ? path.ToString()
            : null;
        if (data?.Length > Math.Min(most, MostHeld))
            return data;
        Hold(run.Text.Length + (data?.Length ?? 0));
        return _paths[run] = data;
    }

    private void Hold(int characters)
    {
        characters += CharactersPerEntry;
        if (_held + characters > MostHeld)
            Clear();
        _held += characters;
    }

    // A font of the page that came or went is behind the handle it had.
    private void Renew()
    {
        if (Measurer is not IPageTextMeasurer fonts || fonts.Version == _version)
            return;
        _version = fonts.Version;
        Clear();
    }

    private void Clear()
    {
        _advances.Clear();
        _paths.Clear();
        _held = 0;
    }

    private sealed class PathWriter(Run run, int most) : IGlyphOutlineSink
    {
        private readonly StringBuilder _data = new();

        public void MoveTo(float x, float y) => Add('M', [x, y]);

        public void LineTo(float x, float y) => Add('L', [x, y]);

        public void QuadraticTo(float controlX, float controlY, float x, float y) => Add('Q', [controlX, controlY, x, y]);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            Add('C', [control1X, control1Y, control2X, control2Y, x, y]);

        public void Close()
        {
            if (_data.Length <= most)
                _data.Append('Z');
        }

        public override string ToString() => _data.ToString();

        private void Add(char command, ReadOnlySpan<float> points)
        {
            if (_data.Length > most)
                return;
            _data.Append(command);
            for (int i = 0; i < points.Length; i++)
            {
                float at = points[i] * run.Scale + (i % 2 == 0 ? run.X : run.Y);
                if (i > 0)
                    _data.Append(' ');
                // A drawing of a few units is shown many times larger.
                _data.Append(CultureInfo.InvariantCulture, $"{(float.IsFinite(at) ? at : 0):0.#####}");
            }
        }
    }
}
