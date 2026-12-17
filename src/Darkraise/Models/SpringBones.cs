using System.Numerics;

namespace Darkraise.Models;

/// <summary>Something that moves a posed model further each frame: secondary motion such as spring bones.</summary>
public interface IPoseSimulation
{
    /// <summary>
    /// Moves the pose on by <paramref name="seconds"/>: changes the world transforms of the nodes it drives, and of their
    /// descendants, from the animated pose the view computed.
    /// </summary>
    /// <param name="model">The model posed.</param>
    /// <param name="local">Every node's local transform in the animated pose.</param>
    /// <param name="world">Every node's world transform in the animated pose, changed in place.</param>
    /// <param name="seconds">The time since the last call; 0 for a pose that is not a step in time.</param>
    void Apply(Model model, ReadOnlySpan<Matrix4x4> local, Span<Matrix4x4> world, float seconds);

    /// <summary>True while the simulation is still moving with no change of the pose: the view keeps drawing.</summary>
    bool Active { get; }
}

/// <summary>
/// One chain of spring bones: a lock of hair or a panel of a skirt, from its root joint down to its tip. Every joint
/// but the last swings toward where the animation puts it (stiffness), loses speed (drag) and falls (gravity), and its
/// tip is kept out of the colliders. The parameters mean what VRM's spring bones mean.
/// </summary>
/// <param name="Joints">The chain's nodes, root first; each is the parent of the next.</param>
/// <param name="Stiffness">How strongly a joint returns to its animated direction, per second (VRM stiffness, about 0 to 4).</param>
/// <param name="Drag">The share of its speed a joint loses each step, 0 (none) to 1 (all).</param>
/// <param name="Gravity">How strongly the chain falls, per second (VRM gravity power, about 0 to 2).</param>
/// <param name="GravityDirection">The direction of gravity in the model's space.</param>
/// <param name="HitRadius">The radius of each joint's tip against the colliders, in metres.</param>
public sealed record SpringChain(
    IReadOnlyList<int> Joints,
    float Stiffness,
    float Drag,
    float Gravity,
    Vector3 GravityDirection,
    float HitRadius
)
{
    /// <summary>
    /// For a panel of cloth that lies over something: the line, in the space of the root joint's parent, about which a
    /// positive turn swings the panel out, away from what is under it. Its joints then swing out from where the
    /// animation puts them, and along the cloth, but not in. Null for a chain that swings freely.
    /// </summary>
    public Vector3? OutwardAxis { get; init; }
}

/// <summary>A sphere, or a capsule to <paramref name="Tail"/>, carried by a node, that spring bones stay out of.</summary>
/// <param name="Node">The node it moves with.</param>
/// <param name="Offset">Its centre in the node's space.</param>
/// <param name="Radius">Its radius in metres.</param>
/// <param name="Tail">The capsule's other end in the node's space, or null for a sphere.</param>
public sealed record SpringCollider(int Node, Vector3 Offset, float Radius, Vector3? Tail = null);

/// <summary>
/// Spring bones (VRM's model): verlet integration of each joint's tail at a fixed step, the tail kept at the bone's
/// length and pushed out of the colliders, each joint turned to point at its tail. Deterministic for a given sequence of
/// poses and steps.
/// </summary>
public sealed class SpringSimulation : IPoseSimulation
{
    private const float Step = 1f / 60;
    private const float MaxCatchUp = 0.1f;

    private readonly SpringChain[] _chains;
    private readonly SpringCollider[] _colliders;
    private readonly Vector3[][] _current;
    private readonly Vector3[][] _previous;
    private bool _started;
    private float _owed;
    private float _motion;

    /// <summary>A simulation of the chains among the colliders, starting at rest in the first pose it is given.</summary>
    /// <param name="chains">The chains.</param>
    /// <param name="colliders">The colliders.</param>
    public SpringSimulation(IReadOnlyList<SpringChain> chains, IReadOnlyList<SpringCollider> colliders)
    {
        _chains = [.. chains];
        _colliders = [.. colliders];
        _current = [.. _chains.Select(c => new Vector3[Math.Max(0, c.Joints.Count - 1)])];
        _previous = [.. _chains.Select(c => new Vector3[Math.Max(0, c.Joints.Count - 1)])];
    }

    /// <summary>The chains, with their parameters as last tuned.</summary>
    public IReadOnlyList<SpringChain> Chains => _chains;

