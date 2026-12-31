// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_streamcontentparser.cpp, cpdf_streamparser.cpp, cpdf_contentparser.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf.Fonts;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Content;

/// <summary>Follows the operators of a content stream to what it shows.</summary>
/// <remarks>
/// It takes what PDFium takes: operands that are missing are 0, operators that are unknown do nothing, and a page ends where
/// its streams do. Paths and pictures are left out when only texts are asked for.
/// </remarks>
internal sealed partial class ContentReader
{
    private const int MaxOperands = 16;
    private const int MaxForms = 40;
    private const int BytesPerState = 256;
    private const int BytesPerObject = 256;
    private const int BytesPerCode = 32;

    private readonly PageContent _page;
    private readonly PdfDictionary _resources;
    private readonly IByteSource _source;
    private readonly PdfReader _reader;
    private readonly PdfObject?[] _operands = new PdfObject?[MaxOperands];
    private readonly Stack<ContentState> _states = new();
    private readonly List<ContentObject> _objects = [];
    private int _operandCount;
    private ContentState _state;
    private ContentMark? _mark;

    private ContentReader(PageContent page, PdfDictionary resources, IByteSource source, PdfReader reader, ContentState state)
    {
        _page = page;
        _resources = resources;
        _source = source;
        _reader = reader;
        _state = state;
    }

