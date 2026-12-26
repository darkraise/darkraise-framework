using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Building;

/// <summary>
/// A figure described as parts, read and checked; <see cref="FigureBuilder.Build"/> makes the model of it.
/// <see cref="FigureFormat"/> explains the file.
/// </summary>
[Experimental("DRMODEL001")]
public sealed class FigureFile
{
    private const string UsualColour = "#C8C8C8";
    private const int LongestName = 100;

    private FigureFile() { }

    /// <summary>The figure's name.</summary>
    public required string Name { get; init; }

    /// <summary>The length of one dot, in metres.</summary>
    public required double MetresPerDot { get; init; }

    /// <summary>The row the figure stands on: height 0.</summary>
    public required double GroundRow { get; init; }

    /// <summary>The reference pictures, or null when the file names none.</summary>
    public required ReferenceSet? References { get; init; }

    /// <summary>The numbers typed in the file, keys that are numbers included; a file of views it only names does not count.</summary>
    public required int Numbers { get; init; }

    /// <summary>The parts it makes, those of a mirror included, in their order.</summary>
    public IReadOnlyList<string> PartNames => [.. Parts.SelectMany(part => part.Names)];

    internal IReadOnlyList<PartSpec> Parts { get; private init; } = [];

    /// <summary>Reads a parts file; paths in it start at its folder.</summary>
    /// <param name="path">The file.</param>
    /// <param name="limits">The limits to hold; <see cref="BuildLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The figure, whose pictures are cut out.</returns>
    /// <exception cref="FileFormatException">Something in the file is wrong or past a limit; the message names the place.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static FigureFile Read(string path, BuildLimits? limits = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        limits ??= BuildLimits.Default;
        string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        using IByteSource source = ByteSource.FromFile(path);
        byte[] file = ReferenceSet.ReadAll(source, limits.MaxFileBytes, "the file");
        return Read(file, name => ByteSource.FromFile(Path.Combine(folder, name)), limits, cancellationToken);
    }

    /// <summary>Reads a parts file from its bytes; the files it names come from <paramref name="open"/>.</summary>
    /// <param name="file">The file, JSON in UTF-8.</param>
    /// <param name="open">Opens a file by its path as the text gives it; the source is disposed after use.</param>
    /// <param name="limits">The limits to hold; <see cref="BuildLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The figure, whose pictures are cut out.</returns>
    /// <exception cref="FileFormatException">Something in the file is wrong or past a limit; the message names the place.</exception>
    public static FigureFile Read(
        ReadOnlyMemory<byte> file,
        Func<string, IByteSource> open,
        BuildLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(open);
        limits ??= BuildLimits.Default;
        if (file.Length > limits.MaxFileBytes)
            throw new ModelLimitExceededException($"the file has {file.Length} bytes, allowed are {limits.MaxFileBytes}");
        using JsonDocument document = FileNode.Parse(file);
        FileNode root = FileNode.Root(document);
        string[] known = [.. FigureFormat.FileKeys.Select(key => key.Name)];
        foreach ((string key, FileNode value) in root.Members())
        {
            if (FigureFormat.KeptKeys.Contains(key))
                throw value.Refuse("this key is kept for a later version of the format and cannot be used yet");
            if (!known.Contains(key))
                throw value.UnknownKey(known);
        }

        FigureFormat.Version.Need(root).Number(1, 1);
        string name = FigureFormat.Name.Find(root) is FileNode given ? ReadName(given) : "figure";
        Dictionary<string, ModelMaterial> colours = ReadColours(root);

        FileNode views = FigureFormat.Views.Need(root);
        (double MetresPerDot, double GroundRow)? scale = ReferenceSet.ReadScaleAlone(views);

        // The parts are checked before the pictures are read, which takes the time.
        List<PartSpec> parts = ReadParts(root, colours, limits, cancellationToken);
        ReferenceSet? references = scale is null ? ReferenceSet.Read(views, open, limits.References, cancellationToken) : null;
        return new FigureFile
        {
            Name = name,
            MetresPerDot = references?.MetresPerDot ?? scale!.Value.MetresPerDot,
            GroundRow = references?.GroundRow ?? scale!.Value.GroundRow,
            References = references,
            Numbers = root.CountNumbers(),
            Parts = parts,
        };
    }

    private static List<PartSpec> ReadParts(
        FileNode root,
        Dictionary<string, ModelMaterial> colours,
        BuildLimits limits,
        CancellationToken cancellationToken
    )
    {
        FileNode list = FigureFormat.Parts.Need(root);
        var parts = new List<PartSpec>();
        var names = new HashSet<string>();
        long points = 0;
        FileNode[] nodes = list.Items(int.MaxValue);
        if (nodes.Length == 0)
            throw list.Refuse("there is no part");
        foreach (FileNode node in nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PartSpec part = ReadPart(node, colours);
            foreach (string name in part.Names)
                if (!names.Add(name))
                    throw (FigureFormat.PartName.Find(node) ?? node).Refuse($"there is already a part '{name}'");
            if (names.Count > limits.MaxParts)
                throw new ModelLimitExceededException($"{list.Place}: there are more than {limits.MaxParts} parts");
            if (part.Points > limits.MaxPartPoints)
                throw new ModelLimitExceededException(
                    $"{node.Place}: '{part.Names[0]}' would have {part.Points} points, allowed are {limits.MaxPartPoints}: give it fewer columns or steps"
                );
            points += part.Points * part.Names.Count;
            if (points > limits.MaxPoints)
                throw new ModelLimitExceededException(
                    $"{node.Place}: with '{part.Names[0]}' the figure would have {points} points, allowed are {limits.MaxPoints}"
                );
            part.Skin.Shape.Hold(limits, cancellationToken);
            parts.Add(part);
        }

        return parts;
    }

    private static PartSpec ReadPart(FileNode node, Dictionary<string, ModelMaterial> colours)
    {
        string name = ReadName(FigureFormat.PartName.Need(node));
        SkinSpec skin = ReadSkin(node, FigureFormat.PartKeys);
        return new PartSpec(
            skin.Mirror is null ? [name] : [name, skin.Mirror.NameFor(name)],
            FigureFormat.PartColour.Find(node) is FileNode colour ? ReadColour(colour, colours) : MaterialOf(UsualColour)!,
            skin,
            node.CountNumbers()
        );
    }

    /// <summary>Reads a shape with its modifiers: what a part has beside its name, and all a piece of a melt has.</summary>
    /// <param name="node">The part or the piece.</param>
    /// <param name="owners">The keys it may have beside those of its shape.</param>
    internal static SkinSpec ReadSkin(FileNode node, IReadOnlyList<FormatKey> owners)
    {
        ShapeKind kind = KindOf(FigureFormat.PartShape.Need(node), FigureFormat.Shapes, shape => shape.Page.Name);
        node.Allow([.. owners.Concat(kind.Page.Keys).Select(key => key.Name)]);
        Shape shape = kind.Read(node);

        var modifiers = new List<Modifier>();
        bool isClosed = shape.IsClosed;
        long points = shape.Points;
        MirrorModifier? mirror = null;
        if (FigureFormat.PartModifiers.Find(node) is FileNode list)
        {
            foreach (FileNode item in list.Items(1000))
            {
                ModifierKind change = KindOf(
                    FigureFormat.ModifierKindKey.Need(item),
                    FigureFormat.Modifiers,
                    modifier => modifier.Page.Name
                );
                item.Allow([FigureFormat.ModifierKindKey.Name, .. change.Page.Keys.Select(key => key.Name)]);
                Modifier modifier = change.Read(item);
                if (mirror is not null)
                    throw item.Refuse("mirror has to be the last modifier");
                if (modifier is ThicknessModifier)
                {
                    if (isClosed)
                        throw item.Refuse("the part is closed already; give the shape \"lids\": false first");
                    isClosed = true;
                    points *= 2;
                }

                if (modifier is MirrorModifier last)
                    mirror = last;
                else
                    modifiers.Add(modifier);
            }
        }

        return new SkinSpec(shape, modifiers, mirror, points, isClosed);
    }

    private static T KindOf<T>(FileNode node, T[] kinds, Func<T, string> nameOf)
    {
        string word = node.String();
        foreach (T kind in kinds)
            if (nameOf(kind) == word)
                return kind;
        string nearest = FileNode.Nearest(word, [.. kinds.Select(nameOf)]);
        throw node.Refuse($"this is not known; the nearest is '{nearest}'");
    }

    private static string ReadName(FileNode node)
    {
        string name = node.String();
        return name.Length is > 0 and <= LongestName && !name.Any(char.IsControl)
            ? name
            : throw node.Refuse($"a name of 1 to {LongestName} letters is expected here");
    }

    private static Dictionary<string, ModelMaterial> ReadColours(FileNode root)
    {
        var colours = new Dictionary<string, ModelMaterial>();
        if (FigureFormat.Colours.Find(root) is not FileNode list)
            return colours;
        foreach ((string key, FileNode value) in list.Members())
            colours.Add(
                key,
                (MaterialOf(value.String()) ?? throw value.Refuse("a colour is expected here, as \"#RRGGBB\"")) with
                {
                    Name = key,
                }
            );
        return colours;
    }

    private static ModelMaterial ReadColour(FileNode node, Dictionary<string, ModelMaterial> colours)
    {
        string word = node.String();
        if (colours.TryGetValue(word, out ModelMaterial? known))
            return known;
        if (MaterialOf(word) is ModelMaterial own)
            return own;
        throw node.Refuse(
            word.StartsWith('#') || colours.Count == 0
                ? "a colour is expected here, as \"#RRGGBB\" or a name out of 'colours'"
                : $"'colours' does not hold this name; the nearest is '{FileNode.Nearest(word, [.. colours.Keys])}'"
        );
    }

    /// <summary>The dull material of a colour given as <c>#RRGGBB</c>, or null.</summary>
    private static ModelMaterial? MaterialOf(string colour)
    {
        if (
            colour.Length != 7
            || colour[0] != '#'
            || !int.TryParse(colour.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)
        )
            return null;
        return new ModelMaterial
        {
            Name = colour,
            BaseColorFactor = new Vector4(
                SrgbEncoding.Decode((byte)(rgb >> 16)),
                SrgbEncoding.Decode((byte)(rgb >> 8)),
                SrgbEncoding.Decode((byte)rgb),
                1
            ),
            MetallicFactor = 0,
            RoughnessFactor = 0.62f,
        };
    }
}

