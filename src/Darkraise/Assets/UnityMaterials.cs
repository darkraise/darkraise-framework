using System.Numerics;
using System.Text;
using Darkraise.Models;
using static Darkraise.Assets.UnityYaml;

namespace Darkraise.Assets;

/// <summary>
/// Gives a model in a Unity project the materials Unity would give it. The model's <c>.meta</c> decides: with Material
/// Creation Mode None every material is Unity's default one; a material its <c>externalObjects</c> remap names is read
/// from the <c>.mat</c> file of the remapped GUID; in the legacy external-materials mode (<c>materialLocation: 0</c>) the
/// <c>.mat</c> file is looked for by name (the diffuse texture's, the material's or the model's and the material's) in
/// <c>Materials</c> folders, beside the model, then up to <c>Assets</c>, then anywhere in the project; any other material
/// stays the model's own. A <c>.mat</c> file overrides only what it sets under the Standard or URP Lit property names.
/// </summary>
public static class UnityMaterials
{
    /// <summary>The <see cref="ModelMaterial.Source"/> of Unity's default material.</summary>
    public const string DefaultMaterialSource = "Unity default material";

    private const long MaxFileLength = 16 * 1024 * 1024;
    private const string MaterialType = "UnityEngine:Material";

    private static readonly string[] KnownProperties =
    [
        "_BaseColor",
        "_Color",
        "_BaseMap",
        "_MainTex",
        "_Metallic",
        "_Smoothness",
        "_Glossiness",
        "_MetallicGlossMap",
        "_SpecGlossMap",
        "_BumpMap",
        "_BumpScale",
        "_OcclusionMap",
        "_OcclusionStrength",
        "_EmissionColor",
        "_EmissionMap",
        "_Surface",
        "_AlphaClip",
        "_Mode",
        "_Cutoff",
        "_Cull",
    ];

    /// <summary>
    /// The model at <paramref name="modelPath"/>, read as <paramref name="model"/>, with the materials Unity gives it;
    /// <paramref name="model"/> itself when the path is in no Unity project of <paramref name="catalog"/>, has no
    /// readable model importer <c>.meta</c>, or no material changes and nothing is to be reported. What does not
    /// resolve is added to the load report as <see cref="ModelLoadNoteKind.UnresolvedMaterial"/> notes, and a texture
    /// that cannot be found or read as <see cref="ModelLoadNoteKind.MissingFile"/>.
    /// </summary>
    /// <param name="model">The model as its file describes it.</param>
    /// <param name="modelPath">The model's full path.</param>
    /// <param name="catalog">The catalogue holding the model's project: it finds assets by GUID and <c>.mat</c> files by name.</param>
    /// <param name="limits">The limits the textures read are charged to, with the model's own images; the defaults when null.</param>
    public static Model Apply(Model model, string modelPath, AssetCatalog catalog, ModelLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(modelPath);
        ArgumentNullException.ThrowIfNull(catalog);
        string fullPath = Path.GetFullPath(modelPath);
        if (ProjectOf(catalog, fullPath) is not { } project)
            return model;
        if (ReadText(fullPath + UnityMeta.Extension) is not { } meta || ReadImporter(meta) is not { } importer)
            return model;

        return new Resolution(model, fullPath, project, catalog, limits ?? ModelLimits.Default).Apply(importer);
    }

    // The root of the deepest Unity project of the catalogue whose Assets folder holds the path.
    private static string? ProjectOf(AssetCatalog catalog, string path)
    {
        string? found = null;
        foreach (string relative in catalog.UnityProjects)
        {
            string root = Path.GetFullPath(relative.Length == 0 ? catalog.Root : Path.Join(catalog.Root, relative));
            string assets = Path.Join(root, "Assets") + Path.DirectorySeparatorChar;
            if (path.StartsWith(assets, StringComparison.OrdinalIgnoreCase) && (found is null || root.Length > found.Length))
                found = root;
        }

        return found;
    }

