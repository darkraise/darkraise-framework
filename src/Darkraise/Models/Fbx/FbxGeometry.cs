using System.Numerics;
using Darkraise.Models.Wavefront;

namespace Darkraise.Models.Fbx;

/// <summary>A primitive built from an FBX mesh, with the control point each of its vertices came from.</summary>
/// <param name="Slot">The material slot of the model, from 0.</param>
/// <param name="Primitive">The triangles and their attributes.</param>
/// <param name="ControlPoints">For each vertex, the control point of the geometry it came from.</param>
internal sealed record FbxPrimitive(int Slot, MeshPrimitive Primitive, int[] ControlPoints);

/// <summary>
/// Builds the primitives of an FBX <c>Geometry</c> of class <c>Mesh</c>: its polygons split into triangles, with the
/// normals, texture coordinates, colours and material slots of its layer elements in each mapping
/// (<c>ByPolygonVertex</c>, <c>ByVertice</c>, <c>ByPolygon</c>, <c>AllSame</c>) and reference
/// (<c>Direct</c>, <c>IndexToDirect</c>) mode. A corner whose element index is outside its data gets the default value.
/// </summary>
internal static class FbxGeometry
{
    /// <summary>The texture coordinate sets kept; more are reported.</summary>
    public const int MaxTexCoordSets = 4;

