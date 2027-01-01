using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models.Comparing;
using Darkraise.Models.Painting;
using Darkraise.Models.Rendering;
using Darkraise.Models.Rigging;

namespace Darkraise.Models.Building;

/// <summary>
/// A figure described as parts, read and checked; <see cref="FigureBuilder.Build"/> makes the model of it.
/// <see cref="FigureFormat"/> explains the file.
/// </summary>
[Experimental("DRMODEL001")]
public sealed class FigureFile
{
    private const string UsualColour = "#C8C8C8";
    internal const int LongestName = 100;
    private const int MostLayers = 64;
    private static readonly Dictionary<string, string> NothingSet = [];

    private FigureFile() { }

    /// <summary>The figure's name.</summary>
    public required string Name { get; init; }

    /// <summary>The length of one dot, in metres.</summary>
    public required double MetresPerDot { get; init; }

    /// <summary>The row the figure stands on: height 0.</summary>
    public required double GroundRow { get; init; }

    /// <summary>The reference pictures, or null when the file names none.</summary>
    public required ReferenceSet? References { get; init; }

    /// <summary>
    /// The numbers typed in the file, keys that are numbers included, <see cref="PaintNumbers"/> and
    /// <see cref="RigNumbers"/> left out; a file of views it only names does not count.
    /// </summary>
    public required int Numbers { get; init; }

    /// <summary>The numbers typed for the paint of the figure and of its parts.</summary>
    public required int PaintNumbers { get; init; }

    /// <summary>The numbers typed for the bones of the figure, for how its parts follow them, and for its walk.</summary>
    public required int RigNumbers { get; init; }

    /// <summary>Its parts, those of a mirror and those that are guides included, in their order.</summary>
    public IReadOnlyList<string> PartNames => [.. Parts.SelectMany(part => part.Names)];

    /// <summary>Whether the file says how the figure is painted, for <see cref="FigurePainter"/>.</summary>
    public required bool IsPainted { get; init; }

    /// <summary>Whether the file has bones, for <see cref="FigureRig"/>.</summary>
    public bool IsRigged => Rig is not null;

    /// <summary>Whether the file says how the figure walks, for <see cref="WalkClip"/>.</summary>
    public bool IsWalking => Walk is not null;

    /// <summary>Whether another seed could give another figure: a value of its <c>named</c> is drawn, or the seed is used.</summary>
    public required bool UsesSeed { get; init; }

    /// <summary>Where the face is in one of the pictures, or null when the file does not say.</summary>
    public FaceBox? Face => Paint.Face;

    internal IReadOnlyList<PartSpec> Parts { get; private init; } = [];

    internal PaintSpec Paint { get; private init; } = PaintSpec.Usual;

    internal RigSpec? Rig { get; private init; }

    internal WalkSpec? Walk { get; private init; }

    /// <summary>The pictures layers take paint out of beside the views, by the path the file gives them.</summary>
    internal IReadOnlyDictionary<string, PaintPicture> Pictures { get; private init; } = new Dictionary<string, PaintPicture>();

    /// <summary>A view as a picture to take paint out of: its figure.</summary>
    internal static PaintPicture PictureOf(ReferenceView view) => new(view.KeptPixels, view.Width, view.Height, view.Figure);

