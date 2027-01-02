using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Painting;

namespace Darkraise.Models.Polygons;

/// <summary>
/// A mesh file: a <see cref="PolygonMesh"/> and the steps to do to it, as JSON. A row of numbers stands there as a list
/// or as base64 of little-endian 32-bit values, which another program writes at once and which rounds nothing.
/// </summary>
/// <param name="Mesh">The mesh.</param>
/// <param name="Steps">What to do to it, in this order.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonMeshFile(PolygonMesh Mesh, IReadOnlyList<PolygonStep> Steps)
{
    /// <summary>The version a file names.</summary>
    public const int Version = 1;

    private const int UsualView = 512;

    internal const int LongestName = 200;
    private const string AsItIs = "as it is";

    // How many clips a step may name, and how many times it may tell that a foot stands.
    private const int MostNamed = 1024;

    // How many leg lengths a typed pose may shift something, and how many bones it may name: more than there are.
    private const double MostLegs = 1000;
    private const int MostPosed = 64;

    // Metres a second: past the speed of any figure's feet.
    private const double MostSpeed = 1000;
    private const string Moved = "moved";
    private const int Depth = 8;

    // Past any model, and far enough from the end of single precision that no step's sums leave it.
    internal const float Largest = 1e6f;

    internal static readonly string[] StepNames =
    [
        "soften",
        "evenNormals",
        "shade",
        "reduce",
        "turn",
        "weld",
        "keep",
        "place",
        "split",
        "mend",
        "turnOut",
        "unwrap",
        "bake",
        "bones",
        "cut",
        "pose",
        "mark",
        "smooth",
        "backs",
        "skeleton",
        "weights",
        "clip",
        "check",
        "ground",
        "animate",
    ];

    /// <summary>The pictures it asks for; none for the usual one.</summary>
    public IReadOnlyList<PolygonView> Views { get; init; } = [];

    /// <summary>Whether another seed could give another mesh: a value of its <c>named</c> is drawn, or the seed is used.</summary>
    public bool UsesSeed { get; init; }

    /// <summary>
    /// The files that were read for it beside itself, as full paths: the model, the buffers, materials and pictures which that
    /// names, and the pictures it names itself.
    /// </summary>
    public IReadOnlyList<string> FilesRead { get; init; } = [];

    /// <summary>
    /// What was left out of the model, such as a picture that is not there, and its clips when the file asks for none; cameras are
    /// not told.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Reads a mesh file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The mesh and its steps.</returns>
    /// <exception cref="FileFormatException">Something in the file is wrong or past a limit; the message names the place.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static PolygonMeshFile Read(
        string path,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Read(path, NoneTyped, limits, cancellationToken);

    /// <summary>Reads a mesh file whose steps may use clips that are typed already.</summary>
    /// <param name="path">The file.</param>
    /// <param name="typed">The clips that a step <c>animate</c> may <c>use</c>, by the names it has for them.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The mesh and its steps.</returns>
    /// <exception cref="FileFormatException">Something in the file is wrong or past a limit; the message names the place.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static PolygonMeshFile Read(
        string path,
        IReadOnlyDictionary<string, AnimateStep> typed,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Read(path, typed, NothingSet, limits, cancellationToken);

    /// <summary>Reads a mesh file with other values for some of its names.</summary>
    /// <param name="path">The file.</param>
    /// <param name="typed">The clips that a step <c>animate</c> may <c>use</c>, by the names it has for them.</param>
    /// <param name="set">What takes the place of a value under <c>named</c>, by its name; <c>seed</c> is always there.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The mesh and its steps.</returns>
    /// <exception cref="FileFormatException">Something in the file is wrong or past a limit; the message names the place.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static PolygonMeshFile Read(
        string path,
        IReadOnlyDictionary<string, AnimateStep> typed,
        IReadOnlyDictionary<string, string> set,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentException.ThrowIfNullOrEmpty(path);
        limits ??= PolygonLimits.Default;
        using IByteSource source = ByteSource.FromFile(path);
        string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        return Read(ReferenceSet.ReadAll(source, limits.MaxFileBytes, "the file"), folder, typed, set, limits, cancellationToken);
    }

    /// <summary>
    /// Reads a clip that is typed in a file of its own, for others to use: an object with the keys <c>seconds</c>, <c>loop</c>,
    /// <c>mirror</c> and <c>keys</c> of a step <c>animate</c>.
    /// </summary>
    /// <param name="file">The file, JSON in UTF-8.</param>
    /// <param name="name">The name the clip gets.</param>
    /// <returns>The clip as a step.</returns>
    /// <exception cref="FileFormatException">Something in the file is wrong or past a limit; the message names the place.</exception>
    public static AnimateStep ReadTyped(ReadOnlyMemory<byte> file, string name)
    {
        using JsonDocument document = FileNode.Parse(file, Depth);
        FileNode root = FileNode.Root(document);
        root.Allow(PolygonFormat.TypedClipKeys);
        return ReadTyped(root, name, PolygonLimits.Default);
    }

    private static readonly Dictionary<string, AnimateStep> NoneTyped = [];
    private static readonly Dictionary<string, string> NothingSet = [];

    /// <summary>Reads a mesh file from its bytes. One that names a model is refused: only a file has a folder to look in.</summary>
    /// <param name="file">The file, JSON in UTF-8.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The mesh and its steps.</returns>
    /// <exception cref="FileFormatException">Something in the file is wrong or past a limit; the message names the place.</exception>
    public static PolygonMeshFile Read(
        ReadOnlyMemory<byte> file,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Read(file, null, NoneTyped, NothingSet, limits ?? PolygonLimits.Default, cancellationToken);

    private static PolygonMeshFile Read(
        ReadOnlyMemory<byte> file,
        string? folder,
        IReadOnlyDictionary<string, AnimateStep> typed,
        IReadOnlyDictionary<string, string> set,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (file.Length > limits.MaxFileBytes)
            throw new ModelLimitExceededException($"the file has {file.Length} bytes, allowed are {limits.MaxFileBytes}");
        (JsonDocument workedOut, bool usesSeed) = NamedValues.Parse(file, Depth, limits.MaxFileBytes, set, cancellationToken);
        using JsonDocument document = workedOut;
        FileNode root = FileNode.Root(document);
        root.Allow(PolygonFormat.FileKeys);
        root.Need("version").Number(Version, Version);
        string? name = root.Find("name") is FileNode given ? ReadName(given) : null;
        PolygonMesh mesh;
        string[] read = [];
        string[] notes = [];
        if (root.Find("model") is FileNode model)
        {
            (mesh, read, notes) = ReadModel(root, model, name, folder, limits, cancellationToken);
        }
        else
        {
            foreach (string key in PolygonFormat.ModelKeys)
            {
                if (root.Find(key) is FileNode opening)
                    throw opening.Refuse("this goes with 'model', and the file has none");
            }

            mesh = ReadMesh(root, name ?? "mesh", limits, cancellationToken);
        }

        if (root.Find("pictures") is FileNode pictures)
        {
            (mesh, string[] seen) = Dress(mesh, pictures, folder, limits, cancellationToken);
            read = [.. read, .. seen];
        }

        FileNode[] steps = root.Find("steps")?.Items(limits.MaxSteps) ?? [];
        FileNode[] views = root.Find("views")?.Items(limits.MaxViews) ?? [];
        var state = new StepsRead(mesh, views, folder, typed);
        var made = new PolygonMeshFile(mesh, [.. steps.Select(step => ReadStep(step, state, limits, cancellationToken))])
        {
            FilesRead = [.. read, .. state.FilesRead.Where(one => !read.Contains(one, StringComparer.Ordinal))],
            Notes = notes,
            UsesSeed = usesSeed,
            Views = [.. views.Select(view => ReadView(view, state, limits, cancellationToken))],
        };
        // Their names become names of files, of which Windows takes two that differ in their case alone for one.
        Unlike(views, made.Views.Select(view => view.Name.ToUpperInvariant()));
        return made;
    }

    /// <summary>Puts the pictures on every material of a mesh that has none yet.</summary>
    private static (PolygonMesh Mesh, string[] Read) Dress(
        PolygonMesh mesh,
        FileNode node,
        string? folder,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
    {
        node.Allow(PolygonFormat.PictureKeys);
        if (mesh.Uvs.Count == 0)
            throw node.Refuse("the mesh has no UV layer they could lie on");
        if (mesh.Materials.Any(material => (material.ColourPicture ?? material.NormalPicture) is not null))
            throw node.Refuse("the model brings pictures of its own");
        var read = new List<string>();
        PolygonPicture? colour = Picture("colour");
        PolygonPicture? normals = Picture("normals");
        if (read.Count == 0)
            throw node.Refuse("'colour' or 'normals' has to be there");
        mesh = mesh.With(
            materials:
            [
                .. mesh.Materials.Select(material =>
                    material with
                    {
                        Colour = colour is null ? material.Colour : Vector3.One,
                        ColourPicture = colour,
                        NormalPicture = normals,
                    }
                ),
            ]
        );
        return (mesh, [.. read]);

        PolygonPicture? Picture(string key)
        {
            if (node.Find(key) is not FileNode given)
                return null;
            string path = PathOf(given, folder, "picture");
            try
            {
                using IByteSource source = ByteSource.FromFile(path);
                if (source.Length > limits.MaxPictureBytes)
                    throw new ModelLimitExceededException(
                        $"{given.Place}: it has {source.Length} bytes, allowed are {limits.MaxPictureBytes}"
                    );
                byte[] bytes = new byte[source.Length];
                _ = source.ReadAt(0, bytes);
                read.Add(path);
                var picture = new PolygonPicture(bytes, TextureSampler.Default);
                // Opened once here, so that one that cannot be read is told at its place and not drawn without a word.
                picture.Open(cancellationToken).Dispose();
                return picture;
            }
            catch (Exception e) when (e is ImagingException and not ModelLimitExceededException or InvalidDataException)
            {
                throw new MalformedFileException($"{given.Place}: {given.String()} cannot be read as a picture: {e.Message}", e);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new MalformedFileException($"{given.Place}: {given.String()}: {e.Message}", e);
            }
        }
    }

    private static PolygonView ReadView(
        FileNode node,
        StepsRead state,
        PolygonLimits limits,
        CancellationToken cancellationToken,
        bool isMarked = false
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        node.Allow(PolygonFormat.ViewKeys);
        FileNode named = node.Need("name");
        string name = named.String();
        if (name.Length is 0 or > 64 || !name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_'))
            throw named.Refuse("1 to 64 letters, digits, - and _ are expected here: the name becomes part of a file's");
        if (node.Find("size") is null && limits.MaxTexels < UsualView)
            throw node.Refuse($"without size a picture is {UsualView} texels wide, allowed are {limits.MaxTexels}");
        FileNode? on = node.Find("on");
        FileNode? box = node.Find("box");
        if ((node.Find("pose") ?? on ?? DrawnBones()) is FileNode bent)
            state.NeedBones(bent);
        if (on is FileNode wanted && box is not null)
            throw wanted.Refuse("'box' says already what fills the picture");
        if (node.Find("pose") is FileNode pose)
            state.AddPoses(pose, 1, limits);
        FileNode? clip = node.Find("clip");
        FileNode? moments = node.Find("moments");
        if ((clip is null) != (moments is null))
            throw (clip ?? moments)!.Value.Refuse("'clip' and 'moments' go together: which clip, and which seconds of it");
        if (clip is not null && node.Find("pose") is FileNode both)
            throw both.Refuse("the clip says already how the bones are turned");
        PolygonMoment[] shown = moments is FileNode list
            ? [.. list.Items(limits.MaxMoments, 1).Select(one => ReadMoment(one, node, limits))]
            : [];
        int size = node.Find("size") is FileNode wide ? Texels(wide, 16, limits) : UsualView;
        if (!isMarked)
            state.AddPictures(node, shown.Length, size, limits);
        return new PolygonView(name)
        {
            Clip = clip is FileNode there ? ReadClipThere(there, state) : null,
            Moments = shown,
            Pose = ReadTurns(node.Find("pose"), state.Bones),
            Backs = node.Find("backs")?.Flag() ?? true,
            Bones = node.Find("bones")?.Flag() ?? false,
            On = on is null ? [] : KnownNames(on, [.. state.Bones.Select(bone => bone.Name)], "bone"),
            Box = box is FileNode part ? ReadBox(part) : null,
            Turn = node.Find("turn")?.Number(-360, 360) ?? 0,
            Up = node.Find("up")?.Number(-90, 90) ?? 0,
            Size = size,
            Flat = One("light", "lit", "flat"),
            Parallel = node.Find("parallel")?.Flag() ?? false,
            Clear = One("ground", "light", "clear"),
            Fit = One("fit", "sphere", "front") ? PolygonFit.Front : PolygonFit.Sphere,
            Room = node.Find("room")?.Number(1, 10) ?? 1.05,
        };

        FileNode? DrawnBones() => node.Find("bones") is FileNode drawn && drawn.Flag() ? drawn : null;

        // Whether the key says the second of two words; the first is the usual one.
        bool One(string key, string usual, string other)
        {
            if (node.Find(key) is not FileNode word)
                return false;
            string said = word.String();
            return said == other || (said == usual ? false : throw word.Refuse($"\"{usual}\" or \"{other}\" is expected here"));
        }
    }

    /// <summary>A moment of a clip: its second alone, or with where the camera looks.</summary>
    private static PolygonMoment ReadMoment(FileNode node, FileNode view, PolygonLimits limits)
    {
        if (!node.IsObject)
            return new PolygonMoment(Second(node));
        node.Allow(PolygonFormat.MomentKeys);
        double at = Second(node.Need("at"));
        if (PolygonFormat.MomentKeys.Skip(1).All(key => node.Find(key) is null))
            return new PolygonMoment(at);
        return new PolygonMoment(at)
        {
            Look = new PolygonLook(
                ReadPlace(node.Need("centre")),
                (node.Find("turn") ?? view.Find("turn"))?.Number(-360, 360) ?? 0,
                (node.Find("up") ?? view.Find("up"))?.Number(-90, 90) ?? 0,
                node.Need("across").Number(1e-3, Largest)
            ),
        };

        // Longer than any clip can be, at the lowest rate there is.
        double Second(FileNode node) => node.Number(0, limits.MaxFrames / PolygonClip.LeastRate);
    }

    private static PolygonBox ReadBox(FileNode node)
    {
        FileNode[] corners = node.Items(2, 2);
        (Vector3 from, Vector3 to) = (Corner(corners[0]), Corner(corners[1]));
        if (Vector3.Min(from, to) != from || from == to)
            throw corners[1].Refuse("the upper corner is expected here: no number below the first one's, and one above");
        return new PolygonBox(from, to);

        static Vector3 Corner(FileNode corner)
        {
            FileNode[] shares = corner.Items(3, 3);
            return new((float)shares[0].Number(-1, 2), (float)shares[1].Number(-1, 2), (float)shares[2].Number(-1, 2));
        }
    }

    private static string PathOf(FileNode node, string? folder, string what)
    {
        string given = node.String();
        if (folder is null)
            throw node.Refuse($"only a mesh file on disk can name a {what}: it is looked for beside that file");
        if (given.Length == 0 || given.Contains('\0', StringComparison.Ordinal))
            throw node.Refuse($"the path of a {what} file is expected here");
        // Such a path reaches another computer or a device: a mesh file from elsewhere must not make this one call there.
        string start = given.Replace('/', '\\');
        if (start.StartsWith(@"\\", StringComparison.Ordinal) || start.StartsWith(@"\??\", StringComparison.Ordinal))
            throw node.Refuse($"a {what} on this computer is expected here, not a path of the network or of a device");
        return Path.GetFullPath(Path.Combine(folder, given));
    }

    private static (PolygonMesh Mesh, string[] Read, string[] Notes) ReadModel(
        FileNode root,
        FileNode node,
        string? name,
        string? folder,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
    {
        foreach (string key in PolygonFormat.ShapeKeys)
        {
            if (root.Find(key) is FileNode shape)
                throw shape.Refuse("the model brings its own; leave out either this key or 'model'");
        }

        string path = PathOf(node, folder, "model");
        string given = node.String();
        bool apart = root.Find("apart") is FileNode flag && flag.Flag();
        bool bound = root.Find("bound") is FileNode rest && rest.Flag();
        FileNode[] left = root.Find("leave")?.Items(limits.MaxNodes) ?? [];
        string[] leave = [.. left.Select(one => one.String())];
        FileNode[] wished = root.Find("clips")?.Items(limits.MaxClips) ?? [];
        string[] clips = [.. wished.Select(one => one.String())];
        var opening = new PolygonModelOptions
        {
            Apart = apart,
            Bound = bound,
            Leave = leave,
            Clips = clips,
        };
        // Has its place already, which is not that of the model.
        MalformedFileException? refused = null;
        try
        {
            (Model model, List<string> read) = OpenModel(path, limits, cancellationToken);
            if (PolygonModel.Missing(model, leave, out HashSet<string> names, cancellationToken) is >= 0 and int missing)
                refused = left[missing]
                    .Refuse(
                        $"the model draws no mesh of this name; the nearest is '{FileNode.Nearest(leave[missing], [.. names])}'"
                    );
            string[] clipNames = clips.Length > 0 ? ModelClips.Names(model) : [];
            if (refused is null && ModelClips.Missing(clipNames, clips) is >= 0 and int unknown)
                refused = wished[unknown].Refuse(ModelClips.Unknown(clips[unknown], clipNames));
            if (refused is not null)
                throw refused;
            name ??= PolygonModel.CleanName(Path.GetFileNameWithoutExtension(path), "mesh");
            IEnumerable<string> notes = ModelClips
                .Notes(model, clips)
                .Concat(
                    model
                        .Report.Notes.Where(note =>
                            note.Kind != ModelLoadNoteKind.SkippedCamera
                            && (note.Kind != ModelLoadNoteKind.SkippedAnimation || clips.Length > 0)
                        )
                        .Select(note => note.Message)
                )
                .Distinct();
            return (PolygonModel.Open(model, name, limits, opening, cancellationToken), [.. read], [.. notes]);
        }
        catch (ModelLimitExceededException e)
        {
            throw new ModelLimitExceededException($"{node.Place}: {given}: {e.Message}");
        }
        catch (Exception e) when (e != refused && e is ImagingException or IOException or UnauthorizedAccessException)
        {
            throw new MalformedFileException($"{node.Place}: {given}: {e.Message}", e);
        }
    }

    /// <summary>Reads a model from disk, and tells the files that were read for it, itself first.</summary>
    private static (Model Model, List<string> Read) OpenModel(
        string path,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
    {
        using IByteSource source = ByteSource.FromFile(path);
        if (source.Length > limits.MaxModelBytes)
            throw new ModelLimitExceededException($"it has {source.Length} bytes, allowed are {limits.MaxModelBytes}");
        var read = new List<string> { path };
        var seen = new HashSet<string>(read, StringComparer.Ordinal);
        string beside = Path.GetDirectoryName(path) ?? "";
        var options = new ModelReadOptions
        {
            ResolveFile = relative =>
            {
                string at = Path.Combine(beside, relative);
                // Asked first: it says no to a name that is none, where GetFullPath throws.
                if (!File.Exists(at))
                    return null;
                at = Path.GetFullPath(at);
                if (seen.Add(at))
                    read.Add(at);
                return ByteSource.FromFile(at);
            },
            Limits = new ModelLimits
            {
                MaxInputBytes = limits.MaxModelBytes,
                MaxBufferBytes = limits.MaxModelBytes,
                MaxImageBytes = limits.MaxModelBytes,
                MaxVertices = limits.MaxPoints,
                MaxIndices = limits.MaxPoints,
                MaxRecords = 2_000_000,
            },
        };
        return (ModelReaderRegistry.CreateDefault().ReadFile(path, options, cancellationToken), read);
    }

    private static PolygonMesh ReadMesh(FileNode root, string name, PolygonLimits limits, CancellationToken cancellationToken)
    {
        Vector3[] points = Rows<Vector3>(root.Need("points"), 3, null, "point", limits, cancellationToken);
        FileNode sizesNode = root.Need("sizes");
        int[] sizes = sizesNode.Wholes(limits.MaxPoints, 3, limits.MaxPoints, cancellationToken);
        FileNode cornersNode = root.Need("corners");
        int[] corners = cornersNode.Wholes(limits.MaxPoints, 0, points.Length - 1, cancellationToken);
        CheckFaces(sizesNode, sizes, cornersNode, corners, points.Length, cancellationToken);

        FileNode[] materialNodes = root.Need("materials").Items(limits.MaxMaterials, 1);
        var materials = new PolygonMaterial[materialNodes.Length];
        for (int i = 0; i < materials.Length; i++)
            materials[i] = ReadMaterial(materialNodes[i]);
        Unlike(materialNodes, materials.Select(m => m.Name));

        PolygonSkin? skin = ReadSkin(
            root.Find("bones"),
            root.Find("armature"),
            root.Find("weights"),
            points.Length,
            limits,
            cancellationToken
        );
        return new PolygonMesh
        {
            Name = name,
            Points = points,
            Sizes = sizes,
            Corners = corners,
            Materials = materials,
            FaceMaterials = root.Find("faceMaterials") is FileNode faces
                ? Exactly(faces, faces.Wholes(limits.MaxPoints, 0, materials.Length - 1, cancellationToken), sizes.Length, "face")
                : default,
            Uvs = Layers<Vector2>(root.Find("uvs"), 2, limits.MaxUvLayers, corners.Length, limits, cancellationToken),
            Colours = Layers<Vector4>(root.Find("colours"), 4, limits.MaxColourLayers, corners.Length, limits, cancellationToken),
            Normals = root.Find("normals") is FileNode normals
                ? Rows<Vector3>(normals, 3, corners.Length, "corner", limits, cancellationToken)
                : default,
            Marks = ReadMarks(root.Find("marks"), sizes.Length, limits, cancellationToken),
            Nodes = ReadNodes(root.Find("nodes"), limits),
            Skin = skin,
            Clips = ReadClips(root.Find("clips"), skin, limits, cancellationToken),
        };
    }

    /// <summary>
    /// Writes the file; every row of numbers goes out as base64, so reading it again gives the same bits. The pictures of
    /// materials are left out: a mesh file has no place for them.
    /// </summary>
    /// <param name="output">Where it goes.</param>
    /// <param name="limits">The limits it is to be read with; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the writing.</param>
    /// <exception cref="ModelLimitExceededException">
    /// <see cref="Read(ReadOnlyMemory{byte}, PolygonLimits?, CancellationToken)"/> would refuse the file, for its size or for
    /// something in the mesh, such as a point too far out or two materials of one name; the message names the key.
    /// </exception>
    public void Write(Stream output, PolygonLimits? limits = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        limits ??= PolygonLimits.Default;
        Mesh.Check();
        PolygonMeshRules.Hold(Mesh, limits, cancellationToken);
        using var json = new Utf8JsonWriter(output);
        json.WriteStartObject();
        json.WriteNumber("version", Version);
        json.WriteString("name", Mesh.Name);
        Row("points", Mesh.Points.Span);
        Row("sizes", Mesh.Sizes.Span);
        Row("corners", Mesh.Corners.Span);
        List(
            "materials",
            Mesh.Materials,
            material =>
            {
                json.WriteString("name", material.Name);
                Numbers("colour", material.Colour.X, material.Colour.Y, material.Colour.Z);
            }
        );
        if (Mesh.FaceMaterials.Length > 0)
            Row("faceMaterials", Mesh.FaceMaterials.Span);
        List(
            "uvs",
            Mesh.Uvs,
            layer =>
            {
                json.WriteString("name", layer.Name);
                Row("values", layer.Values.Span);
            }
        );
        List(
            "colours",
            Mesh.Colours,
            layer =>
            {
                json.WriteString("name", layer.Name);
                Row("values", layer.Values.Span);
            }
        );
        if (Mesh.Normals.Length > 0)
            Row("normals", Mesh.Normals.Span);
        List(
            "marks",
            Mesh.Marks,
            mark =>
            {
                json.WriteString("name", mark.Name);
                Row<int>("faces", [.. Enumerable.Range(0, mark.Faces.Length).Where(face => mark.Faces.Span[face])]);
            }
        );
        List(
            "nodes",
            Mesh.Nodes,
            node =>
            {
                json.WriteString("name", node.Name);
                Numbers("place", node.Place.X, node.Place.Y, node.Place.Z);
                Numbers("turn", node.Turn.X, node.Turn.Y, node.Turn.Z, node.Turn.W);
                json.WriteNumber("scale", node.Scale);
            }
        );
        if (Mesh.Skin is PolygonSkin skin)
            WriteSkin(skin);
        List("clips", Mesh.Clips, WriteClip);
        List("steps", Steps, WriteStep);
        List("views", Views, WriteView);
        json.WriteEndObject();
        json.Flush();
        if (json.BytesCommitted > limits.MaxFileBytes)
            throw new ModelLimitExceededException(
                $"the mesh file: it has {json.BytesCommitted} bytes, allowed are {limits.MaxFileBytes}"
            );

        void Row<T>(string key, ReadOnlySpan<T> values)
            where T : unmanaged
        {
            cancellationToken.ThrowIfCancellationRequested();
            NeedLittleEndian();
            json.WriteBase64String(key, MemoryMarshal.AsBytes(values));
        }

        void Numbers(string key, params ReadOnlySpan<float> values)
        {
            json.WriteStartArray(key);
            foreach (float value in values)
                json.WriteNumberValue(value);
            json.WriteEndArray();
        }

        void Names(string key, IReadOnlyList<string> names)
        {
            json.WriteStartArray(key);
            foreach (string name in names)
                json.WriteStringValue(name);
            json.WriteEndArray();
        }

        void List<T>(string key, IReadOnlyList<T> items, Action<T> write)
        {
            if (items.Count == 0)
                return;
            json.WriteStartArray(key);
            foreach (T item in items)
            {
                json.WriteStartObject();
                write(item);
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        void WriteSkin(PolygonSkin skin)
        {
            if (skin.Armature != PolygonSkin.UsualArmature)
                json.WriteString("armature", skin.Armature);
            List(
                "bones",
                skin.Bones,
                bone =>
                {
                    json.WriteString("name", bone.Name);
                    if (bone.Parent >= 0)
                        json.WriteString("parent", skin.Bones[bone.Parent].Name);
                    Numbers("place", bone.Place.X, bone.Place.Y, bone.Place.Z);
                    Numbers("turn", bone.Turn.X, bone.Turn.Y, bone.Turn.Z, bone.Turn.W);
                }
            );
            int[] bones = new int[skin.Weights.Length * 4];
            var values = new Vector4[skin.Weights.Length];
            for (int i = 0; i < values.Length; i++)
            {
                JointInfluences at = skin.Weights.Span[i];
                (bones[4 * i], bones[(4 * i) + 1]) = (at.Joint0, at.Joint1);
                (bones[(4 * i) + 2], bones[(4 * i) + 3]) = (at.Joint2, at.Joint3);
                values[i] = at.Weights;
            }

            json.WriteStartObject("weights");
            Row<int>("bones", bones);
            Row<Vector4>("values", values);
            json.WriteEndObject();
        }

        void WriteClip(PolygonClip clip)
        {
            json.WriteString("name", clip.Name);
            json.WriteNumber("rate", clip.Rate);
            json.WriteNumber("frames", clip.Frames);
            json.WriteStartObject("bones");
            foreach (PolygonMotion motion in clip.Motions)
            {
                json.WriteStartObject(Mesh.Skin!.Bones[motion.Bone].Name);
                Row("turns", motion.Turns.Span);
                Row("places", motion.Places.Span);
                if (!motion.Scales.IsEmpty)
                    Row("scales", motion.Scales.Span);
                json.WriteEndObject();
            }

            json.WriteEndObject();
            // A mesh may hold more than the writer should keep in memory at once.
            json.Flush();
        }

        void WriteView(PolygonView view)
        {
            json.WriteString("name", view.Name);
            json.WriteNumber("turn", view.Turn);
            json.WriteNumber("up", view.Up);
            json.WriteNumber("size", view.Size);
            json.WriteString("light", view.Flat ? "flat" : "lit");
            json.WriteBoolean("parallel", view.Parallel);
            json.WriteString("ground", view.Clear ? "clear" : "light");
            json.WriteString("fit", view.Fit == PolygonFit.Front ? "front" : "sphere");
            json.WriteNumber("room", view.Room);
            if (view.Pose.Count > 0)
                WriteTurns("pose", view.Pose);
            if (view.Clip is not null)
            {
                json.WriteString("clip", view.Clip);
                WriteMoments(view.Moments);
            }

            if (!view.Backs)
                json.WriteBoolean("backs", false);
            if (view.Bones)
                json.WriteBoolean("bones", true);
            if (view.On.Count > 0)
                Names("on", view.On);
            if (view.Box is PolygonBox box)
            {
                json.WriteStartArray("box");
                WritePlace(box.From);
                WritePlace(box.To);
                json.WriteEndArray();
            }
        }

        void WriteMoments(IReadOnlyList<PolygonMoment> moments)
        {
            json.WriteStartArray("moments");
            foreach (PolygonMoment moment in moments)
            {
                if (moment.Look is not PolygonLook look)
                {
                    json.WriteNumberValue(moment.At);
                    continue;
                }

                json.WriteStartObject();
                json.WriteNumber("at", moment.At);
                json.WritePropertyName("centre");
                WritePlace(look.Centre);
                json.WriteNumber("turn", look.Turn);
                json.WriteNumber("up", look.Up);
                json.WriteNumber("across", look.Across);
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        void WriteBones(BonesStep step)
        {
            Names("drop", step.Drop);
            json.WriteNumber("share", step.Share);
            Names("merge", step.Merge);
            Pairs("rename", step.Rename);
            Pairs("parent", step.Parent);
            List(
                "add",
                step.Add,
                bone =>
                {
                    json.WriteString("name", bone.Name);
                    if (bone.Parent is not null)
                        json.WriteString("parent", bone.Parent);
                    Numbers("at", bone.At.X, bone.At.Y, bone.At.Z);
                    Numbers("turn", bone.Turn.X, bone.Turn.Y, bone.Turn.Z, bone.Turn.W);
                }
            );

            void Pairs(string key, IReadOnlyList<KeyValuePair<string, string>> pairs)
            {
                json.WriteStartObject(key);
                foreach ((string from, string to) in pairs)
                    json.WriteString(from, to);
                json.WriteEndObject();
            }
        }

        void WritePose(PoseStep step)
        {
            json.WriteStartObject("aim");
            foreach (PolygonAim aim in step.Aims)
            {
                json.WriteStartObject(aim.Bone);
                Names("with", aim.With);
                Numbers("to", aim.To.X, aim.To.Y, aim.To.Z);
                json.WriteEndObject();
            }

            json.WriteEndObject();
            WriteTurns("turn", step.Turns);
            json.WriteBoolean("rest", step.Rest);
        }

        void WriteTurns(string? key, IReadOnlyList<PolygonTurn> turns)
        {
            if (key is not null)
                json.WritePropertyName(key);
            json.WriteStartObject();
            foreach (PolygonTurn turn in turns)
            {
                json.WriteStartArray(turn.Bone);
                if (turn.About is Vector3 way)
                    WritePlace(way);
                else
                    json.WriteStringValue(turn.Axis.ToString());
                json.WriteNumberValue(turn.Degrees);
                json.WriteEndArray();
            }

            json.WriteEndObject();
        }

        void WritePlace(Vector3 place)
        {
            json.WriteStartArray();
            json.WriteNumberValue(place.X);
            json.WriteNumberValue(place.Y);
            json.WriteNumberValue(place.Z);
            json.WriteEndArray();
        }

        void WriteClipStep(ClipStep step)
        {
            json.WriteString("from", step.From.File);
            json.WriteString("clip", step.From.Clip.Name);
            json.WriteString("as", step.As);
            json.WriteString("way", step.Way == ClipWay.Moved ? Moved : AsItIs);
            if (step.Span is (double from, double to))
            {
                json.WriteStartArray("span");
                json.WriteNumberValue(from);
                json.WriteNumberValue(to);
                json.WriteEndArray();
            }

            if (step.Loop)
                json.WriteBoolean("loop", true);
            if (step.Grip > 0)
                json.WriteNumber("grip", step.Grip);
            json.WriteStartObject("bones");
            foreach ((string ours, string theirs) in step.Bones)
                json.WriteString(ours, theirs);
            json.WriteEndObject();
        }

        void WriteGroundStep(GroundStep step)
        {
            Names("clips", step.Clips);
            Names("hold", step.Hold);
            json.WriteNumber("speed", step.Speed);
            json.WriteBoolean("lies", step.Lies);
            json.WriteStartObject("stands");
            foreach ((string side, IReadOnlyList<(double From, double To)> spans) in step.Stands)
            {
                json.WriteStartArray(side);
                foreach ((double from, double to) in spans)
                {
                    json.WriteStartArray();
                    json.WriteNumberValue(from);
                    json.WriteNumberValue(to);
                    json.WriteEndArray();
                }

                json.WriteEndArray();
            }

            json.WriteEndObject();
            WriteRoles(step.Bones);
        }

        void WriteAnimateStep(AnimateStep step)
        {
            json.WriteString("as", step.As);
            json.WriteNumber("seconds", step.Seconds);
            json.WriteBoolean("loop", step.Loop);
            json.WriteBoolean("mirror", step.Mirror);
            WriteRoles(step.Bones);
            json.WriteStartArray("keys");
            foreach (PoseKey key in step.Keys)
            {
                json.WriteStartObject();
                json.WriteNumber("at", key.At);
                if (key.Hips is Vector3 hips)
                    Three("hips", hips);
                All("turn", key.Turn, Three);
                All("aim", key.Aim, Three);
                All(
                    "feet",
                    key.Feet,
                    (side, foot) =>
                    {
                        json.WriteStartObject(side);
                        Three("at", foot.At);
                        json.WriteNumber("pitch", foot.Pitch);
                        if (foot.Under > 0)
                            json.WriteNumber("under", foot.Under);
                        json.WriteEndObject();
                    }
                );
                All("grip", key.Grip, json.WriteNumber);
                json.WriteEndObject();
            }

            json.WriteEndArray();

            void All<T>(string what, IReadOnlyList<KeyValuePair<string, T>> all, Action<string, T> write)
            {
                if (all.Count == 0)
                    return;
                json.WriteStartObject(what);
                foreach ((string name, T value) in all)
                    write(name, value);
                json.WriteEndObject();
            }

            void Three(string what, Vector3 three)
            {
                json.WriteStartArray(what);
                json.WriteNumberValue(three.X);
                json.WriteNumberValue(three.Y);
                json.WriteNumberValue(three.Z);
                json.WriteEndArray();
            }
        }

        void WriteRoles(IReadOnlyList<KeyValuePair<string, string>> bones)
        {
            json.WriteStartObject("bones");
            foreach ((string role, string bone) in bones)
                json.WriteString(role, bone);
            json.WriteEndObject();
        }

        void WriteMark(MarkStep step)
        {
            json.WriteString("as", step.As);
            if (step.Bones.Count > 0)
            {
                Names("bones", step.Bones);
                json.WriteBoolean("below", step.Below);
                json.WriteString("by", step.By == PolygonFaceRule.Main ? "main" : "share");
            }

            Names("materials", step.Materials);
            Names("without", step.Without);
            if (step.Rects.Count > 0)
                Rects(step.Rects);
        }

        void Rects(IReadOnlyList<PolygonRect> rects)
        {
            json.WriteStartArray("rects");
            foreach (PolygonRect rect in rects)
            {
                json.WriteStartArray();
                foreach (double side in new[] { rect.Left, rect.Top, rect.Right, rect.Bottom })
                    json.WriteNumberValue(side);
                json.WriteEndArray();
            }

            json.WriteEndArray();
        }

        void WriteStep(PolygonStep step)
        {
            json.WriteString("do", step.Name);
            switch (step)
            {
                case SoftenStep soften:
                    json.WriteNumber("levels", soften.Levels);
                    Names("clamp", soften.Clamp);
                    if (soften.Crease is not null)
                    {
                        json.WriteStartObject("crease");
                        json.WriteNumber("angle", soften.Crease.Angle);
                        json.WriteStartObject("soft");
                        foreach ((string mark, double crease) in soften.Crease.Soft)
                            json.WriteNumber(mark, crease);
                        json.WriteEndObject();
                        json.WriteEndObject();
                    }

                    break;
                case EvenNormalsStep even:
                    json.WriteNumber("passes", even.Passes);
                    Names("materials", even.Materials);
                    if (even.Rounded)
                        json.WriteBoolean("rounded", true);
                    break;
                case ShadeStep shade:
                    json.WriteNumber("rays", shade.Rays);
                    json.WriteNumber("distance", shade.Distance);
                    json.WriteNumber("least", shade.Least);
                    if (shade.Rounded)
                        json.WriteBoolean("rounded", true);
                    break;
                case ReduceStep reduce:
                    if (reduce.Share is double left)
                        json.WriteNumber("share", left);
                    else
                        json.WriteNumber("triangles", reduce.Triangles);
                    if (reduce.Only is not null)
                        json.WriteString("only", reduce.Only);
                    if (reduce.But is not null)
                        json.WriteString("but", reduce.But);
                    break;
                case TurnStep turn:
                    json.WriteNumber("degrees", turn.Degrees);
                    break;
                case WeldStep weld:
                    json.WriteNumber("share", weld.Share);
                    if (weld.Bare)
                        json.WriteBoolean("bare", true);
                    if (weld.Middle)
                        json.WriteBoolean("middle", true);
                    break;
                case KeepStep keep:
                    json.WriteString("as", keep.As);
                    break;
                case PlaceStep place:
                    json.WriteNumber("height", place.Height);
                    break;
                case MendStep mend:
                    json.WriteNumber("share", mend.Share);
                    json.WriteNumber("hole", mend.Hole);
                    json.WriteNumber("piece", mend.Piece);
                    break;
                case UnwrapStep unwrap:
                    json.WriteNumber("size", unwrap.Size);
                    break;
                case BakeStep bake:
                    json.WriteString("from", bake.From);
                    json.WriteNumber("size", bake.Size);
                    json.WriteNumber("margin", bake.Margin);
                    json.WriteNumber("out", bake.Out);
                    json.WriteNumber("in", bake.In);
                    break;
                case BonesStep change:
                    WriteBones(change);
                    break;
                case CutStep cut:
                    Rects(cut.Rects);
                    break;
                case PoseStep pose:
                    WritePose(pose);
                    break;
                case MarkStep mark:
                    WriteMark(mark);
                    break;
                case SmoothStep smooth:
                    json.WriteNumber("angle", smooth.Angle);
                    json.WriteStartObject("over");
                    foreach ((string mark, PolygonOver sides) in smooth.Over)
                        json.WriteString(mark, sides == PolygonOver.Both ? "both" : "either");
                    json.WriteEndObject();
                    break;
                case BacksStep backs:
                    json.WriteNumber("offset", backs.Offset);
                    json.WriteNumber("rays", backs.Rays);
                    json.WriteNumber("reach", backs.Reach);
                    json.WriteStartArray("poses");
                    foreach (IReadOnlyList<PolygonTurn> pose in backs.Poses)
                        WriteTurns(null, pose);
                    json.WriteEndArray();
                    break;
                case SkeletonStep skeleton:
                    json.WriteString("view", skeleton.View.Name);
                    json.WriteStartObject("marks");
                    foreach ((string mark, Vector2 at) in skeleton.Marks)
                        Numbers(mark, at.X, at.Y);
                    json.WriteEndObject();
                    break;
                case WeightsStep weights:
                    json.WriteNumber("bones", weights.Bones);
                    break;
                case ClipStep clip:
                    WriteClipStep(clip);
                    break;
                case GroundStep ground:
                    WriteGroundStep(ground);
                    break;
                case AnimateStep animate:
                    WriteAnimateStep(animate);
                    break;
                case CheckStep check:
                    json.WriteString("clip", check.Clip);
                    json.WriteNumber("speed", check.Speed);
                    break;
                case SplitStep split:
                    json.WriteNumber("parts", split.Parts);
                    json.WriteNumber("part", split.Part);
                    break;
            }
        }
    }

    private static void CheckFaces(
        FileNode sizesNode,
        int[] sizes,
        FileNode cornersNode,
        int[] corners,
        int points,
        CancellationToken cancellationToken
    )
    {
        if (sizes.Length == 0)
            throw sizesNode.Refuse("one face at least is needed");
        long sum = 0;
        foreach (int size in sizes)
            sum += size;
        if (sum != corners.Length)
            throw sizesNode.Refuse($"the faces have {sum} corners, but 'corners' has {corners.Length}");
        int[] lastFace = new int[points];
        int corner = 0;
        for (int face = 0; face < sizes.Length; face++)
        {
            if ((face & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            for (int end = corner + sizes[face]; corner < end; corner++)
            {
                if (lastFace[corners[corner]] == face + 1)
                    throw cornersNode.At(corner).Refuse($"face {face} has the point {corners[corner]} twice");
                lastFace[corners[corner]] = face + 1;
            }
        }
    }

    private static PolygonMaterial ReadMaterial(FileNode node)
    {
        node.Allow(PolygonFormat.MaterialKeys);
        Vector3 colour = new(0.8f);
        if (node.Find("colour") is FileNode given)
        {
            FileNode[] parts = given.Items(3, 3);
            colour = new((float)parts[0].Number(0, 1), (float)parts[1].Number(0, 1), (float)parts[2].Number(0, 1));
        }

        return new PolygonMaterial(ReadName(node.Need("name")), colour);
    }

    private static PolygonMark[] ReadMarks(FileNode? list, int faces, PolygonLimits limits, CancellationToken cancellationToken)
    {
        FileNode[] nodes = list?.Items(limits.MaxMarks) ?? [];
        var marks = new PolygonMark[nodes.Length];
        for (int i = 0; i < marks.Length; i++)
        {
            nodes[i].Allow(PolygonFormat.MarkKeys);
            bool[] flags = new bool[faces];
            foreach (int face in nodes[i].Need("faces").Wholes(faces, 0, faces - 1, cancellationToken))
                flags[face] = true;
            marks[i] = new PolygonMark(ReadName(nodes[i].Need("name")), flags);
        }

        Unlike(nodes, marks.Select(mark => mark.Name));
        return marks;
    }

    private static PolygonNode[] ReadNodes(FileNode? list, PolygonLimits limits)
    {
        FileNode[] items = list?.Items(limits.MaxNodes) ?? [];
        var nodes = new PolygonNode[items.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            items[i].Allow(PolygonFormat.NodeKeys);
            nodes[i] = new PolygonNode(
                ReadName(items[i].Need("name")),
                ReadPlace(items[i].Need("place")),
                ReadTurn(items[i].Find("turn")),
                items[i].Find("scale") is FileNode scale ? (float)scale.Number(1e-6, Largest) : 1
            );
        }

        Unlike(items, nodes.Select(node => node.Name));
        return nodes;
    }

    private static Vector3 ReadPlace(FileNode node)
    {
        FileNode[] place = node.Items(3, 3);
        return new Vector3(Coordinate(place[0]), Coordinate(place[1]), Coordinate(place[2]));

        static float Coordinate(FileNode node) => (float)node.Number(-Largest, Largest);
    }

    private static Quaternion ReadTurn(FileNode? node)
    {
        if (node is not FileNode given)
            return Quaternion.Identity;
        FileNode[] parts = given.Items(4, 4);
        var turn = new Quaternion(Part(parts[0]), Part(parts[1]), Part(parts[2]), Part(parts[3]));
        if (turn.LengthSquared() is < 0.98f or > 1.02f)
            throw given.Refuse("a turn is x, y, z, w of a quaternion of length 1");
        // One that is as near to 1 as single precision gets stays: to divide it again would change its last bit.
        return MathF.Abs(turn.LengthSquared() - 1) > 1e-6f ? Quaternion.Normalize(turn) : turn;

        static float Part(FileNode node) => (float)node.Number(-1.01, 1.01);
    }

    private static PolygonSkin? ReadSkin(
        FileNode? list,
        FileNode? armature,
        FileNode? weights,
        int points,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (list is not FileNode named)
            return (weights ?? armature) is FileNode alone ? throw alone.Refuse("there are no 'bones' to go with") : null;
        FileNode[] items = named.Items(Math.Min(limits.MaxBones, PolygonSkin.MostBones), 1);
        string[] names = new string[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            items[i].Allow(PolygonFormat.BoneKeys);
            names[i] = ReadName(items[i].Need("name"));
        }

        Unlike(items, names);
        Dictionary<string, int> numberOf = names.Index().ToDictionary(one => one.Item, one => one.Index, StringComparer.Ordinal);
        PolygonBone[] bones =
        [
            .. items.Select(
                (item, i) => new PolygonBone(names[i], Parent(item), ReadPlace(item.Need("place")), ReadTurn(item.Find("turn")))
            ),
        ];
        if (PolygonSkin.WrongBone(bones) is (int bone, string what))
            throw (items[bone].Find("parent") ?? items[bone]).Refuse($"this bone {what}");
        return new PolygonSkin
        {
            Bones = bones,
            Armature = armature is FileNode above ? ReadName(above) : PolygonSkin.UsualArmature,
            Weights = weights is FileNode given
                ? ReadWeights(given, points, bones.Length, cancellationToken)
                : new JointInfluences[points],
        };

        int Parent(FileNode item)
        {
            if (item.Find("parent") is not FileNode parent)
                return -1;
            string name = parent.String();
            return numberOf.TryGetValue(name, out int number)
                ? number
                : throw parent.Refuse($"there is no bone of this name; the nearest is '{FileNode.Nearest(name, names)}'");
        }
    }

    private static JointInfluences[] ReadWeights(FileNode node, int points, int bones, CancellationToken cancellationToken)
    {
        node.Allow(PolygonFormat.WeightKeys);
        FileNode bonesNode = node.Need("bones");
        int[] at = Exactly(bonesNode, bonesNode.Wholes(4L * points, 0, bones - 1, cancellationToken), 4L * points, "point");
        FileNode valuesNode = node.Need("values");
        float[] values = valuesNode.Singles(4L * points, Largest, cancellationToken);
        if (values.Length != 4L * points)
            throw valuesNode.Refuse($"4 numbers for each point are expected, {4L * points} together, here are {values.Length}");
        var weights = new JointInfluences[points];
        for (int i = 0; i < points; i++)
        {
            int first = 4 * i;
            weights[i] = new JointInfluences(
                (ushort)at[first],
                (ushort)at[first + 1],
                (ushort)at[first + 2],
                (ushort)at[first + 3],
                new Vector4(values.AsSpan(first, 4))
            );
            if (PolygonSkin.WrongWeights(weights[i], bones) is string wrong)
                throw valuesNode.At(first).Refuse($"point {i} {wrong}");
        }

        return weights;
    }

    private static PolygonClip[] ReadClips(
        FileNode? list,
        PolygonSkin? skin,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (list is not FileNode given)
            return [];
        FileNode[] items = given.Items(limits.MaxClips);
        if (skin is null)
            throw given.Refuse("there are no 'bones' that they could move");
        IReadOnlyList<PolygonBone> bones = skin.Bones;
        Dictionary<string, int> numberOf = bones
            .Index()
            .ToDictionary(one => one.Item.Name, one => one.Index, StringComparer.Ordinal);
        var clips = new PolygonClip[items.Length];
        long boneFrames = 0;
        for (int i = 0; i < clips.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileNode item = items[i];
            item.Allow(PolygonFormat.ClipKeys);
            string name = ReadName(item.Need("name"));
            double rate = item.Need("rate").Number(PolygonClip.LeastRate, PolygonClip.MostRate);
            int frames = Whole(item.Need("frames"), 1, limits.MaxFrames);
            (string Key, FileNode Value)[] moved = item.Find("bones") is FileNode motions ? Members(motions, bones.Count) : [];
            boneFrames += (long)frames * moved.Length;
            // Before one of its rows is read.
            limits.CheckBoneFrames(boneFrames, given.Place);
            clips[i] = new PolygonClip(name, rate, frames, [.. moved.Select(one => ReadMotion(one.Key, one.Value, frames))]);
        }

        Unlike(items, clips.Select(clip => clip.Name));
        return clips;

        PolygonMotion ReadMotion(string bone, FileNode node, int frames)
        {
            node.Allow(PolygonFormat.MotionKeys);
            if (!numberOf.TryGetValue(bone, out int number))
                throw UnknownBone(node, bone, [.. bones.Select(one => one.Name)]);
            FileNode turnsNode = node.Need("turns");
            Quaternion[] turns = Rows<Quaternion>(turnsNode, 4, frames, "frame", limits, cancellationToken);
            for (int frame = 0; frame < turns.Length; frame++)
            {
                float length = turns[frame].LengthSquared();
                if (!(length is >= 0.98f and <= 1.02f))
                    throw turnsNode.At(4 * frame).Refuse("a turn is x, y, z, w of a quaternion of length 1");
                // As ReadTurn: one that is as near to 1 as single precision gets keeps its bits.
                if (MathF.Abs(length - 1) > 1e-6f)
                    turns[frame] = Quaternion.Normalize(turns[frame]);
            }

            return new PolygonMotion(
                number,
                turns,
                Rows<Vector3>(node.Need("places"), 3, frames, "frame", limits, cancellationToken)
            )
            {
                Scales = node.Find("scales") is FileNode scales
                    ? Rows<Vector3>(scales, 3, frames, "frame", limits, cancellationToken)
                    : default,
            };
        }
    }

    /// <summary>What the mesh will have when the next step begins, as far as the names in a step hang on it.</summary>
    private sealed class StepsRead(
        PolygonMesh mesh,
        FileNode[] views,
        string? folder,
        IReadOnlyDictionary<string, AnimateStep> typed
    )
    {
        /// <summary>The clips that a step may use by their names.</summary>
        public IReadOnlyDictionary<string, AnimateStep> Typed => typed;

        private readonly Dictionary<string, Model> _models = new(StringComparer.Ordinal);

        public FileNode[] Views => views;

        /// <summary>The files that were read for the steps.</summary>
        public List<string> FilesRead { get; } = [];

        /// <summary>The model that a step names, read once for all steps.</summary>
        public (Model Model, string Path) Open(FileNode node, PolygonLimits limits, CancellationToken cancellationToken)
        {
            string path = PathOf(node, folder, "model");
            if (_models.TryGetValue(path, out Model? model))
                return (model, path);
            try
            {
                (model, List<string> read) = OpenModel(path, limits, cancellationToken);
                FilesRead.AddRange(read.Where(one => !FilesRead.Contains(one, StringComparer.Ordinal)));
                return (_models[path] = model, path);
            }
            catch (ModelLimitExceededException e)
            {
                throw new ModelLimitExceededException($"{node.Place}: {node.String()}: {e.Message}");
            }
            catch (Exception e) when (e is ImagingException or IOException or UnauthorizedAccessException)
            {
                throw new MalformedFileException($"{node.Place}: {node.String()}: {e.Message}", e);
            }
        }

        private readonly Dictionary<(string Path, string? Clip), ClipSource> _taken = [];

        /// <summary>A clip of such a model, taken once however many steps ask for it; all of them count together against the limit.</summary>
        public ClipSource Take(Model model, string? clip, string path, PolygonLimits limits, CancellationToken cancellationToken)
        {
            if (!_taken.TryGetValue((path, clip), out ClipSource? source))
            {
                long before = _taken.Values.Sum(one => one.Clip.BoneFrames);
                _taken[(path, clip)] = source = ClipSource.Open(model, clip, path, limits, before, cancellationToken);
            }

            return source;
        }

        public string[] Uvs { get; private set; } = [.. mesh.Uvs.Select(layer => layer.Name)];

        public string[] Materials { get; private set; } = [.. mesh.Materials.Select(material => material.Name)];

        public bool HasColours { get; private set; } = mesh.Colours.Count > 0;

        public HashSet<string> Kept { get; } = new(StringComparer.Ordinal);

        public PolygonBone[] Bones { get; private set; } = [.. mesh.Skin?.Bones ?? []];

        /// <summary>The names of its clips.</summary>
        public List<string> Clips { get; } = [.. mesh.Clips.Select(clip => clip.Name)];

        public HashSet<string> Marks { get; } = new(mesh.Marks.Select(mark => mark.Name), StringComparer.Ordinal);

        private int _poses;

        public void AddPoses(FileNode node, int count, PolygonLimits limits)
        {
            _poses += count;
            if (_poses > limits.MaxPoses)
                throw new ModelLimitExceededException($"{node.Place}: allowed are {limits.MaxPoses} poses in a file");
        }

        private int _moments;
        private long _dots;

        /// <summary>Counts the pictures of a view: one, or one for each moment.</summary>
        public void AddPictures(FileNode node, int moments, int size, PolygonLimits limits)
        {
            _moments += moments;
            if (_moments > limits.MaxMoments)
                throw new ModelLimitExceededException($"{node.Place}: allowed are {limits.MaxMoments} moments in a file");
            _dots += (long)size * size * Math.Max(1, moments);
            if (_dots > limits.MaxViewDots)
                throw new ModelLimitExceededException(
                    $"{node.Place}: allowed are {limits.MaxViewDots} dots in all pictures of a file together"
                );
        }

        public void NeedBones(FileNode node)
        {
            if (Bones.Length == 0)
                throw node.Refuse(PolygonSkin.None);
        }

        /// <summary>Refuses a step that would change what the clips stand on.</summary>
        public void NeedNoClips(FileNode node)
        {
            if (Clips.Count > 0)
                throw node.Refuse(PolygonClip.InTheWay);
        }

        public void Change(FileNode node, BonesStep step, PolygonLimits limits)
        {
            try
            {
                Bones = BonePlan.Of(Bones, step, limits.MaxBones).Bones;
            }
            catch (BoneException e)
            {
                throw new MalformedFileException($"{node.Place}.{e.Place}: {e.Message}", e);
            }
        }

        /// <summary>The bones that a skeleton makes; where they are is known only when the step runs.</summary>
        public void Add((string Bone, string? Parent)[] bones, bool whole)
        {
            List<PolygonBone> all = whole ? [] : [.. Bones];
            // A finger that is marked anew keeps the bones it has.
            foreach ((string bone, string? parent) in bones.Where(one => !all.Any(there => there.Name == one.Bone)))
                all.Add(new PolygonBone(bone, all.FindIndex(one => one.Name == parent), Vector3.Zero, Quaternion.Identity));
            Bones = [.. all];
        }

        public void Unwrapped() => Uvs = [PolygonUnwrap.Layer];

        public void Bare() => (Uvs, Materials, HasColours) = ([], [mesh.Name], false);

        public void Baked() => HasColours = false;
    }

    private static PolygonStep ReadStep(FileNode node, StepsRead state, PolygonLimits limits, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FileNode kind = node.Need("do");
        switch (kind.String())
        {
            case "soften":
                node.Allow(PolygonFormat.SoftenKeys);
                return new SoftenStep(
                    node.Find("levels") is FileNode levels ? Whole(levels, 1, limits.MaxLevels) : 1,
                    KnownNames(node.Find("clamp"), state.Uvs, "UV layer")
                )
                {
                    Crease = node.Find("crease") is FileNode crease ? ReadCreases(crease, state) : null,
                };
            case "evenNormals":
                node.Allow(PolygonFormat.EvenNormalsKeys);
                return new EvenNormalsStep(
                    node.Find("passes") is FileNode passes ? Whole(passes, 1, 100) : 2,
                    node.Find("materials") is FileNode some ? KnownNames(some, state.Materials, "material") : state.Materials,
                    node.Find("rounded") is FileNode rounded && rounded.Flag()
                );
            case "shade":
                node.Allow(PolygonFormat.ShadeKeys);
                if (!state.HasColours)
                    throw node.Refuse("there is no layer in 'colours' to shade");
                return new ShadeStep(
                    node.Find("rays") is FileNode rays ? Whole(rays, 1, limits.MaxRays) : 32,
                    (float)node.Need("distance").Number(1e-6, Largest),
                    node.Find("least") is FileNode least ? (float)least.Number(0, 1) : 0,
                    node.Find("rounded") is FileNode shadeRounded && shadeRounded.Flag()
                );
            case "reduce":
                node.Allow(PolygonFormat.ReduceKeys);
                FileNode? shared = node.Find("share");
                if (shared is not null && node.Find("triangles") is FileNode both)
                    throw both.Refuse("'triangles' and 'share' say the same thing; one of them is expected here");
                return new ReduceStep(shared is null ? Whole(node.Need("triangles"), 1, limits.MaxPoints) : 0)
                {
                    Share = shared?.Number(1e-6, 1),
                    Only = ReadMark(node.Find("only"), state),
                    But = ReadMark(node.Find("but"), state),
                };
            case "turn":
                node.Allow(PolygonFormat.TurnKeys);
                return new TurnStep(node.Need("degrees").Number(-360, 360));
            case "weld":
                node.Allow(PolygonFormat.WeldKeys);
                float share = ReadShare(node, 0);
                bool bare = node.Find("bare") is FileNode bareNode && bareNode.Flag();
                if (bare)
                    state.Bare();
                return new WeldStep(share, bare) { Middle = node.Find("middle") is FileNode middle && middle.Flag() };
            case "keep":
                node.Allow(PolygonFormat.KeepKeys);
                FileNode under = node.Need("as");
                string kept = ReadName(under);
                if (!state.Kept.Add(kept))
                    throw under.Refuse("another mesh is kept under this name already");
                if (state.Kept.Count > limits.MaxKept)
                    throw new ModelLimitExceededException($"{under.Place}: allowed are {limits.MaxKept} kept meshes");
                return new KeepStep(kept);
            case "place":
                node.Allow(PolygonFormat.PlaceKeys);
                return new PlaceStep((float)node.Need("height").Number(1e-6, Largest));
            case "split":
                node.Allow(PolygonFormat.SplitKeys);
                int parts = Whole(node.Need("parts"), 1, PolygonSplit.MostParts);
                return new SplitStep(parts, Whole(node.Need("part"), 0, parts - 1));
            case "mend":
                node.Allow(PolygonFormat.MendKeys);
                return new MendStep(
                    ReadShare(node, 0.0005f),
                    node.Find("hole") is FileNode hole ? Whole(hole, 0, PolygonMend.LargestHole) : 32,
                    node.Find("piece") is FileNode piece ? Whole(piece, 0, limits.MaxPoints) : 16
                );
            case "turnOut":
                node.Allow(PolygonFormat.TurnOutKeys);
                return new TurnOutStep();
            case "unwrap":
                node.Allow(PolygonFormat.UnwrapKeys);
                FileNode sheet = node.Need("size");
                int side = Texels(sheet, TextureLayout.LeastSize, limits);
                state.Unwrapped();
                return side % 4 == 0 ? new UnwrapStep(side) : throw sheet.Refuse("a multiple of 4 is expected here");
            case "bake":
                node.Allow(PolygonFormat.BakeKeys);
                if (state.Uvs.Length == 0)
                    throw node.Refuse("there is no UV layer to bake on; the step unwrap makes one");
                FileNode source = node.Need("from");
                if (!state.Kept.Contains(source.String()))
                    throw source.Refuse(
                        state.Kept.Count == 0
                            ? "no mesh is kept before this step"
                            : $"no mesh is kept under this name; the nearest is '{FileNode.Nearest(source.String(), [.. state.Kept])}'"
                    );
                state.Baked();
                return new BakeStep(
                    source.String(),
                    Texels(node.Need("size"), 1, limits),
                    node.Find("margin") is FileNode margin ? Whole(margin, 0, SurfaceBake.LargestMargin) : 8,
                    node.Find("out") is FileNode above ? (float)above.Number(0, 1) : 0.013f,
                    node.Find("in") is FileNode below ? (float)below.Number(0, 1) : 0.02f
                );
            case "bones":
                node.Allow(PolygonFormat.BonesKeys);
                state.NeedBones(node);
                BonesStep change = ReadBones(node, limits);
                state.Change(node, change, limits);
                return change;
            case "cut":
                node.Allow(PolygonFormat.CutKeys);
                if (state.Uvs.Length == 0)
                    throw node.Refuse("there is no UV layer for the rectangles to lie on");
                return new CutStep(ReadRects(node.Need("rects")));
            case "pose":
                node.Allow(PolygonFormat.PoseKeys);
                state.NeedBones(node);
                state.NeedNoClips(node);
                return new PoseStep(ReadAims(node.Find("aim"), state.Bones), ReadTurns(node.Find("turn"), state.Bones))
                {
                    Rest = node.Find("rest")?.Flag() ?? true,
                };
            case "mark":
                node.Allow(PolygonFormat.MarkingKeys);
                return ReadMark(node, state, limits);
            case "smooth":
                node.Allow(PolygonFormat.SmoothKeys);
                return new SmoothStep(node.Need("angle").Number(0, 180), ReadOver(node.Find("over"), state));
            case "backs":
                node.Allow(PolygonFormat.BacksKeys);
                return new BacksStep(
                    (float)node.Need("offset").Number(1e-6, 1),
                    node.Find("rays") is FileNode count ? Whole(count, 1, limits.MaxRays) : 24,
                    node.Find("reach") is FileNode reach ? (float)reach.Number(1e-6, Largest) : 2,
                    node.Find("poses") is FileNode poses
                        ? ReadPoses(poses, state, limits)
                        :
                        [
                            [],
                        ]
                );
            case "skeleton":
                node.Allow(PolygonFormat.SkeletonKeys);
                state.NeedNoClips(node);
                return ReadSkeleton(node, state, limits, cancellationToken);
            case "weights":
                node.Allow(PolygonFormat.WeighingKeys);
                state.NeedBones(node);
                state.NeedNoClips(node);
                return new WeightsStep(node.Find("bones") is FileNode most ? Whole(most, 1, 4) : 4);
            case "clip":
                node.Allow(PolygonFormat.ClipStepKeys);
                state.NeedBones(node);
                return ReadClipStep(node, state, limits, cancellationToken);
            case "check":
                node.Allow(PolygonFormat.CheckKeys);
                state.NeedBones(node);
                return new CheckStep(
                    ReadClipThere(node.Need("clip"), state),
                    node.Find("speed")?.Number(-MostSpeed, MostSpeed) ?? 0
                );
            case "ground":
                return ReadGroundStep(node, state);
            case "animate":
                return ReadAnimateStep(node, state, limits);
            default:
                throw kind.Refuse($"this step is not known; the nearest is '{FileNode.Nearest(kind.String(), StepNames)}'");
        }
    }

    private static ClipStep ReadClipStep(
        FileNode node,
        StepsRead state,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
    {
        FileNode wayNode = node.Need("way");
        ClipWay way = wayNode.String() switch
        {
            AsItIs => ClipWay.AsItIs,
            Moved => ClipWay.Moved,
            _ => throw wayNode.Refuse($"\"{AsItIs}\" or \"{Moved}\" is expected here"),
        };
        string name = ReadNewClip(node.Need("as"), state);
        double grip = node.Find("grip")?.Number(0, 1) ?? 0;
        if (grip > 0 && way != ClipWay.Moved)
            throw node.Need("grip").Refuse($"only a clip whose way is \"{Moved}\" has a grip; this one keeps the fingers it has");
        FileNode from = node.Need("from");
        FileNode? wanted = node.Find("clip");
        (Model model, string path) = state.Open(from, limits, cancellationToken);
        ClipSource source;
        try
        {
            source = state.Take(model, wanted?.String(), path, limits, cancellationToken);
        }
        catch (ModelLimitExceededException e)
        {
            throw new ModelLimitExceededException($"{from.Place}: {e.Message}");
        }
        catch (MalformedFileException e)
        {
            throw new MalformedFileException($"{(model.Animations.Count == 0 ? from : wanted ?? node).Place}: {e.Message}", e);
        }

        string[] theirs = [.. source.Skin.Bones.Select(bone => bone.Name)];
        return new ClipStep(source, name, way)
        {
            Span = node.Find("span") is FileNode span ? ReadSpan(span) : null,
            Loop = node.Find("loop")?.Flag() ?? false,
            Grip = grip,
            Bones = node.Find("bones") is FileNode bones
                ?
                [
                    .. Members(bones, state.Bones.Length)
                        .Select(one =>
                        {
                            if (!IsRole(one.Key))
                                CheckBone(one.Value, one.Key, state.Bones);
                            string their = one.Value.String();
                            return theirs.Contains(their, StringComparer.Ordinal) || IsRole(their)
                                ? KeyValuePair.Create(one.Key, their)
                                : throw UnknownBone(one.Value, their, theirs);
                        }),
                ]
                : [],
        };

        bool IsRole(string bone) => way == ClipWay.Moved && FigureBones.IsRole(bone);

        static (double From, double To) ReadSpan(FileNode span)
        {
            FileNode[] ends = span.Items(2, 2);
            double from = ends[0].Number(0, Largest);
            double to = ends[1].Number(0, Largest);
            return to > from ? (from, to) : throw ends[1].Refuse("a second after the first one is expected here");
        }
    }

    private static AnimateStep ReadAnimateStep(FileNode node, StepsRead state, PolygonLimits limits)
    {
        node.Allow(PolygonFormat.AnimateKeys);
        state.NeedBones(node);
        string name = ReadNewClip(node.Need("as"), state);
        AnimateStep step;
        if (node.Find("use") is FileNode use)
        {
            foreach (string key in (string[])["loop", "mirror", "keys"])
            {
                if (node.Find(key) is FileNode own)
                    throw own.Refuse($"'use' brings its own '{key}'");
            }

            if (!state.Typed.TryGetValue(use.String(), out AnimateStep? typed))
                throw use.Refuse(
                    state.Typed.Count == 0
                        ? "there are no clips here that could be used"
                        : $"there is no '{FileNode.Cut(use.String())}'; there are {string.Join(", ", state.Typed.Keys)}"
                );
            step = typed with
            {
                As = name,
                Seconds = node.Find("seconds") is FileNode seconds ? ReadSeconds(seconds, limits) : typed.Seconds,
            };
        }
        else
        {
            step = ReadTyped(node, name, limits);
        }

        return step with
        {
            Bones = ReadRoles(node.Find("bones"), state.Bones),
        };
    }

    private static double ReadSeconds(FileNode node, PolygonLimits limits) =>
        node.Number(1 / AnimateStep.Rate, limits.MaxFrames / AnimateStep.Rate);

    private static AnimateStep ReadTyped(FileNode node, string name, PolygonLimits limits)
    {
        double lasts = ReadSeconds(node.Need("seconds"), limits);
        bool isLoop = node.Find("loop")?.Flag() ?? false;
        bool isMirrored = node.Find("mirror")?.Flag() ?? false;
        FileNode typed = node.Need("keys");
        FileNode[] nodes = typed.Items(AnimateStep.MostKeys, 2);
        PoseKey[] keys = [.. nodes.Select(ReadPoseKey)];
        if (AnimateStep.Fault(keys, isLoop, isMirrored) is (int key, string wrong))
            throw (key < 0 ? typed : nodes[key]).Refuse(wrong);
        return new AnimateStep(name, lasts, keys) { Loop = isLoop, Mirror = isMirrored };
    }

    private static PoseKey ReadPoseKey(FileNode node)
    {
        node.Allow(PolygonFormat.TypedKeys);
        return new PoseKey(node.Need("at").Number(0, 1))
        {
            Hips = node.Find("hips") is FileNode hips ? Three(hips, MostLegs) : null,
            Turn = All("turn", turn => Three(turn, 360)),
            Aim = All("aim", aim => Three(aim, Largest)),
            Feet = All(
                "feet",
                foot =>
                {
                    foot.Allow(PolygonFormat.PoseFootKeys);
                    return new PoseFoot(
                        foot.Find("at") is FileNode at ? Three(at, MostLegs) : default,
                        foot.Find("pitch")?.Number(-180, 180) ?? 0
                    )
                    {
                        Under = foot.Find("under")?.Number(0, 1) ?? 0,
                    };
                }
            ),
            Grip = All("grip", grip => grip.Number(0, 1)),
        };

        KeyValuePair<string, T>[] All<T>(string key, Func<FileNode, T> read) =>
            node.Find(key) is FileNode all
                ? [.. Members(all, MostPosed).Select(one => KeyValuePair.Create(one.Key, read(one.Value)))]
                : [];

        static Vector3 Three(FileNode node, double most)
        {
            FileNode[] three = node.Items(3, 3);
            return new(
                (float)three[0].Number(-most, most),
                (float)three[1].Number(-most, most),
                (float)three[2].Number(-most, most)
            );
        }
    }

    private static GroundStep ReadGroundStep(FileNode node, StepsRead state)
    {
        node.Allow(PolygonFormat.GroundKeys);
        state.NeedBones(node);
        string[] clips =
        [
            .. node.Need("clips")
                .Items(MostNamed, 1)
                .Select(one => one.String() == GroundStep.All ? GroundStep.All : ReadClipThere(one, state)),
        ];
        FileNode[] hold = node.Find("hold")?.Items(FigureBones.Sides.Length) ?? [];
        string[] sides = [.. hold.Select(Side)];
        if (sides.Distinct().Count() < sides.Length)
            throw hold[^1].Refuse("this one is named already");
        return new GroundStep(clips, sides, node.Find("speed")?.Number(-MostSpeed, MostSpeed) ?? 0)
        {
            Lies = node.Find("lies")?.Flag() ?? false,
            Stands = node.Find("stands") is FileNode stands
                ?
                [
                    .. stands
                        .Members()
                        .Select(one =>
                            sides.Contains(one.Key, StringComparer.Ordinal)
                                ? KeyValuePair.Create(one.Key, Spans(one.Value))
                                : throw one.Value.Refuse("only a foot that 'hold' names can be said to stand")
                        ),
                ]
                : [],
            Bones = ReadRoles(node.Find("bones"), state.Bones),
        };

        static string Side(FileNode one) =>
            FigureBones.Sides.Contains(one.String(), StringComparer.Ordinal)
                ? one.String()
                : throw one.Refuse("\"Left\" or \"Right\" is expected here");

        static IReadOnlyList<(double From, double To)> Spans(FileNode all) =>
            [
                .. all.Items(MostNamed, 1)
                    .Select(span =>
                    {
                        FileNode[] ends = span.Items(2, 2);
                        return (ends[0].Number(0, Largest), ends[1].Number(0, Largest));
                    }),
            ];
    }

    /// <summary>What bones are, such as LeftFoot, each with the name of its bone.</summary>
    private static KeyValuePair<string, string>[] ReadRoles(FileNode? node, PolygonBone[] bones) =>
        node is not FileNode roles
            ? []
            :
            [
                .. Members(roles, bones.Length)
                    .Select(one =>
                    {
                        if (!FigureBones.IsRole(one.Key))
                            throw one.Value.Refuse($"'{FileNode.Cut(one.Key)}' is nothing that a bone can be, as LeftFoot is");
                        CheckBone(one.Value, one.Value.String(), bones);
                        return KeyValuePair.Create(one.Key, one.Value.String());
                    }),
            ];

    /// <summary>The name of a clip that the mesh has by then.</summary>
    private static string ReadClipThere(FileNode node, StepsRead state)
    {
        string name = node.String();
        return state.Clips.Contains(name, StringComparer.Ordinal)
            ? name
            : throw node.Refuse(ModelClips.Unknown(name, [.. state.Clips]));
    }

    /// <summary>The name of a clip that a step makes, which those after it know.</summary>
    private static string ReadNewClip(FileNode node, StepsRead state)
    {
        string name = ReadName(node);
        if (state.Clips.Contains(name, StringComparer.Ordinal))
            throw node.Refuse("the mesh has a clip of this name already");
        state.Clips.Add(name);
        return name;
    }

    private static SkeletonStep ReadSkeleton(
        FileNode node,
        StepsRead state,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
    {
        FileNode named = node.Need("view");
        string[] names = [.. state.Views.Select(view => view.Need("name").String())];
        int number = Array.IndexOf(names, named.String());
        if (number < 0)
            throw named.Refuse(
                names.Length == 0
                    ? "the file has no 'views'; the marks lie on the picture of one"
                    : $"there is no view of this name; the nearest is '{FileNode.Nearest(named.String(), names)}'"
            );
        FileNode marked = node.Need("marks");
        (string Key, FileNode Value)[] marks = Members(marked, JointMarks.All.Length);
        if (marks.Length == 0)
            throw marked.Refuse("one mark at least is expected here");
        string[] given = [.. marks.Select(mark => mark.Key)];
        // Before the view is read whole: it may name bones that are not there yet, and this says why that cannot be.
        FileNode shown = state.Views[number];
        if ((shown.Find("pose") ?? shown.Find("on")) is FileNode bent)
            throw bent.Refuse("the step skeleton marks this view, which is only for a figure at rest, framed without bones");
        bool body = JointMarks.HasBody(given);
        try
        {
            state.Add(JointMarks.Bones(given, [.. state.Bones.Select(bone => bone.Name)]), body);
        }
        catch (BoneException e)
        {
            throw new MalformedFileException($"{node.Place}.{e.Place}: {e.Message}", e);
        }

        if (state.Bones.Length > limits.MaxBones)
            throw new ModelLimitExceededException(
                $"{node.Place}: there would be {state.Bones.Length} bones, allowed are {limits.MaxBones}"
            );
        // Read once the step's bones are known: the picture that was marked may show them.
        // Its pictures are counted when all views are read.
        PolygonView view = ReadView(shown, state, limits, cancellationToken, isMarked: true);
        if (FigureJoints.WrongView(view, body) is (_, string why))
            throw named.Refuse(why);
        return new SkeletonStep(view, [.. marks.Select(mark => KeyValuePair.Create(mark.Key, Dot(mark.Value)))]);

        Vector2 Dot(FileNode mark)
        {
            FileNode[] at = mark.Items(2, 2);
            return new Vector2((float)at[0].Number(0, view.Size), (float)at[1].Number(0, view.Size));
        }
    }

    private static BonesStep ReadBones(FileNode node, PolygonLimits limits)
    {
        FileNode[] added = node.Find("add")?.Items(limits.MaxBones) ?? [];
        return new BonesStep(
            Texts("drop"),
            node.Find("share") is FileNode share ? share.Number(0, 1) : BonesStep.UsualShare,
            Texts("merge"),
            Pairs("rename", ReadName),
            Pairs("parent", parent => parent.String()),
            [.. added.Select(ReadNewBone)]
        );

        string[] Texts(string key) => [.. (node.Find(key)?.Items(limits.MaxBones) ?? []).Select(item => item.String())];

        KeyValuePair<string, string>[] Pairs(string key, Func<FileNode, string> read) =>
            node.Find(key) is FileNode pairs
                ? [.. Members(pairs, limits.MaxBones).Select(one => KeyValuePair.Create(one.Key, read(one.Value)))]
                : [];
    }

    private static PolygonNewBone ReadNewBone(FileNode node)
    {
        node.Allow(PolygonFormat.NewBoneKeys);
        return new PolygonNewBone(
            ReadName(node.Need("name")),
            node.Find("parent")?.String(),
            ReadPlace(node.Need("at")),
            ReadTurn(node.Find("turn"))
        );
    }

    /// <summary>The members of an object whose keys are names.</summary>
    private static (string Key, FileNode Value)[] Members(FileNode node, int most)
    {
        (string, FileNode)[] members = [.. node.Members().Take(most + 1)];
        return members.Length <= most ? members : throw node.Refuse($"it has more than {most} entries");
    }

    private static PolygonAim[] ReadAims(FileNode? node, PolygonBone[] bones)
    {
        if (node is not FileNode aims)
            return [];
        return
        [
            .. Members(aims, bones.Length)
                .Select(one =>
                {
                    CheckBone(one.Value, one.Key, bones);
                    one.Value.Allow(PolygonFormat.AimKeys);
                    FileNode with = one.Value.Need("with");
                    FileNode to = one.Value.Need("to");
                    Vector3 direction = ReadPlace(to);
                    if (with.Items(bones.Length, 1).Length > 0 && direction == Vector3.Zero)
                        throw to.Refuse("0, 0, 0 is no direction");
                    return new PolygonAim(one.Key, KnownNames(with, [.. bones.Select(bone => bone.Name)], "bone"), direction);
                }),
        ];
    }

    private static PolygonTurn[] ReadTurns(FileNode? node, PolygonBone[] bones)
    {
        if (node is not FileNode turns)
            return [];
        return
        [
            .. Members(turns, bones.Length)
                .Select(one =>
                {
                    CheckBone(one.Value, one.Key, bones);
                    FileNode[] turn = one.Value.Items(2, 2);
                    if (turn[0].IsList)
                    {
                        Vector3 way = ReadPlace(turn[0]);
                        return way != Vector3.Zero
                            ? new PolygonTurn(one.Key, 'z', turn[1].Number(-360, 360)) { About = way }
                            : throw turn[0].Refuse("0, 0, 0 is no direction");
                    }

                    string axis = turn[0].String();
                    return axis is "x" or "y" or "z"
                        ? new PolygonTurn(one.Key, axis[0], turn[1].Number(-360, 360))
                        : throw turn[0].Refuse("\"x\", \"y\", \"z\" or a direction is expected here");
                }),
        ];
    }

    private static void CheckBone(FileNode node, string name, PolygonBone[] bones)
    {
        if (!bones.Any(bone => bone.Name == name))
            throw UnknownBone(node, name, [.. bones.Select(bone => bone.Name)]);
    }

    private static MalformedFileException UnknownBone(FileNode node, string name, string[] names) =>
        node.Refuse($"there is no bone of this name; the nearest is '{FileNode.Nearest(name, names)}'");

    private static MarkStep ReadMark(FileNode node, StepsRead state, PolygonLimits limits)
    {
        FileNode named = node.Need("as");
        if (node.Find("bones") is FileNode theirs && theirs.Items(limits.MaxBones).Length > 0)
            state.NeedBones(theirs);
        var mark = new MarkStep(ReadName(named))
        {
            Bones = KnownNames(node.Find("bones"), [.. state.Bones.Select(bone => bone.Name)], "bone"),
            Below = node.Find("below") is FileNode below && below.Flag(),
            By = node.Find("by") is FileNode by
                ? by.String() switch
                {
                    "share" => PolygonFaceRule.Share,
                    "main" => PolygonFaceRule.Main,
                    _ => throw by.Refuse("\"share\" or \"main\" is expected here"),
                }
                : PolygonFaceRule.Share,
            Materials = KnownNames(node.Find("materials"), state.Materials, "material"),
            Without = KnownNames(node.Find("without"), state.Materials, "material"),
            Rects = node.Find("rects") is FileNode rects ? ReadRects(rects) : [],
        };
        if (mark.Bones.Count + mark.Materials.Count + mark.Without.Count + mark.Rects.Count == 0)
            throw node.Refuse("it has to say which faces: by 'bones', 'materials', 'without' or 'rects'");
        if (mark.Rects.Count > 0 && state.Uvs.Length == 0)
            throw node.Refuse("there is no UV layer for the rectangles to lie on");
        if (!state.Marks.Add(mark.As))
            throw named.Refuse("another mark has this name already");
        return state.Marks.Count <= limits.MaxMarks
            ? mark
            : throw new ModelLimitExceededException($"{named.Place}: allowed are {limits.MaxMarks} marks");
    }

    private static PolygonCreases ReadCreases(FileNode node, StepsRead state)
    {
        node.Allow(PolygonFormat.CreaseKeys);
        double angle = node.Need("angle").Number(0, 180);
        if (node.Find("soft") is not FileNode soft)
            return new PolygonCreases(angle, []);
        (string Mark, FileNode Crease)[] all = Members(soft, state.Marks.Count + 1);
        foreach ((string mark, FileNode crease) in all)
            CheckMark(crease, mark, state);
        return new PolygonCreases(angle, [.. all.Select(one => KeyValuePair.Create(one.Mark, one.Crease.Number(0, 1)))]);
    }

    private static KeyValuePair<string, PolygonOver>[] ReadOver(FileNode? node, StepsRead state)
    {
        if (node is not FileNode over)
            return [];
        return [.. Members(over, state.Marks.Count + 1).Select(one => KeyValuePair.Create(one.Key, Sides(one.Key, one.Value)))];

        PolygonOver Sides(string mark, FileNode sides)
        {
            CheckMark(sides, mark, state);
            return sides.String() switch
            {
                "both" => PolygonOver.Both,
                "either" => PolygonOver.Either,
                _ => throw sides.Refuse("\"both\" or \"either\" is expected here"),
            };
        }
    }

    private static PolygonTurn[][] ReadPoses(FileNode node, StepsRead state, PolygonLimits limits)
    {
        FileNode[] poses = node.Items(limits.MaxPoses, 1);
        state.AddPoses(node, poses.Length, limits);
        foreach (FileNode pose in poses.Where(pose => pose.IsObject && pose.Members().Any()))
            state.NeedBones(pose);
        return [.. poses.Select(pose => ReadTurns(pose, state.Bones))];
    }

    private static string? ReadMark(FileNode? node, StepsRead state)
    {
        if (node is not FileNode named)
            return null;
        string mark = named.String();
        CheckMark(named, mark, state);
        return mark;
    }

    private static void CheckMark(FileNode node, string name, StepsRead state)
    {
        if (!state.Marks.Contains(name))
            throw node.Refuse(
                state.Marks.Count == 0
                    ? "no faces are marked before this step"
                    : $"no faces are marked so; the nearest is '{FileNode.Nearest(name, [.. state.Marks])}'"
            );
    }

    private static PolygonRect[] ReadRects(FileNode node)
    {
        return [.. node.Items(FaceMarking.MostRects, 1).Select(Rect)];

        static PolygonRect Rect(FileNode rect)
        {
            FileNode[] sides = rect.Items(4, 4);
            var read = new PolygonRect(Side(0), Side(1), Side(2), Side(3));
            return read.Right > read.Left && read.Bottom > read.Top
                ? read
                : throw rect.Refuse("left, top, right and bottom are expected, right over left and bottom over top");

            double Side(int i) => sides[i].Number(-Largest, Largest);
        }
    }

    private static int Texels(FileNode node, int least, PolygonLimits limits) =>
        Whole(node, least, Math.Max(least, Math.Min(limits.MaxTexels, TextureLayout.MostSize)));

    private static float ReadShare(FileNode node, float usual)
    {
        if (node.Find("share") is not FileNode given)
            return usual;
        float share = (float)given.Number(0, PolygonWeld.LargestShare);
        return share is > 0 and < PolygonWeld.LeastShare
            ? throw given.Refuse($"0 or at least {PolygonWeld.LeastShare} is expected here")
            : share;
    }

    private static string[] KnownNames(FileNode? list, string[] known, string what)
    {
        FileNode[] items = list?.Items(known.Length) ?? [];
        string[] names = new string[items.Length];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = items[i].String();
            if (!known.Contains(names[i]))
                throw items[i].Refuse($"there is no {what} of this name; the nearest is '{FileNode.Nearest(names[i], known)}'");
        }

        return names;
    }

    private static PolygonLayer<T>[] Layers<T>(
        FileNode? list,
        int width,
        int most,
        int corners,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
        where T : unmanaged
    {
        FileNode[] nodes = list?.Items(most) ?? [];
        var layers = new PolygonLayer<T>[nodes.Length];
        for (int i = 0; i < layers.Length; i++)
        {
            nodes[i].Allow(PolygonFormat.LayerKeys);
            layers[i] = new PolygonLayer<T>(
                ReadName(nodes[i].Need("name")),
                Rows<T>(nodes[i].Need("values"), width, corners, "corner", limits, cancellationToken)
            );
        }

        Unlike(nodes, layers.Select(layer => layer.Name));
        return layers;
    }

    /// <summary>Numbers taken <paramref name="width"/> at a time, for exactly <paramref name="count"/> things when that is given.</summary>
    private static T[] Rows<T>(
        FileNode node,
        int width,
        int? count,
        string thing,
        PolygonLimits limits,
        CancellationToken cancellationToken
    )
        where T : unmanaged
    {
        float[] values = node.Singles((long)(count ?? limits.MaxPoints) * width, Largest, cancellationToken);
        if (values.Length == 0 || values.Length % width != 0)
            throw node.Refuse($"{width} numbers for each {thing} are expected, here are {values.Length}");
        Exactly(node, values, (long)(count ?? (values.Length / width)) * width, thing);
        return MemoryMarshal.Cast<float, T>(values).ToArray();
    }

    private static T[] Exactly<T>(FileNode node, T[] values, long expected, string thing) =>
        values.Length == expected
            ? values
            : throw node.Refuse($"{expected} numbers are expected, the same for each {thing}, here are {values.Length}");

    /// <summary>Refuses the second of two things of one name.</summary>
    private static void Unlike(FileNode[] nodes, IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int i = 0;
        foreach (string name in names)
        {
            if (!seen.Add(name))
                throw nodes[i].Need("name").Refuse("another one has this name already");
            i++;
        }
    }

    private static string ReadName(FileNode node)
    {
        string name = node.String();
        return name.Length is > 0 and <= LongestName && !name.Any(char.IsControl)
            ? name
            : throw node.Refuse($"a name of 1 to {LongestName} letters is expected here");
    }

    private static int Whole(FileNode node, int least, int most)
    {
        double value = node.Number(least, most);
        return value == Math.Floor(value) ? (int)value : throw node.Refuse("a whole number is expected here");
    }

    internal static void NeedLittleEndian()
    {
        if (!BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException("Mesh files are read and written on little-endian hosts only.");
    }
}