    /// <summary>The colliders.</summary>
    public IReadOnlyList<SpringCollider> Colliders => _colliders;

    /// <summary>The chain parameters, changed while the simulation runs (tuning sliders): the chains keep their joints.</summary>
    /// <param name="chain">The chain's index in <see cref="Chains"/>.</param>
    /// <param name="stiffness">The new stiffness.</param>
    /// <param name="drag">The new drag.</param>
    /// <param name="gravity">The new gravity power.</param>
    public void Tune(int chain, float stiffness, float drag, float gravity) =>
        _chains[chain] = _chains[chain] with { Stiffness = stiffness, Drag = Math.Clamp(drag, 0, 1), Gravity = gravity };

    /// <inheritdoc />
    public bool Active => !_started || _motion > 1e-5f;

    /// <summary>How far, at most, a tip moved in the last step, in metres: 0 when the chains are at rest.</summary>
    public float Motion => _motion;

    /// <summary>The deepest a tip was inside a collider after the last step, in metres (0 when none is).</summary>
    public float Penetration { get; private set; }

    /// <summary>How far, at most, a tip hangs from where the animation alone puts it, in metres.</summary>
    public float Swing { get; private set; }

    /// <summary>Starts again from the animated pose, at rest.</summary>
    public void Reset()
    {
        _started = false;
        _owed = 0;
    }

    /// <inheritdoc />
    public void Apply(Model model, ReadOnlySpan<Matrix4x4> local, Span<Matrix4x4> world, float seconds)
    {
        int nodes = model.Nodes.Count;
        if (!_started)
        {
            for (int c = 0; c < _chains.Length; c++)
            {
                IReadOnlyList<int> joints = _chains[c].Joints;
                for (int k = 0; k + 1 < joints.Count; k++)
                {
                    if ((uint)joints[k + 1] >= (uint)nodes)
                        continue;
                    _current[c][k] = _previous[c][k] = world[joints[k + 1]].Translation;
                }
            }

            _started = true;
        }

        // A long stall (a paused view, a dragged window) is not simulated in full.
        _owed = Math.Min(_owed + Math.Max(seconds, 0), MaxCatchUp);
        int steps = (int)(_owed / Step);
        _owed -= steps * Step;
        float motion = 0;
        float penetration = 0;
        float swing = 0;
        Span<Vector3> colliderStart = stackalloc Vector3[_colliders.Length];
        Span<Vector3> colliderEnd = stackalloc Vector3[_colliders.Length];
        for (int i = 0; i < _colliders.Length; i++)
        {
            SpringCollider collider = _colliders[i];
            if ((uint)collider.Node >= (uint)nodes)
                continue;
            colliderStart[i] = Vector3.Transform(collider.Offset, world[collider.Node]);
            colliderEnd[i] = collider.Tail is { } tail ? Vector3.Transform(tail, world[collider.Node]) : colliderStart[i];
        }

        for (int c = 0; c < _chains.Length; c++)
        {
            SpringChain chain = _chains[c];
            IReadOnlyList<int> joints = chain.Joints;
            Vector3 gravity =
                chain.GravityDirection.LengthSquared() > 0 ? Vector3.Normalize(chain.GravityDirection) : -Vector3.UnitY;
            Vector3? outwardAxis = null;
            if (
                chain.OutwardAxis is { } given
                && joints.Count > 0
                && (uint)joints[0] < (uint)nodes
                && model.Nodes[joints[0]].Parent is >= 0 and var parent
                && parent < nodes
            )
                outwardAxis = Normalize(Vector3.TransformNormal(given, world[parent]), Vector3.UnitX);
            for (int k = 0; k + 1 < joints.Count; k++)
            {
                int joint = joints[k],
                    child = joints[k + 1];
                if ((uint)joint >= (uint)nodes || (uint)child >= (uint)nodes)
                    continue;
                Vector3 head = world[joint].Translation;
                // Where the animation alone points the bone, with the joint's parent where the simulation put it.
                Vector3 animatedTail = world[child].Translation;
                Vector3 target = animatedTail - head;
                float length = target.Length();
                if (length < 1e-6f)
                    continue;
                Vector3 axis = target / length;
                Vector3 outward = outwardAxis is { } turning ? Normalize(Vector3.Cross(turning, axis), default) : default;
                Vector3 current = _current[c][k],
                    previous = _previous[c][k];
                for (int s = 0; s < steps; s++)
                {
                    Vector3 next =
                        current
                        + ((current - previous) * (1 - chain.Drag))
                        + (axis * (chain.Stiffness * Step))
                        + (gravity * (chain.Gravity * Step));
                    next = head + (Normalize(next - head, axis) * length);
                    next = KeepOut(
                        Collide(next, head, length, chain.HitRadius, colliderStart, colliderEnd),
                        head,
                        length,
                        outward
                    );
                    motion = MathF.Max(motion, Vector3.Distance(next, current));
                    previous = current;
                    current = next;
                }

                if (steps == 0)
                {
                    // No step owed (a pose without time): the tail keeps its place relative to the moved head.
                    current = KeepOut(
                        Collide(
                            head + (Normalize(current - head, axis) * length),
                            head,
                            length,
                            chain.HitRadius,
                            colliderStart,
                            colliderEnd
                        ),
                        head,
                        length,
                        outward
                    );
                }

                _current[c][k] = current;
                _previous[c][k] = previous;
                penetration = MathF.Max(penetration, Depth(current, chain.HitRadius, colliderStart, colliderEnd));
                swing = MathF.Max(swing, Vector3.Distance(current, animatedTail));

                // Turn the joint about its head so that its child lies on the simulated tail.
                Quaternion turn = FromTo(axis, Normalize(current - head, axis));
                Matrix4x4 about =
                    Matrix4x4.CreateTranslation(-head) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(head);
                world[joint] *= about;
                UpdateDescendants(model, joint, local, world);
            }
        }

        _motion = steps > 0 ? motion : _motion;
        Penetration = penetration;
        Swing = swing;
    }

