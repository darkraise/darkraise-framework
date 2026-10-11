using System.Text.Json;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Develop;

/// <summary>Where a document's pristine develop pixels come from. Both subtypes carry the pixels; they
/// differ in what else they remember about their origin.</summary>
public abstract record DevelopSource
{
    /// <summary>The pristine pixels the develop pipeline reads. Every source has them in memory; what
    /// varies is whether they were captured from an open document or decoded from a file.</summary>
    public abstract TileSurface Pixels { get; }
}

/// <summary>The pristine pixels a rendered source was captured from (spec §3.7). v0.20 adds
/// RawFileSource beside it.</summary>
public sealed record EmbeddedSource(TileSurface Capture) : DevelopSource
{
    public override TileSurface Pixels => Capture;
}

/// <summary>
/// A camera raw file, decoded once into linear camera-space pixels. The path and hash are the DURABLE
/// half -- doc 10 §Camera RAW decode requires a .dfp to reference a raw source by path plus SHA-256 and
/// never to embed the raw bytes -- while <see cref="Camera"/> is what makes those pixels interpretable,
/// since camera-space values mean nothing without the matrix that produced them.
/// </summary>
public sealed record RawFileSource(string Path, string Sha256, TileSurface Capture, RawCameraColor Camera) : DevelopSource
{
    public override TileSurface Pixels => Capture;
}

/// <summary>
/// What the camera itself said about the light it was shot under, as the panel's two boxes read it.
/// Null for a rendered source, which has no camera to ask.
/// </summary>
public readonly record struct DevelopCameraReading(double TemperatureK, double Tint);

/// <summary>
/// What a document remembers about its develop pipeline: where the pristine pixels came from, the
/// parameters to run over them, and which layer a commit bakes into. Carried ON the revision rather
/// than in a session, so a render pinned to an older revision paints that revision's parameters
/// (spec §3.6).
/// </summary>
public sealed record DevelopState(DevelopSource Source, DevelopParameters Parameters, LayerId BaseLayerId, int SchemaVersion)
{
    public const int CurrentSchemaVersion = 2;

    /// <summary>
    /// The camera's own balance read back through the ACTIVE colour source as a temperature and tint,
    /// clamped to the ranges
    /// <see cref="WhiteBalanceSettings.Validate"/> enforces. A STARTING POINT for Custom, never a
    /// re-derivation of how the picture opens: As-Shot renders through the file's exact recorded
    /// multipliers. Computed on access rather than cached, which is affordable because the panel asks
    /// once per develop session.
    /// </summary>
    public DevelopCameraReading? CameraReading
    {
        get
        {
            if (ColorSource is not { } source)
                return null;
            // Through the ACTIVE source's matrices, not the embedded ones: with a profile chosen, the
            // renderer interpolates its matrix AT this temperature, so a panel that solved the same
            // fixed point through the camera's own matrix would name an illuminant the picture was
            // never rendered at. The two agree only while no profile is chosen, which is why this was
            // invisible before v0.22 rather than absent.
            RawColorMath.ReadingFor(
                source.XyzToCameraAt,
                RawColorMath.AsShotGains(source.Camera),
                out double kelvin,
                out double tint,
                out _
            );
            return new DevelopCameraReading(Math.Clamp(kelvin, 2000, 50000), Math.Clamp(tint, -150, 150));
        }
    }

    /// <summary>
    /// True when this develop state has never come from a file and has never been committed -- spec
    /// §3.5's "first entry into Develop", the one moment a null
    /// <see cref="DevelopParameters.CameraProfileId"/> cannot yet be a deliberate choice to KEEP,
    /// because there has been no opportunity to make and keep one. Derived from
    /// <see cref="PersistedSection"/> (null only for a state that never came from a file) and
    /// <see cref="CommittedPixelsHash"/> (null only before the first commit) rather than stored
    /// separately, so it needs no schema of its own and cannot drift from what those two already mean:
    /// the moment either one is set, a null identity might be a real, kept choice, and auto-selecting
    /// over it again would silently override it.
    /// </summary>
    public bool IsFirstDevelopEntry => PersistedSection is null && CommittedPixelsHash is null;

