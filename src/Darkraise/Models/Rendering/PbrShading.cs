using System.Numerics;
using System.Runtime.CompilerServices;

namespace Darkraise.Models.Rendering;

/// <summary>What shading needs at one point of a surface; vectors are unit length and in the rig's space.</summary>
internal readonly record struct SurfaceSample(
    Vector3 Normal,
    Vector3 ToEye,
    Vector3 BaseColor,
    float Metallic,
    float Roughness,
    float Occlusion,
    Vector3 Emissive
);

/// <summary>A directional light: the unit direction towards it and its linear radiance.</summary>
/// <param name="ToLight">The unit direction towards the light.</param>
/// <param name="Radiance">The linear radiance.</param>
public readonly record struct RigLight(Vector3 ToLight, Vector3 Radiance);

/// <summary>
/// The lights a model is shown under: directional lights and a hemisphere of ambient light from <see cref="Sky"/>
/// along <see cref="Up"/> to <see cref="Ground"/> opposite it. The default rig is in view space, so it turns with the camera.
/// </summary>
/// <param name="Lights">The directional lights.</param>
/// <param name="Sky">The ambient radiance from along <see cref="Up"/>.</param>
/// <param name="Ground">The ambient radiance from opposite <see cref="Up"/>.</param>
/// <param name="Up">The unit direction of the sky.</param>
public sealed record LightRig(IReadOnlyList<RigLight> Lights, Vector3 Sky, Vector3 Ground, Vector3 Up)
{
    /// <summary>
    /// A key light above and to the left of the camera, a dim fill from the right, a rim light from behind, and a soft
    /// sky; together they show a matte surface facing the camera at about its base colour.
    /// </summary>
    public static LightRig Default { get; } =
        new(
            [
                new RigLight(Vector3.Normalize(new Vector3(-0.45f, 0.65f, 0.6f)), new Vector3(1.15f, 1.13f, 1.08f)),
                new RigLight(Vector3.Normalize(new Vector3(0.7f, 0.1f, 0.5f)), new Vector3(0.27f, 0.29f, 0.33f)),
                new RigLight(Vector3.Normalize(new Vector3(0.2f, 0.5f, -0.85f)), new Vector3(0.55f)),
            ],
            Sky: new Vector3(0.16f, 0.17f, 0.19f),
            Ground: new Vector3(0.06f, 0.055f, 0.05f),
            Up: Vector3.UnitY
        );

    /// <summary>The same rig with its directions carried through <paramref name="rotation"/> (row vectors, no translation).</summary>
    public LightRig Transform(Matrix4x4 rotation) =>
        new(
            [
                .. Lights.Select(light =>
                    light with
                    {
                        ToLight = Vector3.Normalize(Vector3.TransformNormal(light.ToLight, rotation)),
                    }
                ),
            ],
            Sky,
            Ground,
            Vector3.Normalize(Vector3.TransformNormal(Up, rotation))
        );
}

/// <summary>
/// glTF's metallic-roughness model under a light rig: Lambert diffuse and GGX specular (Smith visibility, Schlick
/// Fresnel) per light; the hemisphere's light on diffuse and, through an analytic split-sum fit, on specular, both
/// darkened by occlusion; emission added.
/// </summary>
internal static class PbrShading
{
    private const float DielectricReflectance = 0.04f;

    // A mirror-smooth GGX lobe turns a directional light into a single bright pixel; this floor keeps highlights visible.
    private const float MinimumRoughness = 0.045f;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static Vector3 Shade(in SurfaceSample surface, LightRig rig)
    {
        Vector3 n = surface.Normal;
        Vector3 v = surface.ToEye;
        float nDotV = MathF.Max(Vector3.Dot(n, v), 1e-4f);
        float metallic = Math.Clamp(surface.Metallic, 0, 1);
        float roughness = Math.Clamp(surface.Roughness, MinimumRoughness, 1);
        float alpha2 = roughness * roughness * roughness * roughness;
        Vector3 f0 = Vector3.Lerp(new Vector3(DielectricReflectance), surface.BaseColor, metallic);
        Vector3 diffuse = surface.BaseColor * ((1 - DielectricReflectance) * (1 - metallic));

        Vector3 result = surface.Emissive;
        foreach (RigLight light in rig.Lights)
        {
            Vector3 l = light.ToLight;
            float nDotL = Vector3.Dot(n, l);
            if (!(nDotL > 0))
                continue;
            Vector3 h = Vector3.Normalize(l + v);
            float nDotH = MathF.Max(Vector3.Dot(n, h), 0);
            float vDotH = MathF.Max(Vector3.Dot(v, h), 0);
            float lobe = (nDotH * nDotH * (alpha2 - 1)) + 1;
            float distribution = alpha2 / (MathF.PI * lobe * lobe);
            float visibility =
                0.5f
                / (
                    (nDotL * MathF.Sqrt((nDotV * nDotV * (1 - alpha2)) + alpha2))
                    + (nDotV * MathF.Sqrt((nDotL * nDotL * (1 - alpha2)) + alpha2))
                );
            float grazing = Pow5(1 - vDotH);
            Vector3 fresnel = f0 + ((Vector3.One - f0) * grazing);
            result += (diffuse + (fresnel * (MathF.PI * distribution * visibility))) * light.Radiance * nDotL;
        }

        Vector3 reflected = Vector3.Reflect(-v, n);
        Vector3 ambient = (diffuse * Hemisphere(rig, n)) + (EnvironmentBrdf(f0, roughness, nDotV) * Hemisphere(rig, reflected));
        return result + (ambient * surface.Occlusion);
    }

    private static Vector3 Hemisphere(LightRig rig, Vector3 direction) =>
        Vector3.Lerp(rig.Ground, rig.Sky, (Vector3.Dot(direction, rig.Up) * 0.5f) + 0.5f);

    // Karis's analytic fit of the split-sum environment BRDF (Unreal Engine 4 mobile shading).
    private static Vector3 EnvironmentBrdf(Vector3 f0, float roughness, float nDotV)
    {
        var r = (roughness * new Vector4(-1, -0.0275f, -0.572f, 0.022f)) + new Vector4(1, 0.0425f, 1.04f, -0.04f);
        float a004 = (MathF.Min(r.X * r.X, MathF.Pow(2, -9.28f * nDotV)) * r.X) + r.Y;
        float scale = (-1.04f * a004) + r.Z;
        float bias = (1.04f * a004) + r.W;
        return (f0 * scale) + new Vector3(bias);
    }

    private static float Pow5(float x)
    {
        float x2 = x * x;
        return x2 * x2 * x;
    }
}