    // A tail on the inner side of where the animation puts it is brought back beside it.
    private static Vector3 KeepOut(Vector3 tail, Vector3 head, float length, Vector3 outward)
    {
        float inward = -Vector3.Dot(tail - head, outward);
        return inward <= 0 ? tail : head + (Normalize(tail - head + (outward * inward), tail - head) * length);
    }

    private Vector3 Collide(
        Vector3 tail,
        Vector3 head,
        float length,
        float hitRadius,
        ReadOnlySpan<Vector3> starts,
        ReadOnlySpan<Vector3> ends
    )
    {
        for (int i = 0; i < _colliders.Length; i++)
        {
            Vector3 closest = Closest(starts[i], ends[i], tail);
            float reach = _colliders[i].Radius + hitRadius;
            Vector3 away = tail - closest;
            float distance = away.Length();
            if (distance >= reach)
                continue;
            Vector3 push = distance > 1e-6f ? away / distance : Vector3.UnitZ;
            tail = closest + (push * reach);
            tail = head + (Normalize(tail - head, push) * length);
        }

        return tail;
    }

    private float Depth(Vector3 tail, float hitRadius, ReadOnlySpan<Vector3> starts, ReadOnlySpan<Vector3> ends)
    {
        float depth = 0;
        for (int i = 0; i < _colliders.Length; i++)
            depth = MathF.Max(
                depth,
                _colliders[i].Radius + hitRadius - Vector3.Distance(tail, Closest(starts[i], ends[i], tail))
            );
        return MathF.Max(0, depth - hitRadius);
    }

    private static Vector3 Closest(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float lengthSquared = ab.LengthSquared();
        if (lengthSquared < 1e-12f)
            return a;
        float t = Math.Clamp(Vector3.Dot(p - a, ab) / lengthSquared, 0, 1);
        return a + (ab * t);
    }

    private static Vector3 Normalize(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : fallback;

    private static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        float dot = Math.Clamp(Vector3.Dot(from, to), -1, 1);
        if (dot > 0.999999f)
            return Quaternion.Identity;
        Vector3 cross = Vector3.Cross(from, to);
        if (cross.LengthSquared() < 1e-12f)
            cross = MathF.Abs(from.X) < 0.9f ? Vector3.Cross(from, Vector3.UnitX) : Vector3.Cross(from, Vector3.UnitY);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(cross), MathF.Acos(dot));
    }

    private static void UpdateDescendants(Model model, int node, ReadOnlySpan<Matrix4x4> local, Span<Matrix4x4> world)
    {
        foreach (int child in model.Nodes[node].Children)
        {
            if ((uint)child >= (uint)world.Length)
                continue;
            world[child] = local[child] * world[node];
            UpdateDescendants(model, child, local, world);
        }
    }
}
