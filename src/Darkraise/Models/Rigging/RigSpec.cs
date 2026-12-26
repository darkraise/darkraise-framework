using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Rigging;

/// <summary>The skeleton of a parts file, read and checked: every bone by itself, those of the other side and of rings included.</summary>
[Experimental("DRMODEL001")]
internal sealed class RigSpec
{
    public const int MostBones = 256;

    private const int LeastInRing = 3;

    private static readonly FormatKey From = new(
        "from",
        "[x, y, r]",
        "Where it begins: the joint it turns in. In a ring x is how far each bone stands from the upright line through [0, y]."
    );
    private static readonly FormatKey To = new("to", "[x, y, r]", "Where it ends.");
    private static readonly FormatKey ParentKey = new(
        "parent",
        "a bone's name",
        "The bone it hangs on and follows. The hips usually have none."
    );
    private static readonly CountKey Ring = new(
        "ring",
        LeastInRing,
        32,
        null,
        "Makes so many bones of it, evenly round the figure, for a skirt: skirt.0 in front, on towards the own left side. A part takes them all by the one name, skirt."
    );
    private static readonly NumberKey HangKey = new(
        "hang",
        0,
        1,
        0,
        "How much of its way down it keeps when its parent turns: at 0 it turns along, at 1 it goes on hanging as it did. For a long sleeve or a loose lock, about 0.75."
    );

    public static readonly FormatPage Page = new(
        "rig",
        "The skeleton: bones by their names, each from one point to another. Name them hips, spine, chest, neck, head, and shoulder, upper, lower, hand, thigh, shin and foot with .L behind, so that a walk finds them; other names are free. A bone that ends in .L makes the one in .R, on the figure's other side and hanging on its parent's other side. At most 256 bones. With a rig every part says by its bones which of them it follows.",
        [From, To, ParentKey, Ring, HangKey],
        """
        "rig": {
          "hips": { "from": [0, 0, 124], "to": [0, 0, 112] },
          "spine": { "from": [0, 0, 112], "to": [0, 0, 90], "parent": "hips" },
          "thigh.L": { "from": [9, 0, 122], "to": [10, 1, 158], "parent": "hips" },
          "shin.L": { "from": [10, 1, 158], "to": [10, 3, 192], "parent": "thigh.L" },
          "skirt": { "from": [16, 0, 119], "to": [40, 0, 185], "parent": "hips", "ring": 6 },
          "tail": { "from": [0, 14, 60], "to": [0, 20, 110], "parent": "spine", "hang": 0.75 }
        }
        """
    );

    private readonly Dictionary<string, int> _numbers;

    /// <summary>For every ring the numbers of its bones, the front one first.</summary>
    private readonly Dictionary<string, int[]> _rings;

    /// <summary>For every bone the one on the figure's other side, or itself.</summary>
    private readonly int[] _otherSides;

    private RigSpec(BoneSpec[] bones, Dictionary<string, int[]> rings)
    {
        Bones = bones;
        _numbers = bones.Select((bone, number) => (bone.Name, number)).ToDictionary(bone => bone.Name, bone => bone.number);
        _rings = rings;
        _otherSides = [.. bones.Select(bone => _numbers[OtherSide(bone.Name)])];
    }

    /// <summary>The bones, each behind its parent.</summary>
    public IReadOnlyList<BoneSpec> Bones { get; }

    /// <summary>Every name a part can take: the bones and the rings.</summary>
    public IEnumerable<string> Names => _numbers.Keys.Concat(_rings.Keys);

    /// <summary>The number of a bone, or -1.</summary>
    public int NumberOf(string name) => _numbers.GetValueOrDefault(name, -1);

    /// <summary>The number of the bone on the figure's other side; the same for one that has no side.</summary>
    public int OtherSideOf(int bone) => _otherSides[bone];

    /// <summary>The bones of a name, one alone or a ring's; null when there is none.</summary>
    public int[]? Find(string name) =>
        _rings.TryGetValue(name, out int[]? ring) ? ring : (NumberOf(name) is >= 0 and int one ? [one] : null);

    /// <summary>The name on the figure's other side: <c>arm.L</c> for <c>arm.R</c> and the other way round; itself when it has no side.</summary>
    public static string OtherSide(string name) =>
        name.Length > 2 && name[^2..] is ".L" ? name[..^2] + ".R"
        : name.Length > 2 && name[^2..] is ".R" ? name[..^2] + ".L"
        : name;

