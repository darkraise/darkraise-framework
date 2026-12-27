using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Rigging;

/// <summary>Which bones a part follows: one it follows whole, and blends that give a share of what stands before them to others.</summary>
[Experimental("DRMODEL001")]
internal sealed class PartBones
{
    private const int MostBlends = 32;

    /// <summary>A bend that is not said reaches so far to both sides of the joint, as a share of the bone's length.</summary>
    private const double SoftJoint = 0.15;

    private static readonly FormatKey ToKey = new("to", "a bone's name, or a ring's", "The bone that gets the share.");
    private static readonly FormatKey Table = new(
        "table",
        "{ \"<share>\": [strength, …], … }",
        "Raw strengths: lines, each at its place along the shape, from 0 to 1, whose strengths stand at even steps across. For what the other keys cannot say."
    );

    /// <summary>The key of a part.</summary>
    public static readonly FormatKey Key = new(
        "bones",
        "a bone's name, or [\"hips\", { \"to\": \"thigh.L\", … }, …]",
        "What it follows, in a file with a rig: there every part that is no guide needs it. The page bones explains it."
    );

    public static readonly FormatPage Page = new(
        "bones",
        "What a part follows: one bone's name, or a list that begins with one and goes on with blends. Each blend takes a share of all that stands before it and gives it to its bone, so nothing is ever left over: [\"hips\", { \"to\": \"thigh.L\", \"rows\": { \"118\": 0, \"132\": 1 } }] follows the hips above row 118 and the thigh from 132 on. What several blends share comes last, since a blend takes from all before it alike: trousers of one piece are [\"thigh.L\", { \"to\": \"thigh.R\", \"between\": [[8, 0, 0], [-8, 0, 0]] }, { \"to\": \"hips\", \"rows\": { \"118\": 1, \"132\": 0 } }]. Its keys say where and how strongly, and are multiplied; without any of them the share grows softly round the joint of the bone itself, which is right for a knee or an elbow. A sleeve or an arm whose walk brings it down needs a last blend at the armpit, from the arm towards the body, or it comes through there: { \"to\": \"chest\", \"between\": [[24, 0, 84], [16, 0, 90]] }. A ring shares by the angle round the figure. A part a mirror makes follows the bones of the other side. At most 32 blends, and at a point the four strongest bones count.",
        [ToKey, .. Strength.PlaceKeys, Table],
        """
        { "name": "leg.L", "shape": "tube", "colour": "#E8C09A", "columns": 12, "steps": 14,
          "path": [[9, 0, 116, 8], [10, 1, 158, 6], [10, 3, 196, 5]],
          "bones": ["hips", { "to": "thigh.L", "rows": { "118": 0, "132": 1 } }, { "to": "shin.L" }],
          "modifiers": [{ "kind": "mirror" }] }
        """
    );

    private readonly RigSpec _rig;
    private readonly int[] _first;
    private readonly Blend[] _blends;

    private PartBones(RigSpec rig, int[] first, Blend[] blends)
    {
        _rig = rig;
        _first = first;
        _blends = blends;
    }

    /// <summary>What follows one bone alone.</summary>
    public static PartBones Of(RigSpec rig, int bone) => new(rig, [bone], []);

    /// <param name="node">What the part says.</param>
    /// <param name="rig">The bones there are.</param>
    /// <param name="hasPlaces">Whether along and across mean something on the part.</param>
    public static PartBones Read(FileNode node, RigSpec rig, bool hasPlaces)
    {
        if (node.IsText)
            return new PartBones(rig, Find(node, rig), []);
        FileNode[] items = node.Items(MostBlends + 1, 1);
        if (!items[0].IsText)
            throw items[0].Refuse("the list begins with the name of the bone that has what no blend takes");
        return new PartBones(rig, Find(items[0], rig), [.. items.Skip(1).Select(item => ReadBlend(item, rig, hasPlaces))]);
    }

