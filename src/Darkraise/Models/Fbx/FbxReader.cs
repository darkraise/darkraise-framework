using System.Numerics;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Models.Fbx;

/// <summary>
/// Reads binary FBX files, versions 7000 to 7999: the model hierarchy with each node's transform as the FBX SDK
/// composes it (pivots, offsets, pre- and post-rotation, rotation order, geometric transform), mesh geometry split into
/// triangles with one primitive per material, and Lambert and Phong materials with their textures, embedded or beside
/// the file. The model is converted to Y up and metres. An ASCII FBX file is refused as unsupported.
/// </summary>
/// <remarks>
/// Skins, animation, blend shapes, cameras, lights, NURBS and lines are not loaded; the load report names what was
/// skipped.
/// </remarks>
public sealed class FbxReader : IModelReader
{
    /// <inheritdoc/>
    public ModelFormatInfo Format { get; } = new("fbx", "Autodesk FBX", [".fbx"]);

    /// <inheritdoc/>
    /// <remarks>A binary file is recognised by its signature; any <c>.fbx</c> file is taken, so that an ASCII one is refused by name.</remarks>
    public bool CanRead(ReadOnlySpan<byte> header, string? extension) =>
        FbxParser.IsBinary(header) || string.Equals(extension, ".fbx", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Model Read(IByteSource source, ModelReadOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        ModelBudget.Check(source.Length, options.Limits.MaxInputBytes, "input bytes");
        ModelBudget.Check(source.Length, System.Array.MaxLength, "input bytes in one array");

        var data = new byte[source.Length];
        int read = source.ReadAt(0, data);
        if (read != data.Length)
            data = data[..read];
        var budget = new ModelBudget(options.Limits);
        (int version, FbxNode[] roots) = FbxParser.Parse(data, budget, cancellationToken);
        return new Loader(FbxDocument.Build(version, roots), options, budget, cancellationToken).Load();
    }

    private sealed class Loader
    {
        private readonly FbxDocument _document;
        private readonly ModelBudget _budget;
        private readonly CancellationToken _cancellationToken;
        private readonly FbxMaterials _materials;
        private readonly List<ModelLoadNote> _notes = [];
        private readonly HashSet<ModelLoadNoteKind> _noted = [];
        private readonly List<ModelMesh> _meshes = [];
        private readonly Dictionary<long, IReadOnlyList<FbxPrimitive>> _geometries = [];
        private readonly Dictionary<string, int> _meshesByMaterials = new(StringComparer.Ordinal);

        public Loader(FbxDocument document, ModelReadOptions options, ModelBudget budget, CancellationToken cancellationToken)
        {
            _document = document;
            _budget = budget;
            _cancellationToken = cancellationToken;
            _materials = new FbxMaterials(document, options, budget, Note);
        }

        public Model Load()
        {
            List<FbxObject> models = [.. _document.Ordered.Where(item => item.Type == "Model")];
            ModelBudget.Check(models.Count, _budget.Limits.MaxNodes, "nodes");
            var indexOf = new Dictionary<long, int>();
            for (int i = 0; i < models.Count; i++)
                indexOf[models[i].Id] = i;

            int[] parents = Parents(models, indexOf);
            var nodes = new List<NodeDraft>(models.Count);
            for (int i = 0; i < models.Count; i++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                FbxObject model = models[i];
                (Matrix4x4 local, Matrix4x4 geometric) = FbxTransforms.Of(model.Properties);
                nodes.Add(new NodeDraft(model.Name, parents[i], local) { Mesh = MeshOf(model) });
                if (model.Subclass is "Camera" or "Light")
                    NoteOnce(ModelLoadNoteKind.SkippedCamera, "Cameras and lights were not loaded.");
                if (nodes[i].Mesh is int mesh && !geometric.IsIdentity)
                {
                    // The geometric transform moves the geometry and not the children: a child node of its own carries it.
                    nodes[i].Mesh = null;
                    ModelBudget.Check(nodes.Count + 1L, _budget.Limits.MaxNodes, "nodes");
                    nodes.Add(new NodeDraft(null, i, geometric) { Mesh = mesh });
                }
            }

            NoteSkipped();
            List<int> roots = [.. Enumerable.Range(0, nodes.Count).Where(node => nodes[node].Parent < 0)];
            Matrix4x4 conversion = FbxTransforms.Conversion(_document.Settings);
            if (!conversion.IsIdentity)
            {
                ModelBudget.Check(nodes.Count + 1L, _budget.Limits.MaxNodes, "nodes");
                int root = nodes.Count;
                nodes.Add(new NodeDraft(null, -1, conversion));
                foreach (int node in roots)
                    nodes[node].Parent = root;
                roots = [root];
            }

            if (conversion.GetDeterminant() < 0)
                FlipWinding();

            var children = new List<int>[nodes.Count];
            for (int node = 0; node < nodes.Count; node++)
                children[node] = [];
            for (int node = 0; node < nodes.Count; node++)
            {
                if (nodes[node].Parent >= 0)
                    children[nodes[node].Parent].Add(node);
            }

            return new Model
            {
                Nodes =
                [
                    .. nodes.Select(
                        (draft, node) =>
                            new ModelNode
                            {
                                Name = draft.Name,
                                Parent = draft.Parent,
                                Children = children[node],
                                LocalTransform = draft.Local,
                                Rest = FbxTransforms.Decompose(draft.Local),
                                Mesh = draft.Mesh,
                            }
                    ),
                ],
                SceneRoots = roots,
                Meshes = _meshes,
                Materials = _materials.Materials,
                Textures = _materials.Textures,
                Images = _materials.Images,
                Report = _notes.Count == 0 ? ModelLoadReport.Empty : new ModelLoadReport([.. _notes]),
            };
        }

        // Each model's parent is the first model it is connected under; a connection that would close a cycle is dropped.
        private int[] Parents(List<FbxObject> models, Dictionary<long, int> indexOf)
        {
            var parents = new int[models.Count];
            for (int i = 0; i < models.Count; i++)
            {
                parents[i] = -1;
                foreach ((FbxObject parent, string? _) in _document.ParentsOf(models[i].Id))
                {
                    if (parent.Type == "Model" && indexOf.TryGetValue(parent.Id, out int index) && index != i)
                    {
                        parents[i] = index;
                        break;
                    }
                }
            }

            var state = new byte[models.Count];
            for (int start = 0; start < models.Count; start++)
            {
                var path = new List<int>();
                int node = start;
                while (node >= 0 && state[node] == 0)
                {
                    state[node] = 1;
                    path.Add(node);
                    node = parents[node];
                }

                if (node >= 0 && state[node] == 1)
                    parents[node] = -1;
                foreach (int visited in path)
                    state[visited] = 2;
            }

            return parents;
        }

        private int? MeshOf(FbxObject model)
        {
            FbxObject? geometry = _document
                .ChildrenOf(model.Id)
                .Select(link => link.Child)
                .FirstOrDefault(child => child.Type == "Geometry");
            if (geometry is null)
                return null;
            if (geometry.Subclass != "Mesh")
            {
                NoteOnce(
                    ModelLoadNoteKind.SkippedPrimitive,
                    $"Geometry of the kind '{geometry.Subclass}' (curves, NURBS, patches) was not loaded."
                );
                return null;
            }

            if (!_geometries.TryGetValue(geometry.Id, out IReadOnlyList<FbxPrimitive>? primitives))
                _geometries[geometry.Id] = primitives = FbxGeometry.Build(geometry, _budget, Note, _cancellationToken);
            if (primitives.Count == 0)
                return null;

            List<FbxObject> slots =
            [
                .. _document.ChildrenOf(model.Id).Select(link => link.Child).Where(child => child.Type == "Material"),
            ];
            int?[] materials = [.. slots.Select(slot => (int?)_materials.IndexOf(slot))];
            string key = $"{geometry.Id}:{string.Join(',', materials)}";
            if (_meshesByMaterials.TryGetValue(key, out int known))
                return known;

            ModelBudget.Check(_meshes.Count + 1L, _budget.Limits.MaxMeshes, "meshes");
            int index = _meshes.Count;
            _meshesByMaterials[key] = index;
            _meshes.Add(
                new ModelMesh
                {
                    Name = geometry.Name,
                    Primitives =
                    [
                        .. primitives.Select(primitive => new MeshPrimitive
                        {
                            Positions = primitive.Primitive.Positions,
                            Normals = primitive.Primitive.Normals,
                            TexCoords = primitive.Primitive.TexCoords,
                            Colors = primitive.Primitive.Colors,
                            Indices = primitive.Primitive.Indices,
                            Material = primitive.Slot < materials.Length ? materials[primitive.Slot] : null,
                        }),
                    ],
                }
            );
            return index;
        }

        private void NoteSkipped()
        {
            foreach (FbxObject item in _document.Ordered)
            {
                if (item.Type == "Deformer" && item.Subclass == "Skin")
                    NoteOnce(ModelLoadNoteKind.SkippedSkin, "Skins were not loaded; the model is shown in its bind pose.");
                else if (item.Type == "Deformer" && item.Subclass == "BlendShape")
                    NoteOnce(ModelLoadNoteKind.SkippedMorphTargets, "Blend shapes were not loaded.");
                else if (item.Type == "AnimationStack")
                    NoteOnce(ModelLoadNoteKind.SkippedAnimation, "Animation stacks were not loaded.");
            }
        }

        // A conversion that mirrors the model turns its triangles inside out: each is wound the other way. Meshes made
        // from one geometry share its index arrays, so each geometry is flipped once.
        private void FlipWinding()
        {
            foreach (IReadOnlyList<FbxPrimitive> primitives in _geometries.Values)
            {
                foreach (FbxPrimitive primitive in primitives)
                {
                    if (
                        !System.Runtime.InteropServices.MemoryMarshal.TryGetArray(
                            primitive.Primitive.Indices,
                            out ArraySegment<uint> segment
                        )
                    )
                        continue;
                    Span<uint> indices = segment.AsSpan();
                    for (int i = 0; i + 2 < indices.Length; i += 3)
                        (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
                }
            }
        }

        private void Note(ModelLoadNoteKind kind, string message) => _notes.Add(new ModelLoadNote(kind, message));

        private void NoteOnce(ModelLoadNoteKind kind, string message)
        {
            if (_noted.Add(kind))
                Note(kind, message);
        }
    }

    private sealed class NodeDraft(string? name, int parent, Matrix4x4 local)
    {
        public string? Name { get; } = name;

        public int Parent { get; set; } = parent;

        public Matrix4x4 Local { get; } = local;

        public int? Mesh { get; set; }
    }
}
