using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models.Building;

namespace Darkraise.Models.Comparing;

/// <summary>
/// The reference pictures of one figure with what is needed to hold a model against them: the scale, the ground and the
/// place of the viewer. Measures are dots, the pictures' pixels.
/// </summary>
/// <remarks>
/// The file is a JSON object with <c>metresPerDot</c>, <c>groundRow</c>, optionally <c>distance</c> and <c>eyeRow</c>, and one
/// object per view: <c>"front": { "picture": "refs/front.png", "centre": 400, "turn": 0 }</c>, optionally with
/// <c>fill</c>, <c>cut</c> and <c>leaveOut</c>, each a list of polygons of <c>[column, row]</c> points.
/// </remarks>
[Experimental("DRMODEL001")]
public sealed class ReferenceSet
{
    /// <summary>The distance of the viewer in dots when none is given.</summary>
    public const double UsualDistance = 8000;

    internal const double FarthestDot = 100_000;
    private const string ViewsKey = "views";

    /// <summary>The keys of the block beside its views, and those of a view; the format's page explains them.</summary>
    internal static readonly string[] Keys = ["metresPerDot", "groundRow", "distance", "eyeRow"];
    internal static readonly string[] ViewKeys = ["picture", "centre", "turn", "fill", "cut", "leaveOut"];

    private ReferenceSet() { }

    /// <summary>The length of one dot, in metres.</summary>
    public required double MetresPerDot { get; init; }

    /// <summary>The row the figure stands on: height 0.</summary>
    public required double GroundRow { get; init; }

    /// <summary>How far the viewer stands from the figure's middle, in dots.</summary>
    public required double Distance { get; init; }

    /// <summary>The row of the viewer's eye: what lies there is seen level.</summary>
    public required double EyeRow { get; init; }

    /// <summary>The views, in the order of the file.</summary>
    public required IReadOnlyList<ReferenceView> Views { get; init; }

    /// <summary>
    /// Tells two sets apart: 16 digits over every number of the set and the bytes of its pictures. The pictures' paths and
    /// the way the file is laid out do not count.
    /// </summary>
    public required string Hash { get; init; }

