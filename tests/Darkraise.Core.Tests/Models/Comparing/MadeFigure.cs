using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Comparing;

/// <summary>
/// A figure of boxes and ovals measured as a picture is: x in dots towards its own left, y in dots towards its back, rows
/// downwards. A dot is a hundredth of a metre.
/// </summary>
internal sealed class MadeFigure(double groundRow = 200)
{
    public const double MetresPerDot = 0.01;

    private readonly List<(string Name, Vector3[] Positions, uint[] Indices)> _parts = [];
    private readonly Dictionary<int, RenderColor> _colours = [];
    private readonly Dictionary<int, float> _opacities = [];

    /// <summary>A box with four points of its own for every side, as a model with sharp edges has them.</summary>
    public MadeFigure Box(string name, double right, double left, double front, double back, double top, double bottom)
    {
        Vector3 low = Place(right, back, bottom);
        Vector3 high = Place(left, front, top);
        var positions = new List<Vector3>();
        var indices = new List<uint>();
        for (int axis = 0; axis < 3; axis++)
        {
            for (int end = 0; end < 2; end++)
            {
                uint first = (uint)positions.Count;
                for (int corner = 0; corner < 4; corner++)
                {
                    Vector3 point = low;
                    point[axis] = end == 0 ? low[axis] : high[axis];
                    point[(axis + 1) % 3] = corner is 1 or 2 ? high[(axis + 1) % 3] : low[(axis + 1) % 3];
                    point[(axis + 2) % 3] = corner is 2 or 3 ? high[(axis + 2) % 3] : low[(axis + 2) % 3];
                    positions.Add(point);
                }

                indices.AddRange(
                    end == 1
                        ? [first, first + 1, first + 2, first, first + 2, first + 3]
                        : [first, first + 2, first + 1, first, first + 3, first + 2]
                );
            }
        }

        return Raw(name, [.. positions], [.. indices]);
    }

    public MadeFigure Oval(string name, double x, double y, double row, double width, double depth, double height)
    {
        const int Rings = 48;
        const int Columns = 96;
        var positions = new List<Vector3>();
        var indices = new List<uint>();
        for (int ring = 0; ring <= Rings; ring++)
        {
            for (int column = 0; column <= Columns; column++)
            {
                double down = Math.PI * ring / Rings;
                double around = Math.Tau * (column % Columns) / Columns;
                double wide = ring % Rings == 0 ? 0 : Math.Sin(down);
                positions.Add(
                    Place(
                        x + (width / 2 * wide * Math.Cos(around)),
                        y + (depth / 2 * wide * Math.Sin(around)),
                        row - (height / 2 * Math.Cos(down))
                    )
                );
                if (ring == Rings || column == Columns)
                    continue;
                uint at = (uint)((ring * (Columns + 1)) + column);
                uint below = at + Columns + 1;
                if (ring > 0)
                    indices.AddRange([at, at + 1, below + 1]);
                if (ring + 1 < Rings)
                    indices.AddRange([at, below + 1, below]);
            }
        }

        return Raw(name, [.. positions], [.. indices]);
    }

    public MadeFigure Raw(string name, Vector3[] positions, uint[] indices)
    {
        _parts.Add((name, positions, indices));
        return this;
    }

    /// <summary>Gives the last part a dull colour; a figure without any has the default material.</summary>
    public MadeFigure Coloured(byte red, byte green, byte blue)
    {
        _colours[_parts.Count - 1] = new RenderColor(red, green, blue, 255);
        return this;
    }

    /// <summary>Lets the last part, which has a colour, be seen through.</summary>
    public MadeFigure SeeThrough(float opacity)
    {
        _opacities[_parts.Count - 1] = opacity;
        return this;
    }

    /// <summary>The same figure as one node with one mesh, as many programs write it; a primitive for each part.</summary>
    public Model BuildAsOne() =>
        new()
        {
            Nodes = [new ModelNode { Name = "figure", Mesh = 0 }],
            SceneRoots = [0],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        .. _parts.Select(
                            (part, i) =>
                                new MeshPrimitive
                                {
                                    Positions = part.Positions,
                                    Indices = part.Indices,
                                    Material = MaterialOf(i),
                                }
                        ),
                    ],
                },
            ],
            Materials = Materials(),
        };

    /// <summary>The model: a node per part under one root, each part's points counted from its own middle.</summary>
    public Model Build()
    {
        var nodes = new List<ModelNode>
        {
            new() { Name = "figure", Children = [.. Enumerable.Range(1, _parts.Count)] },
        };
        var meshes = new List<ModelMesh>();
        foreach ((string name, Vector3[] positions, uint[] indices) in _parts)
        {
            Vector3 middle = positions[0];
            nodes.Add(
                new ModelNode
                {
                    Name = name,
                    Parent = 0,
                    Mesh = meshes.Count,
                    LocalTransform = Matrix4x4.CreateTranslation(middle),
                }
            );
            meshes.Add(
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = positions.Select(p => p - middle).ToArray(),
                            Indices = indices,
                            Material = MaterialOf(meshes.Count),
                        },
                    ],
                }
            );
        }

        return new Model
        {
            Nodes = nodes,
            SceneRoots = [0],
            Meshes = meshes,
            Materials = Materials(),
        };
    }

    private int? MaterialOf(int part) => _colours.ContainsKey(part) ? part : null;

    private ModelMaterial[] Materials() =>
        _colours.Count == 0
            ? []
            :
            [
                .. Enumerable
                    .Range(0, _parts.Count)
                    .Select(part => (Colour: _colours.GetValueOrDefault(part), Opacity: _opacities.GetValueOrDefault(part, 1)))
                    .Select(its => new ModelMaterial
                    {
                        BaseColorFactor = new Vector4(
                            SrgbEncoding.Decode(its.Colour.R),
                            SrgbEncoding.Decode(its.Colour.G),
                            SrgbEncoding.Decode(its.Colour.B),
                            its.Opacity
                        ),
                        AlphaMode = its.Opacity < 1 ? AlphaMode.Blend : AlphaMode.Opaque,
                        MetallicFactor = 0,
                        RoughnessFactor = 0.8f,
                    }),
            ];

    private Vector3 Place(double x, double y, double row) =>
        new((float)(x * MetresPerDot), (float)((groundRow - row) * MetresPerDot), (float)(-y * MetresPerDot));
}
