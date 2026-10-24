using System.Text;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>
/// Records what a tool controller asks of the text port, so a controller test can assert the gesture
/// rather than the engine — which descriptor a click chose, whether a tool switch committed or
/// cancelled, whether a style write went to the layer or the selection.
/// </summary>
public sealed class FakeDocumentTextPort : IDocumentTextPort
{
    public List<FakeTextEditHandle> Handles { get; } = [];
    public FakeTextEditHandle? LastHandle => Handles.Count == 0 ? null : Handles[^1];

    public PointD? LastPointAnchor { get; private set; }
    public RectD? LastParagraphBox { get; private set; }
    public LayerId? LastReEnteredLayer { get; private set; }
    public PointD? LastHitPoint { get; private set; }
    public TextStyle? LastStyle { get; private set; }

    /// <summary>When set, <see cref="BeginExistingLayer"/> refuses with this reason instead of starting.</summary>
    public string? RefuseReEntryWith { get; set; }

    /// <summary>When set, <see cref="BeginPointText"/> and <see cref="BeginParagraphText"/> throw
    /// <see cref="TextBackendUnavailableException"/> with this message, as an engine without a text backend does.</summary>
    public string? RefuseNewWith { get; set; }

    public ITextEditHandle BeginPointText(PointD anchor, TextStyle style)
    {
        if (RefuseNewWith is { } refusal)
            throw new TextBackendUnavailableException(refusal);
        LastPointAnchor = anchor;
        LastStyle = style;
        return Track();
    }

    public ITextEditHandle BeginParagraphText(RectD box, TextStyle style)
    {
        if (RefuseNewWith is { } refusal)
            throw new TextBackendUnavailableException(refusal);
        LastParagraphBox = box;
        LastStyle = style;
        NextKind = TextKind.Paragraph;
        return Track();
    }

    public TextEditStart BeginExistingLayer(LayerId layer, PointD? hitPoint = null)
    {
        LastReEnteredLayer = layer;
        LastHitPoint = hitPoint;
        return RefuseReEntryWith is { } reason ? TextEditStart.Refused(reason) : TextEditStart.Started(Track());
    }

    /// <summary>What the NEXT handle reports as its kind. Re-entry is the case that matters: the
    /// controller cannot know a re-entered layer's kind from the gesture.</summary>
    public TextKind NextKind { get; set; } = TextKind.Point;

    /// <summary>What the NEXT handle reports as its style. Null means "whatever it was opened with".</summary>
    public TextStyle? NextStyle { get; set; }

    private FakeTextEditHandle Track()
    {
        var handle = new FakeTextEditHandle { Kind = NextKind };
        if (NextStyle is { } style)
            handle.Style = style;
        else if (LastStyle is { } opened)
            handle.Style = opened;
        Handles.Add(handle);
        return handle;
    }
}

public sealed class FakeTextEditHandle : ITextEditHandle
{
    private readonly StringBuilder _inserted = new();

    public string Inserted => _inserted.ToString();
    public int Commits { get; private set; }
    public int Cancels { get; private set; }
    public int Disposals { get; private set; }
    public List<(CaretMove Move, bool Extend)> CaretMoves { get; } = [];
    public List<(PointD Point, bool Extend)> CaretPoints { get; } = [];
    public List<TextStyle> LayerStyles { get; } = [];
    public List<RunStyleOverrides> RunStyles { get; } = [];
    public List<SizeD> BoxSizes { get; } = [];
    public int Backspaces { get; private set; }
    public int Deletes { get; private set; }
    public int SelectAlls { get; private set; }

    /// <summary>What <see cref="HasInk"/> answers. Defaults to following what was inserted.</summary>
    public bool? HasInkOverride { get; set; }

    public bool HasInk => HasInkOverride ?? _inserted.Length > 0;

    /// <summary>What <see cref="Kind"/> answers; the port sets it as it hands the handle out.</summary>
    public TextKind Kind { get; set; } = TextKind.Point;

    /// <summary>What <see cref="Style"/> answers — the styling a re-entered layer already carries.</summary>
    public TextStyle Style { get; set; } =
        new()
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(400),
            Style = FontStyle.Normal,
            SizePt = 24,
            Color = new ColorRgba(0, 0, 0, 255),
            Alignment = TextAlignment.Left,
        };

    public event Action<TextEditGeometry>? GeometryChanged;

    /// <summary>Drives the overlay's subscription the way a real session's layout pass would.</summary>
    public void RaiseGeometry(TextEditGeometry geometry) => GeometryChanged?.Invoke(geometry);

    public void InsertText(string text) => _inserted.Append(text);

    public void DeleteBackward()
    {
        Backspaces++;
        if (_inserted.Length > 0)
            _inserted.Length--;
    }

    public void DeleteForward() => Deletes++;

    public void MoveCaret(CaretMove move, bool extend) => CaretMoves.Add((move, extend));

    public void SetCaretFromPoint(PointD point, bool extend) => CaretPoints.Add((point, extend));

    /// <summary>What <see cref="SelectedText"/> answers; Select All sets it to everything inserted.</summary>
    public string SelectedText { get; set; } = string.Empty;

    public void SelectAll()
    {
        SelectAlls++;
        SelectedText = Inserted;
    }

    public void SetLayerStyle(TextStyle style) => LayerStyles.Add(style);

    public void SetSelectionRunStyle(RunStyleOverrides styleOverrides) => RunStyles.Add(styleOverrides);

    public void SetBoxSize(SizeD size) => BoxSizes.Add(size);

    /// <summary>When set, <see cref="CommitAsync"/> answers a refusal carrying this message.</summary>
    public string? CommitRefusal { get; set; }

    public Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        Commits++;
        return Task.FromResult(
            CommitRefusal is { } reason ? CommandResult.Fail(new CommandFailure("refused", reason)) : CommandResult.Ok()
        );
    }

    public void Cancel() => Cancels++;

    public void Dispose() => Disposals++;
}
