using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;

namespace Darkraise.Models.Comparing;

/// <summary>
/// Takes a model apart into the pieces that hang together, so that a model of one mesh can be told part by part as one
/// with a node for every part is.
/// </summary>
[Experimental("DRMODEL001")]
public static class ModelPieces
{
    /// <summary>The most pieces one node gives; the smallest beyond it stay together as the last.</summary>
    internal const int Most = 1_000;

    /// <summary>
    /// The model with a node for every piece: triangles that share a point hang together, and two points at the same
    /// place are one. A node of several pieces keeps its place and draws nothing itself; its pieces hang below it, named
    /// after it and numbered from 1, the one with the most triangles first (<c>body#1</c>). They keep materials, texture
    /// coordinates, skin and clips.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The model; what does not change is shared with <paramref name="model"/>.</returns>
    public static Model TakeApart(Model model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ModelNode[] old = [.. model.Nodes];
        var nodes = new List<ModelNode>(old);
        var meshes = new List<ModelMesh>(model.Meshes);
        var known = new Dictionary<int, int[]>();
        var piecesOf = new Dictionary<int, int[]>();
        for (int n = 0; n < old.Length; n++)
        {
            if (old[n].Mesh is not int mesh || (uint)mesh >= (uint)model.Meshes.Count)
                continue;
            if (!known.TryGetValue(mesh, out int[]? pieces))
            {
                List<ModelMesh> found = Split(model.Meshes[mesh], cancellationToken);
                pieces = [.. Enumerable.Range(meshes.Count, found.Count)];
                meshes.AddRange(found);
                known[mesh] = pieces;
            }

            if (pieces.Length < 2)
                continue;
            string name = GreyModel.NameOf(model, n);
            int first = nodes.Count;
            for (int p = 0; p < pieces.Length; p++)
            {
                nodes.Add(
                    new ModelNode
                    {
                        Name = string.Create(CultureInfo.InvariantCulture, $"{name}#{p + 1}"),
                        Parent = n,
                        Rest = NodeTransform.Identity,
                        Mesh = pieces[p],
                        Skin = old[n].Skin,
                    }
                );
            }

            piecesOf[n] = [.. Enumerable.Range(first, pieces.Length)];
            nodes[n] = new ModelNode
            {
                Name = old[n].Name,
                Parent = old[n].Parent,
                Children = [.. old[n].Children, .. piecesOf[n]],
                LocalTransform = old[n].LocalTransform,
                Rest = old[n].Rest,
            };
        }

        if (piecesOf.Count == 0)
            return model;
        return new Model
        {
            Nodes = nodes,
            SceneRoots = model.SceneRoots,
            Meshes = meshes,
            Materials = model.Materials,
            Textures = model.Textures,
            Images = model.Images,
            Skins = model.Skins,
            Animations = [.. model.Animations.Select(clip => Follow(clip, piecesOf))],
            Report = model.Report,
        };
    }

    /// <summary>The clip with the channels that move a mesh's morph targets on every piece of that mesh.</summary>
    private static ModelAnimation Follow(ModelAnimation clip, Dictionary<int, int[]> piecesOf)
    {
        if (!clip.Channels.Any(channel => channel.Path == AnimationPath.Weights && piecesOf.ContainsKey(channel.Node)))
            return clip;
        return new ModelAnimation
        {
            Name = clip.Name,
            Rate = clip.Rate,
            Channels =
            [
                .. clip.Channels.SelectMany(channel =>
                    channel.Path == AnimationPath.Weights && piecesOf.TryGetValue(channel.Node, out int[]? pieces)
                        ? pieces.Select(piece => new AnimationChannel
                        {
                            Node = piece,
                            Path = channel.Path,
                            Interpolation = channel.Interpolation,
                            Times = channel.Times,
                            Values = channel.Values,
                        })
                        : [channel]
                ),
            ],
        };
    }

