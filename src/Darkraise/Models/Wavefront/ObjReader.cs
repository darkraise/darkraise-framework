using System.Globalization;
using System.Numerics;
using Darkraise.IO;

namespace Darkraise.Models.Wavefront;

/// <summary>
/// Reads Wavefront OBJ files and the MTL material libraries they name: one mesh and one root node per object or group,
/// one primitive per material in it, polygons split into triangles, texture coordinates turned to a top-left origin.
/// </summary>
public sealed class ObjReader : IModelReader
{
    /// <inheritdoc/>
    public ModelFormatInfo Format { get; } = new("obj", "Wavefront OBJ", [".obj"]);

    /// <inheritdoc/>
    /// <remarks>OBJ has no signature: the reader takes the <c>.obj</c> extension only.</remarks>
    public bool CanRead(ReadOnlySpan<byte> header, string? extension) =>
        string.Equals(extension, ".obj", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Model Read(IByteSource source, ModelReadOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        ModelBudget.Check(source.Length, options.Limits.MaxInputBytes, "input bytes");
        ModelBudget.Check(source.Length, System.Array.MaxLength, "input bytes in one array");

        var text = new byte[source.Length];
        int read = source.ReadAt(0, text);
        return new Loader(options, cancellationToken).Load(text.AsSpan(0, read));
    }

    private sealed class Loader
    {
        private const string Format = "OBJ";

        private readonly ModelReadOptions _options;
        private readonly CancellationToken _cancellationToken;
        private readonly ModelBudget _budget;
        private readonly ObjMaterials _materials;
        private readonly List<ModelLoadNote> _notes = [];
        private readonly List<Vector3> _positions = [];
        private readonly List<Vector4> _colours = [];
        private readonly List<Vector2> _texCoords = [];
        private readonly List<Vector3> _normals = [];
        private readonly List<Group> _groups = [];
        private readonly List<Corner> _corners = [];
        private readonly List<Vector3> _cornerPositions = [];
        private readonly List<int> _triangles = [];
        private Group _group = new(null);
        private string? _material;
        private bool _notedLines;
        private bool _notedFreeForm;

        public Loader(ModelReadOptions options, CancellationToken cancellationToken)
        {
            _options = options;
            _cancellationToken = cancellationToken;
            _budget = new ModelBudget(options.Limits);
            _materials = new ObjMaterials(options, _budget, Note);
        }

        public Model Load(ReadOnlySpan<byte> text)
        {
            var lines = new ObjLines(text);
            while (lines.Next(out ReadOnlySpan<byte> statement))
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var words = new ObjWords(statement);
                words.Next(out ReadOnlySpan<byte> keyword);
                if (keyword.SequenceEqual("v"u8))
                    Vertex(ref words);
                else if (keyword.SequenceEqual("vt"u8))
                    TexCoord(ref words);
                else if (keyword.SequenceEqual("vn"u8))
                {
                    ModelBudget.Check(_normals.Count + 1L, _options.Limits.MaxVertices, "normals");
                    _normals.Add(new Vector3(words.Float(Format, "vn"), words.Float(Format, "vn"), words.Float(Format, "vn")));
                }
                else if (keyword.SequenceEqual("f"u8))
                    Face(ref words);
                else if (keyword.SequenceEqual("o"u8) || keyword.SequenceEqual("g"u8))
                    StartGroup(words.Rest());
                else if (keyword.SequenceEqual("usemtl"u8))
                    _material = words.Rest();
                else if (keyword.SequenceEqual("mtllib"u8))
                    Library(words.Rest());
                else if (keyword.SequenceEqual("l"u8) || keyword.SequenceEqual("p"u8))
                    NoteOnce(ref _notedLines, "Lines and points were left out.");
                else if (keyword.SequenceEqual("curv"u8) || keyword.SequenceEqual("curv2"u8) || keyword.SequenceEqual("surf"u8))
                    NoteOnce(ref _notedFreeForm, "Free-form curves and surfaces were left out.");
            }

            return Build();
        }

        private void Note(ModelLoadNoteKind kind, string message) => _notes.Add(new ModelLoadNote(kind, message));

        private void NoteOnce(ref bool noted, string message)
        {
            if (!noted)
                Note(ModelLoadNoteKind.SkippedPrimitive, message);
            noted = true;
        }

        private void Vertex(ref ObjWords words)
        {
            ModelBudget.Check(_positions.Count + 1L, _options.Limits.MaxVertices, "positions");
            var position = new Vector3(words.Float(Format, "v"), words.Float(Format, "v"), words.Float(Format, "v"));
            Span<float> extra = stackalloc float[3];
            int count = 0;
            while (count < 3 && words.Next(out ReadOnlySpan<byte> word))
                extra[count++] = ObjWords.ParseFloat(word, Format, "v");
            _positions.Add(position);
            _colours.Add(count == 3 ? new Vector4(extra[0], extra[1], extra[2], 1) : default);
        }

        private void TexCoord(ref ObjWords words)
        {
            ModelBudget.Check(_texCoords.Count + 1L, _options.Limits.MaxVertices, "texture coordinates");
            float u = words.Float(Format, "vt");
            float v = words.Next(out ReadOnlySpan<byte> second) ? ObjWords.ParseFloat(second, Format, "vt") : 0;
            _texCoords.Add(new Vector2(u, 1 - v));
        }

        // The names are separated by spaces, but exporters also write one name that holds spaces: try that first.
        private void Library(string names)
        {
            if (names.Length == 0 || _materials.Load(names, _cancellationToken))
                return;
            string[] parts = names.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1)
            {
                Note(ModelLoadNoteKind.MissingFile, $"The material library '{names}' was not found.");
                return;
            }

            foreach (string part in parts)
            {
                if (!_materials.Load(part, _cancellationToken))
                    Note(ModelLoadNoteKind.MissingFile, $"The material library '{part}' was not found.");
            }
        }