    public static IReadOnlyList<FbxPrimitive> Build(
        FbxObject geometry,
        ModelBudget budget,
        Action<ModelLoadNoteKind, string> note,
        CancellationToken cancellationToken
    )
    {
        FbxNode node = geometry.Node;
        double[] vertices = node.ChildDoubles("Vertices") ?? [];
        int[] polygonVertices = node.ChildInts("PolygonVertexIndex") ?? [];
        if (vertices.Length % 3 != 0)
            throw FbxNode.Malformed(
                $"the geometry '{geometry.Name}' has {vertices.Length} vertex coordinates, not a multiple of 3"
            );
        int controlPoints = vertices.Length / 3;
        var positions = new Vector3[controlPoints];
        for (int i = 0; i < controlPoints; i++)
            positions[i] = new Vector3((float)vertices[3 * i], (float)vertices[3 * i + 1], (float)vertices[3 * i + 2]);

        Layer? normals = Layer.Find(node, "LayerElementNormal", "Normals", "NormalsIndex", 3);
        Layer? colours = Layer.Find(node, "LayerElementColor", "Colors", "ColorIndex", 4);
        Layer? materials = Layer.Find(node, "LayerElementMaterial", "Materials", null, 1);
        List<Layer> texCoords =
        [
            .. node.ChildrenNamed("LayerElementUV")
                .OrderBy(element => element.Properties.Length > 0 ? element.Long(0) : 0)
                .Select(element => Layer.Of(element, "UV", "UVIndex", 2))
                .OfType<Layer>(),
        ];
        if (texCoords.Count > MaxTexCoordSets)
        {
            note(
                ModelLoadNoteKind.SkippedAttribute,
                $"The geometry '{geometry.Name}' has {texCoords.Count} texture coordinate sets; the first {MaxTexCoordSets} are kept."
            );
            texCoords.RemoveRange(MaxTexCoordSets, texCoords.Count - MaxTexCoordSets);
        }

        var builders = new Dictionary<int, Builder>();
        var corners = new List<int>();
        var cornerPositions = new List<Vector3>();
        var triangles = new List<int>();
        int polygon = 0;
        int cornerStart = 0;
        bool notedShort = false;
        for (int corner = 0; corner < polygonVertices.Length; corner++)
        {
            int value = polygonVertices[corner];
            bool last = value < 0 || corner == polygonVertices.Length - 1;
            int point = value < 0 ? ~value : value;
            if ((uint)point >= (uint)controlPoints)
                throw FbxNode.Malformed($"the geometry '{geometry.Name}' uses control point {point} of {controlPoints}");
            corners.Add(point);
            if (!last)
                continue;

            if ((polygon & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (corners.Count < 3)
            {
                if (!notedShort)
                    note(
                        ModelLoadNoteKind.SkippedPrimitive,
                        $"The geometry '{geometry.Name}' has polygons of fewer than three corners; they were left out."
                    );
                notedShort = true;
            }
            else
            {
                int slot = materials is null ? 0 : Math.Max(0, (int)materials.Value(polygon, cornerStart, corners[0], 0));
                if (!builders.TryGetValue(slot, out Builder? builder))
                {
                    budget.Primitives(1);
                    builders[slot] = builder = new Builder(texCoords.Count);
                }

                cornerPositions.Clear();
                foreach (int index in corners)
                    cornerPositions.Add(positions[index]);
                triangles.Clear();
                ObjTriangulator.Triangulate(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(cornerPositions), triangles);
                budget.Indices(triangles.Count);
                foreach (int local in triangles)
                {
                    int global = cornerStart + local;
                    int point2 = corners[local];
                    var key = new Corner(
                        point2,
                        normals?.Vector3(polygon, global, point2) ?? default,
                        colours is null ? default : Linear(colours.Vector4(polygon, global, point2)),
                        texCoords.Count > 0 ? texCoords[0].TexCoord(polygon, global, point2) : default,
                        texCoords.Count > 1 ? texCoords[1].TexCoord(polygon, global, point2) : default,
                        texCoords.Count > 2 ? texCoords[2].TexCoord(polygon, global, point2) : default,
                        texCoords.Count > 3 ? texCoords[3].TexCoord(polygon, global, point2) : default
                    );
                    builder.Add(key, positions[point2], budget);
                }
            }

            corners.Clear();
            polygon++;
            cornerStart = corner + 1;
        }

        return
        [
            .. builders
                .OrderBy(pair => pair.Key)
                .Select(pair => pair.Value.Finish(pair.Key, normals is not null, colours is not null)),
        ];
    }

    // FBX writers store vertex colours in sRGB, as Blender's exporter does by default; a primitive's colours are linear.
    private static Vector4 Linear(Vector4 colour) => new(ToLinear(colour.X), ToLinear(colour.Y), ToLinear(colour.Z), colour.W);

    private static float ToLinear(float value) => value <= 0.04045f ? value / 12.92f : MathF.Pow((value + 0.055f) / 1.055f, 2.4f);

    private readonly record struct Corner(
        int Point,
        Vector3 Normal,
        Vector4 Colour,
        Vector2 Uv0,
        Vector2 Uv1,
        Vector2 Uv2,
        Vector2 Uv3
    );

    private sealed class Builder(int texCoordSets)
    {
        private readonly Dictionary<Corner, uint> _vertices = [];
        private readonly List<Corner> _corners = [];
        private readonly List<Vector3> _positions = [];
        private readonly List<uint> _indices = [];

        public void Add(Corner corner, Vector3 position, ModelBudget budget)
        {
            if (!_vertices.TryGetValue(corner, out uint index))
            {
                budget.Vertices(1);
                index = (uint)_positions.Count;
                _vertices.Add(corner, index);
                _corners.Add(corner);
                _positions.Add(position);
            }

            _indices.Add(index);
        }

        public FbxPrimitive Finish(int slot, bool normals, bool colours)
        {
            var texCoords = new List<ReadOnlyMemory<Vector2>>();
            for (int set = 0; set < texCoordSets; set++)
            {
                texCoords.Add(
                    _corners
                        .Select(corner =>
                            set switch
                            {
                                0 => corner.Uv0,
                                1 => corner.Uv1,
                                2 => corner.Uv2,
                                _ => corner.Uv3,
                            }
                        )
                        .ToArray()
                );
            }

            var primitive = new MeshPrimitive
            {
                Positions = _positions.ToArray(),
                Normals = normals ? _corners.Select(corner => corner.Normal).ToArray() : default,
                Colors = colours ? _corners.Select(corner => corner.Colour).ToArray() : default,
                TexCoords = texCoords,
                Indices = _indices.ToArray(),
                Material = slot,
            };
            return new FbxPrimitive(slot, primitive, [.. _corners.Select(corner => corner.Point)]);
        }
    }

    /// <summary>One layer element: its data, its index and how both map onto the mesh.</summary>
    private sealed class Layer(string mapping, double[] data, int[]? index, int width)
    {
        public static Layer? Find(FbxNode geometry, string element, string dataName, string? indexName, int width) =>
            geometry
                .ChildrenNamed(element)
                .OrderBy(child => child.Properties.Length > 0 ? child.Long(0) : 0)
                .Select(child => Of(child, dataName, indexName, width))
                .FirstOrDefault(layer => layer is not null);

        public static Layer? Of(FbxNode element, string dataName, string? indexName, int width)
        {
            double[]? data = element.ChildDoubles(dataName);
            if (data is null)
                return null;
            string mapping = element.ChildText("MappingInformationType") ?? "AllSame";
            string reference = element.ChildText("ReferenceInformationType") ?? "Direct";
            bool indexed = reference is "IndexToDirect" or "Index" && indexName is not null;
            int[]? index = indexed ? element.ChildInts(indexName!) : null;
            return new Layer(mapping, data, index, width);
        }

        public double Value(int polygon, int corner, int point, int component)
        {
            int at = Element(polygon, corner, point);
            return at < 0 ? 0 : data[at * width + component];
        }

        public Vector3 Vector3(int polygon, int corner, int point)
        {
            int at = Element(polygon, corner, point);
            return at < 0 ? default : new Vector3((float)data[at * 3], (float)data[at * 3 + 1], (float)data[at * 3 + 2]);
        }

        public Vector4 Vector4(int polygon, int corner, int point)
        {
            int at = Element(polygon, corner, point);
            return at < 0
                ? System.Numerics.Vector4.One
                : new Vector4((float)data[at * 4], (float)data[at * 4 + 1], (float)data[at * 4 + 2], (float)data[at * 4 + 3]);
        }

        // FBX puts the origin of texture coordinates at the bottom left; a primitive's is at the top left.
        public Vector2 TexCoord(int polygon, int corner, int point)
        {
            int at = Element(polygon, corner, point);
            return at < 0 ? default : new Vector2((float)data[at * 2], 1 - (float)data[at * 2 + 1]);
        }

        private int Element(int polygon, int corner, int point)
        {
            int at = mapping switch
            {
                "ByPolygonVertex" => corner,
                "ByVertice" or "ByVertex" or "ByControlPoint" => point,
                "ByPolygon" => polygon,
                _ => 0,
            };
            if (index is not null)
                at = (uint)at < (uint)index.Length ? index[at] : -1;
            return at >= 0 && (long)(at + 1) * width <= data.Length ? at : -1;
        }
    }
}