    /// <summary>What a page shows, in the order it does.</summary>
    /// <param name="page">The page.</param>
    /// <param name="file">The page's file.</param>
    /// <param name="work">What reading it counts for.</param>
    /// <param name="draws">Whether more than the texts is wanted.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    internal static List<ContentObject> Read(
        PdfPage page,
        PdfFile file,
        PdfWork work,
        bool draws,
        CancellationToken cancellationToken
    )
    {
        var content = new PageContent(file, page.Resources, work, cancellationToken);
        byte[] bytes = page.Dictionary["Contents"] switch
        {
            PdfStream stream => content.Decode(stream),
            PdfArray streams => Join(streams, content),
            _ => [],
        };
        var state = new ContentState(Matrix3x2.Identity) { Drawing = draws ? DrawingState.Default : null };
        return Read(content, bytes, page.Resources, state)._objects;
    }

    private static byte[] Join(PdfArray streams, PageContent content)
    {
        using var all = new MemoryStream();
        for (int i = 0; i < streams.Count; i++)
        {
            if (streams[i] is PdfStream stream)
                all.Write(content.Decode(stream));
            content.Work.Charge(1);
            all.WriteByte((byte)' ');
        }

        return all.ToArray();
    }

    private static ContentReader Read(PageContent page, byte[] bytes, PdfDictionary resources, ContentState state)
    {
        IByteSource source = ByteSource.FromMemory(bytes);
        using var reader = new PdfReader(source, page.File, page.Work);
        var content = new ContentReader(page, resources, source, reader, state);
        content.Read();
        return content;
    }

    private void Read()
    {
        const int WordsBetweenChecks = 1024;
        for (int words = 0; ; words++)
        {
            if (words % WordsBetweenChecks == 0)
                _page.CancellationToken.ThrowIfCancellationRequested();
            switch (_reader.Next())
            {
                case PdfToken.End:
                    return;
                case PdfToken.Keyword
                    when _reader.IsKeyword("true"u8) || _reader.IsKeyword("false"u8) || _reader.IsKeyword("null"u8):
                    AddOperand();
                    break;
                case PdfToken.Keyword:
                    Do(_reader.Text);
                    Array.Clear(_operands);
                    _operandCount = 0;
                    break;
                case PdfToken.ArrayEnd or PdfToken.DictionaryEnd:
                    break;
                case PdfToken.Number:
                    AddOperand(_reader.CreateNumber());
                    break;
                default:
                    AddOperand();
                    break;
            }
        }
    }

    private void AddOperand()
    {
        _reader.Position = _reader.TokenStart;
        AddOperand(_reader.ReadObject(null));
    }

    // Only the last ones are kept.
    private void AddOperand(PdfObject? operand) => _operands[_operandCount++ % MaxOperands] = operand;

    // Counted from the last.
    private PdfObject? GetOperand(int index) =>
        index < Math.Min(_operandCount, MaxOperands) ? _operands[(_operandCount - 1 - index) % MaxOperands] : null;

    private float GetNumber(int index) => ToNumber(GetOperand(index));

    private static float ToNumber(PdfObject? value) => (float)((value as PdfNumber)?.Value ?? 0);

    private string GetName(int index) => (GetOperand(index) as PdfName)?.Value ?? "";

    private Matrix3x2 GetMatrix() => new(GetNumber(5), GetNumber(4), GetNumber(3), GetNumber(2), GetNumber(1), GetNumber(0));

    private void Do(ReadOnlySpan<byte> name)
    {
        switch (name)
        {
            case [(byte)'q']:
                _page.Work.Charge(BytesPerState);
                _states.Push(_state);
                break;
            case [(byte)'Q']:
                if (_states.TryPop(out ContentState kept))
                    _state = kept;
                break;
            case [(byte)'c', (byte)'m']:
                _state.Concatenate(GetMatrix());
                break;
            case [(byte)'w']:
                _state.Style = _state.Style with { LineWidth = GetNumber(0) };
                break;
            case [(byte)'g', (byte)'s']:
                if (Find("ExtGState", GetName(0)) is PdfDictionary settings)
                    Set(settings);
                break;
            case [(byte)'D', (byte)'o']:
                if (Find("XObject", GetName(0)) is PdfStream shown)
                    Show(shown);
                break;
            case [(byte)'B', (byte)'M', (byte)'C']:
                Mark(GetName(0), null);
                break;
            case [(byte)'B', (byte)'D', (byte)'C']:
                PdfDictionary? properties = GetOperand(0) switch
                {
                    PdfName property => Find("Properties", property.Value) as PdfDictionary,
                    PdfDictionary direct => direct,
                    _ => null,
                };
                if (properties is not null)
                    Mark(GetName(1), properties);
                break;
            case [(byte)'E', (byte)'M', (byte)'C']:
                _mark = _mark?.Around;
                break;
            case [(byte)'B', (byte)'I']:
                if (InlineImage.Read(_reader, _source, name => Find("ColorSpace", name)) is { } image)
                    ShowImage(image);
                break;
            default:
                DoText(name);
                if (_state.Drawing is not null && !DoPath(name))
                    DoColor(name);
                break;
        }
    }

    private void DoText(ReadOnlySpan<byte> name)
    {
        switch (name)
        {
            case [(byte)'B', (byte)'T']:
                _state.SetTextMatrix(Matrix3x2.Identity);
                break;
            case [(byte)'E', (byte)'T']:
                ClipToTexts();
                break;
            case [(byte)'T', (byte)'m']:
                _state.SetTextMatrix(GetMatrix());
                break;
            case [(byte)'T', (byte)'f']:
                SetFont(Find("Font", GetName(1)) as PdfDictionary, GetNumber(0));
                break;
            case [(byte)'T', (byte)'c']:
                _state.Style = _state.Style with { CharacterSpacing = GetNumber(0) };
                break;
            case [(byte)'T', (byte)'w']:
                _state.Style = _state.Style with { WordSpacing = GetNumber(0) };
                break;
            case [(byte)'T', (byte)'r']:
                if (GetNumber(0) is >= 0 and < 8 and float mode)
                    _state.Style = _state.Style with { Mode = (int)mode };
                break;
            case [(byte)'T', (byte)'z']:
                if (_operandCount == 1)
                    _state.SetHorizontalScale(GetNumber(0) / 100);
                break;
            case [(byte)'T', (byte)'L']:
                _state.Leading = GetNumber(0);
                break;
            case [(byte)'T', (byte)'s']:
                _state.Rise = GetNumber(0);
                break;
            case [(byte)'T', (byte)'d']:
                _state.MoveLine(new Vector2(GetNumber(1), GetNumber(0)));
                break;
            case [(byte)'T', (byte)'D']:
                _state.MoveLine(new Vector2(GetNumber(1), GetNumber(0)));
                _state.Leading = -GetNumber(0);
                break;
            case [(byte)'T', (byte)'*']:
                MoveToNextLine();
                break;
            case [(byte)'T', (byte)'j']:
                Show();
                break;
            case [(byte)'\'']:
                MoveToNextLine();
                Show();
                break;
            case [(byte)'"']:
                _state.Style = _state.Style with { WordSpacing = GetNumber(2), CharacterSpacing = GetNumber(1) };
                MoveToNextLine();
                Show();
                break;
            case [(byte)'T', (byte)'J']:
                if (GetOperand(0) is PdfArray parts)
                    Show(parts);
                break;
        }
    }

    // A resource of the stream, or of the page when the stream has none of its kind.
    private PdfObject Find(string kind, string name)
    {
        PdfDictionary? all = _resources.GetDictionary(kind) ?? _page.Resources.GetDictionary(kind);
        return all?[name] ?? PdfNull.Instance;
    }

    private void Mark(string name, PdfDictionary? properties)
    {
        _page.Work.Charge(BytesPerObject);
        _mark = new ContentMark(_mark, name, properties, _page.Work);
    }

    private void Set(PdfDictionary settings)
    {
        if (settings.GetArray("Font") is { } font)
            SetFont(font.GetDictionary(0), ToNumber(font[1]));
        if (settings["LW"] is PdfNumber width)
            _state.Style = _state.Style with { LineWidth = ToNumber(width) };
        _page.Work.Charge(BytesPerState);
        _state.Drawing = _state.Drawing?.With(settings, _state.Transform, _page.Work);
    }

    private void SetFont(PdfDictionary? dictionary, float size)
    {
        _state.Style = _state.Style with { Font = _page.GetFont(dictionary) ?? _state.Style.Font, Size = size };
    }

    private void Show(PdfStream shown)
    {
        string? kind = shown.Dictionary.GetName("Subtype");
        if (kind == "Form")
            ShowForm(shown);
        else if (kind == "Image")
            ShowImage(shown);
    }

    private void ShowForm(PdfStream form)
    {
        _page.CancellationToken.ThrowIfCancellationRequested();
        _page.Work.Charge(BytesPerObject);
        if (_page.Forms.Count > MaxForms || !_page.Forms.Add(form))
            return;
        Matrix3x2 matrix = PdfMatrix.Read(form.Dictionary.GetArray("Matrix")) ?? Matrix3x2.Identity;
        PdfDictionary resources = form.Dictionary.GetDictionary("Resources") ?? _resources;
        ContentState state = _state.ForForm(matrix);
        state.Drawing = _state.Drawing is { } drawing ? GetFormDrawing(form.Dictionary, drawing, matrix) : null;
        List<ContentObject> objects = Read(_page, _page.Decode(form), resources, state)._objects;
        _page.Forms.Remove(form);
        if (objects.Count > 0)
            _objects.Add(new FormObject(objects, _state.Transform, form.Dictionary, _mark, _state.Drawing));
    }

    private void MoveToNextLine() => _state.MoveLine(new Vector2(0, -_state.Leading));

    private void Show()
    {
        if (GetOperand(0) is PdfString { Bytes.Length: > 0 } text)
            Show([text], [0]);
    }

    private void Show(PdfArray parts)
    {
        var texts = new List<PdfString>();
        var kernings = new List<float>();
        float before = 0;
        foreach (PdfObject part in parts.Items)
        {
            if (part is PdfString text)
            {
                if (text.Bytes.Length == 0)
                    continue;
                texts.Add(text);
                kernings.Add(0);
            }
            else if (texts.Count == 0)
            {
                before += ToNumber(part);
            }
            else
            {
                kernings[^1] += ToNumber(part);
            }
        }

        if (_state.Style.Font is not { } font)
            return;
        bool isVertical = font.IsVertical && parts.Items.Any(part => part is PdfString);
        _state.Move(-before * _state.Style.Size / 1000, isVertical);
        if (texts.Count > 0)
            Show(texts, kernings);
    }

    // Each kerning comes off after its text.
    private void Show(List<PdfString> texts, List<float> kernings)
    {
        if (_state.Style.Font is not { } font)
            return;
        var codes = new List<uint>();
        var kerningOfCode = new List<float>();
        for (int i = 0; i < texts.Count; i++)
        {
            ReadOnlySpan<byte> bytes = texts[i].Bytes;
            _page.Work.Charge((long)bytes.Length * BytesPerCode);
            for (int at = 0; at < bytes.Length; )
            {
                codes.Add(font.ReadCode(bytes, ref at));
                kerningOfCode.Add(0);
            }

            if (i < texts.Count - 1)
                kerningOfCode[^1] = kernings[i];
        }

        _page.CancellationToken.ThrowIfCancellationRequested();
        _page.Work.Charge(BytesPerObject);
        var text = new TextObject(
            _state.Style,
            _state.GetShownMatrix(),
            _mark,
            [.. codes],
            [.. kerningOfCode],
            _state.Drawing,
            _state.Transform,
            _page.CancellationToken
        );
        if (_state.Drawing is not null && _state.Style.IsClip && _clipTexts.Count < MaxClipTexts)
            _clipTexts.Add(text);
        _objects.Add(text);
        _state.Move(text.Advance - (kernings[^1] * _state.Style.Size / 1000), font.IsVertical);
    }

    /// <summary>What the streams of one page share.</summary>
    private sealed class PageContent(PdfFile file, PdfDictionary resources, PdfWork work, CancellationToken cancellationToken)
    {
        // A page keeps its fonts, whatever becomes of the file's.
        private readonly Dictionary<PdfDictionary, PdfFont?> _fonts = [];

        internal PdfFile File => file;

        internal PdfDictionary Resources => resources;

        internal PdfWork Work => work;

        internal CancellationToken CancellationToken => cancellationToken;

        /// <summary>The forms that are being shown, each inside the one before.</summary>
        internal HashSet<PdfStream> Forms { get; } = [];

        internal byte[] Decode(PdfStream stream)
        {
            try
            {
                Filters.PdfStreamData data = stream.Decode(work, file.Limits.MaxStreamBytes, cancellationToken);
                return data.Picture is null ? data.Bytes.ToArray() : [];
            }
            catch (UnsupportedFormatException)
            {
                return [];
            }
        }

        internal PdfFont? GetFont(PdfDictionary? dictionary)
        {
            dictionary ??= FontCache.Default;
            if (!_fonts.TryGetValue(dictionary, out PdfFont? font))
                _fonts[dictionary] = font = file.Fonts.Get(dictionary, work, cancellationToken);
            return font;
        }
    }
}
