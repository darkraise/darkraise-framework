using System.Numerics;

namespace Darkraise.Models.Wavefront;

/// <summary>
/// The materials of the MTL libraries an OBJ file names, with the diffuse textures they use. A library or texture that
/// cannot be found is noted and skipped.
/// </summary>
internal sealed class ObjMaterials(ModelReadOptions options, ModelBudget budget, Action<ModelLoadNoteKind, string> note)
{
    private const string Format = "MTL";

    // The options of map_Kd and the number of values each takes; -o, -s and -t take one to three.
    private static readonly Dictionary<string, int> TextureOptions = new(StringComparer.Ordinal)
    {
        ["-blendu"] = 1,
        ["-blendv"] = 1,
        ["-bm"] = 1,
        ["-boost"] = 1,
        ["-cc"] = 1,
        ["-clamp"] = 1,
        ["-imfchan"] = 1,
        ["-mm"] = 2,
        ["-texres"] = 1,
        ["-type"] = 1,
        ["-o"] = 3,
        ["-s"] = 3,
        ["-t"] = 3,
    };

    private readonly List<ModelMaterial> _materials = [];
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);
    private readonly List<ModelImage> _images = [];
    private readonly Dictionary<string, int> _imageByPath = new(StringComparer.Ordinal);
    private readonly HashSet<string> _libraries = new(StringComparer.Ordinal);

    public IReadOnlyList<ModelMaterial> Materials => _materials;

    public IReadOnlyList<ModelImage> Images => _images;

    /// <summary>The index of the material named <paramref name="name"/>, or null when no library defines it.</summary>
    public int? Find(string name) => _byName.TryGetValue(name, out int index) ? index : null;

    /// <summary>Reads the library at <paramref name="path"/>; true when it was found.</summary>
    public bool Load(string path, CancellationToken cancellationToken)
    {
        string local = ObjPaths.Local(path);
        if (local.Length == 0)
            return false;
        // Named again it would only add the same materials, which the first ones hide.
        if (_libraries.Contains(local))
            return true;
        long cap = budget.Limits.MaxInputBytes;
        byte[]? text = ModelFiles.Read(options, budget, local, Math.Min(cap + 1, System.Array.MaxLength), Format);
        if (text is null)
            return false;
        ModelBudget.Check(text.Length, cap, "bytes in a material library");
        // One file has any number of paths, so what is read is counted as well.
        budget.BufferBytes(text.Length);
        _libraries.Add(local);

        ModelMaterial? material = null;
        string? name = null;
        var lines = new ObjLines(text);
        while (lines.Next(out ReadOnlySpan<byte> statement))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var words = new ObjWords(statement);
            words.Next(out ReadOnlySpan<byte> keyword);
            if (keyword.SequenceEqual("newmtl"u8))
            {
                Add(name, material);
                name = words.Rest();
                material = new ModelMaterial
                {
                    Name = name,
                    MetallicFactor = 0,
                    RoughnessFactor = 1,
                };
                continue;
            }

            if (material is null)
                continue;
            if (keyword.SequenceEqual("Kd"u8) && Colour(ref words, "Kd") is { } diffuse)
                material = material with { BaseColorFactor = new Vector4(diffuse, material.BaseColorFactor.W) };
            else if (keyword.SequenceEqual("Ke"u8) && Colour(ref words, "Ke") is { } emissive)
                material = material with { EmissiveFactor = emissive };
            else if (keyword.SequenceEqual("d"u8))
                material = WithAlpha(material, Dissolve(ref words, "d"));
            else if (keyword.SequenceEqual("Tr"u8))
                material = WithAlpha(material, 1 - Dissolve(ref words, "Tr"));
            else if (keyword.SequenceEqual("map_Kd"u8) && TexturePath(ref words) is { Length: > 0 } texture)
                material = material with { BaseColorTexture = new TextureSlot(Texture(texture), 0) };
        }

        Add(name, material);
        return true;
    }

    private void Add(string? name, ModelMaterial? material)
    {
        if (name is null || material is null)
            return;
        budget.Materials(1);
        _byName.TryAdd(name, _materials.Count);
        _materials.Add(material);
    }

    private static ModelMaterial WithAlpha(ModelMaterial material, float alpha)
    {
        alpha = Math.Clamp(alpha, 0, 1);
        return material with
        {
            BaseColorFactor = material.BaseColorFactor with { W = alpha },
            AlphaMode = alpha < 1 ? AlphaMode.Blend : AlphaMode.Opaque,
        };
    }

    // A colour written as r [g b]; the spectral and xyz forms are left at their default.
    private static Vector3? Colour(ref ObjWords words, string what)
    {
        if (!words.Next(out ReadOnlySpan<byte> first))
            throw ObjWords.Malformed(Format, $"{what} lacks a colour.");
        if (first.SequenceEqual("spectral"u8) || first.SequenceEqual("xyz"u8))
            return null;
        float r = ObjWords.ParseFloat(first, Format, what);
        if (!words.Next(out ReadOnlySpan<byte> second))
            return new Vector3(r);
        float g = ObjWords.ParseFloat(second, Format, what);
        return new Vector3(r, g, words.Float(Format, what));
    }

    private static float Dissolve(ref ObjWords words, string what)
    {
        if (!words.Next(out ReadOnlySpan<byte> word))
            throw ObjWords.Malformed(Format, $"{what} lacks a number.");
        if (word.SequenceEqual("-halo"u8))
            return words.Float(Format, what);
        return ObjWords.ParseFloat(word, Format, what);
    }

    // The file name after the options; it may hold spaces.
    private static string TexturePath(ref ObjWords words)
    {
        while (true)
        {
            ObjWords before = words;
            if (!words.Next(out ReadOnlySpan<byte> word))
                return "";
            string option = System.Text.Encoding.UTF8.GetString(word);
            if (!TextureOptions.TryGetValue(option, out int values))
                return before.Rest();
            for (int i = 0; i < values; i++)
            {
                ObjWords value = words;
                if (!words.Next(out ReadOnlySpan<byte> argument))
                    return "";
                if (
                    i > 0
                    && (option is "-o" or "-s" or "-t")
                    && !float.TryParse(argument, System.Globalization.CultureInfo.InvariantCulture, out _)
                )
                {
                    words = value;
                    break;
                }
            }
        }
    }

    private int Texture(string path)
    {
        string local = ObjPaths.Local(path);
        if (_imageByPath.TryGetValue(local, out int index))
            return index;

        ModelBudget.Check(_images.Count + 1L, budget.Limits.MaxImages, "images");
        byte[]? data = local.Length == 0 ? null : ModelFiles.Read(options, budget, local, null, Format);
        string? mimeType = data is null ? null : ModelFiles.Sniff(data);
        if (data is null)
            note(ModelLoadNoteKind.MissingFile, $"The texture file '{ModelNotes.Short(path)}' was not found.");
        else if (mimeType is null)
            note(ModelLoadNoteKind.UnsupportedImage, $"The texture file '{ModelNotes.Short(path)}' is neither PNG nor JPEG.");

        _imageByPath[local] = _images.Count;
        _images.Add(
            new ModelImage
            {
                Name = Path.GetFileName(local),
                MimeType = mimeType,
                Uri = path,
                Data = data ?? [],
            }
        );
        return _images.Count - 1;
    }
}

internal static class ObjPaths
{
    /// <summary>
    /// <paramref name="path"/> with forward slashes when it is relative; for a rooted path, a drive or a scheme only its
    /// file name, so a library exported with an absolute path is looked for beside the model.
    /// </summary>
    public static string Local(string path)
    {
        string slashed = path.Replace('\\', '/');
        if (!slashed.StartsWith('/') && !slashed.Contains(':', StringComparison.Ordinal))
            return slashed;
        int cut = slashed.LastIndexOfAny(['/', ':']);
        return slashed[(cut + 1)..];
    }
}