    private static string? ReadText(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length <= MaxFileLength ? File.ReadAllText(path, Encoding.UTF8) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A model importer's material settings, with Unity's defaults for the keys an older .meta leaves out.</summary>
    internal sealed record Importer(
        int ImportMode,
        int Location,
        int NameRule,
        int Search,
        IReadOnlyDictionary<string, string> Remap
    );

    internal static Importer? ReadImporter(string text)
    {
        List<Line> lines = Lines(text);
        int start = lines.FindIndex(line => line.Indent == 0 && line.Key == "ModelImporter");
        if (start < 0)
            return null;

        int end = BlockEnd(lines, start);
        int importMode = 1,
            location = 0,
            nameRule = 0,
            search = 1;
        var remap = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = start + 1; i < end; i++)
        {
            if (lines[i].Indent != 2 || lines[i].IsItem)
                continue;
            if (lines[i].Key == "materials")
            {
                for (int j = i + 1; j < end && lines[j].Indent > 2; j++)
                {
                    if (lines[j].Indent != 4 || Integer(lines[j].Value) is not int value)
                        continue;
                    switch (lines[j].Key)
                    {
                        case "materialImportMode":
                            importMode = value;
                            break;
                        case "importMaterials":
                            importMode = value == 0 ? 0 : importMode;
                            break;
                        case "materialLocation":
                            location = value;
                            break;
                        case "materialName":
                            nameRule = value;
                            break;
                        case "materialSearch":
                            search = value;
                            break;
                    }
                }
            }
            else if (lines[i].Key == "externalObjects")
            {
                ReadRemap(lines, i, BlockEnd(lines, i), remap);
            }
        }

        return new Importer(importMode, location, nameRule, search, remap);
    }

    // Each item: "first:" holding type, assembly and name, then "second: {fileID: …, guid: …, type: 2}".
    private static void ReadRemap(List<Line> lines, int start, int end, Dictionary<string, string> remap)
    {
        int indent = lines[start].Indent;
        for (int i = start + 1; i < end; i++)
        {
            if (!lines[i].IsItem || lines[i].Indent != indent)
                continue;
            string? type = null,
                name = null,
                guid = null;
            for (int j = i + 1; j < end && !(lines[j].IsItem && lines[j].Indent == indent); j++)
            {
                Line line = lines[j];
                switch (line.Key)
                {
                    case "type":
                        type = Scalar(line.Value);
                        break;
                    case "name":
                        name = Scalar(line.Value);
                        break;
                    case "second":
                        guid = Pairs(line.Value)?.GetValueOrDefault("guid");
                        break;
                }
            }

            if (type == MaterialType && name is not null && guid is not null && UnityMeta.IsGuid(guid.ToLowerInvariant()))
                remap.TryAdd(name, guid.ToLowerInvariant());
        }
    }

    /// <summary>One texture property of a <c>.mat</c> file: the texture's GUID (null for none) and its tiling and offset.</summary>
    internal sealed record TextureProperty(string? Guid, Vector2 Scale, Vector2 Offset);

    /// <summary>The saved properties of a <c>.mat</c> file.</summary>
    internal sealed record MaterialFile(
        IReadOnlyDictionary<string, double> Floats,
        IReadOnlyDictionary<string, Vector4> Colors,
        IReadOnlyDictionary<string, TextureProperty> Textures,
        IReadOnlySet<string> Keywords
    );