        private void StartGroup(string name)
        {
            if (_group.Primitives.Count > 0)
            {
                _group = new Group(name.Length == 0 ? null : name);
                return;
            }

            _group.Name = name.Length == 0 ? null : name;
        }

        private void Face(ref ObjWords words)
        {
            _corners.Clear();
            while (words.Next(out ReadOnlySpan<byte> word))
            {
                if (_corners.Count >= 2)
                    _budget.Indices(3);
                _corners.Add(ParseCorner(word));
            }

            if (_corners.Count < 3)
                throw ObjWords.Malformed(Format, $"a face has {_corners.Count} corners; it needs three or more.");

            Primitive primitive = PrimitiveFor(_material);
            _cornerPositions.Clear();
            foreach (Corner corner in _corners)
                _cornerPositions.Add(_positions[corner.Position]);
            _triangles.Clear();
            ObjTriangulator.Triangulate(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_cornerPositions), _triangles);
            foreach (int corner in _triangles)
                primitive.Indices.Add(primitive.VertexOf(_corners[corner], this));
        }

        private Corner ParseCorner(ReadOnlySpan<byte> word)
        {
            int slash = word.IndexOf((byte)'/');
            ReadOnlySpan<byte> first = slash < 0 ? word : word[..slash];
            ReadOnlySpan<byte> rest = slash < 0 ? default : word[(slash + 1)..];
            int second = rest.IndexOf((byte)'/');
            ReadOnlySpan<byte> texCoord = second < 0 ? rest : rest[..second];
            ReadOnlySpan<byte> normal = second < 0 ? default : rest[(second + 1)..];
            if (normal.IndexOf((byte)'/') >= 0)
                throw ObjWords.Malformed(
                    Format,
                    $"the corner '{System.Text.Encoding.UTF8.GetString(word)}' has more than three parts."
                );
            return new Corner(
                Resolve(first, _positions.Count, "position"),
                texCoord.IsEmpty ? -1 : Resolve(texCoord, _texCoords.Count, "texture coordinate"),
                normal.IsEmpty ? -1 : Resolve(normal, _normals.Count, "normal")
            );
        }

        // A one-based index, or a negative one counting back from the last element read so far.
        private static int Resolve(ReadOnlySpan<byte> word, int count, string what)
        {
            if (!int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int index) || index == 0)
                throw ObjWords.Malformed(Format, $"'{System.Text.Encoding.UTF8.GetString(word)}' is not a {what} index.");
            long resolved = index > 0 ? index - 1L : count + (long)index;
            if (resolved < 0 || resolved >= count)
                throw ObjWords.Malformed(Format, $"the {what} index {index} is outside the {count} read so far.");
            return (int)resolved;
        }

        private Primitive PrimitiveFor(string? material)
        {
            if (_group.Primitives.Count == 0)
            {
                ModelBudget.Check(_groups.Count + 1L, _options.Limits.MaxMeshes, "meshes");
                ModelBudget.Check(_groups.Count + 1L, _options.Limits.MaxNodes, "nodes");
                _groups.Add(_group);
            }

            if (_group.Find(material) is { } existing)
                return existing;

            _budget.Primitives(1);
            var primitive = new Primitive(material);
            _group.Add(primitive);
            return primitive;
        }

        private Model Build()
        {
            var meshes = new ModelMesh[_groups.Count];
            var nodes = new ModelNode[_groups.Count];
            for (int i = 0; i < _groups.Count; i++)
            {
                Group group = _groups[i];
                meshes[i] = new ModelMesh { Name = group.Name, Primitives = [.. group.Primitives.Select(Finish)] };
                nodes[i] = new ModelNode { Name = group.Name, Mesh = i };
            }

            return new Model
            {
                Nodes = nodes,
                SceneRoots = [.. Enumerable.Range(0, nodes.Length)],
                Meshes = meshes,
                Materials = [.. _materials.Materials],
                Textures =
                [
                    .. Enumerable
                        .Range(0, _materials.Images.Count)
                        .Select(image => new ModelTexture(image, TextureSampler.Default)),
                ],
                Images = [.. _materials.Images],
                Report = _notes.Count == 0 ? ModelLoadReport.Empty : new ModelLoadReport([.. _notes]),
            };
        }

        private MeshPrimitive Finish(Primitive primitive) =>
            new()
            {
                Positions = primitive.Positions.ToArray(),
                Normals = primitive.AllNormals ? primitive.Normals.ToArray() : default,
                TexCoords = primitive.AllTexCoords ? [primitive.TexCoords.ToArray()] : [],
                Colors = primitive.AllColours ? primitive.Colours.ToArray() : default,
                Indices = primitive.Indices.ToArray(),
                Material = primitive.Material is null ? null : _materials.Find(primitive.Material),
            };

        private readonly record struct Corner(int Position, int TexCoord, int Normal);

        private sealed class Group(string? name)
        {
            private readonly Dictionary<string, Primitive> _named = new(StringComparer.Ordinal);
            private Primitive? _unnamed;

            public string? Name { get; set; } = name;

            public List<Primitive> Primitives { get; } = [];

            public Primitive? Find(string? material) => material is null ? _unnamed : _named.GetValueOrDefault(material);

            public void Add(Primitive primitive)
            {
                Primitives.Add(primitive);
                if (primitive.Material is null)
                    _unnamed = primitive;
                else
                    _named[primitive.Material] = primitive;
            }
        }

        private sealed class Primitive(string? material)
        {
            private readonly Dictionary<Corner, uint> _vertices = [];

            public string? Material { get; } = material;

            public List<Vector3> Positions { get; } = [];

            public List<Vector3> Normals { get; } = [];

            public List<Vector2> TexCoords { get; } = [];

            public List<Vector4> Colours { get; } = [];

            public List<uint> Indices { get; } = [];

            public bool AllNormals { get; private set; } = true;

            public bool AllTexCoords { get; private set; } = true;

            public bool AllColours { get; private set; } = true;

            public uint VertexOf(Corner corner, Loader loader)
            {
                if (_vertices.TryGetValue(corner, out uint index))
                    return index;
                loader._budget.Vertices(1);
                index = (uint)Positions.Count;
                _vertices.Add(corner, index);
                Positions.Add(loader._positions[corner.Position]);
                Vector4 colour = loader._colours[corner.Position];
                Colours.Add(colour);
                AllColours &= colour.W != 0;
                TexCoords.Add(corner.TexCoord < 0 ? default : loader._texCoords[corner.TexCoord]);
                AllTexCoords &= corner.TexCoord >= 0;
                Normals.Add(corner.Normal < 0 ? default : loader._normals[corner.Normal]);
                AllNormals &= corner.Normal >= 0;
                return index;
            }
        }
    }
}
