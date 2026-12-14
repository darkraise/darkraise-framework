using System.Numerics;

namespace Darkraise.Models.Rendering;

/// <summary>
/// The lights a model is drawn under in <see cref="RenderMode.Shaded"/> and <see cref="RenderMode.ShadedWireframe"/>: a
/// key light, which alone casts shadows, a dim fill and a rim light that stay with the camera, and a hemisphere of
/// ambient light from <see cref="SkyColor"/> above to <see cref="GroundColor"/> below. Colours are linear.
/// </summary>
public sealed record RenderLighting
{
    private static readonly Vector3 DefaultKeyDirection = Vector3.Normalize(new Vector3(0.45f, -0.65f, -0.6f));

    /// <summary>
    /// The lights every picture was drawn under before lighting could be chosen: a key above and to the left of the
    /// camera that turns with it, the fill and rim, a soft sky, no shadows.
    /// </summary>
    public static RenderLighting Default { get; } = new();

    /// <summary>
    /// The lights of an asset editor: a key fixed in the model's space, from above, in front and to the left of a model
    /// that faces +Z, a brighter hemisphere so the side away from the key keeps its form, and shadows.
    /// </summary>
    public static RenderLighting Studio { get; } =
        new()
        {
            KeyDirection = Vector3.Normalize(new Vector3(0.5f, -0.8f, -0.55f)),
            KeyFollowsCamera = false,
            KeyIntensity = 0.9f,
            FillIntensity = 0.6f,
            SkyColor = new Vector3(0.26f, 0.28f, 0.32f),
            GroundColor = new Vector3(0.1f, 0.095f, 0.09f),
            Shadows = true,
            ShadowSoftness = 1.5f,
        };

    /// <summary>
    /// The direction the key light travels, in model space, or in the camera's space (X right, Y up, Z toward the
    /// viewer) when <see cref="KeyFollowsCamera"/>; its length is ignored, and zero is taken as the default direction.
    /// </summary>
    public Vector3 KeyDirection { get; init; } = DefaultKeyDirection;

    /// <summary>
    /// Whether the lights turn with the camera: <see cref="KeyDirection"/> is then in the camera's space and the
    /// hemisphere's sky is the camera's up. When false the key is fixed in model space and the sky is +Y.
    /// </summary>
    public bool KeyFollowsCamera { get; init; } = true;

    /// <summary>The key light's strength; 1 shows a matte surface facing it at about its base colour.</summary>
    public float KeyIntensity { get; init; } = 1;

    /// <summary>The strength of the fill and rim lights, which always turn with the camera and cast no shadow.</summary>
    public float FillIntensity { get; init; } = 1;

    /// <summary>The ambient light from above.</summary>
    public Vector3 SkyColor { get; init; } = new(0.16f, 0.17f, 0.19f);

    /// <summary>The ambient light from below.</summary>
    public Vector3 GroundColor { get; init; } = new(0.06f, 0.055f, 0.05f);

    /// <summary>
    /// The ambient light's strength. A surface's diffuse colour takes the hemisphere's colour along its normal, from
    /// <see cref="GroundColor"/> facing down to <see cref="SkyColor"/> facing up, and its specular colour takes the
    /// colour along the mirrored view direction, so a rough metal is not black.
    /// </summary>
    public float AmbientIntensity { get; init; } = 1;

    /// <summary>
    /// Whether the key light casts shadows, on the model and, when a <see cref="FloorGrid"/> is drawn, on its plane.
    /// Surfaces of an <see cref="AlphaMode.Blend"/> material receive shadows and cast none. Only the Direct3D renderer
    /// draws shadows: <see cref="SoftwareRenderer"/> ignores this.
    /// </summary>
    public bool Shadows { get; init; }

    /// <summary>How much of the key light a shadow takes away, from 0 (none) to 1 (all of it).</summary>
    public float ShadowStrength { get; init; } = 0.85f;

    /// <summary>
    /// The width of the shadows' soft edge, in hundredths of the model's size; 0 is the hardest edge the shadow map
    /// holds.
    /// </summary>
    public float ShadowSoftness { get; init; } = 1;

    /// <summary>The lights in model space for <paramref name="camera"/>; the key is the first.</summary>
    /// <param name="camera">The camera the frame is drawn from.</param>
    public LightRig ToRig(ModelCamera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        Matrix4x4 fromView = Matrix4x4.Transpose(camera.View);
        LightRig rig = LightRig.Default;
        if (Equals(Default))
            return rig.Transform(fromView);

        Vector3 toKey = -KeyDirection;
        float length = toKey.Length();
        toKey = length > 0 && float.IsFinite(length) ? toKey / length : -DefaultKeyDirection;
        if (KeyFollowsCamera)
            toKey = Vector3.Normalize(Vector3.TransformNormal(toKey, fromView));
        var lights = new RigLight[rig.Lights.Count];
        lights[0] = new RigLight(toKey, rig.Lights[0].Radiance * Positive(KeyIntensity));
        for (int i = 1; i < lights.Length; i++)
        {
            RigLight light = rig.Lights[i];
            lights[i] = new RigLight(
                Vector3.Normalize(Vector3.TransformNormal(light.ToLight, fromView)),
                light.Radiance * Positive(FillIntensity)
            );
        }

        float ambient = Positive(AmbientIntensity);
        return new LightRig(
            lights,
            Vector3.Max(SkyColor, Vector3.Zero) * ambient,
            Vector3.Max(GroundColor, Vector3.Zero) * ambient,
            KeyFollowsCamera ? Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, fromView)) : Vector3.UnitY
        );
    }

    private static float Positive(float value) => value > 0 && float.IsFinite(value) ? value : 0;
}
