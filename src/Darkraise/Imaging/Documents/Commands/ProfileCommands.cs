using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Kernels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Vector;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Documents.Commands;

/// <summary>
/// Re-tags the document with a profile, changing no pixels (FR-COLR-02, doc 03 §Assign and Convert).
/// On-screen appearance changes even though the tiles do not, which is why the whole canvas is marked
/// dirty while every surface instance is left exactly as it was.
/// </summary>
public sealed class AssignProfileCommand(ColorProfile profile) : DocumentCommand
{
    public override string DisplayName => "Assign Profile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        ProfileCommandRules.RequireAssignable(profile);
        profile = ctx.Color.EnsureRegistered(profile);
        // No-op: Document.ExecuteAsync special-cases Apply returning ctx.Revision unchanged, and it
        // must not be published — publishing next == current makes Publish's previous.Release() drop
        // the live revision's own publishing reference (the trap ConvertDepthCommand documents).
        if (ctx.Revision.Profile == profile.Id)
            return ctx.Revision;

        ctx.MarkWholeCanvas();
        return ctx.With(profile: profile.Id);
    }
}

/// <summary>
/// Converts the document into a profile: every raster layer's tiles AND every colour-typed stored
/// parameter — fill colours, gradient stops, shape fill and stroke paints, text fill and its run
/// overrides — so vector content follows the pixels (FR-COLR-02, doc 03 §Assign and Convert).
/// Adjustment parameters are deliberately left alone and warned about.
/// </summary>
/// <remarks>
/// Doc 03 also declares <c>intent</c> and <c>blackPointCompensation</c> parameters. They are NOT
/// accepted here: <see cref="ColorTransform"/> is a matrix and honours neither, so taking them would
/// ship two settings wired to nothing. They arrive with the transform that can obey them.
/// </remarks>
public sealed class ConvertToProfileCommand(ColorProfile target) : DocumentCommand
{
    public override string DisplayName => "Convert to Profile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        ProfileCommandRules.RequireAssignable(target);
        // Without this the transform resolves the target id against a registry that does not hold it,
        // silently falls back to sRGB, converts every pixel into the wrong space, tags the document
        // with the right id anyway, and caches that wrong transform under the key for the session.
        var registered = ctx.Color.EnsureRegistered(target);
        if (ctx.Revision.Profile == target.Id)
            return ctx.Revision;

        var pixels = ctx.Revision.Depth == ColorDepth.Bpc16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        var transform = ctx.Color.GetTransform(new ColorTransformKey(ctx.Revision.Profile, registered.Id, pixels));
        // Stored parameters are 8-bit ColorRgba whatever the document's depth, so they convert through
        // their own transform rather than the document's.
        var parameterTransform =
            pixels == PixelFormat.Bgra8
                ? transform
                : ctx.Color.GetTransform(new ColorTransformKey(ctx.Revision.Profile, registered.Id, PixelFormat.Bgra8));

        var converter = new TreeConverter(ctx, transform, parameterTransform, LayoutTransform);

        ColorTransform LayoutTransform(TileFormat format) =>
            format == ctx.Revision.Format
                ? transform
                : ctx.Color.GetTransform(
                    new ColorTransformKey(
                        ctx.Revision.Profile,
                        registered.Id,
                        format.Depth == PixelDepth.Unorm16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8
                    )
                );
        var root = converter.ConvertGroup(ctx.Revision.Root);
        if (converter.SawAdjustmentLayer)
        {
            ctx.AddWarning(
                new OperationWarning(
                    "color.adjustment-not-converted",
                    "Adjustment layer parameters are channel-relative rather than colours, so they "
                        + "were left unchanged; the composite may differ from what it showed before "
                        + "the conversion."
                )
            );
        }