    /// <summary>The material a <c>.mat</c> file's text holds, or why it cannot be read.</summary>
    internal static MaterialFile? ReadMaterial(string text, out string? error)
    {
        error = null;
        List<Line> lines = Lines(text);
        int start = lines.FindIndex(line => line.Indent == 0 && line.Key == "Material");
        if (start < 0)
        {
            error = "it holds no material";
            return null;
        }

        int end = BlockEnd(lines, start);
        var floats = new Dictionary<string, double>(StringComparer.Ordinal);
        var colors = new Dictionary<string, Vector4>(StringComparer.Ordinal);
        var textures = new Dictionary<string, TextureProperty>(StringComparer.Ordinal);
        var keywords = new HashSet<string>(StringComparer.Ordinal);
        for (int i = start + 1; i < end; i++)
        {
            Line line = lines[i];
            if (line.Indent != 2 || line.IsItem)
                continue;
            switch (line.Key)
            {
                case "m_ShaderKeywords":
                    keywords.UnionWith(Scalar(line.Value).Split(' ', StringSplitOptions.RemoveEmptyEntries));
                    break;
                case "m_ValidKeywords":
                    ReadKeywords(lines, i, end, keywords);
                    break;
                case "m_SavedProperties":
                    int propertiesEnd = BlockEnd(lines, i);
                    for (int j = i + 1; j < propertiesEnd; j++)
                    {
                        if (lines[j].Indent != 4 || lines[j].IsItem)
                            continue;
                        int listEnd = BlockEnd(lines, j);
                        foreach ((string name, string value, int bodyStart, int bodyEnd) in Items(lines, j, listEnd))
                        {
                            switch (lines[j].Key)
                            {
                                case "m_Floats" when Number(value) is double number:
                                    floats.TryAdd(name, number);
                                    break;
                                case "m_Colors" when Map(value) is { } map:
                                    colors.TryAdd(
                                        name,
                                        new Vector4(
                                            (float)map.GetValueOrDefault("r"),
                                            (float)map.GetValueOrDefault("g"),
                                            (float)map.GetValueOrDefault("b"),
                                            (float)map.GetValueOrDefault("a", 1)
                                        )
                                    );
                                    break;
                                case "m_TexEnvs":
                                    textures.TryAdd(name, ReadTexture(lines, bodyStart, bodyEnd));
                                    break;
                            }
                        }

                        j = listEnd - 1;
                    }

                    i = propertiesEnd - 1;
                    break;
            }
        }

        return new MaterialFile(floats, colors, textures, keywords);
    }

