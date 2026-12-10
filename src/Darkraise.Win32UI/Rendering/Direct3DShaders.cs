using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Rendering;

/// <summary>
/// The Direct3D renderer's shaders: the software renderer's frame (SoftwareFrame, PbrShading, SoftwareTexture) ported
/// to HLSL, compiled once per process with d3dcompiler_47.
/// </summary>
internal static class Direct3DShaders
{
    private const uint OptimizationLevel3 = 1 << 15;

    private static readonly Lazy<Compiled?> Cache = new(Compile);

    /// <summary>The compiled shaders, or null when the HLSL compiler is not on this machine.</summary>
    public static Compiled? Get() => Cache.Value;

    internal sealed record Compiled(
        byte[] SceneVertex,
        byte[] SceneGeometry,
        byte[] Opaque,
        byte[] Blend,
        byte[] FullScreen,
        byte[] Grid,
        byte[] Resolve
    );

    private static Compiled? Compile()
    {
        try
        {
            return new Compiled(
                CompileOne("SceneVS", "vs_5_0"),
                CompileOne("SceneGS", "gs_5_0"),
                CompileOne("OpaquePS", "ps_5_0"),
                CompileOne("BlendPS", "ps_5_0"),
                CompileOne("FullScreenVS", "vs_5_0"),
                CompileOne("GridPS", "ps_5_0"),
                CompileOne("ResolvePS", "ps_5_0")
            );
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static unsafe byte[] CompileOne(string entry, string target)
    {
        byte[] source = Encoding.UTF8.GetBytes(Source);
        byte[] entryBytes = Encoding.ASCII.GetBytes(entry + "\0");
        byte[] targetBytes = Encoding.ASCII.GetBytes(target + "\0");
        fixed (byte* s = source)
        fixed (byte* e = entryBytes)
        fixed (byte* t = targetBytes)
        {
            int result = NativeMethods.D3DCompile(
                s,
                (nuint)source.Length,
                null,
                IntPtr.Zero,
                IntPtr.Zero,
                e,
                t,
                OptimizationLevel3,
                0,
                out IntPtr code,
                out IntPtr errors
            );
            try
            {
                if (result < 0)
                {
                    string message = errors == IntPtr.Zero ? $"0x{result:X8}" : Encoding.UTF8.GetString(D3D11.BlobBytes(errors));
                    throw new InvalidOperationException($"The {entry} shader did not compile: {message}");
                }

                return D3D11.BlobBytes(code);
            }
            finally
            {
                D3D11.Release(ref code);
                D3D11.Release(ref errors);
            }
        }
    }

    /// <summary>The frame's constants, as the HLSL <c>Frame</c> buffer lays them out.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FrameConstants
    {
        public System.Numerics.Matrix4x4 ViewProjection;
        public System.Numerics.Matrix4x4 InverseViewProjection;
        public System.Numerics.Vector4 Eye;
        public LightArray LightToward;
        public LightArray LightRadiance;
        public System.Numerics.Vector4 Sky;
        public System.Numerics.Vector4 Ground;
        public System.Numerics.Vector4 Up;
        public System.Numerics.Vector4 Background;
        public System.Numerics.Vector4 Wire;
        public System.Numerics.Vector4 GridLine;
        public System.Numerics.Vector4 GridXAxis;
        public System.Numerics.Vector4 GridZAxis;
        public System.Numerics.Vector4 GridPlane;
        public System.Numerics.Vector4 GridCenter;
        public System.Numerics.Vector2 FrameSize;
        public float Samples;
        public uint Mode;
        public uint LightCount;
        public uint HasGrid;
        private readonly uint _padding0;
        private readonly uint _padding1;
        public System.Numerics.Vector4 BackgroundStraight;
    }

    public const int MaxLights = 4;

    [System.Runtime.CompilerServices.InlineArray(MaxLights)]
    internal struct LightArray
    {
        private System.Numerics.Vector4 _element;
    }

    /// <summary>A batch's constants, as the HLSL <c>Batch</c> buffer lays them out.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct BatchConstants
    {
        public System.Numerics.Vector4 BaseColorFactor;
        public System.Numerics.Vector4 EmissiveFactor;
        public float Metallic;
        public float Roughness;
        public float NormalScale;
        public float OcclusionStrength;
        public float AlphaCutoff;
        public uint AlphaMode;
        public uint HasNormals;
        public uint HasTangents;
        public uint Textures;
        public uint BaseTexCoord;
        public uint MetallicRoughnessTexCoord;
        public uint NormalTexCoord;
        public uint OcclusionTexCoord;
        public uint EmissiveTexCoord;
        private readonly uint _padding0;
        private readonly uint _padding1;
        public SamplerArray Samplers;
    }

    /// <summary>Per texture: its magnification filter, minification filter, and wrap along U and V, as the enums' values.</summary>
    [System.Runtime.CompilerServices.InlineArray(5)]
    internal struct SamplerArray
    {
        private SamplerModes _element;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal record struct SamplerModes(uint MagFilter, uint MinFilter, uint WrapU, uint WrapV);

    private const string Source = """
        #pragma pack_matrix(row_major)

        cbuffer Frame : register(b0)
        {
            float4x4 ViewProjection;
            float4x4 InverseViewProjection;
            float4 Eye;
            float4 LightToward[4];
            float4 LightRadiance[4];
            float4 Sky;
            float4 Ground;
            float4 Up;
            float4 Background;   // premultiplied linear
            float4 Wire;         // premultiplied linear
            float4 GridLine;     // premultiplied linear
            float4 GridXAxis;
            float4 GridZAxis;
            float4 GridPlane;    // height, 1 / cell size, radius
            float4 GridCenter;   // x, z
            float2 FrameSize;
            float Samples;
            uint Mode;           // RenderMode
            uint LightCount;
            uint HasGrid;
            uint2 FramePadding;
            float4 BackgroundStraight; // the background's sRGB bytes / 255
        };

        cbuffer Batch : register(b1)
        {
            float4 BaseColorFactor;
            float4 EmissiveFactor;
            float Metallic;
            float Roughness;
            float NormalScale;
            float OcclusionStrength;
            float AlphaCutoff;
            uint AlphaMode;      // 0 opaque, 1 mask, 2 blend
            uint HasNormals;
            uint HasTangents;
            uint Textures;       // 1 base colour, 2 metallic-roughness, 4 normal, 8 occlusion, 16 emissive
            uint BaseTexCoord;
            uint MetallicRoughnessTexCoord;
            uint NormalTexCoord;
            uint OcclusionTexCoord;
            uint EmissiveTexCoord;
            uint2 BatchPadding;
            uint4 Samplers[5];   // per texture: TextureFilter, TextureMinFilter, TextureWrap along U, along V
        };

        static const uint ModeShaded = 0;
        static const uint ModeUnlit = 1;
        static const uint ModeWireframe = 2;
        static const uint ModeShadedWireframe = 3;
        static const uint ModeNormals = 4;
        static const uint ModeUvChecker = 5;
        static const float Pi = 3.14159265358979;

        struct Vertex
        {
            float3 Position;
            float3 Normal;
            float4 Tangent;
            float2 Uv0;
            float2 Uv1;
            float4 Color;
        };

        StructuredBuffer<Vertex> Vertices : register(t0);
        Texture2D BaseColorMap : register(t1);
        Texture2D MetallicRoughnessMap : register(t2);
        Texture2D NormalMap : register(t3);
        Texture2D OcclusionMap : register(t4);
        Texture2D EmissiveMap : register(t5);
        Texture2D<float4> FrameImage : register(t6);

        struct Surface
        {
            float4 Clip : SV_Position;
            float3 Position : POSITION;
            float3 Normal : NORMAL;
            float4 Tangent : TANGENT;
            float2 Uv0 : TEXCOORD0;
            float2 Uv1 : TEXCOORD1;
            float4 Color : COLOR;
        };

        struct Fragment
        {
            float4 Clip : SV_Position;
            float3 Position : POSITION;
            float3 Normal : NORMAL;
            float4 Tangent : TANGENT;
            float2 Uv0 : TEXCOORD0;
            float2 Uv1 : TEXCOORD1;
            float4 Color : COLOR;
            float3 Weights : WEIGHTS;                 // the source triangle's barycentric weights
            nointerpolation float3 Face : FACENORMAL; // the source triangle's geometric normal
        };

        // The software renderer snaps a vertex inside its clip planes to 1/256 of a frame pixel, rounding to nearest; the
        // vertex is moved onto that grid point, which the rasteriser's own fixed-point grid holds exactly, so shallow
        // edges cover the same samples.
        float4 Snapped(float4 clip)
        {
            float2 guard = 1 + 2 * 8192 / FrameSize;
            if (!(clip.w > 0) || clip.z < 0 || clip.z > clip.w || any(abs(clip.xy) > guard * clip.w)) return clip;
            float2 ndc = clip.xy / clip.w;
            float2 screen = float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5) * FrameSize;
            float2 snapped = round(screen * 256) / 256;
            float2 moved = float2(snapped.x / FrameSize.x * 2 - 1, 1 - snapped.y / FrameSize.y * 2);
            return float4(moved * clip.w, clip.zw);
        }

        Surface SceneVS(uint id : SV_VertexID)
        {
            Vertex v = Vertices[id];
            Surface s;
            s.Clip = Snapped(mul(float4(v.Position, 1), ViewProjection));
            s.Position = v.Position;
            s.Normal = v.Normal;
            s.Tangent = v.Tangent;
            s.Uv0 = v.Uv0;
            s.Uv1 = v.Uv1;
            s.Color = v.Color;
            return s;
        }

        [maxvertexcount(3)]
        void SceneGS(triangle Surface input[3], inout TriangleStream<Fragment> output)
        {
            float3 face = cross(input[1].Position - input[0].Position, input[2].Position - input[0].Position);
            [unroll] for (uint i = 0; i < 3; i++)
            {
                Fragment f;
                f.Clip = input[i].Clip;
                f.Position = input[i].Position;
                f.Normal = input[i].Normal;
                f.Tangent = input[i].Tangent;
                f.Uv0 = input[i].Uv0;
                f.Uv1 = input[i].Uv1;
                f.Color = input[i].Color;
                f.Weights = float3(i == 0, i == 1, i == 2);
                f.Face = face;
                output.Append(f);
            }
        }

        float3 SafeNormalize(float3 v)
        {
            float l = length(v);
            return l > 0 && l < 3.0e38 ? v / l : 0;
        }

        // SoftwareTexture.Sample, texel for texel: the mip level from the UV footprint, then nearest or bilinear texels
        // (decoded to linear by the sRGB view) blended in float, so the alpha test cuts where the software renderer cuts.
        float ReduceCoordinate(float c, uint wrap)
        {
            if (!(abs(c) < 3.0e38)) return 0;
            if (wrap == 0) return c - floor(c);
            if (wrap == 2) return c - 2 * floor(c / 2);
            return clamp(c, -1, 2);
        }

        int WrapIndex(int i, int size, uint wrap)
        {
            if (wrap == 0) return ((i % size) + size) % size;
            if (wrap == 2)
            {
                int period = ((i % (2 * size)) + 2 * size) % (2 * size);
                return period < size ? period : 2 * size - 1 - period;
            }

            return clamp(i, 0, size - 1);
        }

        float4 NearestTexel(Texture2D map, int level, float u, float v, uint4 modes)
        {
            uint w, h, n;
            map.GetDimensions(level, w, h, n);
            int x = WrapIndex((int)floor(u * w), w, modes.z);
            int y = WrapIndex((int)floor(v * h), h, modes.w);
            return map.Load(int3(x, y, level));
        }

        float4 BilinearTexel(Texture2D map, int level, float u, float v, uint4 modes)
        {
            uint w, h, n;
            map.GetDimensions(level, w, h, n);
            float tx = u * w - 0.5;
            float ty = v * h - 0.5;
            float fx = floor(tx);
            float fy = floor(ty);
            int x0 = (int)fx;
            int y0 = (int)fy;
            fx = tx - fx;
            fy = ty - fy;
            int xa = WrapIndex(x0, w, modes.z);
            int xb = WrapIndex(x0 + 1, w, modes.z);
            int ya = WrapIndex(y0, h, modes.w);
            int yb = WrapIndex(y0 + 1, h, modes.w);
            float4 top = lerp(map.Load(int3(xa, ya, level)), map.Load(int3(xb, ya, level)), fx);
            float4 bottom = lerp(map.Load(int3(xa, yb, level)), map.Load(int3(xb, yb, level)), fx);
            return lerp(top, bottom, fy);
        }

        float4 SampleMap(Texture2D map, float2 uv, float2 perX, float2 perY, uint4 modes)
        {
            uint w, h, levels;
            map.GetDimensions(0, w, h, levels);
            float2 size = float2(w, h);
            float lod = log2(max(length(perX * size), length(perY * size)));
            float u = ReduceCoordinate(uv.x, modes.z);
            float v = ReduceCoordinate(uv.y, modes.w);
            if (!(lod > 0)) return modes.x == 0 ? NearestTexel(map, 0, u, v, modes) : BilinearTexel(map, 0, u, v, modes);

            int last = levels - 1;
            lod = min(lod, last);
            int nearestLevel = (int)round(lod);
            int lower = (int)lod;
            int upper = min(lower + 1, last);
            float blend = lod - lower;
            switch (modes.y)
            {
                case 0: return NearestTexel(map, 0, u, v, modes);
                case 1: return BilinearTexel(map, 0, u, v, modes);
                case 2: return NearestTexel(map, nearestLevel, u, v, modes);
                case 3: return BilinearTexel(map, nearestLevel, u, v, modes);
                case 4: return lerp(NearestTexel(map, lower, u, v, modes), NearestTexel(map, upper, u, v, modes), blend);
                default: return lerp(BilinearTexel(map, lower, u, v, modes), BilinearTexel(map, upper, u, v, modes), blend);
            }
        }

        struct UvSet
        {
            float2 Uv;
            float2 PerX;
            float2 PerY;
        };

        float4 SampleSet(Texture2D map, UvSet first, UvSet second, uint set, uint4 modes)
        {
            if (set == 0) return SampleMap(map, first.Uv, first.PerX, first.PerY, modes);
            return SampleMap(map, second.Uv, second.PerX, second.PerY, modes);
        }

        float Decode(float e) { return e <= 0.04045 ? e / 12.92 : pow((e + 0.055) / 1.055, 2.4); }

        float Encode(float l)
        {
            if (!(l > 0)) return 0;
            if (l >= 1) return 1;
            return l <= 0.0031308 ? 12.92 * l : 1.055 * pow(l, 1 / 2.4) - 0.055;
        }

        float3 Hemisphere(float3 direction) { return lerp(Ground.xyz, Sky.xyz, dot(direction, Up.xyz) * 0.5 + 0.5); }

        // Karis's analytic fit of the split-sum environment BRDF, as PbrShading.
        float3 EnvironmentBrdf(float3 f0, float roughness, float nDotV)
        {
            float4 r = roughness * float4(-1, -0.0275, -0.572, 0.022) + float4(1, 0.0425, 1.04, -0.04);
            float a004 = min(r.x * r.x, exp2(-9.28 * nDotV)) * r.x + r.y;
            float scale = -1.04 * a004 + r.z;
            float bias = 1.04 * a004 + r.w;
            return f0 * scale + bias;
        }

        float Pow5(float x) { float x2 = x * x; return x2 * x2 * x; }

        // PbrShading.Shade.
        float3 Pbr(float3 n, float3 v, float3 baseColor, float metallic, float roughness, float occlusion, float3 emissive)
        {
            float nDotV = max(dot(n, v), 1e-4);
            metallic = saturate(metallic);
            roughness = clamp(roughness, 0.045, 1);
            float alpha2 = roughness * roughness * roughness * roughness;
            float3 f0 = lerp(float3(0.04, 0.04, 0.04), baseColor, metallic);
            float3 diffuse = baseColor * ((1 - 0.04) * (1 - metallic));
            float3 result = emissive;
            [loop] for (uint i = 0; i < LightCount; i++)
            {
                float3 l = LightToward[i].xyz;
                float nDotL = dot(n, l);
                if (!(nDotL > 0)) continue;
                float3 h = normalize(l + v);
                float nDotH = max(dot(n, h), 0);
                float vDotH = max(dot(v, h), 0);
                float lobe = nDotH * nDotH * (alpha2 - 1) + 1;
                float distribution = alpha2 / (Pi * lobe * lobe);
                float visibility = 0.5 / (nDotL * sqrt(nDotV * nDotV * (1 - alpha2) + alpha2)
                    + nDotV * sqrt(nDotL * nDotL * (1 - alpha2) + alpha2));
                float3 fresnel = f0 + (1 - f0) * Pow5(1 - vDotH);
                result += (diffuse + fresnel * (Pi * distribution * visibility)) * LightRadiance[i].xyz * nDotL;
            }

            float3 reflected = reflect(-v, n);
            float3 ambient = diffuse * Hemisphere(n) + EnvironmentBrdf(f0, roughness, nDotV) * Hemisphere(reflected);
            return result + ambient * occlusion;
        }

        // The tangent-space normal carried into model space, as SoftwareFrame.MapNormal.
        float3 MapNormal(Fragment f, bool front, float3 normal, float4 texel)
        {
            float4 frame = f.Tangent;
            float3 geometric = front ? normal : -normal;
            float3 tangent = SafeNormalize(frame.xyz - geometric * dot(geometric, frame.xyz));
            if (all(tangent == 0)) return normal;
            float3 bitangent = cross(geometric, tangent) * (frame.w < 0 ? -1 : 1);
            if (!front)
            {
                tangent = -tangent;
                bitangent = -bitangent;
            }

            float3 t = texel.xyz * 2 - 1;
            float3 mapped = SafeNormalize(tangent * (t.x * NormalScale) + bitangent * (t.y * NormalScale) + normal * t.z);
            return all(mapped == 0) ? normal : mapped;
        }

        // As SoftwareFrame.ShadingNormal.
        float3 ShadingNormal(Fragment f, bool front, float4 normalTexel)
        {
            float3 normal = HasNormals != 0 ? SafeNormalize(f.Normal) : float3(0, 0, 0);
            if (all(normal == 0))
            {
                normal = SafeNormalize(f.Face);
                if (dot(normal, Eye.xyz - f.Position) < 0) normal = -normal;
            }
            else if (!front)
            {
                normal = -normal;
            }

            return (Textures & 4) != 0 && HasTangents != 0 ? MapNormal(f, front, normal, normalTexel) : normal;
        }

        float NormalComponent(float value) { return Decode(round(saturate((value + 1) * 0.5) * 255) / 255); }

        float Fraction(float value) { return value - floor(value); }

        // The average over [p - w/2, p + w/2] of a square wave of period 2 that is 1 then -1.
        float Integral(float p, float w)
        {
            return 2 * (abs(Fraction((p - 0.5 * w) * 0.5) - 0.5) - abs(Fraction((p + 0.5 * w) * 0.5) - 0.5)) / w;
        }

        // As SoftwareFrame.Checker.
        float3 Checker(float2 uv, float2 perX, float2 perY)
        {
            const float Cells = 8;
            float2 p = uv * Cells;
            float2 width = max(abs(perX), abs(perY)) * Cells + 1e-4;
            float tinted = 0.5 - 0.5 * Integral(p.x, width.x) * Integral(p.y, width.y);
            float3 tint = float3(0.05 + 0.9 * Fraction(uv.x), 0.05 + 0.9 * Fraction(uv.y), 0.25);
            return lerp(float3(0.6, 0.6, 0.6), tint, tinted);
        }

        float EdgeDistance(float weight, float perX, float perY)
        {
            float gradient = sqrt(perX * perX + perY * perY);
            return gradient > 0 ? abs(weight) / gradient : 1e30;
        }

        // A line one target pixel wide along the source triangle's edges, its coverage of each frame pixel a box filter's.
        float WireCoverage(float3 weights, float3 perX, float3 perY)
        {
            float distance = min(EdgeDistance(weights.x, perX.x, perY.x),
                min(EdgeDistance(weights.y, perX.y, perY.y), EdgeDistance(weights.z, perX.z, perY.z)));
            return saturate(Samples * 0.5 + 0.5 - distance);
        }

        // The surface's linear colour and the alpha a blended material is drawn with (1 for the others); a masked
        // material's pixel below its cutoff is discarded.
        float4 SurfaceColor(Fragment f, bool front)
        {
            UvSet uv0;
            uv0.Uv = f.Uv0;
            uv0.PerX = ddx_fine(f.Uv0);
            uv0.PerY = ddy_fine(f.Uv0);
            UvSet uv1;
            uv1.Uv = f.Uv1;
            uv1.PerX = ddx_fine(f.Uv1);
            uv1.PerY = ddy_fine(f.Uv1);
            float4 baseTexel = float4(1, 1, 1, 1);
            float4 metallicRoughnessTexel = float4(1, 1, 1, 1);
            float4 normalTexel = float4(0.5, 0.5, 1, 1);
            float4 occlusionTexel = float4(1, 1, 1, 1);
            float4 emissiveTexel = float4(1, 1, 1, 1);
            if ((Textures & 1) != 0) baseTexel = SampleSet(BaseColorMap, uv0, uv1, BaseTexCoord, Samplers[0]);
            if ((Textures & 2) != 0)
                metallicRoughnessTexel = SampleSet(MetallicRoughnessMap, uv0, uv1, MetallicRoughnessTexCoord, Samplers[1]);
            if ((Textures & 4) != 0) normalTexel = SampleSet(NormalMap, uv0, uv1, NormalTexCoord, Samplers[2]);
            if ((Textures & 8) != 0) occlusionTexel = SampleSet(OcclusionMap, uv0, uv1, OcclusionTexCoord, Samplers[3]);
            if ((Textures & 16) != 0) emissiveTexel = SampleSet(EmissiveMap, uv0, uv1, EmissiveTexCoord, Samplers[4]);

            float4 baseColor = f.Color * BaseColorFactor * baseTexel;
            if (AlphaMode == 1 && baseColor.a < AlphaCutoff) discard;

            float3 color;
            if (Mode == ModeUnlit)
            {
                color = baseColor.rgb;
            }
            else if (Mode == ModeNormals)
            {
                float3 n = ShadingNormal(f, front, normalTexel);
                color = float3(NormalComponent(n.x), NormalComponent(n.y), NormalComponent(n.z));
            }
            else if (Mode == ModeUvChecker)
            {
                color = Checker(f.Uv0, uv0.PerX, uv0.PerY);
            }
            else
            {
                float3 toEye = SafeNormalize(Eye.xyz - f.Position);
                float3 n = ShadingNormal(f, front, normalTexel);
                float metallic = Metallic;
                float roughness = Roughness;
                if ((Textures & 2) != 0)
                {
                    metallic *= metallicRoughnessTexel.b;
                    roughness *= metallicRoughnessTexel.g;
                }

                float occlusion = (Textures & 8) != 0 ? 1 + OcclusionStrength * (occlusionTexel.r - 1) : 1;
                float3 emissive = EmissiveFactor.xyz;
                if ((Textures & 16) != 0 && any(emissive != 0)) emissive *= emissiveTexel.rgb;
                color = Pbr(n, toEye, baseColor.rgb, metallic, roughness, occlusion, emissive);
            }

            return float4(color, AlphaMode == 2 ? saturate(baseColor.a) : 1);
        }

        bool Wireframe() { return Mode == ModeWireframe || Mode == ModeShadedWireframe; }

        // Opaque and masked surfaces: the nearest one's colour replaces what is under it.
        float4 OpaquePS(Fragment f, bool front : SV_IsFrontFace) : SV_Target
        {
            float3 perX = ddx_fine(f.Weights);
            float3 perY = ddy_fine(f.Weights);
            float4 shaded = SurfaceColor(f, front);
            float4 color = Mode == ModeWireframe ? Background : float4(shaded.rgb, 1);
            if (Wireframe())
            {
                float coverage = WireCoverage(f.Weights, perX, perY);
                color = Wire * coverage + color * (1 - Wire.a * coverage);
            }

            return color;
        }

        // Blended surfaces, drawn farthest first with premultiplied alpha over what is under them: the source over, then
        // the wire over that, folded into one premultiplied colour.
        float4 BlendPS(Fragment f, bool front : SV_IsFrontFace) : SV_Target
        {
            float3 perX = ddx_fine(f.Weights);
            float3 perY = ddy_fine(f.Weights);
            float4 source = SurfaceColor(f, front);
            float4 color = Mode == ModeWireframe ? float4(0, 0, 0, 0) : float4(source.rgb * source.a, source.a);
            if (Wireframe())
            {
                float coverage = WireCoverage(f.Weights, perX, perY);
                color = Wire * coverage + color * (1 - Wire.a * coverage);
            }

            return color;
        }

        float4 FullScreenVS(uint id : SV_VertexID) : SV_Position
        {
            float2 corner = float2((id << 1) & 2, id & 2);
            return float4(corner * float2(2, -2) + float2(-1, 1), 0, 1);
        }

        // Where the ray through the centre of frame pixel (x, y) meets the grid's plane between the near and far planes.
        bool FloorHit(float2 pixel, out float3 hit)
        {
            float ndcX = (pixel.x + 0.5) / FrameSize.x * 2 - 1;
            float ndcY = 1 - (pixel.y + 0.5) / FrameSize.y * 2;
            float4 nearPoint = mul(float4(ndcX, ndcY, 0, 1), InverseViewProjection);
            float4 farPoint = mul(float4(ndcX, ndcY, 1, 1), InverseViewProjection);
            float3 from = nearPoint.xyz / nearPoint.w;
            float3 direction = farPoint.xyz / farPoint.w - from;
            hit = from;
            if (abs(direction.y) < 1e-12) return false;
            float t = (GridPlane.x - from.y) / direction.y;
            hit = from + direction * t;
            return t >= 0 && t <= 1;
        }

        // As SoftwareFrame.DrawGrid: the floor's depth is tested against the surfaces', and its lines blended over.
        float4 GridPS(float4 position : SV_Position, out float depth : SV_Depth) : SV_Target
        {
            float2 pixel = floor(position.xy);
            float3 hit;
            float3 across;
            float3 down;
            bool onFloor = FloorHit(pixel, hit);
            bool acrossOnFloor = FloorHit(pixel + float2(1, 0), across);
            bool downOnFloor = FloorHit(pixel + float2(0, 1), down);
            float4 clip = mul(float4(hit, 1), ViewProjection);
            depth = saturate(clip.z / clip.w);
            if (!onFloor || !(clip.w > 0) || !acrossOnFloor || !downOnFloor) discard;

            float inverseCell = GridPlane.y;
            float radius = GridPlane.z;
            float2 cell = hit.xz * inverseCell;
            float2 width = (abs(across.xz - hit.xz) + abs(down.xz - hit.xz)) * inverseCell;
            float fade = saturate((radius - distance(hit.xz, GridCenter.xy)) / (0.3 * radius));
            float2 nearest = round(cell);
            float halfWidth = Samples * 0.5 + 0.5;
            float alongX = saturate(halfWidth - abs(cell.x - nearest.x) / width.x);
            float alongZ = saturate(halfWidth - abs(cell.y - nearest.y) / width.y);
            // Lines crowding closer than about seven pixels fade, and are gone at two.
            float crowdX = saturate(1 - ((width.x * Samples) - 0.15) / 0.35);
            float crowdZ = saturate(1 - ((width.y * Samples) - 0.15) / 0.35);
            float4 colorX = nearest.x == 0 ? GridZAxis : GridLine;
            float4 colorZ = nearest.y == 0 ? GridXAxis : GridLine;
            float coverX = alongX * (nearest.x == 0 ? 1 : crowdX) * fade;
            float coverZ = alongZ * (nearest.y == 0 ? 1 : crowdZ) * fade;
            float4 color = coverX >= coverZ ? colorX : colorZ;
            float cover = max(coverX, coverZ);
            if (!(cover > 0)) discard;
            return color * cover;
        }

        // Averages each target pixel's samples (premultiplied linear), then writes straight sRGB; a pixel nothing covered
        // keeps the background's own bytes.
        float4 ResolvePS(float4 position : SV_Position) : SV_Target
        {
            uint samples = (uint)Samples;
            int2 origin = int2(position.xy) * samples;
            float4 color = 0;
            [loop] for (uint y = 0; y < samples; y++)
                [loop] for (uint x = 0; x < samples; x++)
                    color += FrameImage.Load(int3(origin + int2(x, y), 0));
            color /= samples * samples;
            if (!(color.a > 0)) return BackgroundStraight;
            float3 straight = color.rgb / color.a;
            return float4(Encode(straight.r), Encode(straight.g), Encode(straight.b), saturate(color.a));
        }
        """;
}
