using System.Collections.Immutable;
using System.Text.Json;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Primitives;
using Xunit;
using BlendMode = Darkraise.Imaging.Documents.BlendMode;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class ManifestJsonTests
{
    [Fact]
    public void Manifest_RoundTrips_ThroughSourceGenContext()
    {
        var m = new DfpManifest
        {
            Canvas = new DfpCanvas(1024, 768, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
                Children =
                [
                    new DfpRasterDto
                    {
                        Id = 1,
                        Name = "Layer 1",
                        SurfaceId = 0,
                    },
                ],
            },
            TileMap = new DfpTileMap([
                new DfpTileEntry(0, 0, 0, "Deflate", 0, 0, 128, 0xDEADBEEF, 0),
            ]),
        };
        string json = JsonSerializer.Serialize(m, DfpJsonContext.Default.DfpManifest);
        var back = JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpManifest)!;
        Assert.Equal(1, back.Version);
        Assert.Equal(1, back.MinReader);
        var group = Assert.IsType<DfpGroupDto>(back.Root);
        var raster = Assert.IsType<DfpRasterDto>(group.Children[0]);
        Assert.Equal(1u, raster.Id);
        Assert.Equal("Layer 1", raster.Name);
        Assert.Equal(0xDEADBEEFu, back.TileMap.Entries[0].Crc32);
    }

    [Fact]
    public void UnknownFields_And_UnknownNode_AreRetainedForForwardCompat()
    {
        // A future writer added a "quantumBlur" node kind and a top-level "future" field.
        string json = """
            {"version":2,"minReader":1,"canvas":{"width":8,"height":8,"ppi":72,"colorDepth":"Bpc8",
              "colorType":"Rgb","pixelDepth":"U8","profileRef":"sRGB"},"future":{"x":1},
              "root":{"kind":"group","id":0,"children":[{"kind":"quantumBlur","id":9,"strength":3}]},
              "tileMap":{"entries":[]}}
            """;
        var m = JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpManifest)!;
        Assert.Equal(2, m.Version);
        Assert.True(m.Unknown!.ContainsKey("future")); // top-level unknown preserved
        var unknown = Assert.IsType<DfpUnknownDto>(((DfpGroupDto)m.Root).Children[0]);
        Assert.Equal(9u, unknown.Id); // unknown node retained as raw JSON

        // Re-serialize: both the top-level unknown field and the unknown node survive round-trip.
        string reserialized = JsonSerializer.Serialize(m, DfpJsonContext.Default.DfpManifest);
        var again = JsonSerializer.Deserialize(reserialized, DfpJsonContext.Default.DfpManifest)!;
        Assert.True(again.Unknown!.ContainsKey("future"));
        var unknownAgain = Assert.IsType<DfpUnknownDto>(((DfpGroupDto)again.Root).Children[0]);
        Assert.Equal(9u, unknownAgain.Id);
        using var doc = JsonDocument.Parse(reserialized);
        var childEl = doc.RootElement.GetProperty("root").GetProperty("children")[0];
        Assert.Equal("quantumBlur", childEl.GetProperty("kind").GetString());
        Assert.Equal(3, childEl.GetProperty("strength").GetInt32());
    }

    [Theory]
    [InlineData("raster")]
    [InlineData("group")]
    [InlineData("adjustment")]
    [InlineData("liveFilter")]
    [InlineData("fill")]
    [InlineData("text")]
    [InlineData("shape")]
    [InlineData("placed")]
    [InlineData("linked")]
    public void EveryNodeKind_RoundTrips_PreservingRuntimeType(string kind)
    {
        DfpNodeDto node = kind switch
        {
            "raster" => new DfpRasterDto
            {
                Id = 1,
                SurfaceId = 7,
                OffsetX = 3,
                OffsetY = 4,
            },
            "group" => new DfpGroupDto
            {
                Id = 2,
                Children = [new DfpRasterDto { Id = 20, SurfaceId = 1 }],
            },
            "adjustment" => new DfpAdjustmentDto { Id = 3, AdjustmentKind = "Curves" },
            "liveFilter" => new DfpLiveFilterDto { Id = 4, FilterKind = "GaussianBlur" },
            "fill" => new DfpFillDto { Id = 5 },
            "text" => new DfpTextDto { Id = 6 },
            "shape" => new DfpShapeDto { Id = 7 },
            "placed" => new DfpPlacedDto
            {
                Id = 8,
                SourceSurfaceId = 2,
                Transform = new Matrix3x2D(1, 0, 0, 1, 10, 20),
            },
            "linked" => new DfpLinkedDto
            {
                Id = 9,
                SourceSurfaceId = 2,
                SourcePath = @"C:\src.png",
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        string json = JsonSerializer.Serialize(node, DfpJsonContext.Default.DfpNodeDto);
        var back = JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpNodeDto)!;
        Assert.Equal(node.GetType(), back.GetType());
        Assert.Equal(node.Id, back.Id);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal(kind, doc.RootElement.GetProperty("kind").GetString());

        if (back is DfpLinkedDto linked)
            Assert.Equal(@"C:\src.png", linked.SourcePath);
    }

    [Fact]
    public void TextContent_RoundTrips_FullFidelity_StyleRunsTransform()
    {
        var text = new TextContent
        {
            Kind = TextKind.Paragraph,
            Text = "Hello world",
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(700),
                Style = FontStyle.Italic,
                SizePt = 18.5,
                Color = new ColorRgba(10, 20, 30, 255),
                Alignment = TextAlignment.Center,
                LineHeightFactor = 1.4,
                TrackingPerMille = 12.5,
            },
            Runs =
            [
                new StyleRun(
                    0,
                    5,
                    new RunStyleOverrides("Arial", new FontWeight(400), null, 24.0, null, null, 2.0)
                ),
                new StyleRun(
                    6,
                    5,
                    new RunStyleOverrides(
                        null,
                        null,
                        FontStyle.Oblique,
                        null,
                        new ColorRgba(200, 0, 0, 255),
                        3.0,
                        null
                    )
                ),
            ],
            Anchor = new PointD(12, 34),
            BoxSize = new SizeD(400, 200),
            Transform = new Matrix3x2D(1.1, 0.2, -0.2, 1.1, 50, 60),
        };

        string json1 = JsonSerializer.Serialize(text, DfpJsonContext.Default.TextContent);
        var back = JsonSerializer.Deserialize(json1, DfpJsonContext.Default.TextContent)!;
        string json2 = JsonSerializer.Serialize(back, DfpJsonContext.Default.TextContent);

        Assert.Equal(json1, json2); // re-serialization stability proves full fidelity
        Assert.Equal("Hello world", back.Text);
        Assert.Equal(TextKind.Paragraph, back.Kind);
        Assert.Equal(text.Style, back.Style); // TextStyle has value equality (no arrays)
        Assert.Equal(2, back.Runs.Length);
        Assert.Equal(text.Runs[0], back.Runs[0]);
        Assert.Equal(text.Runs[1], back.Runs[1]);
        Assert.Equal(text.Transform, back.Transform);
    }

    [Fact]
    public void Matrix3x2D_SerializesAs_SixElementArray()
    {
        var text = TextContent.Empty with { Transform = new Matrix3x2D(1, 2, 3, 4, 5, 6) };
        string json = JsonSerializer.Serialize(text, DfpJsonContext.Default.TextContent);
        using var doc = JsonDocument.Parse(json);
        var t = doc.RootElement.GetProperty("transform");
        Assert.Equal(JsonValueKind.Array, t.ValueKind);
        Assert.Equal(6, t.GetArrayLength());
        Assert.Equal(1, t[0].GetDouble());
        Assert.Equal(2, t[1].GetDouble());
        Assert.Equal(3, t[2].GetDouble());
        Assert.Equal(4, t[3].GetDouble());
        Assert.Equal(5, t[4].GetDouble());
        Assert.Equal(6, t[5].GetDouble());
    }

    [Fact]
    public void ShapeContent_RoundTrips_EachGeometryKind()
    {
        ShapeGeometry[] geometries =
        [
            new RectangleGeometry(new RectD(0, 0, 100, 50), 8),
            new EllipseGeometry(new RectD(10, 10, 80, 40)),
            new LineGeometry(
                new PointD(0, 0),
                new PointD(100, 100),
                new ArrowheadSpec(ArrowheadKind.Triangle, 3, 2),
                new ArrowheadSpec(ArrowheadKind.Open, 2, 1.5)
            ),
        ];

        foreach (var geometry in geometries)
        {
            var shape = new ShapeContent(
                geometry,
                new SolidPaint(new ColorRgba(255, 128, 0, 255)),
                new ShapeStroke(
                    new SolidPaint(new ColorRgba(0, 0, 0, 255)),
                    4.0,
                    StrokeAlignment.Center,
                    [3.0, 2.0],
                    1.0
                ),
                new Matrix3x2D(1, 0, 0, 1, 5, 5)
            );

            string json1 = JsonSerializer.Serialize(shape, DfpJsonContext.Default.ShapeContent);
            var back = JsonSerializer.Deserialize(json1, DfpJsonContext.Default.ShapeContent)!;
            string json2 = JsonSerializer.Serialize(back, DfpJsonContext.Default.ShapeContent);

            Assert.Equal(json1, json2);
            Assert.Equal(geometry.GetType(), back.Geometry.GetType());
            Assert.IsType<SolidPaint>(back.Fill);
            Assert.NotNull(back.Stroke);
            Assert.Equal(StrokeAlignment.Center, back.Stroke!.Alignment);
        }
    }

    [Fact]
    public void ShapeContent_RoundTrips_GradientPaint()
    {
        var spec = new GradientSpec(
            [
                new ColorStop(0f, new ColorRgba(255, 0, 0, 255), 0.5f),
                new ColorStop(1f, new ColorRgba(0, 0, 255, 255), 0.5f),
            ],
            [new AlphaStop(0f, 1f, 0.5f), new AlphaStop(1f, 0.25f, 0.5f)]
        );
        var placement = new GradientPlacement
        {
            Shape = GradientShape.Radial,
            Start = new PointD(0, 0),
            End = new PointD(1, 1),
            Units = GradientUnits.BoundsRelative,
            Reverse = true,
            Scale = 2f,
            Dither = true,
        };
        var shape = new ShapeContent(
            new EllipseGeometry(new RectD(0, 0, 50, 50)),
            new GradientPaint(spec, placement),
            null,
            Matrix3x2D.Identity
        );

        string json1 = JsonSerializer.Serialize(shape, DfpJsonContext.Default.ShapeContent);
        var back = JsonSerializer.Deserialize(json1, DfpJsonContext.Default.ShapeContent)!;
        string json2 = JsonSerializer.Serialize(back, DfpJsonContext.Default.ShapeContent);

        Assert.Equal(json1, json2);
        var paint = Assert.IsType<GradientPaint>(back.Fill);
        Assert.Equal(2, paint.Spec.ColorStops.Length);
        Assert.Equal(GradientShape.Radial, paint.Placement.Shape);
        Assert.True(paint.Placement.Reverse);
    }

    [Fact]
    public void Effects_RoundTrip_ThroughNodeStack()
    {
        var shadow = new DropShadowEffect(
            new ColorRgba(0, 0, 0, 128),
            0.75f,
            5.0,
            135.0,
            10.0,
            0.2f,
            BlendMode.Multiply,
            true
        );
        var glow = new OuterGlowEffect(
            new ColorRgba(255, 255, 0, 200),
            0.6f,
            8.0,
            0.1f,
            BlendMode.Screen,
            true
        );
        var stroke = new StrokeEffect(
            new SolidPaint(new ColorRgba(0, 0, 0, 255)),
            3.0,
            StrokeAlignment.Outside,
            BlendMode.Normal,
            1.0f,
            true
        );

        var node = new DfpRasterDto
        {
            Id = 1,
            SurfaceId = 0,
            Effects =
            [
                new DfpEffectDto(
                    "DropShadow",
                    JsonSerializer.SerializeToElement(
                        shadow,
                        DfpJsonContext.Default.DropShadowEffect
                    )
                ),
                new DfpEffectDto(
                    "OuterGlow",
                    JsonSerializer.SerializeToElement(glow, DfpJsonContext.Default.OuterGlowEffect)
                ),
                new DfpEffectDto(
                    "Stroke",
                    JsonSerializer.SerializeToElement(stroke, DfpJsonContext.Default.StrokeEffect)
                ),
            ],
        };

        string json = JsonSerializer.Serialize<DfpNodeDto>(node, DfpJsonContext.Default.DfpNodeDto);
        var back = Assert.IsType<DfpRasterDto>(
            JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpNodeDto)
        );
        Assert.Equal(3, back.Effects.Length);

        Assert.Equal("DropShadow", back.Effects[0].Kind);
        var backShadow = JsonSerializer.Deserialize(
            back.Effects[0].Parameters,
            DfpJsonContext.Default.DropShadowEffect
        )!;
        Assert.Equal(shadow, backShadow); // DropShadowEffect has value equality (no arrays)

        var backGlow = JsonSerializer.Deserialize(
            back.Effects[1].Parameters,
            DfpJsonContext.Default.OuterGlowEffect
        )!;
        Assert.Equal(glow, backGlow);

        var backStroke = JsonSerializer.Deserialize(
            back.Effects[2].Parameters,
            DfpJsonContext.Default.StrokeEffect
        )!;
        Assert.Equal(stroke, backStroke);
    }

    [Fact]
    public void BlendMode_InEffect_SerializesAsString()
    {
        var shadow = new DropShadowEffect(
            new ColorRgba(0, 0, 0, 255),
            1f,
            0,
            0,
            0,
            0f,
            BlendMode.Multiply,
            true
        );
        string json = JsonSerializer.Serialize(shadow, DfpJsonContext.Default.DropShadowEffect);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("Multiply", doc.RootElement.GetProperty("mode").GetString());
    }

    [Fact]
    public void AdjustmentParameters_RoundTrip_ThroughOpaqueElement()
    {
        var curves = new CurvesParameters(
            new CurveDefinition([new PointD(0, 0), new PointD(0.5, 0.6), new PointD(1, 1)]),
            null,
            null,
            null
        );
        var element = JsonSerializer.SerializeToElement(
            curves,
            DfpJsonContext.Default.CurvesParameters
        );
        var node = new DfpAdjustmentDto
        {
            Id = 1,
            AdjustmentKind = "Curves",
            Parameters = element,
        };

        string json = JsonSerializer.Serialize<DfpNodeDto>(node, DfpJsonContext.Default.DfpNodeDto);
        var back = Assert.IsType<DfpAdjustmentDto>(
            JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpNodeDto)
        );
        Assert.Equal("Curves", back.AdjustmentKind);
        var backCurves = JsonSerializer.Deserialize(
            back.Parameters!.Value,
            DfpJsonContext.Default.CurvesParameters
        )!;
        Assert.Equal(3, backCurves.Composite!.Points.Length);
        Assert.Equal(0.6, backCurves.Composite!.Points[1].Y);
    }

    [Fact]
    public void PixelDepthF32_IsAccepted_Structurally()
    {
        // F32 headroom (D4) round-trips at the schema level; the MinReader rejection is Task 10's.
        var canvas = new DfpCanvas(64, 64, 72, "Bpc32", "Rgb", "F32", "linear");
        var m = new DfpManifest
        {
            Canvas = canvas,
            Root = new DfpRasterDto { Id = 0, SurfaceId = 0 },
            TileMap = new DfpTileMap([]),
        };
        string json = JsonSerializer.Serialize(m, DfpJsonContext.Default.DfpManifest);
        var back = JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpManifest)!;
        Assert.Equal("F32", back.Canvas.PixelDepth);
    }

    [Fact]
    public void PlacedDto_Transform_IsMatrix3x2D_RoundTripsThroughSharedConverter()
    {
        var placed = new DfpPlacedDto
        {
            Id = 1,
            SourceSurfaceId = 3,
            Transform = new Matrix3x2D(1.5, 0.25, -0.25, 1.5, 100, 200),
        };

        string json = JsonSerializer.Serialize<DfpNodeDto>(
            placed,
            DfpJsonContext.Default.DfpNodeDto
        );
        using var doc = JsonDocument.Parse(json);
        var t = doc.RootElement.GetProperty("transform");
        Assert.Equal(JsonValueKind.Array, t.ValueKind);
        Assert.Equal(6, t.GetArrayLength());
        Assert.Equal(1.5, t[0].GetDouble());
        Assert.Equal(0.25, t[1].GetDouble());
        Assert.Equal(-0.25, t[2].GetDouble());
        Assert.Equal(1.5, t[3].GetDouble());
        Assert.Equal(100, t[4].GetDouble());
        Assert.Equal(200, t[5].GetDouble());

        var back = Assert.IsType<DfpPlacedDto>(
            JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpNodeDto)
        );
        Assert.Equal(placed.Transform, back.Transform);
    }

    [Fact]
    public void SubRecordExtensionData_UnknownFieldsInEverySubRecord_ArePreserved()
    {
        // A future writer added an unrecognized field inside each sub-record that previously had no
        // extension data (DfpCanvas, DfpTileEntry, DfpMaskDto, DfpAlphaChannelDto, DfpGuideDto,
        // DfpDevelopDto, DfpDevelopSourceDto).
        string json = """
            {"canvas":{"width":8,"height":8,"ppi":72,"colorDepth":"Bpc8","colorType":"Rgb",
              "pixelDepth":"U8","profileRef":"sRGB","futureCanvasField":"x"},
             "root":{"kind":"raster","id":1,"surfaceId":0,
               "mask":{"surfaceId":5,"defaultValue":255,"offsetX":0,"offsetY":0,"enabled":true,
                 "linked":false,"futureMaskField":7}},
             "alphaChannels":[{"id":1,"name":"Alpha 1","surfaceId":2,"futureAlphaField":true}],
             "guides":[{"id":1,"orientation":"Horizontal","position":10.5,"futureGuideField":"z"}],
             "develop":{"parameters":{},"source":{"kind":"raw","path":"C:\\x.nef","sha256":null,
               "embeddedSurfaceId":null,"futureSourceField":"hint"},"baseLayerId":1,
               "schemaVersion":1,"futureDevelopField":3},
             "tileMap":{"entries":[{"surfaceId":0,"tileX":0,"tileY":0,"encoding":"Raw","chunk":0,
               "offset":0,"length":64,"crc32":1,"uniformValue":0,"futureTileField":42}]}}
            """;

        var m = JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpManifest)!;
        var raster = Assert.IsType<DfpRasterDto>(m.Root);

        Assert.True(m.Canvas.Unknown!.ContainsKey("futureCanvasField"));
        Assert.True(raster.Mask!.Unknown!.ContainsKey("futureMaskField"));
        Assert.True(m.AlphaChannels[0].Unknown!.ContainsKey("futureAlphaField"));
        Assert.True(m.Guides[0].Unknown!.ContainsKey("futureGuideField"));
        Assert.True(m.Develop!.Unknown!.ContainsKey("futureDevelopField"));
        Assert.True(m.Develop!.Source.Unknown!.ContainsKey("futureSourceField"));
        Assert.True(m.TileMap.Entries[0].Unknown!.ContainsKey("futureTileField"));

        // Re-serialize: every sub-record's unknown field survives re-save (this is the format-freeze hazard
        // the review flagged — these fields previously dropped silently on re-save).
        string reserialized = JsonSerializer.Serialize(m, DfpJsonContext.Default.DfpManifest);
        using var doc = JsonDocument.Parse(reserialized);
        var root = doc.RootElement;
        Assert.True(root.GetProperty("canvas").TryGetProperty("futureCanvasField", out _));
        Assert.True(
            root.GetProperty("root").GetProperty("mask").TryGetProperty("futureMaskField", out _)
        );
        Assert.True(root.GetProperty("alphaChannels")[0].TryGetProperty("futureAlphaField", out _));
        Assert.True(root.GetProperty("guides")[0].TryGetProperty("futureGuideField", out _));
        Assert.True(root.GetProperty("develop").TryGetProperty("futureDevelopField", out _));
        Assert.True(
            root.GetProperty("develop")
                .GetProperty("source")
                .TryGetProperty("futureSourceField", out _)
        );
        Assert.True(
            root.GetProperty("tileMap")
                .GetProperty("entries")[0]
                .TryGetProperty("futureTileField", out _)
        );

        // A second load/save cycle keeps preserving them (not a one-shot artifact of the first parse).
        var again = JsonSerializer.Deserialize(reserialized, DfpJsonContext.Default.DfpManifest)!;
        Assert.True(again.Canvas.Unknown!.ContainsKey("futureCanvasField"));
        Assert.True(again.Develop!.Source.Unknown!.ContainsKey("futureSourceField"));
        Assert.True(again.TileMap.Entries[0].Unknown!.ContainsKey("futureTileField"));
    }

    [Fact]
    public void NodeLevel_UnknownField_IsPreserved()
    {
        string json = """
            {"kind":"raster","id":5,"surfaceId":2,"sparkle":true}
            """;
        var node = JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpNodeDto)!;
        var raster = Assert.IsType<DfpRasterDto>(node);
        Assert.Equal(5u, raster.Id);
        Assert.NotNull(raster.Unknown);
        Assert.True(raster.Unknown!.ContainsKey("sparkle"));

        string reserialized = JsonSerializer.Serialize(node, DfpJsonContext.Default.DfpNodeDto);
        using var doc = JsonDocument.Parse(reserialized);
        Assert.True(doc.RootElement.GetProperty("sparkle").GetBoolean());
        // The discriminator is present exactly once.
        Assert.Equal("raster", doc.RootElement.GetProperty("kind").GetString());
    }
}