    /// <summary>
    /// How this state's chosen profile is found on this machine. Not persisted and not part of the
    /// recipe: it is the machine's profile directory, which a document carries no claim over. Null
    /// leaves every identity unresolved, which is the honest reading -- nothing can find the profile,
    /// so the document renders through the camera's own matrix.
    /// </summary>
    internal ICameraProfileResolver? CameraProfiles { get; init; }

    /// <summary>The colour this state renders through, resolved through <see cref="CameraProfiles"/>.
    /// Computed on access, like <see cref="CameraReading"/>, and for the same reason.</summary>
    internal CameraColorSource? ColorSource => DevelopColorSource.For(Source, Parameters, CameraProfiles);

    /// <summary>
    /// The base-layer surface the last develop commit produced, and an IDENTITY TOKEN only: never read
    /// through it. Develop keeps its pristine capture across commits, so a commit rewrites the whole
    /// base layer from that capture -- and if the layer no longer holds either the capture itself
    /// (nothing has been committed yet) or this exact object, something else wrote those pixels and the
    /// commit is about to discard them. Comparing the reference is what answers that; reading it would
    /// not be safe, because a later revision carries this state forward while the surface it names may
    /// belong to a revision whose tiles have already been released. Null until the first commit, and
    /// after a load that could not verify those pixels are still there.
    /// </summary>
    internal TileSurface? CommittedPixels { get; init; }

    /// <summary>
    /// The DURABLE form of <see cref="CommittedPixels"/>: a hex SHA-256 of the base-layer pixels the
    /// last develop commit wrote (see <see cref="DevelopPixelDigest"/>). An object reference cannot
    /// cross a save, so this is what the .dfp carries; on load the reader hashes the base layer it just
    /// rebuilt and re-establishes <see cref="CommittedPixels"/> only when the two agree. That keeps
    /// both failure directions honest -- a reopened file whose base layer is untouched does not cry
    /// wolf on its next commit, and one painted on before the save still warns -- and, unlike a flag
    /// the writer merely asserts, it is VERIFIED against the pixels the file actually holds. Null when
    /// nothing has been committed yet, where the base layer still IS the capture and the reference
    /// check against <see cref="DevelopSource.Pixels"/> answers on its own.
    /// </summary>
    internal string? CommittedPixelsHash { get; init; }

    /// <summary>
    /// The manifest's develop section exactly as the file carried it, or null for a state that never
    /// came from a file. Kept only so members a NEWER version wrote -- an additive parameter group, a
    /// field this build has no property for -- are re-emitted verbatim on the next save instead of
    /// being dropped (doc 10 §Versioning: unknown fields ignored-but-preserved). Nothing reads it for
    /// meaning; the typed members above are the source of truth for everything this version knows.
    /// </summary>
    internal JsonElement? PersistedSection { get; init; }

    /// <summary>How the source sits on the canvas (D113). Identity until a geometry command or a
    /// Develop crop composes into it.</summary>
    public DevelopGeometry Geometry { get; init; } = DevelopGeometry.Identity;

    /// <summary>The base layer's shape as Develop last left it, or null when it is not known, which
    /// makes the next entry re-capture (D114).</summary>
    public DevelopBaseShape? BaseShape { get; init; }

    /// <summary>The vignette frame of a crop-mode preview, in document coordinates; null means the
    /// canvas. Not persisted.</summary>
    internal RectD? PreviewFrame { get; init; }

    /// <summary>The Sharpening analysis a preview frame shows (D124). Not persisted, and cleared by every
    /// commit, so a bake is the photograph whatever was posted.</summary>
    internal SharpeningPreview Preview { get; init; }

    /// <summary>D119: schema 2 only when the geometry needs it, so an older build drops just those
    /// documents' sections instead of rendering them misaligned.</summary>
    internal int SchemaToWrite => Geometry.IsIdentity ? 1 : 2;
}