    public static RigSpec Read(FileNode node)
    {
        var typed = new Dictionary<string, (BoneSpec Bone, string? Parent, FileNode Node)>();
        var rings = new Dictionary<string, int>();
        foreach ((string key, FileNode value) in node.Members())
        {
            value.Allow([.. Page.Keys.Select(known => known.Name)]);
            if (key.Length is 0 or > FigureFile.LongestName || key.Any(char.IsControl))
                throw value.Refuse($"a bone needs a name of 1 to {FigureFile.LongestName} letters");
            if (key != OtherSide(key) && key.EndsWith(".R", StringComparison.Ordinal))
                throw value.Refuse($"type '{OtherSide(key)}' instead: a bone in .L makes the one in .R");
            Spot start = Shape.ReadSpot(From.Need(value));
            FileNode end = To.Need(value);
            Spot to = Shape.ReadSpot(end);
            if (!((to - start).Length > 1e-3))
                throw end.Refuse("this is the same point as 'from': a bone has a length");
            string? parent = ParentKey.Find(value)?.String();
            var bone = new BoneSpec(key, -1, start, to, HangKey.Read(value), null);
            if (Ring.Read(value) is int count)
            {
                if (OtherSide(key) != key)
                    throw Ring.Need(value).Refuse("a ring goes round the figure, so its name has no side");
                if (start.X < 0 || to.X < 0)
                    throw (start.X < 0 ? From : To).Need(value).Refuse("in a ring x is a distance from the middle, 0 or more");
                rings.Add(key, count);
                for (int i = 0; i < count; i++)
                    Add(OfRing(bone, i, count), parent, value);
                continue;
            }

            Add(bone, parent, value);
            if (key.EndsWith(".L", StringComparison.Ordinal))
                Add(
                    bone with
                    {
                        Name = OtherSide(key),
                        From = start with { X = -start.X },
                        To = to with { X = -to.X },
                    },
                    parent is null ? null : OtherSide(parent),
                    value
                );
        }

        if (typed.Count == 0)
            throw node.Refuse("there is no bone");
        BoneSpec[] bones = Order(typed, rings);
        var numbers = bones.Select((bone, number) => (bone.Name, number)).ToDictionary(bone => bone.Name, bone => bone.number);
        return new RigSpec(
            bones,
            rings.ToDictionary(
                ring => ring.Key,
                ring => Enumerable.Range(0, ring.Value).Select(i => numbers[NameInRing(ring.Key, i)]).ToArray()
            )
        );

        void Add(BoneSpec bone, string? parent, FileNode place)
        {
            if (rings.ContainsKey(bone.Name) || !typed.TryAdd(bone.Name, (bone, parent, place)))
                throw place.Refuse($"there is already a bone '{bone.Name}': one in .L makes the one in .R, and a ring its own");
            if (typed.Count > MostBones)
                throw new ModelLimitExceededException($"{place.Place}: there are more than {MostBones} bones");
        }
    }

    private static string NameInRing(string ring, int number) => string.Create(CultureInfo.InvariantCulture, $"{ring}.{number}");

    private static BoneSpec OfRing(BoneSpec bone, int number, int count)
    {
        (double sin, double cos) = Math.SinCos(Math.Tau * number / count);
        return bone with
        {
            Name = NameInRing(bone.Name, number),
            From = Round(bone.From),
            To = Round(bone.To),
            Ring = new RingPlace(bone.From, bone.To, (double)number / count),
        };

        // 0 is the front, y below 0, and a quarter the own left side.
        Spot Round(Spot spot) => new(spot.X * sin, spot.Y - (spot.X * cos), spot.R);
    }

    /// <summary>The bones in the order of the file, but each behind its parent.</summary>
    private static BoneSpec[] Order(
        Dictionary<string, (BoneSpec Bone, string? Parent, FileNode Node)> typed,
        Dictionary<string, int> rings
    )
    {
        var ordered = new List<BoneSpec>();
        var numbers = new Dictionary<string, int>();
        foreach ((_, string? parent, FileNode node) in typed.Values)
        {
            if (parent is null || typed.ContainsKey(parent))
                continue;
            throw ParentKey
                .Need(node)
                .Refuse(
                    rings.ContainsKey(parent)
                        ? $"'{parent}' is a ring: name one of its bones, such as '{NameInRing(parent, 0)}'"
                        : $"there is no bone '{parent}'; the nearest is '{FileNode.Nearest(parent, [.. typed.Keys])}'"
                );
        }

        foreach (string name in typed.Keys)
        {
            // Up to the first bone that is in already, and back down.
            var chain = new Stack<string>();
            var seen = new HashSet<string>();
            for (string? at = name; at is not null && !numbers.ContainsKey(at); at = typed[at].Parent)
            {
                if (!seen.Add(at))
                    throw ParentKey.Need(typed[at].Node).Refuse($"the parents of '{at}' go round in a circle");
                chain.Push(at);
            }

            foreach (string next in chain)
            {
                (BoneSpec bone, string? parent, _) = typed[next];
                numbers.Add(next, ordered.Count);
                ordered.Add(bone with { Parent = parent is null ? -1 : numbers[parent] });
            }
        }

        return [.. ordered];
    }
}

/// <summary>One bone.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Parent">The number of the bone it hangs on, or -1.</param>
/// <param name="From">Where it begins, in dots.</param>
/// <param name="To">Where it ends.</param>
/// <param name="Hang">How much of its way down it keeps when its parent turns.</param>
/// <param name="Ring">Its place in a ring, or null.</param>
[Experimental("DRMODEL001")]
internal sealed record BoneSpec(string Name, int Parent, Spot From, Spot To, double Hang, RingPlace? Ring);

/// <summary>Where a bone stands in its ring.</summary>
/// <param name="From">The beginning of the bones as it was typed: x the distance from the middle.</param>
/// <param name="To">Their end.</param>
/// <param name="Turn">How far round it stands, in turns: 0 in front, a quarter at the own left side.</param>
[Experimental("DRMODEL001")]
internal sealed record RingPlace(Spot From, Spot To, double Turn);
