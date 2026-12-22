using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Editing;
using Darkraise.Models.Rendering;
using Xunit;

namespace Darkraise.Tests.Models;

/// <summary>
/// The editing toolkit on two synthetic models: a "body", an open tube of radius 0.15 from y = 0 to 1.8 skinned to a
/// chain of three bones at y = 0, 0.6 and 1.2 with a morph target "fat" that widens its middle, and a "garment", a
/// wider unskinned tube from y = 0.5 to 1.3 whose node holds a translation.
/// </summary>
public sealed class ModelEditingTests
{
    private const int Segments = 32;

    private static MeshPrimitive Tube(float radius, float y0, float y1, int rings, bool skinned)
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var texCoords = new List<Vector2>();
        var influences = new List<JointInfluences>();
        var indices = new List<uint>();
        for (int r = 0; r <= rings; r++)
        {
            for (int s = 0; s <= Segments; s++)
            {
                float angle = s * MathF.Tau / Segments;
                float y = y0 + ((y1 - y0) * r / rings);
                var normal = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
                positions.Add((normal * radius) + new Vector3(0, y, 0));
                normals.Add(normal);
                texCoords.Add(new Vector2((float)s / Segments, (float)r / rings));
                float t = Math.Clamp(y / 0.6f, 0, 2);
                int joint = Math.Min((int)t, 1);
                influences.Add(
                    new JointInfluences((ushort)joint, (ushort)(joint + 1), 0, 0, new Vector4(1 - (t - joint), t - joint, 0, 0))
                );
            }
        }

