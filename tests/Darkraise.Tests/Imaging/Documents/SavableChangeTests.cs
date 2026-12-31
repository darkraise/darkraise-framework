using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Vector;
using Xunit;
using GradientPlacement = Darkraise.Imaging.Ops.Paint.GradientPlacement;
using GradientSpec = Darkraise.Imaging.Ops.Paint.GradientSpec;

namespace Darkraise.Imaging.Tests.Documents;

// A command refuses what a save would refuse, so that no edit leads to a document that cannot be saved.
public sealed class SavableChangeTests : IAsyncDisposable
{
    private static readonly SizeI Canvas = new(16, 16);

    private readonly EngineRuntime _engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _engine.DisposeAsync();
        File.Delete(_path);
    }

    private Task<Document> NewDocument() =>
        _engine.Documents.CreateAsync(Canvas, 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    private static LayerCommon Common(uint id, string name = "New", BlendMode blend = BlendMode.Normal) =>
        new(new LayerId(id), name, true, 1f, 1f, blend, LayerLocks.None, false, null, LayerEffectStack.Empty, 0);

    private static FillLayer Fill(uint id, string name = "New", BlendMode blend = BlendMode.Normal) =>
        new(Common(id, name, blend), new FillContent.SolidFill(default));

    private static ShapeLayer Shape(uint id, ShapeGeometry geometry, ShapeStroke? stroke = null) =>
        new(Common(id), new ShapeContent(geometry, null, stroke, Matrix3x2D.Identity));

    private static ShapeStroke GradientStroke(int stops, double width = 1)
    {
        var spec = new GradientSpec(
            [.. Enumerable.Range(0, stops).Select(i => new ColorStop(i / (float)stops, default, 0.5f))],
            [new AlphaStop(0, 1, 0.5f)]
        );
        return new ShapeStroke(new GradientPaint(spec, new GradientPlacement()), width, StrokeAlignment.Center, [], 0);
    }

    private static TextContent Words(string text, ImmutableArray<StyleRun> runs) =>
        new()
        {
            Kind = TextKind.Point,
            Text = text,
            Style = new TextStyle { FontFamily = "Segoe UI", SizePt = 12 },
            Runs = runs,
        };

    private static AddLayerCommand Add(LayerNode layer) => new(layer, LayerInsertion.AboveTop);

    private static GroupLayer Nested(int groups, LayerNode inner)
    {
        for (int i = 0; i < groups; i++)
            inner = new GroupLayer(Common((uint)(100 + i)), [inner]);
        return (GroupLayer)inner;
    }

    private static readonly RectangleGeometry Square = new(new RectD(0, 0, 4, 4), 0);

    private static readonly Dictionary<string, (DocumentCommand Command, string Reason)> Refused = new()
    {
        ["an id in use"] = (Add(Fill(1)), "id 1"),
        ["an id twice in a group"] = (Add(new GroupLayer(Common(50), [Fill(51), Fill(51)])), "id 51"),
        ["the root's id"] = (Add(Fill(0)), "id 0"),
        ["an adjustment out of range"] = (
            Add(new AdjustmentLayer(Common(50), AdjustmentKind.BrightnessContrast, new BrightnessContrastParameters(500, 0))),
            "brightness"
        ),
        ["a long name"] = (new RenameLayerCommand(new LayerId(1), new string('n', 513)), "513"),
        ["a long name as a property"] = (
            new SetLayerPropertiesCommand(new LayerId(1), new LayerPropertyChanges(Name: new string('n', 513))),
            "513"
        ),
        ["a long name of a new layer"] = (new AddEmptyLayerCommand(new string('n', 513)), "513"),
        ["a long name in a new group"] = (Add(new GroupLayer(Common(50), [Fill(51, new string('n', 513))])), "513"),
        ["an unknown blend mode"] = (
            new SetLayerPropertiesCommand(new LayerId(1), new LayerPropertyChanges(BlendMode: (BlendMode)99)),
            "99"
        ),
        ["an unknown blend mode of a new layer"] = (Add(Fill(50, blend: (BlendMode)99)), "99"),
        ["a guide nowhere"] = (new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Vertical, double.NaN)), "Guide 1"),
        ["a guide of no orientation"] = (new AddGuideCommand(new Guide(new GuideId(1), (GuideOrientation)7, 1)), "7"),
        ["a picture placed nowhere"] = (
            Add(new PlacedLayer(Common(50), new PlacedContent { Transform = new Matrix3x2D(double.NaN, 0, 0, 1, 0, 0) })),
            "transform"
        ),
        ["a picture over the largest side"] = (
            Add(
                new RasterLayer(
                    Common(50),
                    TileSurface.CreateUniform(new SizeI(DocumentLimits.MaxAxisPixels + 1, 1), TileFormat.Bgra8, 0),
                    default
                )
            ),
            "32769"
        ),
        ["a shape of no size"] = (Add(Shape(50, new EllipseGeometry(new RectD(0, 0, double.NaN, 1)))), ""),
        ["a stroke of a negative width"] = (Add(Shape(50, Square, GradientStroke(2, width: -1))), "width -1"),
        ["a stroke of many stops"] = (Add(Shape(50, Square, GradientStroke(FormatCaps.GradientStops + 1))), "stops"),
        ["a long text"] = (Add(new TextLayer(Common(50), Words(new string('t', (int)FormatCaps.TextContentBytes), []))), "cap"),
        ["groups nested too deep"] = (Add(Nested(DocumentLimits.MaxGroupDepth + 1, Fill(50))), "limit of 30"),
    };

    public static TheoryData<string> RefusedNames => [.. Refused.Keys];

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public async Task WhatASaveRefuses_IsRefusedByTheCommand(string name)
    {
        (DocumentCommand command, string reason) = Refused[name];
        Document document = await NewDocument();
        DocumentRevision before = document.CurrentRevision;
        Assert.Equal(1u, Assert.Single(before.Root.Children).Id.Value);

        CommandResult result = await document.ExecuteAsync(command, null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(DocumentLimitException), result.Failure!.Code);
        Assert.Contains(reason, result.Failure.Message, StringComparison.Ordinal);
        Assert.Same(before, document.CurrentRevision);
        await _engine.Documents.SaveAsync(document, _path, ct: Ct);
    }

    [Fact]
    public async Task AGuide_IsNotMovedNowhere()
    {
        Document document = await NewDocument();
        var guide = new Guide(new GuideId(1), GuideOrientation.Vertical, 3);
        await Run(document, new AddGuideCommand(guide));

        CommandResult result = await document.ExecuteAsync(new MoveGuideCommand(guide.Id, double.PositiveInfinity), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(guide, Assert.Single(document.CurrentRevision.Guides));
    }

    [Theory]
    [InlineData(508, false)]
    [InlineData(512, false)]
    [InlineData(508, true)]
    public async Task ACopyOfALayerWithALongName_CanBeSaved(int length, bool endsInAPair)
    {
        Document document = await NewDocument();
        string name = endsInAPair ? new string('n', 506) + "\U0001F600" : new string('n', length);
        await Run(document, new RenameLayerCommand(new LayerId(1), name));

        await Run(document, new DuplicateLayersCommand([new LayerId(1)]));
        await Run(document, new DuplicateAndMoveCommand([new LayerId(1)], new PointI(1, 1)));

        string expected = new string('n', endsInAPair ? 506 : 507) + " copy";
        Assert.Equal([name, expected, expected], document.CurrentRevision.Root.Children.Select(layer => layer.Name));
        await AssertOpensAgain(document);
    }

    // The deepest place of the richest layer.
    [Fact]
    public async Task ADocumentWithAsManyNestedGroupsAsAllowed_OpensAgain()
    {
        Document document = await NewDocument();
        await Run(document, Add(Shape(50, Square, GradientStroke(2))));
        for (int i = 0; i < DocumentLimits.MaxGroupDepth; i++)
            await Run(document, new GroupLayersCommand([new LayerId(50)]));

        CommandResult grouped = await document.ExecuteAsync(new GroupLayersCommand([new LayerId(50)]), null, Ct);

        Assert.Equal(nameof(DocumentLimitException), grouped.Failure?.Code);
        await AssertOpensAgain(document);
    }

    [Fact]
    public async Task AGroup_IsNotMovedTooDeep()
    {
        Document document = await NewDocument();
        await Run(document, Add(Nested(DocumentLimits.MaxGroupDepth, Fill(50))));
        await Run(document, Add(new GroupLayer(Common(60), [Fill(61)])));
        var inside = new LayerInsertion(new LayerId(50), InsertRelation.Above);

        CommandResult moved = await document.ExecuteAsync(new ReorderLayersCommand([new LayerId(60)], inside), null, Ct);
        Assert.Equal(nameof(DocumentLimitException), moved.Failure?.Code);

        await Run(document, new ReorderLayersCommand([new LayerId(61)], inside));
        await AssertOpensAgain(document);
    }

    // A caller may choose the id that the document would give next.
    [Fact]
    public async Task ANewLayer_GetsAnIdThatIsFree()
    {
        Document document = await NewDocument();
        await Run(document, Add(Fill(2)));
        await Run(document, Add(Fill(3)));

        await Run(document, new AddEmptyLayerCommand("Empty"));

        Assert.Equal([1u, 2u, 3u, 4u], document.CurrentRevision.Root.Children.Select(layer => layer.Id.Value));
    }

    [Fact]
    public async Task UnknownLayersOfTheFile_CountToo()
    {
        const int Unknown = DocumentLimits.MaxLayers - 3;
        var kept = new DfpUnknownNodeSidecar
        {
            Entries =
            [
                .. Enumerable
                    .Range(0, Unknown)
                    .Select(i => new DfpUnknownNodeEntry(0, i, new DfpUnknownDto { Id = (uint)(5000 + i) })),
            ],
        };
        Document document = await _engine.Documents.AdoptAsync(
            DocumentRevision.CreateInitial(
                new RevisionId(0),
                Canvas,
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                GroupLayer.NewRoot(Canvas).WithChildren([Fill(1)])
            ),
            kept
        );
        await Run(document, new AddEmptyLayerCommand("Last"));

        CommandResult result = await document.ExecuteAsync(new AddEmptyLayerCommand("One more"), null, Ct);

        Assert.Equal(nameof(DocumentLimitException), result.Failure?.Code);
        await _engine.Documents.SaveAsync(document, _path, ct: Ct);
    }

    // Other formats allow more; what they bring stays, and can be edited.
    [Fact]
    public async Task ADocumentThatIsTooDeepAlready_CanBeEdited()
    {
        Document document = await _engine.Documents.AdoptAsync(
            DocumentRevision.CreateInitial(
                new RevisionId(0),
                Canvas,
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                GroupLayer.NewRoot(Canvas).WithChildren([Nested(DocumentLimits.MaxGroupDepth + 1, Fill(50))])
            ),
            null
        );
        await Run(document, new RenameLayerCommand(new LayerId(50), "Renamed"));

        var refused = await Assert.ThrowsAsync<SaveRefusedException>(async () =>
            await _engine.Documents.SaveAsync(document, _path, ct: Ct)
        );
        Assert.Contains("limit of 30", refused.Message, StringComparison.Ordinal);

        await Run(document, new UngroupCommand(new LayerId(100)));
        await _engine.Documents.SaveAsync(document, _path, ct: Ct);
    }

    private static async Task Run(Document document, DocumentCommand command)
    {
        CommandResult result = await document.ExecuteAsync(command, null, Ct);
        Assert.True(result.Succeeded, result.Failure?.Message);
    }

    private async Task AssertOpensAgain(Document document)
    {
        await _engine.Documents.SaveAsync(document, _path, ct: Ct);
        Document opened = (await _engine.Documents.OpenAsync(_path, ct: Ct)).Document;
        Assert.Equal(document.CurrentRevision.NodeCount, opened.CurrentRevision.NodeCount);
    }
}
