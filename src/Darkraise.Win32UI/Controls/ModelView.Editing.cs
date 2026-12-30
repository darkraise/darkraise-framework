namespace Darkraise.Win32UI.Controls;

using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Editing;
using Darkraise.Models.Rendering;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>What the left mouse button does in a <see cref="ModelView"/>.</summary>
public enum ModelViewTool
{
    /// <summary>A left drag orbits the camera, with Shift it pans.</summary>
    Orbit,

    /// <summary>A left click picks the triangle under it (<see cref="ModelView.Picked"/>), or a joint.</summary>
    Pick,

    /// <summary>A manipulator moves the selected node along an axis.</summary>
    Move,

    /// <summary>A manipulator turns the selected node about an axis.</summary>
    Rotate,

    /// <summary>A manipulator scales the selected node along one of its axes, or evenly.</summary>
    Scale,

    /// <summary>A left drag paints over the surface (<see cref="ModelView.BrushStroke"/>).</summary>
    Brush,
}

/// <summary>One step of a brush dragged over the model in a <see cref="ModelView"/>.</summary>
/// <param name="Hit">Where the brush is on the posed surface.</param>
/// <param name="Previous">Where the stroke's step before this one was, or null for its first.</param>
/// <param name="IsFirst">Whether this is the stroke's first step.</param>
/// <param name="IsLast">Whether the button was released: the stroke ends with this step.</param>
public readonly record struct ModelBrushStroke(PickHit Hit, PickHit? Previous, bool IsFirst, bool IsLast);

/// <summary>A point marked over the frame of a <see cref="ModelView"/>.</summary>
/// <param name="Position">The point, in the model's space.</param>
/// <param name="Label">The text beside the dot, or null for none.</param>
/// <param name="Color">The dot's colour, or null for the view's own.</param>
public readonly record struct ModelMarker(Vector3 Position, string? Label, Color? Color);

public partial class ModelView
{
    private const float ManipulatorPixels = 64f;
    private const float HandleReach = 8f;
    private const float JointReach = 10f;
    private const float AnglePerPixel = 0.01f;
    private const int RingSegments = 48;
    private const int UniformHandle = 3;

    private IReadOnlyDictionary<string, float>? _morphWeights;
    private IReadOnlyDictionary<int, NodeTransform>? _nodeOverrides;
    private ModelMorphWeights? _morphs;
    private float[] _weightScratch = [];
    private bool _hasMorphs;

    // The pose as the UI thread holds it for picking and the manipulator; the worker's frames have their own arrays.
    private Matrix4x4[] _editWorld = [];
    private bool _editWorldValid;
    private ModelPicker? _picker;

    private ModelViewTool _tool;
    private int _selectedNode = -1;
    private float _brushExtent = 0.1f;
    private IReadOnlyList<ModelMarker> _markers = [];
    private (string View, Vector3? Target, float? Radius)? _pendingLook;

    private int _hotHandle = -1;
    private int _handle = -1;
    private int _dragNode;
    private int _dragStartX;
    private int _dragStartY;
    private NodeTransform _dragStart;
    private NodeTransform _dragLatest;
    private bool _dragChanged;
    private Vector3 _dragOrigin;
    private Vector3 _dragAxis;
    private Vector3 _dragAxisInParent;
    private Matrix4x4 _dragParentInverse;
    private float _dragParam;
    private bool _dragOnPlane;
    private Vector3 _dragU;
    private Vector3 _dragV;
    private float _dragAngle;

    private PickHit? _brushHover;
    private PickHit? _strokePrevious;
    private bool _strokeBegun;

    /// <summary>Raised in the <see cref="ModelViewTool.Pick"/> tool when a left click hits the posed, morphed mesh.</summary>
    public event Action<PickHit>? Picked;

    /// <summary>Raised when <see cref="SelectedNode"/> changed, with the node or -1.</summary>
    public event Action<int>? SelectedNodeChanged;

    /// <summary>
    /// Raised while a manipulator handle is dragged, with the node and its new local transform; the view has already
    /// put the transform in its <see cref="NodeOverrides"/>.
    /// </summary>
    public event Action<int, NodeTransform>? NodeTransformed;

    /// <summary>Raised when a manipulator drag that changed the node ends, with the node and its final local transform.</summary>
    public event Action<int, NodeTransform>? NodeTransformCommitted;

    /// <summary>
    /// Raised in the <see cref="ModelViewTool.Brush"/> tool while the left button is down, for the press and each move
    /// that hits the mesh, and once more on release (at the release point, or the last hit when the release misses).
    /// </summary>
    public event Action<ModelBrushStroke>? BrushStroke;

    /// <summary>
    /// Morph target weights by target name, applied to every mesh that has a target of that name, on top of the
    /// meshes' rest weights and of the weights the playing clip gives; null for none. Setting it draws the model
    /// again without preparing it; set it again after changing the dictionary in place.
    /// </summary>
    public IReadOnlyDictionary<string, float>? MorphWeights
    {
        get => _morphWeights;
        set
        {
            _morphWeights = value;
            EditChanged();
        }
    }