/// <summary>A part as its file says it.</summary>
/// <param name="Names">Its name, and the name of the part a mirror makes of it.</param>
/// <param name="Material">Its colour.</param>
/// <param name="Skin">What it is made of.</param>
/// <param name="Numbers">The numbers typed for it.</param>
[Experimental("DRMODEL001")]
internal sealed record PartSpec(IReadOnlyList<string> Names, ModelMaterial Material, SkinSpec Skin, int Numbers)
{
    /// <summary>The points each of the named parts has.</summary>
    public long Points => Skin.Points;
}

/// <summary>A shape and what changes it.</summary>
/// <param name="Shape">The shape.</param>
/// <param name="Modifiers">What changes it, without the mirror.</param>
/// <param name="Mirror">The mirror behind them, or null.</param>
/// <param name="Points">The points it has in the end.</param>
/// <param name="IsClosed">Whether it has no open edge in the end.</param>
[Experimental("DRMODEL001")]
internal sealed record SkinSpec(
    Shape Shape,
    IReadOnlyList<Modifier> Modifiers,
    MirrorModifier? Mirror,
    long Points,
    bool IsClosed
)
{
    /// <summary>Makes its surface, without the mirror.</summary>
    public Surface Make(CancellationToken cancellationToken)
    {
        Surface surface = Shape.Make(cancellationToken);
        foreach (Modifier modifier in Modifiers)
            surface = modifier.Change(surface, cancellationToken);
        return surface;
    }
}