    private static void ReadKeywords(List<Line> lines, int start, int end, HashSet<string> keywords)
    {
        string inline = lines[start].Value.Trim();
        if (inline.Length >= 2 && inline[0] == '[' && inline[^1] == ']')
        {
            keywords.UnionWith(inline[1..^1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            return;
        }

        for (int i = start + 1; i < end && lines[i].Indent == lines[start].Indent && lines[i].IsItem; i++)
            keywords.Add(Scalar(lines[i].Value));
    }

    // The items of a saved-property list, in either layout: "- _Name: value" with the texture's fields below it, or the
    // older "- first: {name: _Name}" with "second:" holding the value or the texture's fields.
    private static IEnumerable<(string Name, string Value, int BodyStart, int BodyEnd)> Items(List<Line> lines, int list, int end)
    {
        int indent = lines[list].Indent;
        for (int i = list + 1; i < end; i++)
        {
            if (!lines[i].IsItem || lines[i].Indent != indent)
                continue;
            int itemEnd = i + 1;
            while (itemEnd < end && !(lines[itemEnd].IsItem && lines[itemEnd].Indent == indent))
                itemEnd++;
            if (i + 1 >= itemEnd)
                continue;
            Line first = lines[i + 1];
            if (first.Key != "first")
            {
                yield return (first.Key, first.Value, i + 2, itemEnd);
                continue;
            }

            string? name = null;
            for (int j = i + 2; j < itemEnd; j++)
            {
                if (lines[j].Key == "name" && lines[j].Indent > first.Indent)
                    name = Scalar(lines[j].Value);
                else if (lines[j].Key == "second" && lines[j].Indent == first.Indent && name is not null)
                {
                    yield return (name, lines[j].Value, j + 1, itemEnd);
                    break;
                }
            }
        }
    }

    private static TextureProperty ReadTexture(List<Line> lines, int start, int end)
    {
        string? guid = null;
        Vector2 scale = Vector2.One,
            offset = Vector2.Zero;
        for (int i = start; i < end; i++)
        {
            switch (lines[i].Key)
            {
                case "m_Texture" when Pairs(lines[i].Value) is { } texture:
                    if (
                        texture.GetValueOrDefault("fileID") is { } id
                        && id != "0"
                        && texture.GetValueOrDefault("guid") is { } value
                    )
                        guid = value.ToLowerInvariant();
                    break;
                case "m_Scale" when Map(lines[i].Value) is { } map:
                    scale = new Vector2((float)map.GetValueOrDefault("x", 1), (float)map.GetValueOrDefault("y", 1));
                    break;
                case "m_Offset" when Map(lines[i].Value) is { } map:
                    offset = new Vector2((float)map.GetValueOrDefault("x"), (float)map.GetValueOrDefault("y"));
                    break;
            }
        }

        return new TextureProperty(guid, scale, offset);
    }

    // Unity's serialized colours are gamma; a project in linear colour space converts them before shading.
    private static float Linear(float gamma) => gamma <= 0.04045f ? gamma / 12.92f : MathF.Pow((gamma + 0.055f) / 1.055f, 2.4f);

    private static Vector3 Linear(Vector4 gamma) => new(Linear(gamma.X), Linear(gamma.Y), Linear(gamma.Z));

    // One application: the model's lists grow by the textures and images the .mat files add.
    private sealed class Resolution(Model model, string modelPath, string project, AssetCatalog catalog, ModelLimits limits)
    {
        private readonly List<ModelTexture> _textures = [.. model.Textures];
        private readonly List<ModelImage> _images = [.. model.Images];
        private readonly List<ModelLoadNote> _notes = [];
        private readonly Dictionary<string, (MaterialFile? File, string? Error)> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int?> _texturesByGuid = new(StringComparer.Ordinal);
        private long _imageBytes = model.Images.Sum(image => (long)image.Data.Length);

        public Model Apply(Importer importer)
        {
            var materials = new ModelMaterial[model.Materials.Count];
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                ModelMaterial own = model.Materials[i];
                materials[i] = Resolve(own, importer);
                changed |= !ReferenceEquals(materials[i], own);
            }

            if (!changed && _notes.Count == 0)
                return model;
            return new Model
            {
                Nodes = model.Nodes,
                SceneRoots = model.SceneRoots,
                Meshes = model.Meshes,
                Materials = materials,
                Textures = _textures,
                Images = _images,
                Skins = model.Skins,
                Animations = model.Animations,
                Report = new ModelLoadReport([.. model.Report.Notes, .. _notes]),
            };
        }

        private ModelMaterial Resolve(ModelMaterial own, Importer importer)
        {
            if (importer.ImportMode == 0)
                return Default(own);

            string label = own.Name ?? "unnamed";
            string? path = null;
            if (own.Name is { } name && importer.Remap.TryGetValue(name, out string? guid))
            {
                path = catalog.FindByGuid(guid)?.Path;
                if (path is null)
                {
                    Note(
                        ModelLoadNoteKind.UnresolvedMaterial,
                        $"The material '{label}' is remapped to {guid}, which is not in the project."
                    );
                    return own;
                }
            }
            else if (importer.Location == 0)
            {
                path = Search(own, importer);
                if (path is null)
                {
                    Note(
                        ModelLoadNoteKind.UnresolvedMaterial,
                        $"No .mat file named after the material '{label}' was found in a Materials folder."
                    );
                    return own;
                }
            }

            return path is null ? own : FromFile(own, path);
        }

        private static ModelMaterial Default(ModelMaterial own) =>
            new()
            {
                Name = own.Name,
                MetallicFactor = 0,
                RoughnessFactor = 0.5f,
                Source = DefaultMaterialSource,
            };

        // Unity's ModelImporterMaterialName (by texture, by material, by model and material, or the texture's else the
        // model's and the material's) and ModelImporterMaterialSearch (local, up to Assets, everywhere).
        private string? Search(ModelMaterial own, Importer importer)
        {
            string? texture = TextureName(own);
            string? material = own.Name;
            string modelName = Path.GetFileNameWithoutExtension(modelPath);
            string? fileName = importer.NameRule switch
            {
                0 => texture ?? material,
                1 => material,
                2 => material is null ? null : $"{modelName}-{material}",
                _ => texture ?? (material is null ? null : $"{modelName}-{material}"),
            };
            if (string.IsNullOrEmpty(fileName))
                return null;
            fileName += ".mat";

            string assets = Path.Join(project, "Assets");
            for (string? folder = Path.GetDirectoryName(modelPath); folder is not null; folder = Path.GetDirectoryName(folder))
            {
                string candidate = Path.Join(folder, "Materials", fileName);
                if (File.Exists(candidate))
                    return candidate;
                if (importer.Search == 0 || string.Equals(folder, assets, StringComparison.OrdinalIgnoreCase))
                    break;
            }

            if (importer.Search < 2)
                return null;
            string prefix = assets + Path.DirectorySeparatorChar;
            return catalog
                .Entries.Where(entry =>
                    entry.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileName(entry.Path).Equals(fileName, StringComparison.OrdinalIgnoreCase)
                )
                .OrderBy(entry => entry.RelativePath, StringComparer.Ordinal)
                .FirstOrDefault()
                ?.Path;
        }

        private string? TextureName(ModelMaterial own)
        {
            if (
                own.BaseColorTexture is not { } slot
                || (uint)slot.Texture >= (uint)model.Textures.Count
                || model.Textures[slot.Texture].Image is not int image
                || (uint)image >= (uint)model.Images.Count
            )
                return null;
            string? file = model.Images[image].Uri ?? model.Images[image].Name;
            return string.IsNullOrEmpty(file) ? null : Path.GetFileNameWithoutExtension(file.Replace('\\', '/').Split('/')[^1]);
        }

        private ModelMaterial FromFile(ModelMaterial own, string path)
        {
            string file = Path.GetFileName(path);
            if (!_files.TryGetValue(path, out (MaterialFile? File, string? Error) read))
            {
                string? error = null;
                MaterialFile? parsed = ReadText(path) is { } text ? ReadMaterial(text, out error) : null;
                read = (parsed, parsed is null ? error ?? "it could not be read" : null);
                _files[path] = read;
            }

            if (read.File is not { } mat)
            {
                Note(
                    ModelLoadNoteKind.UnresolvedMaterial,
                    $"'{file}' could not be read: {read.Error}; the material '{own.Name}' is the model's own."
                );
                return own;
            }

            string source = Path.GetRelativePath(project, path).Replace('\\', '/');
            if (
                !KnownProperties.Any(name =>
                    mat.Floats.ContainsKey(name) || mat.Colors.ContainsKey(name) || mat.Textures.ContainsKey(name)
                )
            )
            {
                Note(
                    ModelLoadNoteKind.UnresolvedMaterial,
                    $"'{file}' uses a shader whose properties are not Standard or URP Lit; the material '{own.Name}' is drawn as the model's own."
                );
                return own with { Source = source };
            }

            ModelMaterial result = own with { Source = source };
            if (mat.Colors.TryGetValue("_BaseColor", out Vector4 color) || mat.Colors.TryGetValue("_Color", out color))
                result = result with { BaseColorFactor = new Vector4(Linear(color), color.W) };
            if ((Texture(mat, file, "_BaseMap") ?? Texture(mat, file, "_MainTex")) is { } baseMap)
                result = result with { BaseColorTexture = baseMap.Slot };
            if (mat.Floats.TryGetValue("_Metallic", out double metallic))
                result = result with { MetallicFactor = Math.Clamp((float)metallic, 0, 1) };
            if (
                mat.Floats.TryGetValue("_Smoothness", out double smoothness)
                || mat.Floats.TryGetValue("_Glossiness", out smoothness)
            )
                result = result with { RoughnessFactor = Math.Clamp(1 - (float)smoothness, 0, 1) };
            foreach (string packed in (string[])["_MetallicGlossMap", "_SpecGlossMap"])
            {
                if (mat.Textures.TryGetValue(packed, out TextureProperty? map) && map.Guid is not null)
                {
                    Note(
                        ModelLoadNoteKind.SkippedTexture,
                        $"'{file}' sets '{packed}', whose channels the metallic-roughness material does not read."
                    );
                    result = result with { MetallicRoughnessTexture = null };
                }
            }

            if (Texture(mat, file, "_BumpMap") is { } normal)
                result = result with { NormalTexture = normal.Slot };
            if (mat.Floats.TryGetValue("_BumpScale", out double bumpScale))
                result = result with { NormalScale = (float)bumpScale };
            if (Texture(mat, file, "_OcclusionMap") is { } occlusion)
                result = result with { OcclusionTexture = occlusion.Slot };
            if (mat.Floats.TryGetValue("_OcclusionStrength", out double strength))
                result = result with { OcclusionStrength = Math.Clamp((float)strength, 0, 1) };
            if (mat.Colors.ContainsKey("_EmissionColor") || mat.Textures.ContainsKey("_EmissionMap"))
            {
                bool emits = mat.Keywords.Contains("_EMISSION");
                Vector4 emission = mat.Colors.GetValueOrDefault("_EmissionColor");
                (TextureSlot? Slot, bool)? emissionMap = emits ? Texture(mat, file, "_EmissionMap") : null;
                result = result with
                {
                    EmissiveFactor = emits ? Linear(emission) : Vector3.Zero,
                    EmissiveTexture = emits ? emissionMap?.Slot : null,
                };
            }

            if (mat.Floats.TryGetValue("_Surface", out double surface))
            {
                AlphaMode mode =
                    surface == 1 ? AlphaMode.Blend
                    : mat.Floats.GetValueOrDefault("_AlphaClip") == 1 ? AlphaMode.Mask
                    : AlphaMode.Opaque;
                result = result with { AlphaMode = mode };
            }
            else if (mat.Floats.TryGetValue("_Mode", out double standardMode))
            {
                AlphaMode mode = standardMode switch
                {
                    1 => AlphaMode.Mask,
                    2 or 3 => AlphaMode.Blend,
                    _ => AlphaMode.Opaque,
                };
                result = result with { AlphaMode = mode };
            }

            if (mat.Floats.TryGetValue("_Cutoff", out double cutoff))
                result = result with { AlphaCutoff = Math.Clamp((float)cutoff, 0, 1) };
            if (mat.Floats.TryGetValue("_Cull", out double cull))
                result = result with { DoubleSided = cull == 0 };
            return result;
        }

        // The slot a texture property fills, null inside when it names no texture or one that cannot be read; null
        // itself when the .mat does not have the property.
        private (TextureSlot? Slot, bool Present)? Texture(MaterialFile mat, string file, string property)
        {
            if (!mat.Textures.TryGetValue(property, out TextureProperty? texture))
                return null;
            if (texture.Guid is not { } guid)
                return (null, true);
            if (texture.Scale != Vector2.One || texture.Offset != Vector2.Zero)
                Note(
                    ModelLoadNoteKind.UnresolvedMaterial,
                    $"'{file}' tiles or offsets '{property}', which is drawn untiled and unmoved."
                );
            int? index = TextureIndex(guid, file, property);
            return (index is int found ? new TextureSlot(found, 0) : null, true);
        }

        private int? TextureIndex(string guid, string file, string property)
        {
            if (_texturesByGuid.TryGetValue(guid, out int? known))
                return known;

            int? index = null;
            if (guid.StartsWith("0000000000000000", StringComparison.Ordinal))
                Note(
                    ModelLoadNoteKind.MissingFile,
                    $"'{file}' sets a built-in Unity texture as '{property}', which is not read."
                );
            else if (catalog.FindByGuid(guid) is not { } entry)
                Note(
                    ModelLoadNoteKind.MissingFile,
                    $"The texture {guid} that '{file}' sets as '{property}' is not in the project."
                );
            else if (ReadImage(entry.Path, file, property) is int image)
            {
                index = _textures.Count;
                _textures.Add(new ModelTexture(image, TextureSampler.Default));
            }

            _texturesByGuid[guid] = index;
            return index;
        }

        private int? ReadImage(string path, string file, string property)
        {
            string name = Path.GetFileName(path);
            byte[] data;
            try
            {
                long length = new FileInfo(path).Length;
                if (
                    _images.Count + 1L > limits.MaxImages
                    || _imageBytes + length > limits.MaxImageBytes
                    || length > Array.MaxLength
                )
                {
                    Note(
                        ModelLoadNoteKind.MissingFile,
                        $"'{name}', which '{file}' sets as '{property}', is past the model's image limits."
                    );
                    return null;
                }

                data = File.ReadAllBytes(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Note(ModelLoadNoteKind.MissingFile, $"'{name}', which '{file}' sets as '{property}', could not be read.");
                return null;
            }

            _imageBytes += data.Length;
            string? mimeType = ModelFiles.Sniff(data);
            string uri = Path.GetRelativePath(project, path).Replace('\\', '/');
            if (mimeType is null)
                Note(ModelLoadNoteKind.UnsupportedImage, $"The image '{uri}' is neither PNG nor JPEG.");
            _images.Add(
                new ModelImage
                {
                    Name = name,
                    MimeType = mimeType,
                    Uri = uri,
                    Data = data,
                }
            );
            return _images.Count - 1;
        }

        private void Note(ModelLoadNoteKind kind, string message)
        {
            if (!_notes.Exists(note => note.Message == message))
                _notes.Add(new ModelLoadNote(kind, message));
        }
    }
}
