namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>
/// The object enumeration every compiled index is a position in: <c>ChangeState(n)</c>,
/// <c>DChange(n)</c>, <c>DAdd(n)</c> and a group's state all name a slot in one of these lists.
/// </summary>
public sealed class ScriptCompileContext
{
    private readonly ScriptSourceDocument document;
    private readonly List<ScriptObject> ordered;
    private readonly Dictionary<string, List<ScriptObject>> byType = [];
    private readonly Dictionary<int, int> stateIndex;
    private readonly Dictionary<int, int> dialogMessageIndex;
    private readonly Dictionary<int, int> dialogAnswerIndex;
    private readonly Dictionary<int, int> dialogIndex;
    private readonly Dictionary<int, int> groupIndex;
    private readonly Dictionary<int, int> starIndex;

    private ScriptCompileContext(ScriptSourceDocument document)
    {
        this.document = document;
        ordered = document.Objects.OrderBy(o => o.Id).ToList();

        foreach (var obj in ordered)
        {
            if (!byType.TryGetValue(obj.Type, out var list))
            {
                list = [];
                byType[obj.Type] = list;
            }

            list.Add(obj);
        }

        States = ByType("TState");
        DialogMessages = ByType("TDialogMsg");
        DialogAnswers = ByType("TDialogAnswer");
        Dialogs = ByType("TDialog");
        Groups = ByType("TGroup");

        // Stability is load-bearing: stars of equal priority must keep # order, which is what the
        // reference's bubble sort on strict greater-than yields.
        Stars = ByType("TStar").OrderBy(PriorityOf).ToList();

        stateIndex = BuildIndex(States);
        dialogMessageIndex = BuildIndex(DialogMessages);
        dialogAnswerIndex = BuildIndex(DialogAnswers);
        dialogIndex = BuildIndex(Dialogs);
        groupIndex = BuildIndex(Groups);
        starIndex = BuildIndex(Stars);
    }

    public IReadOnlyList<ScriptObject> States { get; }

    public IReadOnlyList<ScriptObject> DialogMessages { get; }

    public IReadOnlyList<ScriptObject> DialogAnswers { get; }

    public IReadOnlyList<ScriptObject> Dialogs { get; }

    public IReadOnlyList<ScriptObject> Groups { get; }

    public IReadOnlyList<ScriptObject> Stars { get; }

    public static ScriptCompileContext Create(ScriptSourceDocument document) => new(document);

    /// <summary>Orders by y, then x, then <c>#</c>.</summary>
    public static void SortByPosition(List<ScriptObject> nodes)
    {
        // The # tie-break is ours, not the reference's: 2004 sorts segmented lists (all Tops, then
        // all Tifs) so equal positions keep type-segment order instead of global # order. The corpus
        // has one cross-type tie (Mod_ShuWarriors.rson: Top#8, Top#10, Tif#113 all at 20,0) where
        // both orderings agree, but an editor allowing two nodes on one point can expose the gap.
        nodes.Sort(
            (a, b) =>
            {
                var cmp = a.PosY.CompareTo(b.PosY);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = a.PosX.CompareTo(b.PosX);
                return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
            }
        );
    }

    public IReadOnlyList<ScriptObject> ByType(string type) => byType.TryGetValue(type, out var list) ? list : [];

    public int IndexOfState(ScriptObject state) => Lookup(stateIndex, state);

    public int IndexOfDialogMessage(ScriptObject message) => Lookup(dialogMessageIndex, message);

    public int IndexOfDialogAnswer(ScriptObject answer) => Lookup(dialogAnswerIndex, answer);

    public int IndexOfDialog(ScriptObject dialog) => Lookup(dialogIndex, dialog);

    public int IndexOfGroup(ScriptObject group) => Lookup(groupIndex, group);

    public int IndexOfStar(ScriptObject star) => Lookup(starIndex, star);

    public IReadOnlyList<ScriptObject> OutgoingTargets(ScriptObject source, string targetType) =>
        Targets(document.Links.Where(l => l.Begin == source.Id).Select(l => l.End), targetType);

    public IReadOnlyList<ScriptObject> RelatedTargets(ScriptObject node, string targetType) =>
        Targets(
            document.Links.Where(l => l.Begin == node.Id || l.End == node.Id).Select(l => l.Begin == node.Id ? l.End : l.Begin),
            targetType
        );

    public ScriptLink? FindOutgoingLink(ScriptObject source, ScriptObject target) =>
        document.Links.FirstOrDefault(l => l.Begin == source.Id && l.End == target.Id);

    /// <summary>Code entry points: the code nodes nothing links into, in execution-listing order.</summary>
    public IReadOnlyList<ScriptObject> CodeRoots()
    {
        var linked = document.Links.Select(l => l.End).ToHashSet();
        var roots = ordered
            .Where(o => (o.Type == "Top" || o.Type == "Tif" || o.Type == "Twhile") && !linked.Contains(o.Id))
            .ToList();
        SortByPosition(roots);
        return roots;
    }

    private static Dictionary<int, int> BuildIndex(IReadOnlyList<ScriptObject> list)
    {
        var map = new Dictionary<int, int>(list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            map[list[i].Id] = i;
        }

        return map;
    }

    private static int Lookup(Dictionary<int, int> map, ScriptObject obj) => map.TryGetValue(obj.Id, out var index) ? index : -1;

    private static int PriorityOf(ScriptObject star) =>
        star.Payload.TryGetValue("Priority", out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var priority)
            ? priority
            : 0;

    private IReadOnlyList<ScriptObject> Targets(IEnumerable<int> ids, string targetType)
    {
        var wanted = ids.ToHashSet();
        return ByType(targetType).Where(o => wanted.Contains(o.Id)).ToList();
    }
}
