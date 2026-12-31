using System.Numerics;
using Darkraise.Models.Polygons;
using Darkraise.Models.Rendering;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>A made-up figure of tubes, two metres high, whose joints are known: it looks along -Y, its left is +X.</summary>
internal sealed class TubeFigure
{
    /// <summary>Where the marks are, in the mesh; the depths of those of the body lie off one line on purpose.</summary>
    public Dictionary<string, Vector3> Marks { get; } = new(StringComparer.Ordinal);

    public PolygonMesh Mesh { get; }

    /// <summary>The view an agent would mark.</summary>
    public static PolygonView Front { get; } =
        new("front")
        {
            Size = 1000,
            Parallel = true,
            Fit = PolygonFit.Front,
        };

    private TubeFigure(bool armsDown, bool fingers, float turn, float heel, float front)
    {
        var tubes = new List<PolygonMesh>
        {
            Tube(new(0, 0, 0.9f), new(0, 0.04f, 1.56f), 0.18f),
            Tube(new(0, 0.04f, 1.5f), new(0, 0, 1.7f), 0.06f),
            Tube(new(0, 0, 1.68f), new(0, 0, 2), 0.14f),
        };
        Marks["neck"] = new(0, 0.016f, 1.62f);
        Marks["head"] = new(0, 0, 1.72f);
        foreach ((string side, float to) in new[] { ("Left", 1f), ("Right", -1f) })
        {
            Vector3 shoulder = new(0.22f * to, 0.04f, 1.5f);
            Vector3 elbow = armsDown ? new(0.32f * to, 0.06f, 1.22f) : new(0.5f * to, 0.06f, 1.5f);
            Vector3 wrist = armsDown ? new(0.36f * to, 0, 0.95f) : new(0.78f * to, 0.02f, 1.5f);
            Limb(side, 0.045f, ("Shoulder", shoulder), ("Elbow", elbow), ("Wrist", wrist));
            Limb(
                side,
                0.05f,
                ("Hip", new(0.1f * to, 0, 0.85f)),
                ("Knee", new(0.11f * to, -0.02f, 0.48f)),
                ("Ankle", new(0.12f * to, 0.03f, 0.14f))
            );
            // The ball of a foot lies a third of its length behind its front.
            tubes.Add(Tube(new(0.12f * to, 0.03f + heel, 0.04f), new(0.12f * to, 0.03f - front, 0.04f), 0.04f));
            Marks[side + "Toe"] = new(0.12f * to, 0.03f - front + (0.3f * (heel + front)), 0.04f);
            if (!fingers)
                continue;
            tubes.Add(Tube(wrist, wrist + new Vector3(0.08f * to, 0, 0), 0.045f));
            for (int finger = 0; finger < 4; finger++)
            {
                float y = 0.05f - (0.035f * finger);
                Vector3 knuckle = wrist + new Vector3(0.08f * to, y, 0);
                Vector3 tip = knuckle + new Vector3(0.12f * to, 0, -0.02f);
                tubes.Add(Tube(knuckle, tip, 0.012f));
                string name = side + new[] { "Pinky", "Ring", "Middle", "Index" }[finger];
                (Marks[name + "Knuckle"], Marks[name + "Tip"]) = (knuckle, Vector3.Lerp(knuckle, tip, 0.97f));
            }
        }

        PolygonMesh mesh = Together([.. tubes]);
        Quaternion around = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn * MathF.PI / 180);
        Mesh = Of([.. mesh.Points.ToArray().Select(point => Vector3.Transform(point, around))], FacesOf(mesh));
        foreach (string mark in Marks.Keys.ToArray())
            Marks[mark] = Vector3.Transform(Marks[mark], around);

        void Limb(string side, float radius, params (string Mark, Vector3 At)[] joints)
        {
            for (int i = 0; i < joints.Length; i++)
            {
                Marks[side + joints[i].Mark] = joints[i].At;
                if (i + 1 < joints.Length)
                    tubes.Add(Tube(joints[i].At, joints[i + 1].At, radius));
            }

            // The limb goes on a little at both ends, so that a mark lies on it and not on its rim.
            Vector3 first = Vector3.Normalize(joints[0].At - joints[1].At);
            Vector3 last = Vector3.Normalize(joints[^1].At - joints[^2].At);
            tubes.Add(Tube(joints[0].At - (first * 0.02f), joints[0].At + (first * 0.02f), radius));
            tubes.Add(Tube(joints[^1].At - (last * 0.02f), joints[^1].At + (last * 0.03f), radius));
        }
    }

    /// <param name="armsDown">Whether the arms hang.</param>
    /// <param name="fingers">Whether it has fingers.</param>
    /// <param name="turn">How far it is turned.</param>
    /// <param name="heel">How far its feet reach behind the ankle.</param>
    /// <param name="front">How far they reach before it.</param>
    public static TubeFigure Make(
        bool armsDown = false,
        bool fingers = false,
        float turn = 0,
        float heel = 0.06f,
        float front = 0.2f
    ) => new(armsDown, fingers, turn, heel, front);

    /// <summary>A mark as an agent would write it down who sees through the figure.</summary>
    public Vector2 Dot(string mark, PolygonView? view = null)
    {
        view ??= Front;
        ModelCamera camera = view.CameraOf(Mesh);
        Vector4 seen = Vector4.Transform(new Vector4(PolygonMesh.YUp(Marks[mark]), 1), camera.View * camera.Projection(1));
        return new Vector2(((seen.X / seen.W) + 1) / 2 * view.Size, (1 - (seen.Y / seen.W)) / 2 * view.Size);
    }

    /// <summary>The marks of some names, all of the body when none is given.</summary>
    public KeyValuePair<string, Vector2>[] Dots(PolygonView? view = null, Func<string, bool>? which = null) =>
        [.. Marks.Keys.Where(which ?? (mark => !IsFinger(mark))).Select(mark => KeyValuePair.Create(mark, Dot(mark, view)))];

    public static bool IsFinger(string mark) =>
        mark.EndsWith("Knuckle", StringComparison.Ordinal) || mark.EndsWith("Tip", StringComparison.Ordinal);

    /// <summary>A closed tube of sixteen sides.</summary>
    public static PolygonMesh Tube(Vector3 from, Vector3 to, float radius, int rings = 1)
    {
        const int Sides = 16;
        Vector3 along = Vector3.Normalize(to - from);
        Vector3 x = Vector3.Normalize(Vector3.Cross(along, MathF.Abs(along.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
        Vector3 y = Vector3.Cross(along, x);
        var points = new List<Vector3>();
        for (int ring = 0; ring <= rings; ring++)
        {
            for (int i = 0; i < Sides; i++)
            {
                (float sin, float cos) = MathF.SinCos(MathF.Tau * i / Sides);
                points.Add(Vector3.Lerp(from, to, (float)ring / rings) + (((x * cos) + (y * sin)) * radius));
            }
        }

        var faces = new List<int[]>
        {
            Enumerable.Range(0, Sides).Reverse().ToArray(),
            Enumerable.Range(rings * Sides, Sides).ToArray(),
        };
        for (int ring = 0; ring < rings; ring++)
        {
            for (int i = 0; i < Sides; i++)
            {
                (int a, int b) = ((ring * Sides) + i, (ring * Sides) + ((i + 1) % Sides));
                faces.Add([a, b, b + Sides, a + Sides]);
            }
        }

        return Of([.. points], [.. faces]);
    }
}