        ctx.MarkWholeCanvas();
        return ctx.With(root: root, profile: target.Id, develop: FollowedDevelop(ctx, root, transform));
    }

    // Develop renders the base layer from the pixels it captured, so they go to the new profile with the layer.
    // Camera raw pixels are in the camera's own space and are read through the document's profile; there only the
    // claim on the base layer's new pixels moves. Null, which keeps the state, where the next entry captures anew.
    private static DevelopState? FollowedDevelop(CommandContext ctx, GroupLayer root, ColorTransform transform)
    {
        if (ctx.Revision.Develop is not { } state || Document.NeedsRecapture(ctx.Revision, state))
            return null;
        var before = ((RasterLayer)ctx.RequireLayer(state.BaseLayerId)).Surface;
        var after = ((RasterLayer)TreeOps.Find(root, state.BaseLayerId)!).Surface;
        if (ReferenceEquals(before, state.CommittedPixels))
            state = state with { CommittedPixels = after, CommittedPixelsHash = DevelopPixelDigest.OfSurface(after) };
        if (state.Source is EmbeddedSource { Capture: var capture })
            state = state with
            {
                Source = new EmbeddedSource(
                    ReferenceEquals(before, capture)
                        ? after
                        : ColorConvert.Convert(capture, transform, ctx.Store, ctx.RecordDelta, ctx.Cancellation)
                ),
            };
        return state;
    }

    private sealed class TreeConverter(
        CommandContext ctx,
        ColorTransform pixels,
        ColorTransform parameters,
        Func<TileFormat, ColorTransform> transformFor
    )
    {
        public bool SawAdjustmentLayer { get; private set; }

        public GroupLayer ConvertGroup(GroupLayer group)
        {
            var children = group.Children.ToBuilder();
            for (int i = 0; i < children.Count; i++)
            {
                children[i] = ConvertNode(children[i]);
            }
            return (GroupLayer)group.WithChildren(children.ToImmutable()).WithCommon(WithConvertedEffects(group.Common));
        }

        // Effect colours (drop shadow, outer glow, stroke paint) live on LayerCommon, which every branch
        // below rebuilds through WithCommon — so they are converted HERE, once, rather than in each
        // branch. Left alone, a shape's fill converted while its shadow did not and the shadow drifted.
        private LayerCommon WithConvertedEffects(LayerCommon common)
        {
            if (common.Effects.IsEmpty)
            {
                return common with { ContentVersion = ctx.NextContentVersion() };
            }
            var effects = ImmutableArray.CreateBuilder<LayerEffect>(common.Effects.Count);
            foreach (var effect in common.Effects.Effects)
            {
                effects.Add(
                    effect switch
                    {
                        DropShadowEffect drop => drop with { Color = Convert(drop.Color) },
                        OuterGlowEffect glow => glow with { Color = Convert(glow.Color) },
                        StrokeEffect stroke => stroke with { Paint = ConvertPaint(stroke.Paint)! },
                        _ => effect,
                    }
                );
            }
            return common with
            {
                Effects = new LayerEffectStack(effects.ToImmutable()),
                ContentVersion = ctx.NextContentVersion(),
            };
        }

        private LayerNode ConvertNode(LayerNode node)
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            switch (node)
            {
                case GroupLayer group:
                    return ConvertGroup(group);

                // A layer mask is coverage, never colour, so RasterLayer's mask rides across untouched.
                case RasterLayer raster:
                    return raster
                        .WithSurface(
                            ColorConvert.Convert(raster.Surface, pixels, ctx.Store, ctx.RecordDelta, ctx.Cancellation),
                            raster.Offset
                        )
                        .WithCommon(WithConvertedEffects(raster.Common));

                // Placed content carries layer-owned source pixels exactly as a raster layer does, so
                // leaving it alone would strand a placed image in the old space with no warning.
                // ⚠ A placed source keeps the DEPTH OF THE FILE IT CAME FROM — ConvertDepthCommand only
                // converts raster layers — so it can differ from the document's. Converting it with the
                // document-depth transform threw IndexOutOfRangeException for an 8-bit source in a
                // 16-bit document, and silently wrote garbage over black in the opposite case.
                case PlacedLayer placed when placed.Content.Source is { } source:
                    return Rebuild(
                        placed,
                        placed.Content with
                        {
                            Source = ColorConvert.Convert(
                                source,
                                transformFor(source.Format),
                                ctx.Store,
                                ctx.RecordDelta,
                                ctx.Cancellation
                            ),
                        }
                    );

                case FillLayer fill:
                    return fill.WithFill(ConvertFill(fill.Fill)).WithCommon(WithConvertedEffects(fill.Common));

                case ShapeLayer shape:
                    return shape
                        .WithContent(
                            shape.Content with
                            {
                                Fill = ConvertPaint(shape.Content.Fill),
                                Stroke = shape.Content.Stroke is { } stroke
                                    ? stroke with
                                    {
                                        Paint = ConvertPaint(stroke.Paint)!,
                                    }
                                    : null,
                            }
                        )
                        .WithCommon(WithConvertedEffects(shape.Common));

                case TextLayer text:
                    return text.WithContent(ConvertText(text.Content)).WithCommon(WithConvertedEffects(text.Common));

                case AdjustmentLayer adjustment:
                    // D26-adjacent, and doc 03 states it: curve/levels/channel-relative parameters are
                    // not colours. Photoshop leaves them too.
                    SawAdjustmentLayer = true;
                    return adjustment.WithCommon(WithConvertedEffects(adjustment.Common));

                default:
                    return node.WithCommon(WithConvertedEffects(node.Common));
            }
        }

        private PlacedLayer Rebuild(PlacedLayer placed, PlacedContent content)
        {
            var common = WithConvertedEffects(placed.Common);
            return placed is LinkedLayer linked
                ? new LinkedLayer(common, content, linked.LinkPath)
                : new PlacedLayer(common, content);
        }

        private FillContent ConvertFill(FillContent fill) =>
            fill switch
            {
                FillContent.SolidFill solid => new FillContent.SolidFill(Convert(solid.Color)),
                FillContent.GradientFill gradient => new FillContent.GradientFill(
                    ConvertGradient(gradient.Spec),
                    gradient.Placement
                ),
                _ => fill,
            };

        private PaintSpec? ConvertPaint(PaintSpec? paint) =>
            paint switch
            {
                SolidPaint solid => new SolidPaint(Convert(solid.Color)),
                GradientPaint gradient => new GradientPaint(ConvertPaintGradient(gradient.Spec), gradient.Placement),
                _ => paint,
            };

        // Shape paints use doc 05's gradient model, which is a DIFFERENT type from the fill layer's:
        // separate colour and alpha stop tracks, and a Midpoint skew per stop. Only the colours move —
        // the alpha track is coverage and the midpoints are ramp geometry.
        private Ops.Paint.GradientSpec ConvertPaintGradient(Ops.Paint.GradientSpec spec)
        {
            var stops = ImmutableArray.CreateBuilder<Ops.Paint.ColorStop>(spec.ColorStops.Length);
            foreach (var stop in spec.ColorStops)
            {
                stops.Add(stop with { Color = Convert(stop.Color) });
            }
            return new Ops.Paint.GradientSpec(stops.ToImmutable(), spec.AlphaStops);
        }

        // Stop POSITIONS are geometry along the ramp and must survive untouched; only the colours move.
        private FillGradientSpec ConvertGradient(FillGradientSpec spec)
        {
            var stops = ImmutableArray.CreateBuilder<GradientStop>(spec.Stops.Length);
            foreach (var stop in spec.Stops)
            {
                stops.Add(stop with { Color = Convert(stop.Color) });
            }
            return new FillGradientSpec(stops.ToImmutable(), spec.Kind);
        }

        private TextContent ConvertText(TextContent content)
        {
            var runs = ImmutableArray.CreateBuilder<StyleRun>(content.Runs.Length);
            foreach (var run in content.Runs)
            {
                // A run override is a second, independently stored colour; converting only the base
                // style leaves the styled span rendering in the document's old space.
                runs.Add(
                    run.Overrides.Color is { } color
                        ? run with
                        {
                            Overrides = run.Overrides with { Color = Convert(color) },
                        }
                        : run
                );
            }
            return content with
            {
                Style = content.Style with { Color = Convert(content.Style.Color) },
                Runs = runs.ToImmutable(),
            };
        }

        // Alpha is coverage, not colour: Transform passes it through, and it is re-read from the source
        // rather than the destination only to make that explicit at the call site.
        private ColorRgba Convert(ColorRgba color)
        {
            Span<byte> source = [color.B, color.G, color.R, color.A];
            Span<byte> destination = stackalloc byte[4];
            parameters.Transform(source, destination, 1);
            return new ColorRgba(destination[2], destination[1], destination[0], color.A);
        }
    }
}

