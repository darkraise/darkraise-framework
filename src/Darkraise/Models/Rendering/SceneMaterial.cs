using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Models.Rendering;

/// <summary>A material as the software renderer draws it: its factors and its decoded textures.</summary>
internal sealed class SceneMaterial
{
    public Vector4 BaseColorFactor { get; init; } = Vector4.One;

    public TextureBinding? BaseColor { get; init; }

    public float MetallicFactor { get; init; } = 1;

    public float RoughnessFactor { get; init; } = 1;

    public TextureBinding? MetallicRoughness { get; init; }

    public TextureBinding? Normal { get; init; }

    public float NormalScale { get; init; } = 1;

    public TextureBinding? Occlusion { get; init; }

    public float OcclusionStrength { get; init; } = 1;

    public Vector3 EmissiveFactor { get; init; }

    public TextureBinding? Emissive { get; init; }

    public bool DoubleSided { get; init; }

    public AlphaMode AlphaMode { get; init; }

    public float AlphaCutoff { get; init; } = 0.5f;

    /// <summary>The model's materials and then the default one; each image is decoded once per colour encoding.</summary>
    public static SceneMaterial[] Build(
        Model model,
        CodecRegistry codecs,
        DecodeLimits limits,
        List<ModelLoadNote> notes,
        CancellationToken cancellationToken
    )
    {
        var textures = new TextureLoader(model, codecs, limits, notes, cancellationToken);
        var materials = new SceneMaterial[model.Materials.Count + 1];
        for (int i = 0; i < model.Materials.Count; i++)
        {
            ModelMaterial material = model.Materials[i];
            materials[i] = new SceneMaterial
            {
                BaseColorFactor = material.BaseColorFactor,
                BaseColor = textures.Bind(material.BaseColorTexture, srgb: true, $"material {i} base colour"),
                MetallicFactor = material.MetallicFactor,
                RoughnessFactor = material.RoughnessFactor,
                MetallicRoughness = textures.Bind(material.MetallicRoughnessTexture, srgb: false, $"material {i} metallic-roughness"),
                Normal = textures.Bind(material.NormalTexture, srgb: false, $"material {i} normal"),
                NormalScale = material.NormalScale,
                Occlusion = textures.Bind(material.OcclusionTexture, srgb: false, $"material {i} occlusion"),
                OcclusionStrength = material.OcclusionStrength,
                EmissiveFactor = material.EmissiveFactor,
                Emissive = textures.Bind(material.EmissiveTexture, srgb: true, $"material {i} emissive"),
                DoubleSided = material.DoubleSided,
                AlphaMode = material.AlphaMode,
                AlphaCutoff = material.AlphaCutoff,
            };
        }

        materials[^1] = new SceneMaterial();
        return materials;
    }

    private sealed class TextureLoader(
        Model model,
        CodecRegistry codecs,
        DecodeLimits limits,
        List<ModelLoadNote> notes,
        CancellationToken cancellationToken
    )
    {
        private readonly Dictionary<(int Image, bool Srgb), SoftwareTexture?> _decoded = [];
        private readonly HashSet<int> _reported = [];

        public TextureBinding? Bind(TextureSlot? slot, bool srgb, string use)
        {
            if (slot is not { } s || (uint)s.Texture >= (uint)model.Textures.Count)
                return null;
            if (s.TexCoord is < 0 or > 1)
            {
                notes.Add(
                    new ModelLoadNote(
                        ModelLoadNoteKind.SkippedAttribute,
                        $"The {use} texture uses texture coordinate set {s.TexCoord}; only sets 0 and 1 are drawn, so it is left out."
                    )
                );
                return null;
            }

            ModelTexture texture = model.Textures[s.Texture];
            if (texture.Image is not int image || (uint)image >= (uint)model.Images.Count)
                return null;
            if (!_decoded.TryGetValue((image, srgb), out SoftwareTexture? decoded))
                _decoded[(image, srgb)] = decoded = Decode(image, srgb);
            return decoded is null ? null : new TextureBinding(decoded, texture.Sampler, s.TexCoord);
        }

        private SoftwareTexture? Decode(int index, bool srgb)
        {
            ModelImage image = model.Images[index];
            if (image.Data.IsEmpty)
                return null;
            try
            {
                using PixelBuffer pixels = codecs.DecodeToBuffer(
                    ByteSource.FromMemory(image.Data),
                    limits: limits,
                    target: PixelFormat.Rgba8,
                    cancellationToken: cancellationToken
                );
                return SoftwareTexture.Create(pixels, srgb, cancellationToken);
            }
            catch (Exception exception) when (exception is ImagingException or InvalidDataException or EndOfStreamException)
            {
                if (_reported.Add(index))
                    notes.Add(
                        new ModelLoadNote(
                            ModelLoadNoteKind.UndecodableImage,
                            $"Image {index} ({image.Name ?? image.Uri ?? "embedded"}) could not be decoded: {exception.Message}"
                        )
                    );
                return null;
            }
        }
    }
}

/// <summary>A material's decoded texture, how it is sampled and with which texture coordinate set.</summary>
internal sealed record TextureBinding(SoftwareTexture Texture, TextureSampler Sampler, int TexCoord);