    /// <summary>The four strongest bones at a point, their weights summing to 1.</summary>
    /// <param name="place">Where the point lies; for the part a mirror made, on the side of the part it was made of.</param>
    /// <param name="along">How far down its shape it lies, from 0 to 1.</param>
    /// <param name="across">How far through its row it lies, from 0 to 1.</param>
    /// <param name="isMirrored">Whether a mirror made the part.</param>
    public JointInfluences At(Spot place, double along, double across, bool isMirrored)
    {
        // A ring goes round the whole figure, so there the point's real place counts.
        Spot real = isMirrored ? place with { X = -place.X } : place;
        Span<double> shares = stackalloc double[RigSpec.MostBones];
        shares = shares[.._rig.Bones.Count];
        shares.Clear();
        Give(shares, _first, 1, real);
        foreach (Blend blend in _blends)
        {
            double share = blend.Strength.At(place, along, across) * (blend.Table?.At(along, across).X ?? 1);
            if (blend.Joint is SoftBend joint)
                share *= joint.At(joint.IsRing ? real : place);
            if (share <= 0)
                continue;
            foreach (ref double other in shares)
                other *= 1 - share;
            Give(shares, blend.To, share, real);
        }

        var strongest = new InfluenceBlend(stackalloc ushort[InfluenceBlend.Capacity], stackalloc float[InfluenceBlend.Capacity]);
        for (int bone = 0; bone < shares.Length; bone++)
        {
            if (shares[bone] > 0)
                strongest.Add((ushort)(isMirrored ? _rig.OtherSideOf(bone) : bone), (float)shares[bone]);
        }

        return strongest.ToInfluences();
    }

    /// <summary>Adds a share to a bone, or to the two of a ring that stand nearest.</summary>
    private void Give(Span<double> shares, int[] to, double share, Spot real)
    {
        if (to.Length == 1)
        {
            shares[to[0]] += share;
            return;
        }

        RingPlace ring = _rig.Bones[to[0]].Ring!;
        double turn = Math.Atan2(real.X, ring.From.Y - real.Y) / Math.Tau;
        double at = (turn < 0 ? turn + 1 : turn) * to.Length;
        int before = (int)at;
        double on = Soft(at - before);
        shares[to[before % to.Length]] += share * (1 - on);
        shares[to[(before + 1) % to.Length]] += share * on;
    }

    private static Blend ReadBlend(FileNode node, RigSpec rig, bool hasPlaces)
    {
        node.Allow([.. Page.Keys.Select(key => key.Name)]);
        int[] to = Find(ToKey.Need(node), rig);
        FileNode? table = Table.Find(node);
        if (!hasPlaces)
        {
            Strength.RefusePlaces(node);
            if (table is FileNode own)
                throw own.Refuse($"a melt has no table: {Strength.NoPlaces}; say where with 'rows' or 'between' instead");
        }

        var strength = new Strength(node);
        return new Blend(
            to,
            strength,
            table is FileNode lines ? new PlaceTable(lines, value => new Vector4((float)value.Number(0, 1), 0, 0, 0)) : null,
            strength.IsEverywhere && table is null ? new SoftBend(rig, to[0]) : null
        );
    }

    private static int[] Find(FileNode name, RigSpec rig) =>
        rig.Find(name.String())
        ?? throw name.Refuse(
            $"the rig has no bone '{name.String()}'; the nearest is '{FileNode.Nearest(name.String(), [.. rig.Names])}'"
        );

    private static double Soft(double share)
    {
        double at = Math.Clamp(share, 0, 1);
        return at * at * (3 - (2 * at));
    }

    /// <param name="To">The bone that gets the share, or those of a ring.</param>
    /// <param name="Strength">How large the share is, by the place.</param>
    /// <param name="Table">The same from raw numbers, or null.</param>
    /// <param name="Joint">The same round the bone's own joint, when nothing else says where.</param>
    private sealed record Blend(int[] To, Strength Strength, PlaceTable? Table, SoftBend? Joint);

    /// <summary>Grows from nothing to full across the joint a bone turns in.</summary>
    private readonly struct SoftBend
    {
        private readonly Spot _joint;
        private readonly Spot _way;
        private readonly double _reach;

        public SoftBend(RigSpec rig, int number)
        {
            BoneSpec bone = rig.Bones[number];
            IsRing = bone.Ring is not null;
            (Spot from, Spot to) = bone.Ring is RingPlace ring ? (ring.From, ring.To) : (bone.From, bone.To);
            Spot way = (to - from).Unit();
            if (!IsRing && bone.Parent >= 0)
            {
                // Halfway between the two bones that meet, as the skin of a knee folds. A bone that leads elsewhere has no say.
                Spot before = (rig.Bones[bone.Parent].To - rig.Bones[bone.Parent].From).Unit();
                if (Spot.Dot(before, way) > 0.2)
                    way = (before + way).Unit();
            }

            _joint = from;
            _way = way;
            _reach = (to - from).Length * SoftJoint;
        }

        /// <summary>Whether it is that of a ring, told by the distance from the ring's middle.</summary>
        public bool IsRing { get; }

        public double At(Spot place)
        {
            if (IsRing)
            {
                double y = place.Y - _joint.Y;
                place = new Spot(Math.Sqrt((place.X * place.X) + (y * y)), _joint.Y, place.R);
            }

            return Soft((Spot.Dot(place - _joint, _way) + _reach) / (2 * _reach));
        }
    }
}