internal static class ProfileCommandRules
{
    // Doc 03:49 — ColorProfile.Read accepts RGB and Gray working/display profiles and CMYK for IMPORT
    // conversion only; a CMYK, device-link, abstract or named-colour profile is never a document's
    // own profile. Gray is refused too until FR-COLR-05 gives the engine a grayscale document mode:
    // tagging an RGB document with a Gray profile would make every later transform meaningless. An RGB
    // profile that converts through lookup tables is refused as well: a document's transforms read the
    // matrix and the tone curves of its profile, and such a profile has neither.
    public static void RequireAssignable(ColorProfile profile)
    {
        if (profile.ColorSpace != ColorSpaceClass.Rgb)
        {
            throw new ColorManagementException(
                $"'{ProfileText.Printable(profile.Description)}' is a {profile.ColorSpace} profile; only RGB profiles can be "
                    + "assigned to a document."
            );
        }
        if (!profile.IsMatrixShaper)
        {
            throw new ColorManagementException(
                $"'{ProfileText.Printable(profile.Description)}' converts through lookup tables; only matrix RGB profiles can be "
                    + "assigned to a document."
            );
        }
        if (profile.IccBytes.Length > FormatCaps.IccBytes)
        {
            throw new ColorManagementException(
                $"'{ProfileText.Printable(profile.Description)}' has {profile.IccBytes.Length} bytes, over the "
                    + $"{FormatCaps.IccBytes}-byte cap of a saved document."
            );
        }
    }
}
