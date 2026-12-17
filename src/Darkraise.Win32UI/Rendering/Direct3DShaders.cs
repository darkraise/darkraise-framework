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
        byte[] Resolve,
        byte[] ShadowVertex,
        byte[] ShadowPixel
    );

    /// <summary>
    /// The folder compiled shaders are kept in between runs, or null to compile them in every process. Read once, when
    /// the shaders are first needed.
    /// </summary>
    public static string? CacheDirectory { get; set; }

    private const int ShaderCount = 9;

    private static Compiled? Compile()
    {
        // The surface shaders take many seconds to compile: with a cache folder that is paid once per version of the
        // source. A file that is missing, cut short or changed is compiled again.
        string? file = null;
        byte[] key = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Source + "|" + OptimizationLevel3));
        string name = $"direct3d-{Convert.ToHexString(key, 0, 8)}.bin";
        // The shaders of this version of the source, compiled when it was written and shipped inside the assembly: the
        // first start on a machine draws shadows at once instead of compiling for many seconds.
        if (Shipped(name) is { } shipped)
            return shipped;
        if (CacheDirectory is { Length: > 0 } directory)
        {
            file = Path.Combine(directory, name);
            if (ReadCache(file) is { } cached)
                return cached;
        }

        Compiled? compiled = CompileAll();
        if (compiled is not null && file is not null)
            WriteCache(file, compiled);
        return compiled;
    }

    private static byte[][] Blobs(Compiled c) =>
        [c.SceneVertex, c.SceneGeometry, c.Opaque, c.Blend, c.FullScreen, c.Grid, c.Resolve, c.ShadowVertex, c.ShadowPixel];

    /// <summary>The embedded resource that holds the shaders compiled from this source, or null when none matches it.</summary>
    /// <remarks>
    /// After changing <see cref="Source"/>, run the app once with a shader cache folder and copy the new
    /// <c>direct3d-*.bin</c> from it into <c>Rendering\Shaders</c> in place of the old one.
    /// </remarks>
    private static Compiled? Shipped(string name)
    {
        using Stream? stream = typeof(Direct3DShaders).Assembly.GetManifestResourceStream(
            "Darkraise.Win32UI.Rendering.Shaders." + name
        );
        if (stream is null)
            return null;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return Parse(copy.ToArray());
    }

    private static Compiled? ReadCache(string file)
    {
        try
        {
            return File.Exists(file) ? Parse(File.ReadAllBytes(file)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Compiled? Parse(byte[] all)
    {
        const int HashLength = 32;
        if (all.Length <= HashLength)
            return null;
        ReadOnlySpan<byte> body = all.AsSpan(0, all.Length - HashLength);
        if (!System.Security.Cryptography.SHA256.HashData(body).AsSpan().SequenceEqual(all.AsSpan(all.Length - HashLength)))
            return null;
        var code = new byte[ShaderCount][];
        int at = 0;
        for (int i = 0; i < ShaderCount; i++)
        {
            if (body.Length - at < 4)
                return null;
            int length = BitConverter.ToInt32(body.Slice(at, 4));
            at += 4;
            if (length <= 0 || length > body.Length - at)
                return null;
            code[i] = body.Slice(at, length).ToArray();
            at += length;
        }

        return at == body.Length
            ? new Compiled(code[0], code[1], code[2], code[3], code[4], code[5], code[6], code[7], code[8])
            : null;
    }

    private static void WriteCache(string file, Compiled compiled)
    {
        try
        {
            using var body = new MemoryStream();
            foreach (byte[] blob in Blobs(compiled))
            {
                body.Write(BitConverter.GetBytes(blob.Length));
                body.Write(blob);
            }

            body.Write(System.Security.Cryptography.SHA256.HashData(body.ToArray()));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // Written beside and moved into place, so another process never reads half a file.
            string temporary = $"{file}.{Environment.ProcessId}.tmp";
            File.WriteAllBytes(temporary, body.ToArray());
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The cache only saves time.
        }
    }

    private static Compiled? CompileAll()
    {
        try
        {
            // Each shader is compiled on its own thread: the surface shaders take seconds, and the compiler is
            // free-threaded.
            (string Entry, string Target)[] shaders =
            [
                ("SceneVS", "vs_5_0"),
                ("SceneGS", "gs_5_0"),
                ("OpaquePS", "ps_5_0"),
                ("BlendPS", "ps_5_0"),
                ("FullScreenVS", "vs_5_0"),
                ("GridPS", "ps_5_0"),
                ("ResolvePS", "ps_5_0"),
                ("ShadowVS", "vs_5_0"),
                ("ShadowPS", "ps_5_0"),
            ];
            var code = new byte[shaders.Length][];
            try
            {
                Parallel.For(0, shaders.Length, i => code[i] = CompileOne(shaders[i].Entry, shaders[i].Target));
            }
            catch (AggregateException exception) when (exception.InnerExceptions.Count > 0)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerExceptions[0]).Throw();
            }

            return new Compiled(code[0], code[1], code[2], code[3], code[4], code[5], code[6], code[7], code[8]);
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
                OptimizationLevel3,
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
        public System.Numerics.Matrix4x4 ShadowMatrix;
        public System.Numerics.Vector4 ShadowKernel;
        public System.Numerics.Vector4 ShadowBias;
    }

    /// <summary>The shadow map's width and height in texels; the HLSL <c>ShadowSize</c> is the same number.</summary>
    public const int ShadowMapSize = 2048;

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
            float4x4 ShadowMatrix;     // model space to the key light's clip space: x and y in -1..1, z in 0..1 along the light
            float4 ShadowKernel;       // the filter's radius in texels along x and y, the shadows' strength (0: none)
            float4 ShadowBias;         // a texel's size in model space, the depth bias in the map's z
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

        // A scene posed here and not on the CPU (ScenePose): each vertex's matrices and targets, the targets' deltas,
        // three rows per matrix, and the targets' weights. Unbound for a scene whose vertices are posed already.
        struct PoseVertex
        {
            uint4 Joints;
            float4 Weights;
            uint4 Targets;
        };
        struct Delta
        {
            float3 Position;
            float3 Normal;
        };
        StructuredBuffer<PoseVertex> PoseVertices : register(t20);
        StructuredBuffer<Delta> Deltas : register(t21);
        StructuredBuffer<float4> Palette : register(t22);
        StructuredBuffer<float> TargetWeights : register(t23);

        Vertex Posed(uint id)
        {
            Vertex v = Vertices[id];
            uint count, stride;
            PoseVertices.GetDimensions(count, stride);
            if (count == 0)
                return v;
            PoseVertex pose = PoseVertices[id];
            [loop]
            for (uint t = 0; t < pose.Targets.y; t++)
            {
                float w = TargetWeights[pose.Targets.z + t];
                if (w != 0)
                {
                    Delta d = Deltas[pose.Targets.x + (t * pose.Targets.w)];
                    v.Position += d.Position * w;
                    v.Normal += d.Normal * w;
                }
            }
            float4 row[3];
            [unroll]
            for (uint r = 0; r < 3; r++)
                row[r] = (Palette[(pose.Joints.x * 3) + r] * pose.Weights.x) + (Palette[(pose.Joints.y * 3) + r] * pose.Weights.y)
                    + (Palette[(pose.Joints.z * 3) + r] * pose.Weights.z) + (Palette[(pose.Joints.w * 3) + r] * pose.Weights.w);
            float4 p = float4(v.Position, 1);
            v.Position = float3(dot(p, row[0]), dot(p, row[1]), dot(p, row[2]));
            float3 n = float3(dot(v.Normal, row[0].xyz), dot(v.Normal, row[1].xyz), dot(v.Normal, row[2].xyz));
            float3 tangent = float3(dot(v.Tangent.xyz, row[0].xyz), dot(v.Tangent.xyz, row[1].xyz), dot(v.Tangent.xyz, row[2].xyz));
            float nl = length(n), tl = length(tangent);
            v.Normal = nl > 0 ? n / nl : 0;
            v.Tangent.xyz = tl > 0 ? tangent / tl : 0;
            return v;
        }
        Texture2D BaseColorMap : register(t1);
        Texture2D MetallicRoughnessMap : register(t2);
        Texture2D NormalMap : register(t3);
        Texture2D OcclusionMap : register(t4);
        Texture2D EmissiveMap : register(t5);
        Texture2D<float4> FrameImage : register(t6);
        Texture2D<float> ShadowMap : register(t7);
        static const float ShadowSize = 2048;
        static const float CreaseBias = 0.35; // the slope of an inward fold whose faces do not shadow each other
        static const float FloorShade = 0.6; // how dark a full shadow is on the floor, which shows the background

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
            Vertex v = Posed(id);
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

        float Fraction(float value) { return value - floor(value); }

        // Whether the shadow map's texel leaves a point at this depth lit; outside the map nothing casts.
        float LitTexel(int2 texel, float depth)
        {
            if (any(texel < 0) || any(texel >= (int)ShadowSize)) return 1;
            return depth <= ShadowMap.Load(int3(texel, 0)) ? 1 : 0;
        }

        // The four texels around a point of the map, compared then blended, so an edge moves smoothly across a texel.
        float LitTap(float2 at, float depth)
        {
            float2 corner = floor(at - 0.5);
            float2 blend = at - 0.5 - corner;
            int2 texel = int2(corner);
            float top = lerp(LitTexel(texel, depth), LitTexel(texel + int2(1, 0), depth), blend.x);
            float bottom = lerp(LitTexel(texel + int2(0, 1), depth), LitTexel(texel + int2(1, 1), depth), blend.x);
            return lerp(top, bottom, blend.y);
        }

        static const float2 ShadowDisc[16] =
        {
            float2(-0.94201624, -0.39906216), float2(0.94558609, -0.76890725), float2(-0.094184101, -0.92938870),
            float2(0.34495938, 0.29387760), float2(-0.91588581, 0.45771432), float2(-0.81544232, -0.87912464),
            float2(-0.38277543, 0.27676845), float2(0.97484398, 0.75648379), float2(0.44323325, -0.97511554),
            float2(0.53742981, -0.47373420), float2(-0.26496911, -0.41893023), float2(0.79197514, 0.19090188),
            float2(-0.24188840, 0.99706507), float2(-0.81409955, 0.91437590), float2(0.19984126, 0.78641367),
            float2(0.14383161, -0.14100790)
        };

        // A point of model space in the shadow map: x and y in texels, z the depth along the light.
        float3 ShadowPoint(float3 position)
        {
            float4 clip = mul(float4(position, 1), ShadowMatrix);
            return float3(float2(clip.x * 0.5 + 0.5, 0.5 - clip.y * 0.5) * ShadowSize, clip.z);
        }

        // What the key light's shadow leaves of it at a point of a surface with this unit normal: 1 in the light, down
        // to 1 - the shadows' strength. perX and perY are the change of the point's ShadowPoint across one pixel: they
        // give the depth of the surface's own plane under each comparison, so a wide filter does not find the surface
        // behind itself, and a little more per texel of reach, so the next face of a shallow inward fold is not found
        // either. The point is also moved off the surface by `lift` texels where the light grazes it and compared
        // a slope-scaled bias nearer the light. The comparisons are spread over a disc, turned per pixel so its steps
        // become grain the supersampling averages.
        float KeyLight(float3 position, float3 normal, float lift, float3 perX, float3 perY, float2 pixel)
        {
            float nDotL = saturate(dot(normal, LightToward[0].xyz));
            float slope = min(sqrt(1 - nDotL * nDotL) / max(nDotL, 1e-3), 8);
            float3 at = ShadowPoint(position + normal * (ShadowBias.x * lift * (1 - nDotL)));
            float depth = at.z - ShadowBias.y * (1 + slope);
            float2 radius = ShadowKernel.xy;
            if (max(radius.x, radius.y) < 0.25) return 1 - ShadowKernel.z * (1 - LitTap(at.xy, depth));

            // The plane's depth per texel along x and y, no steeper than the slope the bias is bounded by.
            float determinant = perX.x * perY.y - perX.y * perY.x;
            float2 plane = float2(perY.y * perX.z - perX.y * perY.z, perX.x * perY.z - perY.x * perX.z);
            plane = abs(determinant) > 1e-12 ? plane / determinant : float2(0, 0);
            plane = clamp(plane, -8 * ShadowBias.y, 8 * ShadowBias.y);
            float angle = 2 * Pi * Fraction(52.9829189 * Fraction(dot(floor(pixel), float2(0.06711056, 0.00583715))));
            float2 turn = float2(cos(angle), sin(angle));
            float lit = 0;
            [loop] for (uint i = 0; i < 16; i++)
            {
                float2 d = ShadowDisc[i];
                float2 offset = float2(d.x * turn.x - d.y * turn.y, d.x * turn.y + d.y * turn.x) * radius;
                lit += LitTap(at.xy + offset, depth + min(dot(offset, plane), 0) - CreaseBias * ShadowBias.y * length(offset));
            }

            return 1 - ShadowKernel.z * (1 - lit / 16);
        }

        // PbrShading.Shade; the first light, the key, is scaled by keyLight, what its shadow leaves of it.
        float3 Pbr(float3 n, float3 v, float3 baseColor, float metallic, float roughness, float occlusion, float3 emissive,
            float keyLight)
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
                float3 lit = (diffuse + fresnel * (Pi * distribution * visibility)) * LightRadiance[i].xyz * nDotL;
                result += i == 0 ? lit * keyLight : lit;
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
            float3 shadowPoint = ShadowPoint(f.Position);
            float3 shadowPerX = ddx_fine(shadowPoint);
            float3 shadowPerY = ddy_fine(shadowPoint);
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
                float keyLight = 1;
                if (ShadowKernel.z > 0)
                {
                    float3 face = SafeNormalize(f.Face);
                    if (!front) face = -face;
                    keyLight = KeyLight(f.Position, face, 1.5, shadowPerX, shadowPerY, f.Clip.xy);
                }

                color = Pbr(n, toEye, baseColor.rgb, metallic, roughness, occlusion, emissive, keyLight);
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

        struct Caster
        {
            float4 Clip : SV_Position;
            float2 Uv0 : TEXCOORD0;
            float2 Uv1 : TEXCOORD1;
            float Alpha : COLOR;
        };

        // The shadow map's pass: the posed vertices as the key light sees them.
        Caster ShadowVS(uint id : SV_VertexID)
        {
            Vertex v = Posed(id);
            Caster c;
            c.Clip = mul(float4(v.Position, 1), ShadowMatrix);
            c.Uv0 = v.Uv0;
            c.Uv1 = v.Uv1;
            c.Alpha = v.Color.a;
            return c;
        }

        // The depth along the light of what casts; a masked material casts only where it is drawn.
        float ShadowPS(Caster c) : SV_Target
        {
            UvSet uv0;
            uv0.Uv = c.Uv0;
            uv0.PerX = ddx_fine(c.Uv0);
            uv0.PerY = ddy_fine(c.Uv0);
            UvSet uv1;
            uv1.Uv = c.Uv1;
            uv1.PerX = ddx_fine(c.Uv1);
            uv1.PerY = ddy_fine(c.Uv1);
            if (AlphaMode == 1)
            {
                float alpha = c.Alpha * BaseColorFactor.a;
                if ((Textures & 1) != 0) alpha *= SampleSet(BaseColorMap, uv0, uv1, BaseTexCoord, Samplers[0]).a;
                if (alpha < AlphaCutoff) discard;
            }

            return c.Clip.z;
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
            // The model's shadow darkens the floor under the lines, in the same pass, so the two cannot fight for depth.
            float shade = 0;
            if (ShadowKernel.z > 0)
            {
                float3 at = ShadowPoint(hit);
                float3 up = float3(0, LightToward[0].y < 0 ? -1 : 1, 0);
                shade = (1 - KeyLight(hit, up, 1, ShadowPoint(across) - at, ShadowPoint(down) - at, position.xy)) * FloorShade;
            }

            if (!(cover > 0) && !(shade > 0)) discard;
            float4 lines = color * cover;
            return lines + float4(0, 0, 0, shade) * (1 - lines.a);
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