    /// <summary>
    /// Reads the views from a file that holds them, or from a parts file, whose <c>views</c> are the views themselves or
    /// the path of their file. Paths start at the file they stand in.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="limits">The limits to hold; <see cref="ReferenceLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The views with their figures cut out.</returns>
    /// <exception cref="FileFormatException">The file, or a picture it names, is wrong or past a limit; the message names the place.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static ReferenceSet Read(string path, ReferenceLimits? limits = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        limits ??= ReferenceLimits.Default;
        using IByteSource source = ByteSource.FromFile(path);
        byte[] file = ReadAll(source, limits.MaxFileBytes, "the file");
        return Read(file, Beside(path), limits, cancellationToken);
    }

    /// <summary>Reads the views from the bytes of a file; the files it names come from <paramref name="open"/>.</summary>
    /// <param name="file">The file, JSON in UTF-8: the views, or a parts file with <c>views</c>.</param>
    /// <param name="open">Opens a file by its path as the text gives it; the source is disposed after use.</param>
    /// <param name="limits">The limits to hold; <see cref="ReferenceLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The views with their figures cut out.</returns>
    /// <exception cref="FileFormatException">The file, or a picture it names, is wrong or past a limit; the message names the place.</exception>
    public static ReferenceSet Read(
        ReadOnlyMemory<byte> file,
        Func<string, IByteSource> open,
        ReferenceLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(open);
        limits ??= ReferenceLimits.Default;
        if (file.Length > limits.MaxFileBytes)
            throw new ModelLimitExceededException($"the file has {file.Length} bytes, allowed are {limits.MaxFileBytes}");
        using JsonDocument typed = FileNode.Parse(file, limits.MaxDepth);
        FileNode root = FileNode.Root(typed);
        // Only a parts file has names: in a file of views alone the key would be that of a view.
        bool hasNames = root.Find(ViewsKey) is not null && root.Find(NamedValues.Key) is not null;
        using JsonDocument? workedOut = hasNames
            ? NamedValues.Parse(file, limits.MaxDepth, limits.MaxFileBytes, null, cancellationToken).Document
            : null;
        if (workedOut is not null)
            root = FileNode.Root(workedOut);
        return Read(root.Find(ViewsKey) ?? root, open, limits, cancellationToken);
    }

    /// <summary>Makes a set of pictures nothing is known about yet but the figure's height: scale, ground and middles are measured.</summary>
    /// <param name="pictures">Each view's name, its path and its encoded picture; a view that is not called front, left, back or right needs its turn.</param>
    /// <param name="height">The figure's height in metres, from its lowest to its highest point.</param>
    /// <param name="limits">The limits to hold; <see cref="ReferenceLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The set, whose numbers are a proposal to correct by eye.</returns>
    /// <exception cref="FileFormatException">A picture is wrong or past a limit; the message names the view.</exception>
    public static ReferenceSet FromPictures(
        IReadOnlyList<ReferencePicture> pictures,
        double height,
        ReferenceLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentOutOfRangeException.ThrowIfZero(pictures.Count);
        if (!(height > 0 && height <= 1000))
            throw new ArgumentOutOfRangeException(nameof(height), height, "The height is above 0 and at most 1000 metres.");
        limits ??= ReferenceLimits.Default;
        if (pictures.Count > limits.MaxViews)
            throw new ModelLimitExceededException($"there are {pictures.Count} pictures, allowed are {limits.MaxViews}");

        var loaded = new List<(ReferencePicture Picture, LoadedPicture Content)>();
        var budget = new PixelBudget(limits.MaxTotalPixels);
        foreach (ReferencePicture picture in pictures)
        {
            if (loaded.Any(other => other.Picture.Name == picture.Name))
                throw new MalformedFileException($"{picture.Name}: there are two pictures of this name");
            if (picture.Name == ViewsKey || Keys.Contains(picture.Name))
                throw new MalformedFileException($"{picture.Name}: a view cannot be called '{picture.Name}', a key of the file");
            using IByteSource source = ByteSource.FromMemory(picture.Content);
            loaded.Add((picture, Load(source, picture.Path, picture.Name, limits, budget, cancellationToken)));
        }

        (ReferencePicture Picture, PictureMask Figure)[] figures =
        [
            .. loaded.Select(view => (view.Picture, PictureCutoutOf(view.Content, view.Picture.Name, cancellationToken))),
        ];
        double[] centres = PictureMeasures.ProposeCentres(
            [.. figures.Select(view => (view.Figure, view.Picture.Turn))],
            cancellationToken
        );
        (_, int top, _, int bottom) = figures[0].Figure.Bounds()!.Value;
        ReferenceView[] views =
        [
            .. figures.Select(
                (view, i) =>
                    new ReferenceView(loaded[i].Content.Pixels, view.Figure, null)
                    {
                        Name = view.Picture.Name,
                        Picture = view.Picture.Path,
                        Centre = centres[i],
                        Turn = view.Picture.Turn,
                    }
            ),
        ];
        return Create(
            height / (bottom + 1 - top),
            bottom + 1,
            UsualDistance,
            views[0].Height / 2.0,
            views,
            [.. loaded.Select(view => view.Content.Hash)]
        );
    }

    /// <summary>The place of a point of a model in the measures of the pictures.</summary>
    /// <param name="point">The point, in metres; the model stands at the origin, its up +Y and its front +Z.</param>
    /// <returns>The place in dots.</returns>
    public FigurePlace PlaceOf(Vector3 point) => FigurePlace.Of(point, MetresPerDot, GroundRow);

    /// <summary>The set as the block a file's <c>views</c> holds, one view a line; read again it has the same <see cref="Hash"/>.</summary>
    /// <returns>The block, JSON with <c>\n</c> at its line ends.</returns>
    public string ToJson()
    {
        var text = new StringBuilder("{\n");
        text.Append(CultureInfo.InvariantCulture, $"  \"metresPerDot\": {MetresPerDot:R}, \"groundRow\": {GroundRow:R}, ");
        text.Append(CultureInfo.InvariantCulture, $"\"distance\": {Distance:R}, \"eyeRow\": {EyeRow:R}");
        foreach (ReferenceView view in Views)
        {
            text.Append(",\n  ").Append(Quoted(view.Name)).Append(": { \"picture\": ").Append(Quoted(view.Picture));
            text.Append(CultureInfo.InvariantCulture, $", \"centre\": {view.Centre:R}, \"turn\": {view.Turn:R}");
            Add("fill", view.Fill);
            Add("cut", view.Cut);
            Add("leaveOut", view.LeaveOut);
            text.Append(" }");
        }

        return text.Append("\n}").ToString();

        void Add(string key, IReadOnlyList<ReadOnlyMemory<Vector2>> polygons)
        {
            if (polygons.Count == 0)
                return;
            text.Append(",\n    \"").Append(key).Append("\": [");
            for (int p = 0; p < polygons.Count; p++)
            {
                text.Append(p == 0 ? "[" : ", [");
                ReadOnlySpan<Vector2> points = polygons[p].Span;
                for (int i = 0; i < points.Length; i++)
                    text.Append(CultureInfo.InvariantCulture, $"{(i == 0 ? "" : ", ")}[{points[i].X:R}, {points[i].Y:R}]");
                text.Append(']');
            }

            text.Append(']');
        }

        static string Quoted(string value) => $"\"{JsonEncodedText.Encode(value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping)}\"";
    }

    /// <summary>Reads the value of <c>views</c>: the block itself, or the path of the file that holds it.</summary>
    internal static ReferenceSet Read(
        FileNode node,
        Func<string, IByteSource> open,
        ReferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (!node.IsText)
            return ReadBlock(node, open, limits, cancellationToken);

        string path = node.String();
        byte[] file;
        using (IByteSource source = Open(node, open, path))
            file = ReadAll(source, limits.MaxFileBytes, node.Place);
        string folder = Path.GetDirectoryName(path) ?? "";
        try
        {
            using JsonDocument document = FileNode.Parse(file, limits.MaxDepth);
            return ReadBlock(FileNode.Root(document), name => open(Path.Combine(folder, name)), limits, cancellationToken);
        }
        catch (ModelLimitExceededException error)
        {
            throw new ModelLimitExceededException($"{path}: {error.Message}");
        }
        catch (MalformedFileException error)
        {
            throw new MalformedFileException($"{path}: {error.Message}", error);
        }
    }

    /// <summary>The scale and the ground row of a block that names no picture; null when it names one.</summary>
    internal static (double MetresPerDot, double GroundRow)? ReadScaleAlone(FileNode node)
    {
        if (!node.IsObject || node.Members().Any(member => !Keys.Contains(member.Key)))
            return null;
        return ReadScale(node);
    }

    private static (double MetresPerDot, double GroundRow) ReadScale(FileNode node) =>
        (node.Need("metresPerDot").Number(1e-6, 10), node.Need("groundRow").Number(-FarthestDot, FarthestDot));

    private static ReferenceSet ReadBlock(
        FileNode node,
        Func<string, IByteSource> open,
        ReferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        (double metresPerDot, double groundRow) = ReadScale(node);
        double distance = node.Find("distance")?.Number(100, 1e7) ?? UsualDistance;
        double? eyeRow = node.Find("eyeRow")?.Number(-FarthestDot, FarthestDot);

        var views = new List<ReferenceView>();
        var hashes = new List<byte[]>();
        var budget = new PixelBudget(limits.MaxTotalPixels);
        foreach ((string key, FileNode value) in node.Members())
        {
            if (Keys.Contains(key))
                continue;
            if (!value.IsObject)
                throw value.UnknownKey(Keys);
            if (key == ViewsKey)
                throw value.Refuse($"a view cannot be called '{ViewsKey}', a key of the file");
            if (views.Count == limits.MaxViews)
                throw value.Refuse($"there are more than {limits.MaxViews} views");
            value.Allow(ViewKeys);
            views.Add(ReadView(key, value, open, limits, budget, hashes, cancellationToken));
        }

        if (views.Count == 0)
            throw node.Refuse("there is no view; give at least \"front\": { \"picture\": …, \"centre\": …, \"turn\": 0 }");
        return Create(metresPerDot, groundRow, distance, eyeRow ?? views[0].Height / 2.0, views, hashes);
    }

    private static ReferenceView ReadView(
        string name,
        FileNode node,
        Func<string, IByteSource> open,
        ReferenceLimits limits,
        PixelBudget budget,
        List<byte[]> hashes,
        CancellationToken cancellationToken
    )
    {
        // Everything cheap is read before the picture is.
        double centre = node.Need("centre").Number(-FarthestDot, FarthestDot);
        double turn =
            node.Find("turn")?.Number(-360, 360)
            ?? ReferenceView.UsualTurn(name)
            ?? throw node.Refuse(
                "'turn' is missing: 0 is the front, 90 the figure's own left side, 180 the back, 270 its right side"
            );
        int left = limits.MaxPolygonPoints;
        List<ReadOnlyMemory<Vector2>> fill = ReadPolygons(node, "fill", limits, ref left);
        List<ReadOnlyMemory<Vector2>> cut = ReadPolygons(node, "cut", limits, ref left);
        List<ReadOnlyMemory<Vector2>> leaveOut = ReadPolygons(node, "leaveOut", limits, ref left);
        FileNode picture = node.Need("picture");
        string path = picture.String();

        LoadedPicture content = LoadPicture(picture, path, open, limits, budget, cancellationToken);
        hashes.Add(content.Hash);
        PictureMask figure = PictureCutoutOf(content, picture.Place, cancellationToken);
        figure.Paint(fill, 1, cancellationToken);
        figure.Paint(cut, 0, cancellationToken);
        if (figure.Bounds() is null)
            throw node.Refuse("'cut' leaves nothing of the figure");
        PictureMask? leftOut = null;
        if (leaveOut.Count > 0)
        {
            leftOut = new PictureMask(content.Width, content.Height);
            leftOut.Paint(leaveOut, 1, cancellationToken);
        }

        return new ReferenceView(content.Pixels, figure, leftOut)
        {
            Name = name,
            Picture = path,
            Centre = centre,
            Turn = turn,
            Fill = fill,
            Cut = cut,
            LeaveOut = leaveOut,
        };
    }

    private static List<ReadOnlyMemory<Vector2>> ReadPolygons(FileNode view, string key, ReferenceLimits limits, ref int left)
    {
        if (view.Find(key) is not FileNode list)
            return [];
        var polygons = new List<ReadOnlyMemory<Vector2>>();
        foreach (FileNode polygon in list.Items(limits.MaxPolygonPoints))
        {
            FileNode[] corners = polygon.Items(limits.MaxPolygonPoints, 3);
            left -= corners.Length;
            if (left < 0)
                throw polygon.Refuse($"the polygons of the view have more than {limits.MaxPolygonPoints} points");
            var points = new Vector2[corners.Length];
            for (int i = 0; i < corners.Length; i++)
            {
                FileNode[] pair = corners[i].Items(2, 2);
                points[i] = new Vector2(
                    (float)pair[0].Number(-FarthestDot, FarthestDot),
                    (float)pair[1].Number(-FarthestDot, FarthestDot)
                );
            }

            polygons.Add(points);
        }

        return polygons;
    }

    /// <summary>
    /// Opens the files that a file names, as <see cref="Read(string, ReferenceLimits?, CancellationToken)"/> does: from its
    /// folder, or by a whole path of this computer. A path of the network or of a device is refused with an
    /// <see cref="IOException"/> before it is touched: a file from elsewhere must not make this computer call another one.
    /// </summary>
    /// <param name="path">The file that names them; it may itself lie on the network.</param>
    /// <returns>What the overloads that read bytes take as <c>open</c>.</returns>
    public static Func<string, IByteSource> Beside(string path)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        return name =>
            NetworkPath.IsNetwork(name)
                ? throw new IOException("It has to be a file on this computer, not a path of the network or of a device.")
                : ByteSource.FromFile(Path.Combine(folder, name));
    }

    private static IByteSource Open(FileNode node, Func<string, IByteSource> open, string path)
    {
        try
        {
            return open(path);
        }
        catch (Exception error)
            when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new MalformedFileException($"{node.Place}: the file '{path}' cannot be read: {error.Message}", error);
        }
    }

    internal static byte[] ReadAll(IByteSource source, long most, string place)
    {
        if (source.Length > most)
            throw new ModelLimitExceededException($"{place}: {source.Length} bytes, allowed are {most}");
        var bytes = new byte[source.Length];
        int read = 0;
        while (read < bytes.Length)
        {
            int count = source.ReadAt(read, bytes.AsSpan(read));
            if (count == 0)
                break;
            read += count;
        }

        return read == bytes.Length ? bytes : bytes[..read];
    }

    /// <summary>Opens the picture a node names.</summary>
    internal static LoadedPicture LoadPicture(
        FileNode node,
        string path,
        Func<string, IByteSource> open,
        ReferenceLimits limits,
        PixelBudget budget,
        CancellationToken cancellationToken
    )
    {
        using IByteSource source = Open(node, open, path);
        return Load(source, path, node.Place, limits, budget, cancellationToken);
    }

    private static LoadedPicture Load(
        IByteSource source,
        string path,
        string place,
        ReferenceLimits limits,
        PixelBudget budget,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] encoded = ReadAll(source, limits.MaxPictureBytes, place);
        using IByteSource memory = ByteSource.FromMemory(encoded);
        long pixels = Math.Min(limits.MaxPicturePixels, budget.Left);
        var decodeLimits = new DecodeLimits
        {
            MaxWidth = limits.MaxPictureSide,
            MaxHeight = limits.MaxPictureSide,
            MaxPixels = pixels,
            MaxInputBytes = limits.MaxPictureBytes,
            MaxDecompressedBytes = Math.Max(64 * 1024 * 1024, pixels * 16),
        };
        try
        {
            using PixelBuffer picture = CodecRegistry
                .CreateDefault()
                .DecodeToBuffer(memory, 0, decodeLimits, PixelFormat.Rgba8, Path.GetExtension(path), cancellationToken);
            budget.Left -= (long)picture.Width * picture.Height;
            (byte[] upright, int width, int height) = Upright(picture);
            return new LoadedPicture(upright, width, height, SHA256.HashData(encoded));
        }
        catch (LimitExceededException error)
        {
            throw new ModelLimitExceededException($"{place}: {error.Message}");
        }
        catch (FileFormatException error)
        {
            throw new MalformedFileException($"{place}: the picture cannot be read: {error.Message}", error);
        }
    }

    /// <summary>The pixels as a viewer shows them: a picture may be stored on its side, with a note how to turn it.</summary>
    private static (byte[] Pixels, int Width, int Height) Upright(PixelBuffer picture)
    {
        (bool isAcross, bool flipX, bool flipY) = ExifOrientationTransform.For(picture.Orientation);
        (int width, int height) = isAcross ? (picture.Height, picture.Width) : (picture.Width, picture.Height);
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> row = picture.GetRow(0, y)[..(picture.Width * 4)];
            if (!isAcross && !flipX)
            {
                row.CopyTo(pixels.AsSpan((flipY ? height - 1 - y : y) * width * 4));
                continue;
            }

            for (int x = 0; x < picture.Width; x++)
            {
                (int column, int line) = isAcross ? (y, x) : (x, y);
                column = flipX ? width - 1 - column : column;
                line = flipY ? height - 1 - line : line;
                row.Slice(x * 4, 4).CopyTo(pixels.AsSpan(((line * width) + column) * 4));
            }
        }

        return (pixels, width, height);
    }

    private static PictureMask PictureCutoutOf(LoadedPicture content, string place, CancellationToken cancellationToken)
    {
        using PixelBuffer picture = PixelBuffer.Wrap(
            content.Pixels,
            content.Width,
            content.Height,
            PixelFormat.Rgba8,
            content.Width * 4
        );
        try
        {
            return PictureCutout.Cut(picture, cancellationToken);
        }
        catch (MalformedFileException error)
        {
            throw new MalformedFileException($"{place}: {error.Message}", error);
        }
    }

    private static ReferenceSet Create(
        double metresPerDot,
        double groundRow,
        double distance,
        double eyeRow,
        IReadOnlyList<ReferenceView> views,
        IReadOnlyList<byte[]> hashes
    )
    {
        using var content = new MemoryStream();
        using (var writer = new BinaryWriter(content, Encoding.UTF8))
        {
            writer.Write("dlender views 1");
            writer.Write(metresPerDot);
            writer.Write(groundRow);
            writer.Write(distance);
            writer.Write(eyeRow);
            foreach (
                (ReferenceView view, byte[] hash) in views.Zip(hashes).OrderBy(pair => pair.First.Name, StringComparer.Ordinal)
            )
            {
                writer.Write(view.Name);
                writer.Write(hash);
                writer.Write(view.Centre);
                writer.Write(view.Turn);
                foreach (
                    IReadOnlyList<ReadOnlyMemory<Vector2>> polygons in (IReadOnlyList<ReadOnlyMemory<Vector2>>[])
                        [view.Fill, view.Cut, view.LeaveOut]
                )
                {
                    writer.Write(polygons.Count);
                    foreach (ReadOnlyMemory<Vector2> polygon in polygons)
                    {
                        writer.Write(polygon.Length);
                        foreach (Vector2 point in polygon.Span)
                        {
                            writer.Write(point.X);
                            writer.Write(point.Y);
                        }
                    }
                }
            }
        }

        return new ReferenceSet
        {
            MetresPerDot = metresPerDot,
            GroundRow = groundRow,
            Distance = distance,
            EyeRow = eyeRow,
            Views = views,
            Hash = Convert.ToHexStringLower(SHA256.HashData(content.ToArray()).AsSpan(0, 8)),
        };
    }
}

