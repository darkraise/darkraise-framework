namespace Darkraise.Win32UI.Tests;

using System.Reflection;
using Darkraise.Win32UI.Controls;

public class GraphOptionsGateTests
{
    /// <summary>
    /// The phase-1 exit criterion, made executable: every public settable member on NodeGraph that
    /// is configuration must be a forwarder onto an options group, which is exactly the set marked
    /// [Obsolete]. Members listed below are not configuration -- they are content, geometry or control state.
    /// </summary>
    [Fact]
    public void EveryConfigurationPropertyIsAForwarder()
    {
        string[] notConfiguration =
        [
            "Options",
            "Nodes",
            "Edges",
            "Annotations",
            "Viewport",
            "Selection",
            "Width",
            "Height",
            "Name",
            "Tag",
            "Parent",
            "IsVisualNode",
            "OwnerWindow",
            "LeftPressIntercept",
        ];

        var offenders = typeof(NodeGraph)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(p => p.CanWrite && p.SetMethod!.IsPublic)
            .Where(p => !notConfiguration.Contains(p.Name))
            .Where(p => p.GetCustomAttribute<ObsoleteAttribute>() is null)
            .Select(p => p.Name)
            .OrderBy(n => n)
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>
    /// NodeGraph's option change router dispatches on the changed member's name alone, with no
    /// notion of which group it came from. A name reused across two groups would therefore run one
    /// group's side effect for the other group's change, silently and without a compiler complaint.
    /// </summary>
    [Fact]
    public void OptionNamesAreUniqueAcrossTheGroups()
    {
        Type[] groups =
        [
            typeof(GraphInteractionOptions),
            typeof(GraphViewportOptions),
            typeof(GraphEdgeOptions),
            typeof(GraphNodeOptions),
            typeof(GraphChromeOptions),
        ];

        var duplicates = groups
            .SelectMany(g => g.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .GroupBy(p => p.Name)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .OrderBy(n => n)
            .ToList();

        Assert.Empty(duplicates);
    }
}
