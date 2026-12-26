// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_streamcontentparser.cpp, cpdf_contentparser.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Pdf.Color;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Content;

/// <summary>What a form, a pattern's tile or a glyph shows.</summary>
/// <param name="Objects">In the order they are drawn.</param>
/// <param name="HasColor">Whether it says its own colours, which a glyph may leave to its text and a tile to its pattern.</param>
internal sealed record DrawnContent(IReadOnlyList<ContentObject> Objects, bool HasColor);

// Paths, colours, pictures and how they are drawn.
internal sealed partial class ContentReader
{
    private const int MaxClipTexts = 1024;
    private const int BytesPerPoint = 12;

    private readonly List<PathPoint> _path = [];
    private readonly List<TextObject> _clipTexts = [];
    private Vector2 _start;
    private Vector2 _current;
    private FillRule? _clipRule;
    private bool _hasColor = true;

    // PDFium counts the operands of the first step of a path only.
    private bool _isInPath;

    /// <summary>What a form shows that no content does, such as the tile of a pattern.</summary>
    /// <param name="form">The form.</param>
    /// <param name="page">The resources of the page, which a form without its own takes.</param>
    /// <param name="file">The form's file.</param>
    /// <param name="work">What reading it counts for.</param>
    /// <param name="state">How it begins to draw.</param>
    /// <param name="around">From the space the form lies in to the space of what shows it.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    internal static DrawnContent ReadForm(
        PdfStream form,
        PdfDictionary page,
        PdfFile file,
        PdfWork work,
        DrawingState state,
        in Matrix3x2 around,
        CancellationToken cancellationToken
    )
    {
        PdfDictionary resources = form.Dictionary.GetDictionary("Resources") ?? page;
        var content = new PageContent(file, page, work, cancellationToken);
        content.Forms.Add(form);
        Matrix3x2 matrix = (PdfMatrix.Read(form.Dictionary.GetArray("Matrix")) ?? Matrix3x2.Identity) * around;
        var begin = new ContentState(matrix) { Drawing = GetFormDrawing(form.Dictionary, state, matrix) };
        ContentReader reader = Read(content, content.Decode(form), resources, begin);
        return new DrawnContent(reader._objects, reader._hasColor);
    }

    // A form is seen inside its box. What is done to it as a whole is not done to its parts again.
    private static DrawingState GetFormDrawing(PdfDictionary form, DrawingState state, in Matrix3x2 matrix)
    {
        ContentClip? clip = null;
        if (form.GetArray("BBox") is { } box)
            clip = new ContentClip(null, ContentPath.Rectangle(ReadBox(box)).Transform(matrix), FillRule.NonZero);
        state = state with { Clip = clip, Blend = PaintBlend.Normal, SoftMask = null };
        return form.GetDictionary("Group")?.GetName("S") == "Transparency"
            ? state with
            {
                FillAlpha = 1,
                StrokeAlpha = 1,
            }
            : state;
    }

    internal static ContentBox ReadBox(PdfArray array)
    {
        float left = ToNumber(array[0]),
            bottom = ToNumber(array[1]),
            right = ToNumber(array[2]),
            top = ToNumber(array[3]);
        return new ContentBox(Math.Min(left, right), Math.Min(bottom, top), Math.Max(left, right), Math.Max(bottom, top));
    }

    private bool DoPath(ReadOnlySpan<byte> name)
    {
        bool wasInPath = _isInPath;
        _isInPath = false;
        switch (name)
        {
            case [(byte)'m']:
                if (wasInPath || _operandCount == 2)
                    AddPoint(GetPoint(0), PathStep.Move);
                _isInPath = true;
                return true;
            case [(byte)'l']:
                if (wasInPath || _operandCount == 2)
                    AddPoint(GetPoint(0), PathStep.Line);
                _isInPath = wasInPath;
                return true;
            case [(byte)'c']:
                AddCurve(GetPoint(4), GetPoint(2), GetPoint(0));
                _isInPath = wasInPath;
                return true;
            case [(byte)'v']:
                AddCurve(_current, GetPoint(2), GetPoint(0));
                _isInPath = wasInPath;
                return true;
            case [(byte)'y']:
                AddCurve(GetPoint(2), GetPoint(0), GetPoint(0));
                _isInPath = wasInPath;
                return true;
            case [(byte)'h']:
                ClosePath();
                _isInPath = wasInPath;
                return true;
            case [(byte)'r', (byte)'e']:
                AddRectangle(GetPoint(2), GetPoint(0));
                _isInPath = wasInPath;
                return true;
            case [(byte)'f'] or [(byte)'F']:
                ShowPath(FillRule.NonZero, false);
                return true;
            case [(byte)'f', (byte)'*']:
                ShowPath(FillRule.EvenOdd, false);
                return true;
            case [(byte)'S']:
                ShowPath(null, true);
                return true;
            case [(byte)'s']:
                ClosePath();
                ShowPath(null, true);
                return true;
            case [(byte)'B']:
                ShowPath(FillRule.NonZero, true);
                return true;
            case [(byte)'B', (byte)'*']:
                ShowPath(FillRule.EvenOdd, true);
                return true;
            case [(byte)'b']:
                ClosePath();
                ShowPath(FillRule.NonZero, true);
                return true;
            case [(byte)'b', (byte)'*']:
                ClosePath();
                ShowPath(FillRule.EvenOdd, true);
                return true;
            case [(byte)'n']:
                ShowPath(null, false);
                return true;
            case [(byte)'W']:
                _clipRule = FillRule.NonZero;
                return true;
            case [(byte)'W', (byte)'*']:
                _clipRule = FillRule.EvenOdd;
                return true;
            default:
                return false;
        }
    }

    private void DoColor(ReadOnlySpan<byte> name)
    {
        DrawingState state = _state.Drawing!;
        _page.Work.Charge(BytesPerState);
        switch (name)
        {
            case [(byte)'g']:
                _state.Drawing = state with { Fill = ContentColor.Create(DeviceColorSpace.Gray, GetNumbers(1)) };
                break;
            case [(byte)'G']:
                _state.Drawing = state with { Stroke = ContentColor.Create(DeviceColorSpace.Gray, GetNumbers(1)) };
                break;
            case [(byte)'r', (byte)'g'] when _operandCount == 3:
                _state.Drawing = state with { Fill = ContentColor.Create(DeviceColorSpace.Rgb, GetNumbers(3)) };
                break;
            case [(byte)'R', (byte)'G'] when _operandCount == 3:
                _state.Drawing = state with { Stroke = ContentColor.Create(DeviceColorSpace.Rgb, GetNumbers(3)) };
                break;
            case [(byte)'k'] when _operandCount == 4:
                _state.Drawing = state with { Fill = ContentColor.Create(DeviceColorSpace.Cmyk, GetNumbers(4)) };
                break;
            case [(byte)'K'] when _operandCount == 4:
                _state.Drawing = state with { Stroke = ContentColor.Create(DeviceColorSpace.Cmyk, GetNumbers(4)) };
                break;
            case [(byte)'c', (byte)'s']:
                _state.Drawing = state with { Fill = GetInitialColor() ?? state.Fill };
                break;
            case [(byte)'C', (byte)'S']:
                _state.Drawing = state with { Stroke = GetInitialColor() ?? state.Stroke };
                break;
            case [(byte)'s', (byte)'c']:
                _state.Drawing = state with { Fill = state.Fill.With(GetNumbers(Math.Min(_operandCount, 4))) };
                break;
            case [(byte)'S', (byte)'C']:
                _state.Drawing = state with { Stroke = state.Stroke.With(GetNumbers(Math.Min(_operandCount, 4))) };
                break;
            case [(byte)'s', (byte)'c', (byte)'n']:
                _state.Drawing = state with { Fill = GetColor(state.Fill) };
                break;
            case [(byte)'S', (byte)'C', (byte)'N']:
                _state.Drawing = state with { Stroke = GetColor(state.Stroke) };
                break;
            case [(byte)'J']:
                _state.Drawing = state with { Cap = DrawingState.ToCap((int)GetNumber(0)) };
                break;
            case [(byte)'j']:
                _state.Drawing = state with { Join = DrawingState.ToJoin((int)GetNumber(0)) };
                break;
            case [(byte)'M']:
                _state.Drawing = state with { MiterLimit = GetNumber(0) };
                break;
            case [(byte)'d']:
                if (GetOperand(1) is PdfArray dashes)
                    _state.Drawing = state with { Dashes = DrawingState.GetNumbers(dashes), DashStart = GetNumber(0) };
                break;
            case [(byte)'d', (byte)'1']:
                _hasColor = false;
                break;
            case [(byte)'s', (byte)'h']:
                if (Find("Shading", GetName(0)) is (PdfDictionary or PdfStream) and var shading)
                    Add(new ShadingObject(shading, _state.Transform, _mark, state));
                break;
        }
    }

    private float[] GetNumbers(int count)
    {
        float[] numbers = new float[count];
        for (int i = 0; i < count; i++)
            numbers[i] = GetNumber(count - 1 - i);
        return numbers;
    }

    private Vector2 GetPoint(int index) => new(GetNumber(index + 1), GetNumber(index));

    private ContentColor? GetInitialColor()
    {
        string name = GetName(0);
        PdfColorSpace? device = name.StartsWith("Device", StringComparison.Ordinal) ? DeviceColorSpace.Find(name) : null;
        PdfObject own =
            name == "Pattern" ? PdfNull.Instance
            : device is null ? Find("ColorSpace", name)
            : Find("ColorSpace", "Default" + name["Device".Length..]);
        PdfColorSpace? space =
            own is PdfNull
                ? device ?? (name == "Pattern" ? PatternColorSpace.Default : null)
                : _page.File.Colors.Find(own, null, _page.Work, _page.CancellationToken);
        if (space is null)
            return null;
        // What stands in for a device's space begins with the device's colour.
        return device is not null && space.Family != PdfColorFamily.Pattern && space.Components == device.Components
            ? ContentColor.GetInitial(device).In(space)
            : ContentColor.GetInitial(space);
    }

    private ContentColor GetColor(ContentColor before)
    {
        int count = Math.Min(_operandCount, MaxOperands);
        if (GetOperand(0) is not PdfName name)
            return count == 0 ? before : before.With(GetNumbers(count));
        if (Find("Pattern", name.Value) is not ((PdfDictionary or PdfStream) and var pattern))
            return before;
        float[] values = new float[count - 1];
        for (int i = 0; i < values.Length; i++)
            values[i] = GetNumber(count - 1 - i);
        return before.With(pattern, values, _state.Around);
    }

    private void AddPoint(Vector2 point, PathStep step)
    {
        if (step == PathStep.Move)
        {
            _start = _current = point;
            if (_path.Count > 0 && _path[^1] is { Step: PathStep.Move, Closes: false })
            {
                _path[^1] = new PathPoint(point, step);
                return;
            }
        }
        else
        {
            _current = point;
            if (_path.Count == 0)
                return;
        }

        _page.Work.Charge(BytesPerPoint);
        _path.Add(new PathPoint(point, step));
    }

    private void AddCurve(Vector2 first, Vector2 second, Vector2 end)
    {
        AddPoint(first, PathStep.Curve);
        AddPoint(second, PathStep.Curve);
        AddPoint(end, PathStep.Curve);
    }

    private void AddRectangle(Vector2 corner, Vector2 size)
    {
        AddPoint(corner, PathStep.Move);
        AddPoint(corner with { X = corner.X + size.X }, PathStep.Line);
        AddPoint(corner + size, PathStep.Line);
        AddPoint(corner with { Y = corner.Y + size.Y }, PathStep.Line);
        AddPoint(corner, PathStep.Line);
        _path[^1] = _path[^1] with { Closes = true };
    }

    private void ClosePath()
    {
        if (_path.Count == 0)
            return;
        if (_start != _current)
            AddPoint(_start, PathStep.Line);
        _path[^1] = _path[^1] with { Closes = true };
    }

    // Ends the path, which is drawn, clips what is drawn later, or both.
    private void ShowPath(FillRule? fill, bool strokes)
    {
        PathPoint[] points = [.. _path];
        FillRule? clip = _clipRule;
        _path.Clear();
        _clipRule = null;
        if (points.Length == 0)
            return;
        DrawingState state = _state.Drawing!;
        if (points.Length == 1)
        {
            if (clip is not null)
            {
                _state.Drawing = state with { Clip = ContentClip.Add(state.Clip, ContentPath.Rectangle(default), default) };
                return;
            }

            // A point has the shape of a pen that is round.
            if (!points[0].Closes || state.Cap != LineCap.Round)
                return;
            points = [points[0] with { Closes = false }, new PathPoint(points[0].Position, PathStep.Line, true)];
        }

        if (points[^1] is { Step: PathStep.Move, Closes: false })
            points = points[..^1];
        _page.Work.Charge(BytesPerObject + ((long)points.Length * BytesPerPoint));
        var path = new ContentPath(points);
        if (fill is not null || strokes)
            Add(new PathObject(path, _state.Transform, fill, strokes ? _state.Style.LineWidth : null, _mark, state));
        if (clip is { } rule)
            _state.Drawing = state with { Clip = ContentClip.Add(state.Clip, path.Transform(_state.Transform), rule) };
    }

    private void ShowImage(PdfStream image)
    {
        if (_state.Drawing is { } state)
            Add(new ImageObject(image, _state.Transform, _resources, _mark, state));
    }

    private void Add(ContentObject shown)
    {
        _page.CancellationToken.ThrowIfCancellationRequested();
        _page.Work.Charge(BytesPerObject);
        _objects.Add(shown);
    }

    private void ClipToTexts()
    {
        if (_clipTexts.Count == 0)
            return;
        if (_state is { Drawing: { } state, Style.IsClip: true })
        {
            _page.Work.Charge(BytesPerObject);
            _state.Drawing = state with { Clip = new ContentClip(state.Clip, [.. _clipTexts]) };
        }

        _clipTexts.Clear();
    }
}
