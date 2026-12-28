using System.Numerics;

namespace Darkraise.Models.Fbx;

/// <summary>
/// Turns FBX Lambert and Phong materials into metallic-roughness ones as Blender reads its own exporter's output: the
/// base colour is the diffuse colour times its factor (a diffuse texture replaces the colour), roughness is
/// <c>1 − √Shininess / 10</c>, the inverse of the exporter's <c>((1 − roughness) × 10)²</c>, metalness is
/// <c>ReflectionFactor</c>, and alpha is <c>1 − TransparencyFactor</c> or, when that is 0 or 1, <c>Opacity</c>. Values the
/// object does not set come from its type's property template. Textures linked to the diffuse colour, the normal map (or
/// bump) and the emissive colour fill their slots; an embedded image is preferred to a file, which is looked for at its
/// relative path, then by its name beside the model.
/// </summary>
internal sealed class FbxMaterials(
    FbxDocument document,
    ModelReadOptions options,
    ModelBudget budget,
    Action<ModelLoadNoteKind, string> note
)
{
    private const string Format = "FBX";

    private readonly Dictionary<long, int> _materials = [];
    private readonly Dictionary<long, int> _textures = [];
    private readonly Dictionary<string, int> _images = new(StringComparer.OrdinalIgnoreCase);

    public List<ModelMaterial> Materials { get; } = [];

    public List<ModelTexture> Textures { get; } = [];

    public List<ModelImage> Images { get; } = [];

    /// <summary>The index of the material made from <paramref name="material"/>, made on first use.</summary>
    public int IndexOf(FbxObject material)
    {
        if (_materials.TryGetValue(material.Id, out int index))
            return index;
        budget.Materials(1);
        index = Materials.Count;
        _materials[material.Id] = index;
        Materials.Add(Build(material));
        return index;
    }

    private ModelMaterial Build(FbxObject material)
    {
        FbxProperties properties = material.Properties;
        Vector3 diffuse = properties.Vector("DiffuseColor", properties.Vector("Diffuse", new Vector3(0.8f)));
        diffuse *= (float)properties.Number("DiffuseFactor", 1);
        double alpha = 1 - properties.Number("TransparencyFactor", 0);
        if (alpha is 0 or 1)
            alpha = properties.OwnNumber("Opacity") ?? 1 - properties.Vector("TransparentColor", Vector3.Zero).X;
        double shininess = Math.Max(0, properties.Number("Shininess", 20));
        Vector3 emissive = properties.Vector("EmissiveColor", Vector3.Zero) * (float)properties.Number("EmissiveFactor", 1);

        TextureSlot? baseColour = null;
        TextureSlot? normal = null;
        TextureSlot? emission = null;
        bool alphaTexture = false;
        foreach ((FbxObject child, string? property) in document.ChildrenOf(material.Id))
        {
            if (child.Type != "Texture" || property is null)
                continue;
            switch (property)
            {
                case "DiffuseColor" or "3dsMax|maps|texmap_diffuse":
                    baseColour ??= new TextureSlot(TextureIndex(child), 0);
                    break;
                case "NormalMap" or "Bump" or "3dsMax|maps|texmap_bump":
                    normal ??= new TextureSlot(TextureIndex(child), 0);
                    break;
                case "EmissiveColor":
                    emission ??= new TextureSlot(TextureIndex(child), 0);
                    break;
                case "TransparencyFactor" or "TransparentColor":
                    alphaTexture = true;
                    break;
                default:
                    note(
                        ModelLoadNoteKind.SkippedTexture,
                        $"The material '{ModelNotes.Short(material.Name)}' links the texture '{ModelNotes.Short(child.Name)}' to '{ModelNotes.Short(property)}', which has no slot."
                    );
                    break;
            }
        }

        // A texture on the diffuse colour replaces it, as Blender reads it: the factor still scales the texture.
        if (baseColour is not null)
            diffuse = new Vector3((float)properties.Number("DiffuseFactor", 1));
        if (emission is not null && emissive == Vector3.Zero)
            emissive = Vector3.One;
        float opacity = Math.Clamp((float)alpha, 0, 1);
        return new ModelMaterial
        {
            Name = material.Name,
            BaseColorFactor = new Vector4(diffuse, opacity),
            BaseColorTexture = baseColour,
            MetallicFactor = Math.Clamp((float)properties.Number("ReflectionFactor", 0), 0, 1),
            RoughnessFactor = Math.Clamp(1 - (float)Math.Sqrt(shininess) / 10, 0, 1),
            NormalTexture = normal,
            NormalScale = (float)properties.Number("BumpFactor", 1),
            EmissiveTexture = emission,
            EmissiveFactor = emissive,
            AlphaMode = opacity < 1 || alphaTexture ? AlphaMode.Blend : AlphaMode.Opaque,
        };
    }

    private int TextureIndex(FbxObject texture)
    {
        if (_textures.TryGetValue(texture.Id, out int index))
            return index;
        ModelBudget.Check(Textures.Count + 1L, budget.Limits.MaxMaterials, "textures");
        FbxProperties properties = texture.Properties;
        var sampler = new TextureSampler(
            TextureFilter.Linear,
            TextureMinFilter.LinearMipmapLinear,
            properties.Integer("WrapModeU", 0) == 1 ? TextureWrap.ClampToEdge : TextureWrap.Repeat,
            properties.Integer("WrapModeV", 0) == 1 ? TextureWrap.ClampToEdge : TextureWrap.Repeat
        );
        index = Textures.Count;
        _textures[texture.Id] = index;
        Textures.Add(new ModelTexture(ImageIndex(texture), sampler));
        return index;
    }

    private int? ImageIndex(FbxObject texture)
    {
        FbxObject? video = document
            .ChildrenOf(texture.Id)
            .Select(link => link.Child)
            .FirstOrDefault(child => child.Type == "Video");
        if (
            video?.Node.Child("Content") is { Properties.Length: > 0 } content
            && content.Properties[0] is byte[] { Length: > 0 } bytes
        )
        {
            string key = $"#video:{video.Id}";
            if (_images.TryGetValue(key, out int embedded))
                return embedded;
            budget.ImageBytes(bytes.Length);
            return Add(
                key,
                new ModelImage
                {
                    Name = video.Name,
                    MimeType = ModelFiles.Sniff(bytes),
                    Data = bytes,
                }
            );
        }

        string?[] names =
        [
            texture.Node.ChildText("RelativeFilename"),
            texture.Node.ChildText("FileName"),
            video?.Node.ChildText("RelativeFilename"),
            video?.Node.ChildText("Filename"),
        ];
        List<string> candidates = [];
        foreach (string? name in names)
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;
            string path = name.Replace('\\', '/');
            if (IsRelative(path))
                candidates.Add(path);
            string file = Path.GetFileName(path);
            if (file.Length > 0)
                candidates.Add(file);
        }

        if (candidates.Count == 0)
            return null;
        foreach (string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_images.TryGetValue(candidate, out int known))
                return known;
            if (ModelFiles.Read(options, budget, candidate, null, Format) is { } data)
                return Add(
                    candidate,
                    new ModelImage
                    {
                        Name = texture.Name,
                        MimeType = ModelFiles.Sniff(data),
                        Uri = candidate,
                        Data = data,
                    }
                );
        }

        string missing = candidates[0];
        if (_images.TryGetValue(missing, out int absent))
            return absent;
        note(
            ModelLoadNoteKind.MissingFile,
            $"The texture '{ModelNotes.Short(texture.Name)}' names '{ModelNotes.Short(missing)}', which was not found."
        );
        return Add(missing, new ModelImage { Name = texture.Name, Uri = missing });
    }

    private int Add(string key, ModelImage image)
    {
        ModelBudget.Check(Images.Count + 1L, budget.Limits.MaxImages, "images");
        if (image.Data.Length > 0 && image.MimeType is null)
            note(
                ModelLoadNoteKind.UnsupportedImage,
                $"The image '{ModelNotes.Short(image.Uri ?? image.Name)}' is neither PNG nor JPEG."
            );
        int index = Images.Count;
        _images[key] = index;
        Images.Add(image);
        return index;
    }

    // An absolute path, a drive or a scheme never resolves: only a path relative to the model's folder does.
    private static bool IsRelative(string path) =>
        path.Length > 0 && path[0] != '/' && !path.Contains(':', StringComparison.Ordinal);
}