/// <summary>A picture that was opened: its pixels as a viewer shows them, RGBA with 8 bits a channel, and the hash of its file.</summary>
internal sealed record LoadedPicture(byte[] Pixels, int Width, int Height, byte[] Hash);

/// <summary>The pixels the pictures of one file may still have together.</summary>
internal sealed class PixelBudget(long pixels)
{
    public long Left { get; set; } = pixels;
}

/// <summary>A place on a figure, measured as it is read off its pictures, in dots.</summary>
/// <param name="X">How far from the figure's middle towards its own left.</param>
/// <param name="Y">How far from its middle towards its back.</param>
/// <param name="Row">The pictures' row, downwards.</param>
[Experimental("DRMODEL001")]
public readonly record struct FigurePlace(double X, double Y, double Row)
{
    /// <summary>The place of a point of a model.</summary>
    /// <param name="point">The point, in metres; the model stands at the origin, its up +Y and its front +Z.</param>
    /// <param name="metresPerDot">The length of one dot, in metres.</param>
    /// <param name="groundRow">The row of height 0.</param>
    /// <returns>The place in dots.</returns>
    public static FigurePlace Of(Vector3 point, double metresPerDot, double groundRow) =>
        new(point.X / metresPerDot, -point.Z / metresPerDot, groundRow - (point.Y / metresPerDot));
}

/// <summary>A picture to make a <see cref="ReferenceSet"/> of.</summary>
/// <param name="Name">The view's name, such as <c>front</c>.</param>
/// <param name="Path">Where the picture lies, as a file should name it.</param>
/// <param name="Content">The encoded picture.</param>
/// <param name="Turn">How far the viewer has walked round the figure, as in <see cref="ReferenceView.Turn"/>.</param>
[Experimental("DRMODEL001")]
public sealed record ReferencePicture(string Name, string Path, ReadOnlyMemory<byte> Content, double Turn);