        int width = Segments + 1;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < Segments; s++)
            {
                uint a = (uint)((r * width) + s);
                uint c = (uint)(((r + 1) * width) + s);
                indices.AddRange([a, c, a + 1, a + 1, c, c + 1]);
            }
        }

        return new MeshPrimitive
        {
            Positions = positions.ToArray(),
            Normals = normals.ToArray(),
            TexCoords = [texCoords.ToArray()],
            Influences = skinned ? influences.ToArray() : default,
            Indices = indices.ToArray(),
            Material = 0,
        };
    }

    private static Model Body()
    {
        MeshPrimitive tube = Tube(0.15f, 0, 1.8f, 36, true);
        Vector3[] deltas =
        [
            .. tube.Positions.ToArray().Select(p => new Vector3(p.X, 0, p.Z) * (p.Y > 0.6f && p.Y < 1.2f ? 0.5f : 0)),
        ];
        var primitive = new MeshPrimitive
        {
            Positions = tube.Positions,
            Normals = tube.Normals,
            TexCoords = tube.TexCoords,
            Influences = tube.Influences,
            Indices = tube.Indices,
            Material = 0,
            Targets = [new MorphTarget { PositionDeltas = deltas }],
        };
        static ModelNode Bone(string name, int parent, int[] children, float y)
        {
            var rest = new NodeTransform(new Vector3(0, y, 0), Quaternion.Identity, Vector3.One);
            return new ModelNode
            {
                Name = name,
                Parent = parent,
                Children = children,
                Rest = rest,
                LocalTransform = rest.ToMatrix(),
            };
        }

        return new Model
        {
            Nodes =
            [
                Bone("Armature", -1, [1], 0),
                Bone("Hips", 0, [2], 0),
                Bone("Spine", 1, [3], 0.6f),
                Bone("Head", 2, [], 0.6f),
                new ModelNode
                {
                    Name = "BodyMesh",
                    Mesh = 0,
                    Skin = 0,
                    Rest = NodeTransform.Identity,
                },
            ],
            Meshes =
            [
                new ModelMesh
                {
                    Name = "body",
                    Primitives = [primitive],
                    TargetNames = ["fat"],
                },
            ],
            Skins =
            [
                new ModelSkin
                {
                    Joints = [1, 2, 3],
                    InverseBindMatrices =
                    [
                        Matrix4x4.Identity,
                        Matrix4x4.CreateTranslation(0, -0.6f, 0),
                        Matrix4x4.CreateTranslation(0, -1.2f, 0),
                    ],
                    Skeleton = 1,
                },
            ],
            Materials = [new ModelMaterial { Name = "skin" }],
        };
    }

    private static Model Garment(float radius = 0.17f, float y0 = 0.5f, float y1 = 1.3f)
    {
        var rest = new NodeTransform(new Vector3(0, 1, 0), Quaternion.Identity, Vector3.One);
        return new Model
        {
            Nodes =
            [
                new ModelNode
                {
                    Name = "Shirt",
                    Mesh = 0,
                    Rest = rest,
                    LocalTransform = rest.ToMatrix(),
                },
            ],
            Meshes = [new ModelMesh { Name = "shirt", Primitives = [Tube(radius, y0 - 1, y1 - 1, 16, false)] }],
            Materials = [new ModelMaterial { Name = "cloth" }],
        };
    }

    private static Matrix4x4[] Pose(Model model, ModelAnimation? clip = null, float time = 0, Action<Matrix4x4[]>? change = null)
    {
        var local = new Matrix4x4[model.Nodes.Count];
        var world = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, clip, time, local);
        change?.Invoke(local);
        ModelPose.World(model, local, world);
        return world;
    }

    private static int NodeNamed(Model model, string name) =>
        Enumerable.Range(0, model.Nodes.Count).First(i => model.Nodes[i].Name == name);

    private static float WorstWeightSum(Model model) =>
        model
            .Meshes.SelectMany(mesh => mesh.Primitives)
            .SelectMany(primitive => primitive.Influences.ToArray())
            .Select(at => MathF.Abs(at.Weights.X + at.Weights.Y + at.Weights.Z + at.Weights.W - 1))
            .DefaultIfEmpty(0)
            .Max();

    private static float MaxDistance(ReadOnlySpan<Vector3> a, ReadOnlySpan<Vector3> b)
    {
        Assert.Equal(a.Length, b.Length);
        float worst = 0;
        for (int i = 0; i < a.Length; i++)
            worst = MathF.Max(worst, Vector3.Distance(a[i], b[i]));
        return worst;
    }

    [Fact]
    public void The_surface_index_finds_the_closest_point_and_the_first_ray_hit()
    {
        MeshSurfaceIndex index = ModelGeometry.Surface(Body()).Index;

        SurfaceHit closest = Assert.NotNull(index.Closest(new Vector3(0.4f, 0.9f, 0)));
        SurfaceHit hit = Assert.NotNull(index.Raycast(new Vector3(1, 0.9f, 0), -Vector3.UnitX, 10));

        Assert.Equal(0.25f, closest.Distance, 3);
        Assert.Equal(1, closest.Barycentric.X + closest.Barycentric.Y + closest.Barycentric.Z, 5);
        Assert.Equal(0.85f, hit.Distance, 3);
        Assert.True(hit.Normal.X > 0.9f);
        Assert.Null(index.Closest(new Vector3(0.4f, 0.9f, 0), 0.1f));
        Assert.Null(index.Raycast(new Vector3(1, 5, 0), -Vector3.UnitX));
        Assert.Null(index.Closest(new Vector3(float.NaN, 0, 0)));
    }

    [Fact]
    public void The_surface_index_leaves_out_degenerate_and_out_of_range_triangles()
    {
        Vector3[] positions = [Vector3.Zero, Vector3.Zero, Vector3.UnitX, Vector3.UnitY];
        uint[] indices = [0, 1, 2, 0, 2, 9, 0, 2, 3, 1];

        MeshSurfaceIndex index = MeshSurfaceIndex.Build(positions, indices);

        Assert.Equal(1, index.TriangleCount);
        Assert.Equal(2, Assert.NotNull(index.Closest(new Vector3(0.2f, 0.2f, 1))).Triangle);
        Assert.Null(MeshSurfaceIndex.Build([]).Closest(Vector3.Zero));
    }

    [Fact]
    public void The_closest_points_of_many_queries_match_single_queries()
    {
        MeshSurfaceIndex index = ModelGeometry.Surface(Body()).Index;
        var random = new Random(7);
        Vector3[] points =
        [
            .. Enumerable
                .Range(0, 5000)
                .Select(_ => new Vector3(random.NextSingle() - 0.5f, random.NextSingle() * 2, random.NextSingle() - 0.5f)),
        ];

        SurfaceHit?[] hits = index.ClosestMany(points);

        for (int i = 0; i < points.Length; i += 97)
            Assert.Equal(index.Closest(points[i]), hits[i]);
    }

    [Fact]
    public void Bounds_and_world_positions_use_the_node_transform()
    {
        ModelBounds bounds = ModelGeometry.Bounds(Garment());

        Assert.Equal(0.5f, bounds.Min.Y, 5);
        Assert.Equal(1.3f, bounds.Max.Y, 5);
        Assert.True(ModelGeometry.Bounds(new Model()).IsEmpty);
    }

    [Fact]
    public void A_fit_puts_the_bounds_on_the_target()
    {
        var target = new ModelBounds(new Vector3(-1, 0, -1), new Vector3(1, 4, 1));

        ModelBounds uniform = ModelGeometry.Bounds(ModelGeometry.FitTo(Garment(), target, uniform: true));
        ModelBounds stretched = ModelGeometry.Bounds(ModelGeometry.FitTo(Garment(), target, uniform: false));

        Assert.Equal(4, uniform.Size.Y, 3);
        Assert.Equal(1.7f, uniform.Size.X, 3);
        Assert.True(Vector3.Distance(uniform.Center, target.Center) < 1e-4f);
        Assert.True(Vector3.Distance(stretched.Min, target.Min) < 1e-3f);
        Assert.True(Vector3.Distance(stretched.Max, target.Max) < 1e-3f);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void A_transform_moves_an_animated_skinned_model_as_a_whole(int kind)
    {
        Matrix4x4 transform = kind switch
        {
            0 => Matrix4x4.CreateScale(2.5f)
                * Matrix4x4.CreateFromYawPitchRoll(0.7f, 0.3f, -0.2f)
                * Matrix4x4.CreateTranslation(1, 2, 3),
            1 => Matrix4x4.CreateScale(0.01f) * Matrix4x4.CreateTranslation(1, 2, 3),
            _ => Matrix4x4.CreateScale(1, 2, 3) * Matrix4x4.CreateTranslation(1, 0, 0),
        };
        Model model = AnimationOps.WithAnimations(Body(), [BendClip()]);

        Model moved = ModelGeometry.Transform(model, transform);

        ReadOnlySpan<Vector3> before = new ModelPicker(model, Pose(model, model.Animations[0], 0.7f))
            .Primitives[0]
            .Positions
            .Span;
        ReadOnlySpan<Vector3> after = new ModelPicker(moved, Pose(moved, moved.Animations[0], 0.7f)).Primitives[0].Positions.Span;
        Vector3[] expected = new Vector3[before.Length];
        for (int i = 0; i < expected.Length; i++)
            expected[i] = Vector3.Transform(before[i], transform);
        Assert.True(MaxDistance(expected, after) < 1e-4f);
        // Only a transform that cannot be baked adds a node.
        Assert.Equal(kind == 2 ? model.Nodes.Count + 1 : model.Nodes.Count, moved.Nodes.Count);
    }

    [Fact]
    public void A_mirror_keeps_the_triangles_facing_outwards()
    {
        Model mirrored = ModelGeometry.Transform(Garment(), Matrix4x4.CreateScale(-1, 1, 1));

        SurfaceHit hit = Assert.NotNull(ModelGeometry.Surface(mirrored).Index.Raycast(new Vector3(1, 0.9f, 0), -Vector3.UnitX));

        Assert.True(hit.Normal.X > 0.9f);
    }

    [Fact]
    public void Welding_joins_unindexed_triangles_and_normals_are_recomputed()
    {
        MeshPrimitive tube = Garment().Meshes[0].Primitives[0];
        uint[] indices = tube.Indices.ToArray();
        Vector3[] soup = [.. indices.Select(index => tube.Positions.Span[(int)index])];
        var model = new Model
        {
            Nodes = [new ModelNode { Mesh = 0 }],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = soup,
                            Indices = Enumerable.Range(0, soup.Length).Select(i => (uint)i).ToArray(),
                        },
                    ],
                },
            ],
        };

        Model welded = ModelGeometry.RecomputeNormals(ModelGeometry.Weld(model, 1e-5f));
        Model faceted = ModelGeometry.RecomputeNormals(model, 1);

        MeshPrimitive result = welded.Meshes[0].Primitives[0];
        Assert.Equal(17 * Segments, result.Positions.Length);
        Assert.Equal(indices.Length, result.Indices.Length);
        for (int v = 0; v < result.Positions.Length; v++)
        {
            Vector3 outward = Vector3.Normalize(result.Positions.Span[v] with { Y = 0 });
            Assert.True(Vector3.Dot(outward, result.Normals.Span[v]) > 0.95f);
        }

        Vector3 face = Vector3.Normalize(Vector3.Cross(soup[1] - soup[0], soup[2] - soup[0]));
        Assert.True(Vector3.Distance(face, faceted.Meshes[0].Primitives[0].Normals.Span[0]) < 1e-4f);
    }

    [Fact]
    public void Tangents_are_unit_vectors_at_right_angles_to_the_normals()
    {
        MeshPrimitive primitive = ModelGeometry.ComputeTangents(Garment()).Meshes[0].Primitives[0];

        Assert.Equal(primitive.Positions.Length, primitive.Tangents.Length);
        for (int v = 0; v < primitive.Tangents.Length; v++)
        {
            Vector4 tangent = primitive.Tangents.Span[v];
            Assert.Equal(1, tangent.AsVector3().Length(), 4);
            Assert.Equal(1, MathF.Abs(tangent.W));
            Assert.True(MathF.Abs(Vector3.Dot(tangent.AsVector3(), primitive.Normals.Span[v])) < 1e-4f);
        }
    }

    [Fact]
    public void Removing_triangles_drops_the_vertices_left_unused_with_their_influences_and_deltas()
    {
        Model body = Body();
        MeshPrimitive before = body.Meshes[0].Primitives[0];

        MeshPrimitive after = ModelGeometry.RemoveTriangles(body, 0, 0, triangle => triangle < Segments * 2).Meshes[0].Primitives[
            0
        ];

        Assert.Equal(before.Indices.Length - (Segments * 6), after.Indices.Length);
        Assert.Equal(before.Positions.Length - (Segments + 1), after.Positions.Length);
        Assert.Equal(after.Positions.Length, after.Influences.Length);
        Assert.Equal(after.Positions.Length, after.Targets[0].PositionDeltas.Length);
        Assert.Same(body, ModelGeometry.RemoveTriangles(body, 0, 0, _ => false));
        Assert.Throws<ArgumentOutOfRangeException>(() => ModelGeometry.RemoveTriangles(body, 1, 0, _ => true));
    }

    [Fact]
    public void Picking_follows_the_morph_and_the_pose()
    {
        Model body = Body();
        var camera = new ModelCamera { Position = new Vector3(0, 0.9f, 3), Target = new Vector3(0, 0.9f, 0) };
        Ray ray = ModelPicking.RayThrough(camera, 400, 300, 800, 600);
        var morphs = new ModelMorphState(body);
        morphs.Set(body, "fat", 1);
        int spine = NodeNamed(body, "Spine");
        Matrix4x4[] moved = Pose(body, null, 0, local => local[spine] *= Matrix4x4.CreateTranslation(0.5f, 0, 0));
        var high = new Ray(new Vector3(0.5f, 1.7f, 3), -Vector3.UnitZ);

        PickHit rest = Assert.NotNull(ModelPicking.Pick(body, Pose(body), ray));
        PickHit morphed = Assert.NotNull(ModelPicking.Pick(body, Pose(body), ray, morphs));

        Assert.True(Vector3.Distance(ray.Direction, -Vector3.UnitZ) < 1e-5f);
        Assert.Equal(2.85f, rest.Distance, 3);
        Assert.Equal(4, rest.Node);
        Assert.Equal(0.5f, rest.TexCoord0.Y, 1);
        Assert.Equal(2.775f, morphed.Distance, 2);
        Assert.Null(ModelPicking.Pick(body, Pose(body), high));
        Assert.NotNull(ModelPicking.Pick(body, moved, high));
    }

    [Fact]
    public void A_ray_through_the_view_matches_the_cameras_projection()
    {
        var camera = new ModelCamera { Position = new Vector3(1, 2, 3), Target = new Vector3(0, 0.9f, 0) };
        Matrix4x4.Invert(camera.View * camera.Projection(800f / 600f), out Matrix4x4 inverse);
        Vector4 point = Vector4.Transform(new Vector4(-0.5f, 0.5f, 0.5f, 1), inverse);

        Ray ray = ModelPicking.RayThrough(camera, 200, 150, 800, 600);

        Assert.True(Vector3.Distance(Vector3.Normalize((point.AsVector3() / point.W) - camera.Position), ray.Direction) < 1e-4f);
    }

    [Fact]
    public void A_joint_is_picked_by_its_bone()
    {
        Model body = Body();

        int picked = ModelPicking.PickJoint(body, Pose(body), new Ray(new Vector3(0.02f, 0.75f, 3), -Vector3.UnitZ), 0.05f);
        int missed = ModelPicking.PickJoint(body, Pose(body), new Ray(new Vector3(2, 0.75f, 3), -Vector3.UnitZ), 0.05f);

        Assert.Equal(NodeNamed(body, "Spine"), picked);
        Assert.Equal(-1, missed);
    }

    [Fact]
    public void A_skin_transfer_binds_the_garment_where_it_is_and_makes_it_follow_the_body()
    {
        Model body = Body();
        Model garment = Garment();

        Model bound = SkinTransfer.Transfer(garment, body, new SkinTransferOptions { SmoothIterations = 1 });

        Assert.Equal(5, bound.Nodes.Count);
        Assert.Equal(0, Assert.Single(bound.Nodes, node => node.Mesh is not null).Skin);
        Assert.Equal(["Hips", "Spine", "Head"], Assert.Single(bound.Skins).Joints.Select(joint => bound.Nodes[joint].Name));
        Assert.True(WorstWeightSum(bound) < 1e-5f);
        Assert.True(MaxDistance(ModelGeometry.WorldPositions(garment, 0)[0], ModelGeometry.WorldPositions(bound, 0)[0]) < 1e-5f);

        int bodySpine = NodeNamed(body, "Spine");
        int boundSpine = NodeNamed(bound, "Spine");
        Matrix4x4 bend = Matrix4x4.CreateRotationZ(0.6f);
        var posedBody = new ModelPicker(body, Pose(body, null, 0, local => local[bodySpine] = bend * local[bodySpine]));
        var posedGarment = new ModelPicker(bound, Pose(bound, null, 0, local => local[boundSpine] = bend * local[boundSpine]));
        foreach (Vector3 vertex in posedGarment.Primitives[0].Positions.Span)
            Assert.InRange(Assert.NotNull(posedBody.Surface.Closest(vertex)).Distance, 0.01f, 0.03f);
    }

    [Fact]
    public void A_skin_transfer_keeps_the_garment_in_place_when_the_rest_pose_is_not_the_bind_pose()
    {
        Model body = BoneOps.ScaleBone(Body(), 2, new Vector3(1.3f, 1, 1.3f), compensateChildren: true);
        Model garment = Garment();

        Model bound = SkinTransfer.Transfer(garment, body);

        Assert.True(MaxDistance(ModelGeometry.WorldPositions(garment, 0)[0], ModelGeometry.WorldPositions(bound, 0)[0]) < 1e-4f);
    }

    [Fact]
    public void A_skin_transfer_handles_a_rigid_joint_a_second_transfer_and_bad_sources()
    {
        Model body = Body();
        Model garment = Garment();

        Model rigid = SkinTransfer.Transfer(garment, body, new SkinTransferOptions { RigidJointName = "Head" });
        Model once = SkinTransfer.Transfer(garment, body);
        Model twice = SkinTransfer.Transfer(once, body);
        Model far = SkinTransfer.Transfer(garment, body, new SkinTransferOptions { MaxDistance = 0.001f });

        Assert.All(
            rigid.Meshes[0].Primitives[0].Influences.ToArray(),
            at => Assert.Equal(new JointInfluences(2, 0, 0, 0, new Vector4(1, 0, 0, 0)), at)
        );
        Assert.Equal(once.Nodes.Count, twice.Nodes.Count);
        Assert.Single(twice.Skins);
        Assert.True(WorstWeightSum(far) < 1e-5f);
        Assert.Throws<ArgumentException>(() => SkinTransfer.Transfer(garment, garment));
        Assert.Throws<ArgumentException>(() =>
            SkinTransfer.Transfer(garment, body, new SkinTransferOptions { RigidJointName = "Tail" })
        );
    }

    [Fact]
    public void A_morph_transfer_gives_the_garment_the_bodys_target()
    {
        Model body = Body();
        Model garment = Garment();

        Model morphed = MorphTransfer.Transfer(garment, body, new MorphTransferOptions { FalloffDistance = 0.1f });

        ModelMesh mesh = morphed.Meshes[0];
        Assert.Equal(["fat"], mesh.TargetNames);
        MorphTarget target = Assert.Single(mesh.Primitives[0].Targets);
        Assert.Equal(mesh.Primitives[0].Positions.Length, target.NormalDeltas.Length);
        Vector3[] world = ModelGeometry.WorldPositions(garment, 0)[0];
        for (int v = 0; v < world.Length; v++)
        {
            float y = world[v].Y;
            if (MathF.Abs(y - 0.6f) < 0.06f || MathF.Abs(y - 1.2f) < 0.06f)
                continue;
            Vector3 expected = y > 0.6f && y < 1.2f ? Vector3.Normalize(world[v] with { Y = 0 }) * 0.075f : Vector3.Zero;
            Assert.True(Vector3.Distance(expected, target.PositionDeltas.Span[v]) < 3e-3f);
        }
    }

    [Fact]
    public void A_morph_transfer_skips_a_target_that_moves_nothing_unless_asked_to_keep_it()
    {
        Model body = Body();
        Model above = Garment(0.17f, 1.4f, 1.7f);

        Assert.Same(above, MorphTransfer.Transfer(above, body));
        Assert.Equal(1, MorphTransfer.Transfer(above, body, new MorphTransferOptions { KeepEmpty = true }).Meshes[0].TargetCount);
        Assert.Same(above, MorphTransfer.Transfer(above, body, new MorphTransferOptions { Only = ["thin"], KeepEmpty = true }));
        Assert.Equal(
            0,
            MorphTransfer.Transfer(Garment(0.4f), body, new MorphTransferOptions { FalloffDistance = 0.1f }).Meshes[0].TargetCount
        );
    }

    [Fact]
    public void The_body_mask_removes_only_triangles_under_the_garment()
    {
        Model body = Body();

        Model masked = BodyMask.HideCovered(body, Garment(), new BodyMaskOptions { Margin = 0.005f }, out int removed);

        MeshPrimitive primitive = masked.Meshes[0].Primitives[0];
        Assert.True(removed > 0);
        Assert.Equal(body.Meshes[0].Primitives[0].Indices.Length - (removed * 3), primitive.Indices.Length);
        Assert.Equal(primitive.Positions.Length, primitive.Influences.Length);
        Assert.Equal(primitive.Positions.Length, primitive.Targets[0].PositionDeltas.Length);
        (int covered, int outside) = CountByHeight(primitive);
        Assert.Equal(0, covered);
        Assert.Equal(CountByHeight(body.Meshes[0].Primitives[0]).Outside, outside);
    }

    [Fact]
    public void The_body_mask_keeps_a_body_that_is_not_under_the_part()
    {
        Model body = Body();

        Assert.Same(body, BodyMask.HideCovered(body, Garment(0.4f), null, out int loose));
        Assert.Same(body, BodyMask.HideCovered(body, Garment(0.13f), null, out int inside));
        Assert.Same(body, BodyMask.HideCovered(body, new Model(), null, out int nothing));
        Assert.Equal(0, loose + inside + nothing);
    }

    // The triangles wholly inside the garment's height, less a ring at each rim, and those wholly outside it.
    private static (int Covered, int Outside) CountByHeight(MeshPrimitive primitive)
    {
        ReadOnlySpan<Vector3> positions = primitive.Positions.Span;
        ReadOnlySpan<uint> indices = primitive.Indices.Span;
        int covered = 0;
        int outside = 0;
        for (int t = 0; t < indices.Length; t += 3)
        {
            float a = positions[(int)indices[t]].Y;
            float b = positions[(int)indices[t + 1]].Y;
            float c = positions[(int)indices[t + 2]].Y;
            float low = MathF.Min(a, MathF.Min(b, c));
            float high = MathF.Max(a, MathF.Max(b, c));
            if (low > 0.56f && high < 1.24f)
                covered++;
            if (high < 0.5f || low > 1.3f)
                outside++;
        }

        return (covered, outside);
    }

    [Fact]
    public void Attaching_a_bound_part_reuses_the_bodys_skeleton_and_skin()
    {
        Model body = Body();
        Model part = MorphTransfer.Transfer(SkinTransfer.Transfer(Garment(), body), body);

        Model merged = ModelMerge.Attach(body, part);

        Assert.Equal(body.Nodes.Count + 1, merged.Nodes.Count);
        Assert.Single(merged.Skins);
        Assert.Equal(2, merged.Meshes.Count);
        Assert.Equal(2, merged.Materials.Count);
        ModelNode shirt = merged.Nodes[NodeNamed(merged, "Shirt")];
        Assert.Equal(0, shirt.Skin);
        Assert.Equal(1, shirt.Mesh);
        Assert.Equal(1, merged.Meshes[1].Primitives[0].Material);
        Assert.Equal(["fat"], merged.Meshes[1].TargetNames);
        Assert.Equal(2, new ModelPicker(merged, Pose(merged)).Primitives.Count);
    }

    [Fact]
    public void Attaching_without_matching_keeps_the_parts_skeleton()
    {
        Model body = Body();
        Model part = SkinTransfer.Transfer(Garment(), body);

        Model merged = ModelMerge.Attach(body, part, new AttachOptions { MatchJointsByName = false });

        Assert.Equal(body.Nodes.Count + part.Nodes.Count, merged.Nodes.Count);
        Assert.Equal(2, merged.Skins.Count);
        Assert.All(merged.Skins[1].Joints, joint => Assert.True(joint >= body.Nodes.Count));
    }

    [Fact]
    public void A_part_is_extracted_and_removed_with_what_only_it_uses()
    {
        Model body = Body();
        Model merged = ModelMerge.Attach(body, SkinTransfer.Transfer(Garment(), body));
        int shirt = NodeNamed(merged, "Shirt");

        Model extracted = ModelMerge.Extract(merged, [shirt]);
        Model removed = ModelMerge.RemoveMeshNodes(merged, node => node.Name == "Shirt");

        Assert.Equal("shirt", Assert.Single(extracted.Meshes).Name);
        Assert.Equal("cloth", Assert.Single(extracted.Materials).Name);
        Assert.Equal(0, extracted.Meshes[0].Primitives[0].Material);
        Assert.Single(extracted.Skins);
        Assert.Equal(5, extracted.Nodes.Count);
        Assert.Equal(body.Nodes.Count, removed.Nodes.Count);
        Assert.Equal("body", Assert.Single(removed.Meshes).Name);
        Assert.Single(removed.Materials);
        Assert.Throws<ArgumentException>(() => ModelMerge.Extract(merged, [1]));
    }

    [Fact]
    public void A_built_target_is_added_replaced_baked_and_recovered_from_the_difference()
    {
        Model body = Body();
        Deformer[] deformers =
        [
            new Deformer
            {
                Kind = DeformerKind.Inflate,
                Center = new Vector3(0, 0.9f, 0.15f),
                Radius = 0.3f,
                Amount = new Vector3(0.05f, 0, 0),
            },
            new Deformer
            {
                Kind = DeformerKind.Radial,
                Center = new Vector3(0, 1.5f, 0),
                Radius = 0.4f,
                Amount = new Vector3(1.5f, 0, 0),
            },
        ];

        Model built = MorphBuilder.Add(body, "belly", deformers);
        Model again = MorphBuilder.Add(
            built,
            "belly",
            [
                new Deformer
                {
                    Kind = DeformerKind.Move,
                    Center = new Vector3(0, 1, 0),
                    Amount = Vector3.UnitY,
                },
            ]
        );
        Model baked = MorphBuilder.Bake(built, new Dictionary<string, float> { ["belly"] = 1 });
        Model recovered = MorphBuilder.FromDifference(MorphBuilder.Remove(built, ["belly"]), baked, "again");

        Assert.Equal(["fat", "belly"], built.Meshes[0].TargetNames);
        Vector3[] deltas = built.Meshes[0].Primitives[0].Targets[1].PositionDeltas.ToArray();
        Assert.InRange(deltas.Max(delta => delta.Length()), 0.04f, 0.08f);
        Assert.Equal(deltas.Length, built.Meshes[0].Primitives[0].Targets[1].NormalDeltas.Length);
        Assert.Equal(2, again.Meshes[0].TargetCount);
        Assert.Equal(["fat"], baked.Meshes[0].TargetNames);
        Assert.Single(baked.Meshes[0].Primitives[0].Targets);
        Assert.Equal(["fat", "again"], recovered.Meshes[0].TargetNames);
        Assert.True(MaxDistance(deltas, recovered.Meshes[0].Primitives[0].Targets[1].PositionDeltas.Span) < 1e-6f);
        Assert.Throws<ArgumentException>(() => MorphBuilder.FromDifference(body, Garment(), "x"));
    }

    [Fact]
    public void A_mirrored_deformer_acts_on_both_sides()
    {
        Model built = MorphBuilder.Add(
            Body(),
            "hips",
            [
                new Deformer
                {
                    Kind = DeformerKind.Move,
                    Center = new Vector3(0.15f, 1, 0),
                    Radius = 0.2f,
                    Amount = new Vector3(0.1f, 0, 0),
                    Mirror = true,
                },
            ]
        );

        MeshPrimitive primitive = built.Meshes[0].Primitives[0];
        ReadOnlySpan<Vector3> deltas = primitive.Targets[1].PositionDeltas.Span;
        ReadOnlySpan<Vector3> positions = primitive.Positions.Span;
        float left = 0;
        float right = 0;
        for (int v = 0; v < deltas.Length; v++)
        {
            // The seam's second copy of each vertex is on the right only.
            if (v % (Segments + 1) == Segments)
                continue;
            if (positions[v].X > 0)
                right += deltas[v].X;
            else
                left += deltas[v].X;
        }

        Assert.True(right > 0.1f);
        Assert.Equal(-right, left, 3);
    }

    [Fact]
    public void The_weight_brush_keeps_weights_summing_to_one()
    {
        Model body = Body();
        int head = NodeNamed(body, "Head");
        var centre = new Vector3(0.15f, 0.3f, 0);
        int at = Array.FindIndex(
            body.Meshes[0].Primitives[0].Positions.ToArray(),
            position => Vector3.Distance(position, centre) < 1e-3f
        );

        Model added = SkinOps.Paint(body, 0, 0, head, centre, 0.2f, 1, SkinBrushMode.Add);
        Model half = SkinOps.Paint(body, 0, 0, head, centre, 0.2f, 0.5f, SkinBrushMode.Add);
        Model subtracted = SkinOps.Paint(half, 0, 0, head, centre, 0.2f, 1, SkinBrushMode.Subtract);
        Model replaced = SkinOps.Paint(body, 0, 0, head, centre, 0.2f, 0.25f, SkinBrushMode.Replace);
        Model smoothed = SkinOps.Paint(added, 0, 0, head, centre, 0.3f, 1, SkinBrushMode.Smooth);

        JointInfluences painted = added.Meshes[0].Primitives[0].Influences.Span[at];
        Assert.Equal(2, painted.Joint0);
        Assert.Equal(1, painted.Weights.X, 3);
        Assert.Equal(0.5f, WeightOf(half.Meshes[0].Primitives[0].Influences.Span[at], 2), 3);
        Assert.Equal(0, WeightOf(subtracted.Meshes[0].Primitives[0].Influences.Span[at], 2), 3);
        Assert.Equal(0.25f, WeightOf(replaced.Meshes[0].Primitives[0].Influences.Span[at], 2), 3);
        Assert.True(WeightOf(smoothed.Meshes[0].Primitives[0].Influences.Span[at], 2) < 1);
        Assert.All(new[] { added, half, subtracted, replaced, smoothed }, model => Assert.True(WorstWeightSum(model) < 1e-5f));
        Assert.Same(body, SkinOps.Paint(body, 0, 0, head, new Vector3(9, 9, 9), 0.2f, 1, SkinBrushMode.Add));
        Assert.Throws<ArgumentException>(() => SkinOps.Paint(body, 0, 0, 0, centre, 0.2f, 1, SkinBrushMode.Add));
        Assert.Throws<ArgumentException>(() => SkinOps.Paint(Garment(), 0, 0, 0, centre, 0.2f, 1, SkinBrushMode.Add));
    }

    private static float WeightOf(JointInfluences at, int joint) =>
        (at.Joint0 == joint ? at.Weights.X : 0)
        + (at.Joint1 == joint ? at.Weights.Y : 0)
        + (at.Joint2 == joint ? at.Weights.Z : 0)
        + (at.Joint3 == joint ? at.Weights.W : 0);

    [Fact]
    public void Weights_are_normalised_limited_and_smoothed()
    {
        Model body = Body();
        MeshPrimitive primitive = body.Meshes[0].Primitives[0];
        JointInfluences[] broken = primitive.Influences.ToArray();
        broken[0] = new JointInfluences(1, 1, 2, 0, new Vector4(2, 2, -1, float.NaN));
        broken[1] = new JointInfluences(2, 0, 0, 0, Vector4.Zero);
        var model = new Model
        {
            Nodes = body.Nodes,
            Skins = body.Skins,
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = primitive.Positions,
                            Indices = primitive.Indices,
                            Influences = broken,
                        },
                    ],
                },
            ],
        };

        Model normalised = SkinOps.Normalize(model);
        Model limited = SkinOps.LimitInfluences(body, 1);
        Model smoothed = SkinOps.Smooth(body, 0, 3);

        ReadOnlySpan<JointInfluences> fixedUp = normalised.Meshes[0].Primitives[0].Influences.Span;
        Assert.Equal(new JointInfluences(1, 0, 0, 0, new Vector4(1, 0, 0, 0)), fixedUp[0]);
        Assert.Equal(new JointInfluences(2, 0, 0, 0, new Vector4(1, 0, 0, 0)), fixedUp[1]);
        Assert.All(limited.Meshes[0].Primitives[0].Influences.ToArray(), at => Assert.Equal(new Vector4(1, 0, 0, 0), at.Weights));
        Assert.True(WorstWeightSum(smoothed) < 1e-5f);
        Assert.Throws<ArgumentOutOfRangeException>(() => SkinOps.LimitInfluences(body, 5));
    }

    [Fact]
    public void Scaling_a_bone_at_rest_reshapes_the_skin_and_leaves_the_bind_matrices()
    {
        Model body = Body();

        Model scaled = BoneOps.ScaleBone(body, NodeNamed(body, "Spine"), new Vector3(2, 1, 2), compensateChildren: true);

        Vector3[] world = ModelGeometry.WorldPositions(scaled, 4)[0];
        Vector3 middle = world.First(position => MathF.Abs(position.Y - 0.6f) < 1e-3f);
        Vector3 top = world.First(position => MathF.Abs(position.Y - 1.8f) < 1e-3f);
        Assert.Equal(0.3f, (middle with { Y = 0 }).Length(), 4);
        Assert.Equal(0.15f, (top with { Y = 0 }).Length(), 4);
        Assert.Same(body.Skins[0].InverseBindMatrices, scaled.Skins[0].InverseBindMatrices);
        Assert.Equal(new Vector3(2, 1, 2), scaled.Nodes[2].Rest!.Value.Scale);
        Assert.Equal(scaled.Nodes[2].Rest!.Value.ToMatrix(), scaled.Nodes[2].LocalTransform);
        Assert.Throws<ArgumentOutOfRangeException>(() => BoneOps.ScaleBone(body, 2, new Vector3(0, 1, 1), false));
    }

    private static ModelAnimation BendClip() =>
        new()
        {
            Name = "bend",
            Channels =
            [
                new AnimationChannel
                {
                    Node = 2,
                    Path = AnimationPath.Rotation,
                    Times = new float[] { 0, 1, 2 },
                    Values = new float[] { 0, 0, 0, 1, 0, 0, 0.38268343f, 0.92387953f, 0.38268343f, 0, 0, 0.92387953f },
                },
                new AnimationChannel
                {
                    Node = 1,
                    Path = AnimationPath.Translation,
                    Times = new float[] { 0, 2 },
                    Values = new float[] { 0, 0, 0, 0.2f, 0.1f, 0 },
                },
            ],
        };

    [Fact]
    public void A_retargeted_clip_moves_a_taller_rig_with_other_bone_axes_the_same_way()
    {
        Model body = Body();
        ModelAnimation clip = BendClip();
        // The target: twice the size, bones under a prefix, and the spine's own axes turned, with the head turned back.
        Model tall = ModelGeometry.Transform(body, Matrix4x4.CreateScale(2));
        Quaternion roll = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(0.3f, 1, 0.2f)), 1.1f);
        ModelNode[] nodes = [.. tall.Nodes];
        nodes[1] = Renamed(nodes[1], "rig:Hips", nodes[1].Rest!.Value);
        nodes[2] = Renamed(nodes[2], "rig:Spine", nodes[2].Rest!.Value with { Rotation = roll });
        nodes[3] = Renamed(
            nodes[3],
            "rig:Head",
            new NodeTransform(
                Vector3.Transform(nodes[3].Rest!.Value.Translation, Quaternion.Inverse(roll)),
                Quaternion.Inverse(roll),
                Vector3.One
            )
        );
        var unbound = new Model
        {
            Nodes = nodes,
            Meshes = tall.Meshes,
            Skins = tall.Skins,
        };
        Matrix4x4[] rest = Pose(unbound);
        var target = new Model
        {
            Nodes = nodes,
            Meshes = tall.Meshes,
            Skins =
            [
                new ModelSkin
                {
                    Joints = tall.Skins[0].Joints,
                    InverseBindMatrices =
                    [
                        .. tall.Skins[0]
                            .Joints.Select(joint => Matrix4x4.Invert(rest[joint], out Matrix4x4 inverse) ? inverse : default),
                    ],
                },
            ],
        };

        ModelAnimation retargeted = AnimationOps.Retarget(clip, body, target, new RetargetOptions { StripPrefixes = ["rig:"] });
        ModelAnimation same = AnimationOps.Retarget(clip, body, body);

        Assert.Equal(2, retargeted.Channels.Count);
        foreach (float time in new[] { 0f, 0.5f, 1f, 1.6f, 2f })
        {
            Vector3[] expected =
            [
                .. new ModelPicker(body, Pose(body, clip, time))
                    .Primitives[0]
                    .Positions.ToArray()
                    .Select(position => position * 2),
            ];
            Assert.True(
                MaxDistance(expected, new ModelPicker(target, Pose(target, retargeted, time)).Primitives[0].Positions.Span)
                    < 1e-3f
            );
        }

        for (int i = 0; i < 12; i++)
            Assert.Equal(clip.Channels[0].Values.Span[i], same.Channels[0].Values.Span[i], 5);
    }

    private static ModelNode Renamed(ModelNode node, string name, NodeTransform rest) =>
        new()
        {
            Name = name,
            Parent = node.Parent,
            Children = node.Children,
            Mesh = node.Mesh,
            Skin = node.Skin,
            Rest = rest,
            LocalTransform = rest.ToMatrix(),
        };

    [Fact]
    public void A_trimmed_and_a_resampled_clip_play_as_the_original_does()
    {
        Model body = Body();
        ModelAnimation clip = BendClip();

        ModelAnimation trimmed = AnimationOps.Trim(clip, 0.5f, 1.5f);
        ModelAnimation resampled = AnimationOps.Resample(clip, 30);
        ModelAnimation looped = AnimationOps.Resample(clip, 10, loop: true);

        Assert.Equal(1, trimmed.Duration, 5);
        Assert.Equal(2, resampled.Duration);
        Assert.Equal(61, resampled.Channels[0].Times.Length);
        for (float time = 0; time <= 1; time += 0.125f)
            Assert.True(PoseDifference(body, clip, time + 0.5f, trimmed, time) < 1e-5f);
        for (float time = 0; time <= 2; time += 0.1f)
            Assert.True(PoseDifference(body, clip, time, resampled, time) < 1e-3f);
        ReadOnlySpan<float> values = looped.Channels[0].Values.Span;
        Assert.True(values[..4].SequenceEqual(values[^4..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => AnimationOps.Trim(clip, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => AnimationOps.Resample(clip, 0));
    }

    [Fact]
    public void A_trimmed_cubic_channel_keeps_its_curve()
    {
        Model body = Body();
        var clip = new ModelAnimation
        {
            Channels =
            [
                new AnimationChannel
                {
                    Node = 1,
                    Path = AnimationPath.Translation,
                    Interpolation = AnimationInterpolation.CubicSpline,
                    Times = new float[] { 0, 1, 2 },
                    Values = new float[] { 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 2, 0, 1, 1, 0, 0, -1, 0, 0, 0, 0, 2, 0, 0, 0, 0, 0 },
                },
            ],
        };

        ModelAnimation trimmed = AnimationOps.Trim(clip, 0.3f, 1.7f);

        for (float time = 0; time <= 1.4f; time += 0.05f)
            Assert.True(PoseDifference(body, clip, time + 0.3f, trimmed, time) < 1e-5f);
    }

    [Fact]
    public void Clips_are_joined_renamed_and_put_on_a_model()
    {
        Model body = Body();
        ModelAnimation clip = BendClip();

        ModelAnimation joined = AnimationOps.Concat(clip, AnimationOps.Rename(AnimationOps.Trim(clip, 0.5f, 1.5f), "b"), "both");
        Model animated = AnimationOps.WithAnimations(body, [clip, joined]);

        Assert.Equal("both", joined.Name);
        Assert.Equal(3, joined.Duration, 5);
        Assert.Equal(2, joined.Channels.Count);
        float[] times = joined.Channels[0].Times.ToArray();
        Assert.All(Enumerable.Range(1, times.Length - 1), i => Assert.True(times[i] > times[i - 1]));
        Assert.Equal(2, animated.Animations.Count);
        Assert.Equal(3, AnimationOps.WithAnimations(animated, [clip], append: true).Animations.Count);
        var stray = new ModelAnimation
        {
            Channels =
            [
                new AnimationChannel
                {
                    Node = 99,
                    Times = new float[] { 0 },
                    Values = new float[3],
                },
            ],
        };
        Assert.Throws<ArgumentException>(() => AnimationOps.WithAnimations(body, [stray]));
    }

    private static float PoseDifference(Model model, ModelAnimation a, float timeA, ModelAnimation b, float timeB)
    {
        var first = new Matrix4x4[model.Nodes.Count];
        var second = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, a, timeA, first);
        ModelPose.Sample(model, b, timeB, second);
        float worst = 0;
        for (int node = 0; node < first.Length; node++)
        for (int row = 0; row < 4; row++)
        for (int column = 0; column < 4; column++)
            worst = MathF.Max(worst, MathF.Abs(first[node][row, column] - second[node][row, column]));
        return worst;
    }

    [Fact]
    public void Simplifying_keeps_the_outline_the_seam_and_every_attribute()
    {
        Model body = Body();
        MeshPrimitive before = body.Meshes[0].Primitives[0];

        Model simplified = Decimator.Simplify(body, 0, 0.25f);

        MeshPrimitive after = simplified.Meshes[0].Primitives[0];
        Assert.True(after.Indices.Length <= before.Indices.Length * 0.3f);
        Assert.Equal(after.Positions.Length, after.Influences.Length);
        Assert.Equal(after.Positions.Length, after.TexCoords[0].Length);
        Assert.Equal(after.Positions.Length, after.Targets[0].PositionDeltas.Length);
        Assert.Equal(ModelGeometry.Bounds(body), ModelGeometry.Bounds(simplified));
        Assert.Equal(0, ModelGeometry.Statistics(simplified).DegenerateTriangles);
        MeshSurfaceIndex surface = ModelGeometry.Surface(simplified).Index;
        Assert.All(
            before.Positions.ToArray(),
            position => Assert.True(Assert.NotNull(surface.Closest(position)).Distance < 0.01f)
        );
        Assert.Same(body, Decimator.Simplify(body, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Decimator.Simplify(body, 0, 0));
    }

    [Fact]
    public void Empty_and_degenerate_models_pass_through_every_operation()
    {
        Model body = Body();
        var empty = new Model();
        var degenerate = new Model
        {
            Nodes = [new ModelNode { Mesh = 0 }],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = new Vector3[] { default, default, Vector3.UnitX },
                            Indices = new uint[] { 0, 1, 2, 0, 2, 9, 1 },
                        },
                        new MeshPrimitive(),
                    ],
                },
            ],
        };

        foreach (Model model in new[] { empty, degenerate })
        {
            Assert.NotNull(ModelGeometry.Statistics(model));
            Assert.NotNull(ModelGeometry.RecomputeNormals(model));
            Assert.NotNull(ModelGeometry.ComputeTangents(model));
            Assert.NotNull(ModelGeometry.Weld(model, 0.1f));
            Assert.NotNull(ModelGeometry.Transform(model, Matrix4x4.CreateScale(2, 1, 1)));
            Assert.NotNull(ModelGeometry.FitTo(model, new ModelBounds(Vector3.Zero, Vector3.One), true));
            Assert.True(WorstWeightSum(SkinTransfer.Transfer(model, body)) < 1e-5f);
            Assert.NotNull(MorphTransfer.Transfer(model, body));
            Assert.NotNull(MorphTransfer.Transfer(body, model));
            Assert.NotNull(BodyMask.HideCovered(model, body));
            Assert.Same(body, BodyMask.HideCovered(body, model));
            Assert.NotNull(ModelMerge.Attach(body, model));
            Assert.NotNull(ModelMerge.Attach(model, body));
            Assert.NotNull(MorphBuilder.Add(model, "x", [new Deformer { Kind = DeformerKind.Inflate, Amount = Vector3.One }]));
            Assert.NotNull(SkinOps.Normalize(model));
            Assert.Null(new ModelPicker(model, Pose(model)).Pick(new Ray(Vector3.UnitZ, -Vector3.UnitZ)));
        }

        Assert.NotNull(Decimator.Simplify(degenerate, 0, 0.5f));
        Assert.NotNull(SkinOps.Smooth(degenerate, 0, 1));
    }
}