    /// <summary>
    /// Local transforms by node index that replace the nodes' rest transforms; null for none. Without a clip a node
    /// takes its transform. While a clip plays, the transform's difference from the node's rest is laid over the
    /// animated pose: the translation's offset is added, the scale's ratio multiplied and the rotation's change
    /// applied after the clip's. Set it again after changing the dictionary in place.
    /// </summary>
    /// <remarks>A model with neither skins, clips nor morph targets is drawn as prepared and does not follow these.</remarks>
    public IReadOnlyDictionary<int, NodeTransform>? NodeOverrides
    {
        get => _nodeOverrides;
        set
        {
            _nodeOverrides = value;
            EditChanged();
        }
    }

    /// <summary>What the left mouse button does; the camera keeps the right and middle buttons and the wheel.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a tool.</exception>
    public ModelViewTool Tool
    {
        get => _tool;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_tool == value)
                return;
            if (_drag is DragKind.Handle or DragKind.Brush)
            {
                ToolUp(null, null);
                EndDrag();
            }

            _tool = value;
            _hotHandle = -1;
            _brushHover = null;
            Invalidate();
        }
    }

    /// <summary>
    /// The node the manipulator acts on, highlighted in the skeleton, or -1 for none. With
    /// <see cref="ShowSkeleton"/> on, a left click near a joint selects it in every tool but
    /// <see cref="ModelViewTool.Orbit"/> and <see cref="ModelViewTool.Brush"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below -1.</exception>
    public int SelectedNode
    {
        get => _selectedNode;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, -1);
            if (_selectedNode == value)
                return;
            _selectedNode = value;
            _hotHandle = -1;
            Invalidate();
            SelectedNodeChanged?.Invoke(value);
        }
    }

    /// <summary>The brush's radius in the model's units, drawn as a circle on the surface under the pointer.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or not a number.</exception>
    public float BrushRadius
    {
        get => _brushExtent;
        set
        {
            if (!float.IsFinite(value) || value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, "The radius must be zero or more.");
            if (_brushExtent == value)
                return;
            _brushExtent = value;
            Invalidate();
        }
    }

    /// <summary>Points in the model's space drawn as dots with their labels over the frame.</summary>
    public IReadOnlyList<ModelMarker> Markers
    {
        get => _markers;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _markers = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Looks at a sphere from one side, so that it fills the view; orbiting, panning and zooming go on from there.
    /// Called while the model is still being prepared, it takes effect once the model is shown.
    /// </summary>
    /// <param name="view">
    /// The side: "front" (the camera on +Z), "back", "left" (the camera on +X), "right", "top" or "three-quarter"
    /// (the default view's direction).
    /// </param>
    /// <param name="target">The sphere's centre, or null for the centre of the model's bounds.</param>
    /// <param name="radius">The sphere's radius, or null for the radius of the model's bounds.</param>
    /// <exception cref="ArgumentException"><paramref name="view"/> names no side.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="radius"/> is not a positive number.</exception>
    public void LookAt(string view, Vector3? target, float? radius)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (ViewAngles(view) is null)
            throw new ArgumentException($"'{view}' is not a view.", nameof(view));
        if (radius is { } given && (!float.IsFinite(given) || given <= 0))
            throw new ArgumentOutOfRangeException(nameof(radius), radius, "The radius must be a positive number.");
        if (_prepared is null)
        {
            _pendingLook = _model is null ? null : (view, target, radius);
            return;
        }

        ChangeView(Looking(view, target, radius));
    }

    /// <summary>
    /// Moves the orbit camera to another camera's position and target. Its up direction, field of view, planes and
    /// <see cref="ModelCamera.ParallelHeight"/> are not taken: the view keeps +Y up and its own, in perspective.
    /// </summary>
    /// <param name="camera">The camera to look from.</param>
    public void SetCamera(ModelCamera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        Vector3 offset = camera.Position - camera.Target;
        float distance = offset.Length();
        if (!float.IsFinite(distance) || distance <= 0)
            throw new ArgumentException("The camera's position must differ from its target.", nameof(camera));
        Vector3 direction = offset / distance;
        ChangeView(
            _orbit with
            {
                Target = camera.Target,
                Yaw = MathF.Atan2(direction.X, direction.Z),
                Pitch = Math.Clamp(MathF.Asin(Math.Clamp(direction.Y, -1, 1)), -ModelOrbit.MaxPitch, ModelOrbit.MaxPitch),
                Distance = distance,
            }
        );
    }

    /// <summary>
    /// Where a point in the model's space is drawn, in the control's own pixels, with the camera and pose of the
    /// view now; null when the point is behind the camera or the view has no area.
    /// </summary>
    /// <param name="point">The point, in the model's space.</param>
    public (float X, float Y)? Project(Vector3 point)
    {
        Rectangle box = LocalContentBox();
        if (box.Width <= 0 || box.Height <= 0)
            return null;
        return new Projector(box, _orbit.Camera).Project(point, out float x, out float y) ? (x, y) : null;
    }

    /// <summary>A node's position in the model's space in the pose shown now (the clip's time and the overrides); null for no such node.</summary>
    /// <param name="node">The node's index.</param>
    public Vector3? NodePosition(int node) =>
        EditWorld() is { } world && (uint)node < (uint)world.Length ? world[node].Translation : null;

    /// <summary>
    /// A point a pointer can take hold of a manipulator handle at, in the control's own pixels: on the axis's line
    /// for <see cref="ModelViewTool.Move"/> and <see cref="ModelViewTool.Scale"/>, on the axis's ring for
    /// <see cref="ModelViewTool.Rotate"/>, the centre for the scale's even handle. Null when no manipulator is shown.
    /// </summary>
    /// <param name="handle">0, 1 or 2 for the X, Y or Z axis; 3 for the scale's even handle.</param>
    public (float X, float Y)? HandlePoint(int handle)
    {
        Rectangle box = LocalContentBox();
        ModelCamera camera = _orbit.Camera;
        if (
            (uint)handle > UniformHandle
            || EditWorld() is not { } world
            || !Manipulator(
                world,
                camera,
                box.Height,
                out Vector3 origin,
                out Vector3 x,
                out Vector3 y,
                out Vector3 z,
                out float length
            )
        )
            return null;
        if (handle == UniformHandle)
            return _tool == ModelViewTool.Scale ? Project(origin) : null;
        Vector3 axis = handle switch
        {
            0 => x,
            1 => y,
            _ => z,
        };
        if (_tool != ModelViewTool.Rotate)
            return Project(origin + (axis * length * 0.8f));
        // Of the ring's points halfway between the other rings, the one drawn farthest from the centre.
        (Vector3 u, Vector3 v) = Perpendiculars(axis);
        (float X, float Y)? centre = Project(origin);
        (float X, float Y)? best = null;
        float bestDistance = -1;
        for (int i = 0; i < 4; i++)
        {
            float angle = (i + 0.5f) * MathF.PI / 2;
            if (
                centre is not { } c
                || Project(origin + (((u * MathF.Cos(angle)) + (v * MathF.Sin(angle))) * length)) is not { } p
            )
                continue;
            float distance = MathF.Abs(p.X - c.X) + MathF.Abs(p.Y - c.Y);
            if (distance > bestDistance)
                (best, bestDistance) = (p, distance);
        }

        return best;
    }

    // ── Test seams ──

    internal void ToolDownForTest(int x, int y) => ToolDown(x, y);

    internal void ToolMoveForTest(int x, int y) => ToolMove(x, y);

    internal void ToolUpForTest(int x, int y)
    {
        ToolUp(x, y);
        EndDrag();
    }

    // ── Camera ──

    private static (float Yaw, float Pitch)? ViewAngles(string view) =>
        view.ToLowerInvariant() switch
        {
            "front" => (0, 0),
            "back" => (MathF.PI, 0),
            "left" => (MathF.PI / 2, 0),
            "right" => (-MathF.PI / 2, 0),
            "top" => (0, ModelOrbit.MaxPitch),
            "three-quarter" => (float.NaN, float.NaN),
            _ => null,
        };

    private ModelOrbit Looking(string view, Vector3? target, float? radius)
    {
        ModelBounds bounds = PreparedBounds;
        (float yaw, float pitch) = ViewAngles(view) ?? default;
        if (float.IsNaN(yaw))
        {
            ModelOrbit standard = ModelOrbit.Default(bounds, Aspect);
            (yaw, pitch) = (standard.Yaw, standard.Pitch);
        }

        Vector3 centre = bounds.IsEmpty ? Vector3.Zero : bounds.Center;
        float modelRadius = ModelOrbit.RadiusOf(bounds);
        Vector3 at = target ?? centre;
        // The planes still hold the whole model when the sphere looked at is a part of it.
        return ModelOrbit.Looking(at, yaw, pitch, radius ?? modelRadius, modelRadius + (at - centre).Length(), Aspect);
    }

    // ── Pose ──

    private void ModelReplaced(Model? model)
    {
        _hasMorphs = model is not null && model.Meshes.Any(mesh => mesh.TargetCount > 0);
        if (model is null || !ReferenceEquals(_pickedSurface?.Model.Meshes, model.Meshes))
            _pickedSurface = null;
        _morphs = null;
        _pendingLook = null;
        _hotHandle = -1;
        _brushHover = null;
        PoseInvalidated();
    }

    private void PoseInvalidated()
    {
        _editWorldValid = false;
        _picker = null;
    }

    // A change of the weights or the overrides is drawn as a moving camera is: fast frames, then a full one.
    private void EditChanged()
    {
        PoseInvalidated();
        if (Posable && _prepared is not null)
        {
            _poseDirty = true;
            MarkMoving();
            RequestFrame();
        }

        Invalidate();
    }

    // Every node's local transform at the clip's time, with the overrides, in _poseLocal.
    private void SampleLocal(Model model)
    {
        int nodes = model.Nodes.Count;
        if (_poseLocal.Length != nodes)
            _poseLocal = new Matrix4x4[nodes];
        ModelAnimation? clip = _clip >= 0 ? model.Animations[_clip] : null;
        ModelPose.Sample(model, clip, _time, _poseLocal);
        if (_nodeOverrides is not { Count: > 0 } overrides)
            return;
        foreach ((int node, NodeTransform transform) in overrides)
        {
            if ((uint)node >= (uint)nodes)
                continue;
            ModelNode rest = model.Nodes[node];
            // A node the clip leaves alone takes the transform as it is.
            _poseLocal[node] =
                clip is null || _poseLocal[node] == rest.LocalTransform
                    ? transform.ToMatrix()
                    : Layered(rest, _poseLocal[node], transform);
        }
    }

    private static NodeTransform? RestOf(ModelNode node)
    {
        if (node.Rest is { } rest)
            return rest;
        return Matrix4x4.Decompose(node.LocalTransform, out Vector3 scale, out Quaternion rotation, out Vector3 translation)
            ? new NodeTransform(translation, rotation, scale)
            : null;
    }

    // The override's difference from the rest, laid over the animated transform.
    private static Matrix4x4 Layered(ModelNode node, Matrix4x4 animated, NodeTransform transform)
    {
        if (
            RestOf(node) is not { } rest
            || !Matrix4x4.Decompose(animated, out Vector3 scale, out Quaternion rotation, out Vector3 translation)
        )
            return transform.ToMatrix();
        Quaternion turn = transform.Rotation * Quaternion.Inverse(rest.Rotation);
        return new NodeTransform(
            translation + transform.Translation - rest.Translation,
            Quaternion.Normalize(turn * rotation),
            scale
                * new Vector3(
                    Ratio(transform.Scale.X, rest.Scale.X),
                    Ratio(transform.Scale.Y, rest.Scale.Y),
                    Ratio(transform.Scale.Z, rest.Scale.Z)
                )
        ).ToMatrix();

        static float Ratio(float value, float rest) => MathF.Abs(rest) > 1e-12f ? value / rest : 1;
    }

    // The weights of a node's mesh: its rest weights, the clip's over them, the named weights over those.
    private void FillWeights(Model model, int node, ModelMesh mesh, Span<float> weights)
    {
        ModelPose.SampleWeights(model, _clip >= 0 ? model.Animations[_clip] : null, _time, node, weights);
        if (_morphWeights is not { Count: > 0 } named)
            return;
        foreach ((string name, float weight) in named)
        {
            int target = mesh.TargetIndex(name);
            if (target >= 0 && target < weights.Length)
                weights[target] = weight;
        }
    }

    // The weights the next frame is posed with, in the one object kept for them; null for a model without targets.
    private ModelMorphWeights? PoseMorphs(Model model)
    {
        if (!_hasMorphs)
            return null;
        _morphs ??= new ModelMorphWeights();
        for (int node = 0; node < model.Nodes.Count; node++)
        {
            if (model.Nodes[node].Mesh is not int index || (uint)index >= (uint)model.Meshes.Count)
                continue;
            ModelMesh mesh = model.Meshes[index];
            int count = mesh.TargetCount;
            if (count == 0)
                continue;
            if (_weightScratch.Length < count)
                _weightScratch = new float[count];
            Span<float> weights = _weightScratch.AsSpan(0, count);
            FillWeights(model, node, mesh, weights);
            // Unchanged weights keep their version, so the renderer does not morph the mesh again.
            if (_morphs[index] is { } kept && kept.AsSpan().SequenceEqual(weights))
                continue;
            _morphs.Set(index, weights);
        }

        return _morphs;
    }

    // The current pose's world transforms, for the UI thread only.
    private Matrix4x4[]? EditWorld()
    {
        if (_model is not { } model)
            return null;
        if (_editWorldValid && _editWorld.Length == model.Nodes.Count)
            return _editWorld;
        if (_editWorld.Length != model.Nodes.Count)
            _editWorld = new Matrix4x4[model.Nodes.Count];
        SampleLocal(model);
        ModelPose.World(model, _poseLocal, _editWorld);
        _editWorldValid = true;
        return _editWorld;
    }

    // The posed, morphed surface, built on the first pick after the pose changed.
    private ModelPicker? Picker()
    {
        if (_picker is not null)
            return _picker;
        if (_model is not { } model || EditWorld() is not { } world)
            return null;
        ModelMorphState? morphs = null;
        if (_hasMorphs)
        {
            morphs = new ModelMorphState(model);
            for (int node = 0; node < model.Nodes.Count; node++)
            {
                if (
                    model.Nodes[node].Mesh is int index
                    && (uint)index < (uint)model.Meshes.Count
                    && model.Meshes[index].TargetCount > 0
                )
                    FillWeights(model, node, model.Meshes[index], morphs[index]);
            }
        }

        // A model replaced by one that differs in its pictures alone, as after each stroke of a brush, has the surface it had.
        if (
            _pickedSurface is { } last
            && ReferenceEquals(last.Model.Meshes, model.Meshes)
            && ReferenceEquals(last.Model.Nodes, model.Nodes)
            && world.AsSpan().SequenceEqual(last.World)
            && SameWeights(model, morphs, last.Morphs)
        )
            return _picker = last.Picker;

        _picker = new ModelPicker(model, world, morphs);
        _pickedSurface = (model, [.. world], morphs, _picker);
        return _picker;
    }

    private (Model Model, Matrix4x4[] World, ModelMorphState? Morphs, ModelPicker Picker)? _pickedSurface;

    private static bool SameWeights(Model model, ModelMorphState? one, ModelMorphState? other)
    {
        if (one is null || other is null)
            return one is null && other is null;
        for (int mesh = 0; mesh < model.Meshes.Count; mesh++)
        {
            if (!one[mesh].AsSpan().SequenceEqual(other[mesh]))
                return false;
        }

        return true;
    }

    private Ray? RayAt(int x, int y)
    {
        Rectangle box = LocalContentBox();
        if (box.Width <= 0 || box.Height <= 0)
            return null;
        return ModelPicking.RayThrough(_orbit.Camera, x - box.X, y - box.Y, box.Width, box.Height);
    }

    private PickHit? HitAt(int x, int y) => RayAt(x, y) is { } ray ? Picker()?.Pick(ray) : null;

    // ── Tools ──

    private bool Manipulates => _tool is ModelViewTool.Move or ModelViewTool.Rotate or ModelViewTool.Scale;

    private void ToolDown(int x, int y)
    {
        if (_model is not { } model || RayAt(x, y) is not { } ray)
            return;
        if (_tool == ModelViewTool.Brush)
        {
            _drag = DragKind.Brush;
            _strokePrevious = null;
            _strokeBegun = false;
            Stroke(HitAt(x, y), last: false);
            return;
        }

        if (Manipulates && HandleAt(x, y) is int handle && handle >= 0 && BeginHandleDrag(model, handle, ray, x, y))
            return;

        if (_showSkeleton && HasSkeleton && EditWorld() is { } world)
        {
            Rectangle box = LocalContentBox();
            float tolerance = JointReach * 2 * MathF.Tan(_orbit.Camera.VerticalFieldOfView / 2) / box.Height;
            int joint = ModelPicking.PickJoint(model, world, ray, tolerance);
            if (joint >= 0)
            {
                SelectedNode = joint;
                return;
            }
        }

        if (_tool == ModelViewTool.Pick && Picker()?.Pick(ray) is { } hit)
            Picked?.Invoke(hit);
    }

    private void ToolMove(int x, int y)
    {
        switch (_drag)
        {
            case DragKind.Handle:
                DragHandle(x, y);
                break;
            case DragKind.Brush:
                Stroke(HitAt(x, y), last: false);
                break;
            default:
                if (_prepared is null)
                    break;
                if (_tool == ModelViewTool.Brush)
                {
                    _brushHover = HitAt(x, y);
                    Invalidate();
                }
                else if (Manipulates)
                {
                    int hot = HandleAt(x, y) ?? -1;
                    if (hot != _hotHandle)
                    {
                        _hotHandle = hot;
                        Invalidate();
                    }
                }

                break;
        }
    }

    // Ends the tool's drag; no point when the capture was lost.
    private void ToolUp(int? x, int? y)
    {
        if (_drag == DragKind.Brush)
        {
            PickHit? hit = (x is int px && y is int py ? HitAt(px, py) : null) ?? _strokePrevious;
            Stroke(hit, last: true);
            _strokePrevious = null;
            _strokeBegun = false;
        }
        else if (_drag == DragKind.Handle)
        {
            _handle = -1;
            Invalidate();
            if (_dragChanged)
                NodeTransformCommitted?.Invoke(_dragNode, _dragLatest);
        }
    }

    private void Stroke(PickHit? hit, bool last)
    {
        _brushHover = hit ?? _brushHover;
        Invalidate();
        if (hit is not { } at)
            return;
        var stroke = new ModelBrushStroke(at, _strokePrevious, !_strokeBegun, last);
        _strokePrevious = at;
        _strokeBegun = true;
        BrushStroke?.Invoke(stroke);
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_drag != DragKind.None || (_brushHover is null && _hotHandle < 0))
            return;
        _brushHover = null;
        _hotHandle = -1;
        Invalidate();
    }

    // ── Manipulator ──

    // The manipulator's place: the node's position, its three axes and their length, which is constant on screen.
    private bool Manipulator(
        ReadOnlySpan<Matrix4x4> world,
        ModelCamera camera,
        float viewHeight,
        out Vector3 origin,
        out Vector3 x,
        out Vector3 y,
        out Vector3 z,
        out float length
    )
    {
        origin = default;
        (x, y, z) = (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        length = 0;
        if (!Manipulates || (uint)_selectedNode >= (uint)world.Length || !(viewHeight > 0))
            return false;
        Matrix4x4 node = world[_selectedNode];
        origin = node.Translation;
        if (_tool == ModelViewTool.Scale)
        {
            // A scale is along the node's own axes.
            x = Unit(Vector3.TransformNormal(Vector3.UnitX, node), x);
            y = Unit(Vector3.TransformNormal(Vector3.UnitY, node), y);
            z = Unit(Vector3.TransformNormal(Vector3.UnitZ, node), z);
        }

        float distance = (origin - camera.Position).Length();
        length = distance * 2 * MathF.Tan(camera.VerticalFieldOfView / 2) * ManipulatorPixels / viewHeight;
        return length > 0 && float.IsFinite(length);
    }

    private static Vector3 Unit(Vector3 vector, Vector3 otherwise)
    {
        float length = vector.Length();
        return length > 1e-12f && float.IsFinite(length) ? vector / length : otherwise;
    }

    // The handle under a point: 0, 1 or 2 for an axis, UniformHandle for the scale's centre, -1 for none; null
    // when there is no manipulator.
    private int? HandleAt(int px, int py)
    {
        Rectangle box = LocalContentBox();
        ModelCamera camera = _orbit.Camera;
        if (
            EditWorld() is not { } world
            || !Manipulator(
                world,
                camera,
                box.Height,
                out Vector3 origin,
                out Vector3 x,
                out Vector3 y,
                out Vector3 z,
                out float length
            )
        )
            return null;
        var projector = new Projector(box, camera);
        if (!projector.Project(origin, out float ox, out float oy))
            return -1;
        if (_tool == ModelViewTool.Scale && Vector2.Distance(new Vector2(px, py), new Vector2(ox, oy)) <= HandleReach)
            return UniformHandle;

        int best = -1;
        float bestDistance = HandleReach;
        Span<Vector3> axes = [x, y, z];
        for (int axis = 0; axis < 3; axis++)
        {
            float distance = float.PositiveInfinity;
            if (_tool == ModelViewTool.Rotate)
            {
                (Vector3 u, Vector3 v) = Perpendiculars(axes[axis]);
                bool before = projector.Project(origin + (u * length), out float x1, out float y1);
                for (int i = 1; i <= RingSegments; i++)
                {
                    float angle = i * 2 * MathF.PI / RingSegments;
                    Vector3 point = origin + (((u * MathF.Cos(angle)) + (v * MathF.Sin(angle))) * length);
                    bool here = projector.Project(point, out float x2, out float y2);
                    if (before && here)
                        distance = MathF.Min(distance, ToSegment(px, py, x1, y1, x2, y2));
                    (before, x1, y1) = (here, x2, y2);
                }
            }
            else if (projector.Project(origin + (axes[axis] * length), out float ex, out float ey))
            {
                distance = ToSegment(px, py, ox, oy, ex, ey);
            }

            if (distance <= bestDistance)
            {
                best = axis;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static (Vector3 U, Vector3 V) Perpendiculars(Vector3 axis)
    {
        Vector3 other = MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        Vector3 u = Vector3.Normalize(Vector3.Cross(other, axis));
        return (u, Vector3.Cross(axis, u));
    }

    private static float ToSegment(float px, float py, float x1, float y1, float x2, float y2)
    {
        var point = new Vector2(px, py);
        var from = new Vector2(x1, y1);
        Vector2 along = new Vector2(x2, y2) - from;
        float lengthSquared = along.LengthSquared();
        float at = lengthSquared > 0 ? Math.Clamp(Vector2.Dot(point - from, along) / lengthSquared, 0, 1) : 0;
        return Vector2.Distance(point, from + (along * at));
    }

    private bool BeginHandleDrag(Model model, int handle, Ray ray, int px, int py)
    {
        int node = _selectedNode;
        Rectangle box = LocalContentBox();
        if (
            EditWorld() is not { } world
            || (uint)node >= (uint)model.Nodes.Count
            || !Manipulator(
                world,
                _orbit.Camera,
                box.Height,
                out Vector3 origin,
                out Vector3 x,
                out Vector3 y,
                out Vector3 z,
                out float length
            )
        )
            return false;
        NodeTransform? start =
            _nodeOverrides is { } overrides && overrides.TryGetValue(node, out NodeTransform held)
                ? held
                : RestOf(model.Nodes[node]);
        if (start is null)
            return false;

        int parent = model.Nodes[node].Parent;
        Matrix4x4 parentWorld = (uint)parent < (uint)world.Length ? world[parent] : Matrix4x4.Identity;
        if (!Matrix4x4.Invert(parentWorld, out _dragParentInverse))
            _dragParentInverse = Matrix4x4.Identity;

        _dragNode = node;
        _dragStart = _dragLatest = start.Value;
        _dragChanged = false;
        _dragOrigin = origin;
        _dragStartX = px;
        _dragStartY = py;
        _dragAxis = handle switch
        {
            0 => x,
            1 => y,
            2 => z,
            _ => default,
        };
        _dragAxisInParent = Unit(Vector3.TransformNormal(_dragAxis, _dragParentInverse), _dragAxis);
        if (_tool == ModelViewTool.Rotate)
        {
            _dragAngle = 0;
            _dragOnPlane = OnPlane(ray, out Vector3 from) && from.Length() > length * 0.05f;
            if (_dragOnPlane)
            {
                _dragU = Vector3.Normalize(from);
                _dragV = Vector3.Cross(_dragAxis, _dragU);
            }
        }
        else if (handle != UniformHandle)
        {
            if (AlongAxis(ray) is not float param)
                return false;
            // A scale is the ratio of the pointer's place along the handle to where it took hold.
            if (_tool == ModelViewTool.Scale && MathF.Abs(param) < length * 0.1f)
                param = length * 0.1f;
            _dragParam = param;
        }

        _handle = handle;
        _hotHandle = handle;
        _drag = DragKind.Handle;
        Invalidate();
        return true;
    }

    // Where along the dragged axis the line is nearest to a ray, from the manipulator's origin; null when the axis
    // points along the ray.
    private float? AlongAxis(Ray ray)
    {
        Vector3 offset = _dragOrigin - ray.Origin;
        float cosine = Vector3.Dot(_dragAxis, ray.Direction);
        float denominator = 1 - (cosine * cosine);
        if (denominator < 1e-4f)
            return null;
        return ((cosine * Vector3.Dot(ray.Direction, offset)) - Vector3.Dot(_dragAxis, offset)) / denominator;
    }

    // Where a ray meets the plane of the dragged ring, from the manipulator's origin; false when the ring is seen
    // edge on.
    private bool OnPlane(Ray ray, out Vector3 fromOrigin)
    {
        fromOrigin = default;
        float facing = Vector3.Dot(ray.Direction, _dragAxis);
        if (MathF.Abs(facing) < 0.15f)
            return false;
        float along = Vector3.Dot(_dragOrigin - ray.Origin, _dragAxis) / facing;
        if (!(along > 0))
            return false;
        fromOrigin = ray.Origin + (ray.Direction * along) - _dragOrigin;
        return true;
    }

    private void DragHandle(int px, int py)
    {
        if (RayAt(px, py) is not { } ray)
            return;
        float pixels = (px - _dragStartX) - (py - _dragStartY);
        NodeTransform next = _dragStart;
        switch (_tool)
        {
            case ModelViewTool.Move:
            {
                if (AlongAxis(ray) is not float param)
                    return;
                Vector3 moved = Vector3.TransformNormal(_dragAxis * (param - _dragParam), _dragParentInverse);
                next = next with { Translation = _dragStart.Translation + moved };
                break;
            }

            case ModelViewTool.Rotate:
            {
                if (!_dragOnPlane)
                    _dragAngle = pixels * AnglePerPixel;
                else if (OnPlane(ray, out Vector3 from))
                    _dragAngle = MathF.Atan2(Vector3.Dot(from, _dragV), Vector3.Dot(from, _dragU));
                Quaternion turn = Quaternion.CreateFromAxisAngle(_dragAxisInParent, _dragAngle);
                next = next with { Rotation = Quaternion.Normalize(turn * _dragStart.Rotation) };
                break;
            }

            case ModelViewTool.Scale:
            {
                float factor;
                if (_handle == UniformHandle)
                    factor = 1 + (pixels * AnglePerPixel);
                else if (AlongAxis(ray) is float param)
                    factor = param / _dragParam;
                else
                    return;
                factor = Math.Clamp(factor, 0.01f, 100f);
                Vector3 factors = _handle switch
                {
                    0 => new Vector3(factor, 1, 1),
                    1 => new Vector3(1, factor, 1),
                    2 => new Vector3(1, 1, factor),
                    _ => new Vector3(factor),
                };
                next = next with { Scale = _dragStart.Scale * factors };
                break;
            }

            default:
                return;
        }

        if (next == _dragLatest)
            return;
        _dragLatest = next;
        _dragChanged = true;
        // A new dictionary each time: the one the owner gave is theirs.
        var overrides = new Dictionary<int, NodeTransform>();
        if (_nodeOverrides is { } held)
        {
            foreach ((int node, NodeTransform transform) in held)
                overrides[node] = transform;
        }

        overrides[_dragNode] = next;
        NodeOverrides = overrides;
        NodeTransformed?.Invoke(_dragNode, next);
    }

    // ── Paint ──

    private readonly struct Projector
    {
        private readonly Rectangle _area;
        private readonly Matrix4x4 _viewProjection;

        public Projector(Rectangle area, ModelCamera camera)
        {
            _area = area;
            _viewProjection = camera.View * camera.Projection(area.Height > 0 ? (float)area.Width / area.Height : 1f);
        }

        // False for a point behind the camera.
        public bool Project(Vector3 point, out float x, out float y)
        {
            Vector4 clip = Vector4.Transform(new Vector4(point, 1), _viewProjection);
            x = _area.X + (((clip.X / clip.W) + 1) * 0.5f * _area.Width);
            y = _area.Y + ((1 - (clip.Y / clip.W)) * 0.5f * _area.Height);
            return clip.W > 1e-5f;
        }
    }

    // The marks of the tools over the frame: the selected bone, the manipulator, the markers and the brush.
    private void PaintEditing(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_prepared is null || contentArea.Width <= 0 || contentArea.Height <= 0)
            return;
        ModelCamera camera = _shownCamera ?? _orbit.Camera;
        var projector = new Projector(contentArea, camera);
        // The pose of the frame shown where there is one, so the marks lie on what is drawn.
        Matrix4x4[]? world = _shownWorld ?? EditWorld();
        (Color select, Color halo, Color marker, Color brush) = EditLook();

        if (world is not null && (uint)_selectedNode < (uint)world.Length)
        {
            if (_showSkeleton && projector.Project(world[_selectedNode].Translation, out float sx, out float sy))
            {
                foreach ((int child, int parent) in _bones)
                {
                    if (parent == _selectedNode && projector.Project(world[child].Translation, out float cx, out float cy))
                        ctx.DrawLine(sx, sy, cx, cy, select, 2.5f);
                }

                ctx.FillEllipse(sx - 6.5f, sy - 6.5f, 13, 13, halo);
                ctx.FillEllipse(sx - 5, sy - 5, 10, 10, select);
            }

            PaintManipulator(ctx, projector, world, camera, contentArea.Height, halo);
        }

        foreach (ModelMarker mark in _markers)
        {
            if (!projector.Project(mark.Position, out float x, out float y))
                continue;
            ctx.FillEllipse(x - 5.5f, y - 5.5f, 11, 11, halo);
            ctx.FillEllipse(x - 4, y - 4, 8, 8, mark.Color ?? marker);
            if (mark.Label is { Length: > 0 } label)
            {
                float height = Tokens.FontSizeSm + 6f;
                // The same text a pixel off in the halo's colour keeps the label legible over any surface.
                ThemeRenderer.DrawText(
                    ctx,
                    label,
                    halo,
                    x + 9,
                    y - (height / 2) + 1,
                    240,
                    height,
                    Tokens.FontSizeSm,
                    Tokens.FontWeightBold,
                    vAlign: 1
                );
                ThemeRenderer.DrawText(
                    ctx,
                    label,
                    brush,
                    x + 8,
                    y - (height / 2),
                    240,
                    height,
                    Tokens.FontSizeSm,
                    Tokens.FontWeightBold,
                    vAlign: 1
                );
            }
        }

        if (_tool == ModelViewTool.Brush && _brushHover is { } hover)
        {
            (Vector3 u, Vector3 v) = Perpendiculars(Unit(hover.Normal, Vector3.UnitY));
            float extent = _brushExtent;
            Ring(ctx, projector, hover.Position, u, v, extent, halo, 3.5f);
            Ring(ctx, projector, hover.Position, u, v, extent, brush, 1.5f);
            if (projector.Project(hover.Position, out float x, out float y))
                ctx.FillEllipse(x - 2, y - 2, 4, 4, brush);
        }
    }

    private static void Ring(
        IDrawingContext ctx,
        Projector projector,
        Vector3 centre,
        Vector3 u,
        Vector3 v,
        float radius,
        Color color,
        float thickness
    )
    {
        if (!(radius > 0))
            return;
        bool before = projector.Project(centre + (u * radius), out float x1, out float y1);
        for (int i = 1; i <= RingSegments; i++)
        {
            float angle = i * 2 * MathF.PI / RingSegments;
            bool here = projector.Project(
                centre + (((u * MathF.Cos(angle)) + (v * MathF.Sin(angle))) * radius),
                out float x2,
                out float y2
            );
            if (before && here)
                ctx.DrawLine(x1, y1, x2, y2, color, thickness);
            (before, x1, y1) = (here, x2, y2);
        }
    }

    private void PaintManipulator(
        IDrawingContext ctx,
        Projector projector,
        Matrix4x4[] world,
        ModelCamera camera,
        float viewHeight,
        Color halo
    )
    {
        if (
            !Manipulator(
                world,
                camera,
                viewHeight,
                out Vector3 origin,
                out Vector3 x,
                out Vector3 y,
                out Vector3 z,
                out float length
            ) || !projector.Project(origin, out float ox, out float oy)
        )
            return;
        (Color xColor, Color yColor, Color zColor) = AxisColors();
        Span<Vector3> axes = [x, y, z];
        Span<Color> colors = [xColor, yColor, zColor];
        for (int axis = 0; axis < 3; axis++)
        {
            float thickness = axis == _hotHandle ? 4f : 2.5f;
            if (_tool == ModelViewTool.Rotate)
            {
                (Vector3 u, Vector3 v) = Perpendiculars(axes[axis]);
                Ring(ctx, projector, origin, u, v, length, colors[axis], thickness);
                continue;
            }

            if (!projector.Project(origin + (axes[axis] * length), out float ex, out float ey))
                continue;
            ctx.DrawLine(ox, oy, ex, ey, halo, thickness + 2f);
            ctx.DrawLine(ox, oy, ex, ey, colors[axis], thickness);
            float end = axis == _hotHandle ? 6f : 4.5f;
            if (_tool == ModelViewTool.Scale)
                ctx.FillRectangle(ex - end, ey - end, end * 2, end * 2, colors[axis]);
            else
                ctx.FillEllipse(ex - end, ey - end, end * 2, end * 2, colors[axis]);
        }

        if (_tool == ModelViewTool.Scale)
        {
            float centre = _hotHandle == UniformHandle ? 6.5f : 5f;
            ctx.FillRectangle(ox - centre - 1.5f, oy - centre - 1.5f, (centre * 2) + 3, (centre * 2) + 3, halo);
            ctx.FillRectangle(ox - centre, oy - centre, centre * 2, centre * 2, EditLook().Brush);
        }
    }

    [ThemeExempt(
        "The tools' marks lie on model content: a cyan selection, a magenta marker and a white brush outline, each over a dark halo, read over any surface colour."
    )]
    private static (Color Select, Color Halo, Color Marker, Color Brush) EditLook() =>
        (new Color(80, 220, 255), new Color(0, 0, 0, 150), new Color(255, 80, 200), new Color(255, 255, 255));
}