    /// <summary>The pieces of a mesh, or nothing when it is one.</summary>
    private static List<ModelMesh> Split(ModelMesh mesh, CancellationToken cancellationToken)
    {
        // The places of all points, and the piece each belongs to as a chain that ends at the piece's first place.
        var numbers = new Dictionary<Vector3, int>();
        var next = new List<int>();
        var placeOf = new int[mesh.Primitives.Count][];
        for (int m = 0; m < placeOf.Length; m++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<Vector3> positions = mesh.Primitives[m].Positions.Span;
            var places = new int[positions.Length];
            for (int i = 0; i < places.Length; i++)
            {
                if (!numbers.TryGetValue(positions[i], out places[i]))
                {
                    places[i] = next.Count;
                    numbers.Add(positions[i], places[i]);
                    next.Add(places[i]);
                }
            }

            placeOf[m] = places;
            ReadOnlySpan<uint> indices = mesh.Primitives[m].Indices.Span;
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                if (!IsTriangle(indices, t, places.Length))
                    continue;
                int a = End(places[indices[t]]);
                a = Join(a, End(places[indices[t + 1]]));
                Join(a, End(places[indices[t + 2]]));
            }
        }

        var triangles = new Dictionary<int, int>();
        for (int m = 0; m < placeOf.Length; m++)
        {
            ReadOnlySpan<uint> indices = mesh.Primitives[m].Indices.Span;
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                if (!IsTriangle(indices, t, placeOf[m].Length))
                    continue;
                int piece = End(placeOf[m][indices[t]]);
                triangles[piece] = triangles.GetValueOrDefault(piece) + 1;
            }
        }

        if (triangles.Count < 2)
            return [];
        var order = new Dictionary<int, int>();
        foreach (int piece in triangles.Keys.OrderByDescending(piece => triangles[piece]).ThenBy(piece => piece))
            order.Add(piece, Math.Min(order.Count, Most - 1));
        int count = Math.Min(order.Count, Most);

        var primitives = new List<MeshPrimitive>[count];
        for (int p = 0; p < count; p++)
            primitives[p] = [];
        for (int m = 0; m < placeOf.Length; m++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MeshPrimitive source = mesh.Primitives[m];
            ReadOnlySpan<uint> indices = source.Indices.Span;
            var kept = new List<uint>?[count];
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                if (IsTriangle(indices, t, placeOf[m].Length))
                    (kept[order[End(placeOf[m][indices[t]])]] ??= []).AddRange(indices.Slice(t, 3));
            }

            for (int p = 0; p < count; p++)
            {
                if (kept[p] is { } its)
                    primitives[p].Add(Part(source, its));
            }
        }

        return
        [
            .. primitives.Select(its => new ModelMesh
            {
                Primitives = its,
                TargetNames = mesh.TargetNames,
                Weights = mesh.Weights,
            }),
        ];

        int End(int place)
        {
            while (next[place] != place)
                place = next[place] = next[next[place]];
            return place;
        }

        int Join(int a, int b)
        {
            int low = Math.Min(a, b);
            next[Math.Max(a, b)] = low;
            return low;
        }
    }

    private static bool IsTriangle(ReadOnlySpan<uint> indices, int at, int points) =>
        indices[at] < points && indices[at + 1] < points && indices[at + 2] < points;

    /// <summary>The primitive with only these triangles and the points they use.</summary>
    private static MeshPrimitive Part(MeshPrimitive source, List<uint> indices)
    {
        var place = new Dictionary<uint, uint>();
        var points = new List<uint>();
        var its = new uint[indices.Count];
        for (int i = 0; i < its.Length; i++)
        {
            if (!place.TryGetValue(indices[i], out its[i]))
            {
                its[i] = (uint)points.Count;
                place.Add(indices[i], its[i]);
                points.Add(indices[i]);
            }
        }

        return new MeshPrimitive
        {
            Positions = Of(source.Positions),
            Normals = Of(source.Normals),
            Tangents = Of(source.Tangents),
            TexCoords = [.. source.TexCoords.Select(Of)],
            Colors = Of(source.Colors),
            Influences = Of(source.Influences),
            Indices = its,
            Material = source.Material,
            Targets =
            [
                .. source.Targets.Select(target => new MorphTarget
                {
                    PositionDeltas = Of(target.PositionDeltas),
                    NormalDeltas = Of(target.NormalDeltas),
                    TangentDeltas = Of(target.TangentDeltas),
                }),
            ],
        };

        ReadOnlyMemory<T> Of<T>(ReadOnlyMemory<T> values)
        {
            if (values.IsEmpty)
                return values;
            var result = new T[points.Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = values.Span[(int)points[i]];
            return result;
        }
    }
}