    /// <summary>Where a place lies in the model, in metres.</summary>
    internal Vector3 PointOf(Spot place) =>
        new((float)(place.X * MetresPerDot), (float)((GroundRow - place.R) * MetresPerDot), (float)(-place.Y * MetresPerDot));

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
    ) => Read(file, open, NothingSet, limits, cancellationToken);

    /// <summary>Reads a parts file from its bytes, with other values for some of its names.</summary>
    /// <param name="file">The file, JSON in UTF-8.</param>
    /// <param name="open">Opens a file by its path as the text gives it; the source is disposed after use.</param>
    /// <param name="set">What takes the place of a value under <c>named</c>, by its name; <c>seed</c> is always there.</param>
    /// <param name="limits">The limits to hold; <see cref="BuildLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The figure, whose pictures are cut out.</returns>
    /// <exception cref="FileFormatException">Something in the file is wrong or past a limit; the message names the place.</exception>
    public static FigureFile Read(
        ReadOnlyMemory<byte> file,
        Func<string, IByteSource> open,
        IReadOnlyDictionary<string, string> set,
        BuildLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(set);
        limits ??= BuildLimits.Default;
        if (file.Length > limits.MaxFileBytes)
            throw new ModelLimitExceededException($"the file has {file.Length} bytes, allowed are {limits.MaxFileBytes}");
        (JsonDocument workedOut, bool usesSeed) = NamedValues.Parse(
            file,
            limits.MaxDepth,
            limits.MaxFileBytes,
            set,
            cancellationToken
        );
        using JsonDocument document = workedOut;
        FileNode root = FileNode.Root(document);
        string[] known = [.. FigureFormat.FileKeys.Select(key => key.Name)];
        foreach ((string key, FileNode value) in root.Members())
        {
            if (!known.Contains(key))
                throw value.UnknownKey(known);
        }

        FigureFormat.Version.Need(root).Number(1, 1);
        string name = FigureFormat.Name.Find(root) is FileNode given ? ReadName(given) : "figure";
        Dictionary<string, ModelMaterial> colours = ReadColours(root);

        FileNode? paint = FigureFormat.Paint.Find(root);
        PaintSpec painting = paint is null ? PaintSpec.Usual : PaintSpec.Read(paint.Value, word => ReadTyped(word, colours));
        if (paint is not null && painting.Sheet > limits.MaxSheet)
            throw new ModelLimitExceededException(
                $"{paint.Value.Place}: the sheet has {painting.Sheet} texels a side, allowed are {limits.MaxSheet}: give it a smaller 'sheet'"
            );

        FileNode? rig = FigureFormat.Rig.Find(root);
        RigSpec? bones = rig is null ? null : RigSpec.Read(rig.Value);

        FileNode? walk = FigureFormat.Walk.Find(root);
        WalkSpec? walking = walk is null ? null : WalkSpec.Read(walk.Value, bones);

        FileNode views = FigureFormat.Views.Need(root);
        (double MetresPerDot, double GroundRow)? scale = ReferenceSet.ReadScaleAlone(views);

        // The parts are checked before the pictures are read, which takes the time.
        var needs = new List<PictureNeed>();
        var whole = new WholeFigure(colours, paint is null ? null : painting, bones);
        List<PartSpec> parts = ReadParts(root, whole, needs, limits, cancellationToken);
        ReferenceSet? references = scale is null ? ReferenceSet.Read(views, open, limits.References, cancellationToken) : null;
        if (painting.Face is FaceBox face && references is not null)
        {
            FileNode its = paint!.Value.Need("face");
            CheckView(its.Need("view"), face.View, references);
            if (FigureColours.CheckFace(references, face) is string wrong)
                throw its.Refuse(wrong);
        }

        Dictionary<string, PaintPicture> pictures = OpenPictures(needs, references, open, limits.References, cancellationToken);
        int paintNumbers = (paint?.CountNumbers() ?? 0) + parts.Sum(part => part.Paint.Numbers);
        int rigNumbers = (rig?.CountNumbers() ?? 0) + (walk?.CountNumbers() ?? 0) + parts.Sum(part => part.BoneNumbers);
        return new FigureFile
        {
            Name = name,
            MetresPerDot = references?.MetresPerDot ?? scale!.Value.MetresPerDot,
            GroundRow = references?.GroundRow ?? scale!.Value.GroundRow,
            References = references,
            Numbers = root.CountNumbers() - paintNumbers - rigNumbers,
            PaintNumbers = paintNumbers,
            RigNumbers = rigNumbers,
            Parts = parts,
            UsesSeed = usesSeed,
            IsPainted = paint is not null,
            Paint = painting,
            Rig = bones,
            Walk = walking,
            Pictures = pictures,
        };
    }

    private static void CheckView(FileNode node, string name, ReferenceSet references)
    {
        if (!references.Views.Any(view => view.Name == name))
            throw node.Refuse(
                $"there is no view '{name}'; the nearest is '{FileNode.Nearest(name, [.. references.Views.Select(view => view.Name)])}'"
            );
    }

    /// <summary>Finds what the layers of paint need: the views have to be there, the other pictures are opened, each once.</summary>
    private static Dictionary<string, PaintPicture> OpenPictures(
        List<PictureNeed> needs,
        ReferenceSet? references,
        Func<string, IByteSource> open,
        ReferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        var pictures = new Dictionary<string, PaintPicture>();
        long ofViews = references?.Views.Sum(view => (long)view.Width * view.Height) ?? 0;
        var budget = new PixelBudget(limits.MaxTotalPixels - ofViews);
        long looked = 0;
        foreach (PictureNeed need in needs)
        {
            if (need.IsView)
            {
                if (references is null)
                    throw need.Node.Refuse("there are no pictures to take it out of: 'views' names none");
                if (need.Name is not null)
                    CheckView(need.Node, need.Name, references);
                else if ((looked += ofViews) > limits.MaxTotalPixels)
                    throw new ModelLimitExceededException(
                        $"{need.Node.Place}: the layers that look at every view would look at {looked} pixels, allowed are {limits.MaxTotalPixels}"
                    );
                continue;
            }

            if (!pictures.TryGetValue(need.Name!, out PaintPicture? picture))
            {
                if (pictures.Count == limits.MaxViews)
                    throw new ModelLimitExceededException($"{need.Node.Place}: there are more than {limits.MaxViews} pictures");
                LoadedPicture found = ReferenceSet.LoadPicture(need.Node, need.Name!, open, limits, budget, cancellationToken);
                picture = new PaintPicture(found.Pixels, found.Width, found.Height, null);
                pictures.Add(need.Name!, picture);
            }

            need.Check?.Invoke(picture);
        }

        return pictures;
    }

    private static List<PartSpec> ReadParts(
        FileNode root,
        WholeFigure whole,
        List<PictureNeed> needs,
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
            PartSpec part = ReadPart(node, whole, needs);
            foreach (PartRef other in part.Skin.Needs)
                CheckNeed(other, parts, nodes);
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

        if (parts.TrueForAll(part => part.IsGuide))
            throw list.Refuse("every part is a guide, so nothing would be built");
        return parts;
    }

    /// <summary>Refuses the name of a part that does not stand before.</summary>
    private static void CheckNeed(PartRef other, List<PartSpec> before, FileNode[] all)
    {
        if (before.Find(part => part.Names.Contains(other.Name)) is PartSpec part)
        {
            if (other.IsLoft && !(part.Names[0] == other.Name && part.Skin.Shape is LoftShape { IsUpright: true }))
                throw other.Node.Refuse("this has to be a loft whose rows are rows of the picture");
            return;
        }

        bool isLater = all.Any(node => FigureFormat.PartName.Find(node) is { IsText: true } name && name.String() == other.Name);
        if (isLater)
            throw other.Node.Refuse("this part comes later in the file or is the part itself: it has to stand before");
        string[] names = [.. before.SelectMany(part => part.Names)];
        throw other.Node.Refuse(
            names.Length == 0
                ? "there is no part before this one"
                : $"there is no such part before this one; the nearest is '{FileNode.Nearest(other.Name, names)}'"
        );
    }

    private static PartSpec ReadPart(FileNode node, WholeFigure whole, List<PictureNeed> needs)
    {
        Dictionary<string, ModelMaterial> colours = whole.Colours;
        string name = ReadName(FigureFormat.PartName.Need(node));
        SkinSpec skin = ReadSkin(node, FigureFormat.PartKeys);
        ModelMaterial colour = FigureFormat.PartColour.Find(node) is FileNode given
            ? ReadColour(given, colours)
            : MaterialOf(UsualColour)!;
        float opacity = (float)FigureFormat.PartOpacity.Read(node);
        bool hasPlaces = skin.Shape is not MeltShape;
        PartPaint paint = ReadPaint(node, new PaintedPart(name, word => ReadTyped(word, colours), hasPlaces, needs), whole.Paint);
        bool isGuide = FigureFormat.PartGuide.Read(node);
        FileNode? follows = PartBones.Key.Find(node);
        int boneNumbers = follows?.CountNumbers() ?? 0;
        return new PartSpec(
            skin.Mirror is null ? [name] : [name, skin.Mirror.NameFor(name)],
            colour with
            {
                BaseColorFactor = colour.BaseColorFactor with { W = opacity },
                RoughnessFactor = (float)FigureFormat.PartRough.Read(node),
                AlphaMode = opacity < 1 ? AlphaMode.Blend : AlphaMode.Opaque,
            },
            skin,
            paint,
            ReadBones(node, follows, name, whole.Rig, hasPlaces, isGuide),
            node.CountNumbers() - paint.Numbers - boneNumbers,
            boneNumbers,
            isGuide,
            node.Place
        );
    }

    private static PartBones? ReadBones(FileNode part, FileNode? follows, string name, RigSpec? rig, bool hasPlaces, bool isGuide)
    {
        if (follows is not FileNode bones)
            return rig is null || isGuide
                ? null
                : throw part.Refuse($"'{name}' has no 'bones': the file has a rig, so every part says which bones it follows");
        return rig is null
            ? throw bones.Refuse("there are no bones to follow: give the file itself a \"rig\" too")
            : PartBones.Read(bones, rig, hasPlaces);
    }

    private static PartPaint ReadPaint(FileNode node, PaintedPart part, PaintSpec? painting)
    {
        FileNode? list = FigureFormat.PartPaintKey.Find(node);
        FileNode? detail = FigureFormat.PartDetail.Find(node);
        FileNode? shade = ShadeSpec.PartKey.Find(node);
        if (painting is null && (list ?? detail ?? shade) is FileNode alone)
            throw alone.Refuse("the figure is not painted: give the file itself \"paint\": {} too");
        var layers = new List<PaintLayer>();
        foreach (FileNode item in list?.Items(MostLayers) ?? [])
        {
            LayerKind layer = KindOf(FigureFormat.LayerKindKey.Need(item), FigureFormat.Layers, kind => kind.Page.Name);
            item.Allow([FigureFormat.LayerKindKey.Name, .. layer.Page.Keys.Select(key => key.Name)]);
            layers.Add(layer.Read(item, part));
        }

        FileNode?[] typed = [list, detail, shade, FigureFormat.PartRough.Find(node), FigureFormat.PartOpacity.Find(node)];
        return new PartPaint(
            layers,
            FigureFormat.PartDetail.Read(node),
            shade is null ? null : ShadeSpec.Read(shade.Value, part.ColourOf, painting!.Shade),
            typed.Sum(given => given?.CountNumbers() ?? 0)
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
        ThicknessModifier? thickness = null;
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
                switch (modifier)
                {
                    case MirrorModifier last:
                        mirror = last;
                        break;
                    case ThicknessModifier wall:
                        if (isClosed)
                            throw item.Refuse("the part is closed already; give the shape \"lids\": false first");
                        thickness = wall;
                        isClosed = true;
                        points *= 2;
                        break;
                    default:
                        CheckChange(modifier, item, shape, isClosed, thickness is not null);
                        modifiers.Add(modifier);
                        break;
                }
            }
        }

        return new SkinSpec(shape, modifiers, thickness, mirror, points, isClosed);
    }

    /// <summary>Refuses a modifier the shape before it does not suit.</summary>
    private static void CheckChange(Modifier modifier, FileNode node, Shape shape, bool isClosed, bool isThick)
    {
        if (isThick)
            throw node.Refuse("this has to come before the thickness");
        if (modifier.NeedsSheet && isClosed)
            throw node.Refuse("this works on an open sheet: give the shape \"lids\": false, or lines that are not a ring");
        if (modifier.LeastRowPoints <= shape.RowPoints)
            return;
        throw node.Refuse(
            shape.RowPoints == 0
                ? "this shape has no rows of points to fold"
                : $"so many need at least {modifier.LeastRowPoints} columns; the shape has {shape.RowPoints}"
        );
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

    /// <summary>A colour as it is typed, red, green and blue from 0 to 1: paint is mixed in these, not in linear light.</summary>
    private static Vector3 ReadTyped(FileNode node, Dictionary<string, ModelMaterial> colours)
    {
        Vector4 linear = ReadColour(node, colours).BaseColorFactor;
        return new Vector3(SrgbEncoding.Encode(linear.X), SrgbEncoding.Encode(linear.Y), SrgbEncoding.Encode(linear.Z)) / 255;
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

/// <summary>What a file says for all its parts.</summary>
/// <param name="Colours">The colours by their names.</param>
/// <param name="Paint">How the figure is painted, or null when it is not.</param>
/// <param name="Rig">Its bones, or null.</param>
[Experimental("DRMODEL001")]
internal sealed record WholeFigure(Dictionary<string, ModelMaterial> Colours, PaintSpec? Paint, RigSpec? Rig);

/// <summary>A part as its file says it.</summary>
/// <param name="Names">Its name, and the name of the part a mirror makes of it.</param>
/// <param name="Material">Its colour, and how it shines and lets through.</param>
/// <param name="Skin">What it is made of.</param>
/// <param name="Paint">What lies over its colour.</param>
/// <param name="Bones">The bones it follows; null in a figure without a rig, and for a guide that names none.</param>
/// <param name="Numbers">The numbers typed for it, those of its paint and its bones left out.</param>
/// <param name="BoneNumbers">The numbers typed for how it follows its bones.</param>
/// <param name="IsGuide">Whether it is there for other parts alone.</param>
/// <param name="Place">Where it stands in the file.</param>
[Experimental("DRMODEL001")]
internal sealed record PartSpec(
    IReadOnlyList<string> Names,
    ModelMaterial Material,
    SkinSpec Skin,
    PartPaint Paint,
    PartBones? Bones,
    int Numbers,
    int BoneNumbers,
    bool IsGuide,
    string Place
)
{
    /// <summary>The points each of the named parts has.</summary>
    public long Points => Skin.Points;
}

/// <summary>A shape and what changes it.</summary>
/// <param name="Shape">The shape.</param>
/// <param name="Modifiers">What changes it, without the thickness and the mirror.</param>
/// <param name="Thickness">The thickness behind them, or null.</param>
/// <param name="Mirror">The mirror behind them, or null.</param>
/// <param name="Points">The points it has in the end.</param>
/// <param name="IsClosed">Whether it has no open edge in the end.</param>
[Experimental("DRMODEL001")]
internal sealed record SkinSpec(
    Shape Shape,
    IReadOnlyList<Modifier> Modifiers,
    ThicknessModifier? Thickness,
    MirrorModifier? Mirror,
    long Points,
    bool IsClosed
)
{
    /// <summary>The earlier parts it needs.</summary>
    public IEnumerable<PartRef> Needs => Shape.Needs.Concat(Modifiers.SelectMany(modifier => modifier.Needs));

    /// <summary>Makes its surface, without the mirror.</summary>
    public Surface Make(Others others, CancellationToken cancellationToken) =>
        Thicken(MakeOuter(others, cancellationToken), others, cancellationToken);

    /// <summary>Makes its surface, without the thickness and the mirror.</summary>
    public Surface MakeOuter(Others others, CancellationToken cancellationToken)
    {
        Surface surface = Shape.Make(others, cancellationToken);
        foreach (Modifier modifier in Modifiers)
            surface = modifier.Change(surface, others, cancellationToken);
        return surface;
    }

    /// <summary>Gives what <see cref="MakeOuter"/> made its thickness.</summary>
    public Surface Thicken(Surface outer, Others others, CancellationToken cancellationToken) =>
        Thickness?.Change(outer, others, cancellationToken) ?? outer;
}
